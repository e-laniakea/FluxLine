using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using D=System.Collections.Generic.Dictionary<string,object>;

namespace Laniakea {
    internal sealed class ClaudeException:Exception {
        internal readonly string Code;
        internal readonly int RetryAfterSec;
        internal ClaudeException(string code,int retryAfterSec=0):base(code){
            Code=code;RetryAfterSec=retryAfterSec;
        }
    }

    // Read-only OAuth usage query for Claude Code CLI credentials.
    // Never touches refreshToken, never caches or logs accessToken.
    internal static class ClaudeClient {
        const string Endpoint="https://api.anthropic.com/api/oauth/usage";
        const string BetaHeader="oauth-2025-04-20";
        const long MaxTime=253402300799999L;
        static readonly string[] Plans={"max_20x","max_5x","max","pro","team","enterprise","free","unknown"};
        static readonly string[] Codes={"ok","network","timeout","login","missing","rateLimit","invalid","unavailable","canceled"};
        static readonly string[] WindowIds={"5h","week","sonnet","opus"};
        static readonly string[] Currencies={"USD","EUR","GBP","JPY","CNY"};
        static readonly SemaphoreSlim Gate=new SemaphoreSlim(1,1);

        static string DefaultCredsPath(){
            string home=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return string.IsNullOrEmpty(home)?"":Path.Combine(home,".claude",".credentials.json");
        }

        internal static bool Installed(string overridePath=null){
            return TryReadCredentials(overridePath,out _,out _,out _);
        }

        static bool TryReadCredentials(string overridePath,out string token,out string plan,out long expiresAt){
            token="";plan="unknown";expiresAt=0;
            try{
                string path=overridePath??DefaultCredsPath();
                if(string.IsNullOrEmpty(path))return false;
                var file=new FileInfo(path);
                if(!file.Exists||(file.Attributes&FileAttributes.ReparsePoint)!=0||file.Length<=2||file.Length>256*1024)return false;
                var root=J.Read(path);
                var oauth=J.Obj(root,"claudeAiOauth");
                string access=J.Str(oauth,"accessToken").Trim();
                if(access.Length<8||access.Length>8192)return false;
                token=access;
                double exp=J.Num(oauth,"expiresAt",0);
                if(exp>0&&exp<=MaxTime){
                    // Some versions store seconds, most store milliseconds.
                    expiresAt=exp<100000000000d?(long)(exp*1000):(long)exp;
                }
                plan=NormalizePlan(J.Str(oauth,"subscriptionType"),J.Str(oauth,"rateLimitTier"));
                return true;
            }catch{return false;}
        }

        internal static string NormalizePlan(string subscriptionType,string rateLimitTier=""){
            string raw=((subscriptionType??"")+" "+(rateLimitTier??"")).ToLowerInvariant();
            if(raw.Contains("20x"))return "max_20x";
            if(raw.Contains("5x"))return "max_5x";
            if(raw.Contains("max"))return "max";
            if(raw.Contains("pro"))return "pro";
            if(raw.Contains("enterprise"))return "enterprise";
            if(raw.Contains("team"))return "team";
            if(raw.Contains("free"))return "free";
            return "unknown";
        }

        internal static string Badge(D usage){
            switch(J.Str(usage,"plan")){
                case "max_20x":return "Max 20x";
                case "max_5x":return "Max 5x";
                case "max":return "Max";
                case "pro":return "Pro";
                case "team":return "Team";
                case "enterprise":return "Enterprise";
                case "free":return "Free";
                default:return "Claude";
            }
        }

        internal static string Explain(string code){
            switch(code){
                case "ok":return "已更新";
                case "login":return "请在终端运行 claude 重新登录";
                case "missing":return "未找到 Claude Code 登录凭证";
                case "rateLimit":return "请求受限，稍后自动重试";
                case "network":return "网络异常";
                case "timeout":return "查询超时";
                case "invalid":return "读数格式异常";
                case "canceled":return "刷新已停止";
                case "unavailable":return "未返回用量";
                default:return "等待读取";
            }
        }

        internal static string WindowTitle(string id){
            switch(id){
                case "5h":return "5 小时剩余";
                case "week":return "每周剩余";
                case "sonnet":return "Sonnet 每周剩余";
                case "opus":return "Opus 每周剩余";
                default:return "周期剩余";
            }
        }

        internal static async Task<D> ReadAsync(CancellationToken ct){
            return await ReadFromAsync(ct,null).ConfigureAwait(false);
        }

        internal static async Task<D> ReadFromAsync(CancellationToken ct,string credsPath){
            ct.ThrowIfCancellationRequested();
            if(!Gate.Wait(0))throw new ClaudeException("unavailable");
            try{
                if(!TryReadCredentials(credsPath,out string token,out string plan,out long expiresAt))
                    throw new ClaudeException("missing");
                if(expiresAt>0&&expiresAt<=Snapshot.Clock)
                    throw new ClaudeException("login");
                var raw=await FetchAsync(token,ct).ConfigureAwait(false);
                return Parse(raw,plan,Snapshot.Clock);
            }catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
            catch(ClaudeException){throw;}
            catch{throw new ClaudeException("network");}
            finally{Gate.Release();}
        }

        static async Task<D> FetchAsync(string token,CancellationToken ct){
            try{ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;}catch{}
            var req=(HttpWebRequest)WebRequest.Create(Endpoint);
            req.Method="GET";
            req.Accept="application/json";
            req.UserAgent="Laniakea/3.6.15";
            req.Headers[HttpRequestHeader.Authorization]="Bearer "+token;
            req.Headers["anthropic-beta"]=BetaHeader;
            req.AllowAutoRedirect=false;
            req.PreAuthenticate=false;
            req.UseDefaultCredentials=false;
            using(var linked=CancellationTokenSource.CreateLinkedTokenSource(ct))
            using(linked.Token.Register(req.Abort)){
                linked.CancelAfter(15000);
                try{
                    using(var res=(HttpWebResponse)await req.GetResponseAsync().ConfigureAwait(false)){
                        if(res.StatusCode!=HttpStatusCode.OK||res.ContentLength>256*1024)
                            throw new ClaudeException("unavailable");
                        using(var reader=new StreamReader(res.GetResponseStream(),Encoding.UTF8)){
                            var buf=new char[256*1024+1];
                            int n=await reader.ReadBlockAsync(buf,0,buf.Length).ConfigureAwait(false);
                            if(n<=0||n>=buf.Length)throw new ClaudeException("invalid");
                            try{return J.Parse(new string(buf,0,n));}
                            catch{throw new ClaudeException("invalid");}
                        }
                    }
                }catch(WebException ex){
                    if(ct.IsCancellationRequested)throw new OperationCanceledException(ct);
                    if(linked.IsCancellationRequested)throw new ClaudeException("timeout");
                    using(var err=ex.Response as HttpWebResponse){
                        if(err!=null){
                            int status=(int)err.StatusCode;
                            if(status==401||status==403)throw new ClaudeException("login");
                            if(status==429)throw new ClaudeException("rateLimit",ParseRetryAfter(err.Headers["Retry-After"]));
                            throw new ClaudeException("unavailable");
                        }
                    }
                    throw new ClaudeException("network");
                }
            }
        }

        internal static int ParseRetryAfter(string raw){
            if(string.IsNullOrWhiteSpace(raw))return 300;
            if(int.TryParse(raw.Trim(),NumberStyles.Integer,CultureInfo.InvariantCulture,out int sec))
                return Math.Max(60,Math.Min(86400,sec));
            if(DateTimeOffset.TryParse(raw.Trim(),CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out var when)){
                long diff=(long)Math.Ceiling((when-DateTimeOffset.UtcNow).TotalSeconds);
                return (int)Math.Max(60,Math.Min(86400,diff));
            }
            return 300;
        }

        static long ParseReset(D row,bool cache){
            if(cache){
                double n=J.Num(row,"resetAt",0);
                return n>=946684800000d&&n<=MaxTime&&n==Math.Floor(n)?(long)n:0;
            }
            string iso=J.Str(row,"resets_at");
            if(iso.Length>0&&DateTimeOffset.TryParse(iso,CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind,out var dto)){
                long ms=dto.ToUnixTimeMilliseconds();
                return ms>=946684800000L&&ms<=MaxTime?ms:0;
            }
            double num=J.Num(row,"resets_at",0);
            if(num>0){
                long ms=num<100000000000d?(long)(num*1000):(long)num;
                return ms>=946684800000L&&ms<=MaxTime?ms:0;
            }
            return 0;
        }

        static void AddWindow(List<D> list,string id,int minutes,D row,bool cache){
            if(row==null||row.Count==0)return;
            double used=J.Num(row,cache?"used":"utilization",-1);
            if(used<0||used>100||double.IsNaN(used)||double.IsInfinity(used))return;
            long reset=ParseReset(row,cache);
            list.Add(new D{["id"]=id,["used"]=Math.Round(used,2),["minutes"]=minutes,["resetAt"]=reset});
        }

        static void AddExtra(D target,D raw,bool cache){
            if(raw==null||raw.Count==0)return;
            bool enabled=J.Bool(raw,cache?"enabled":"is_enabled");
            if(!enabled)return;
            double used=J.Num(raw,cache?"used":"used_credits",-1);
            double limit=J.Num(raw,cache?"limit":"monthly_limit",-1);
            if(used<0||limit<0||used>9007199254740991d||limit>9007199254740991d)return;
            string cur=J.Str(raw,"currency","USD").ToUpperInvariant();
            if(!Currencies.Contains(cur))cur="USD";
            target["extra"]=new D{["enabled"]=true,["used"]=Math.Round(used,2),["limit"]=Math.Round(limit,2),["currency"]=cur};
        }

        internal static D Parse(D raw,string plan,long at){
            if(raw==null)throw new ClaudeException("invalid");
            var windows=new List<D>();
            AddWindow(windows,"5h",300,J.Obj(raw,"five_hour"),false);
            AddWindow(windows,"week",10080,J.Obj(raw,"seven_day"),false);
            AddWindow(windows,"sonnet",10080,J.Obj(raw,"seven_day_sonnet"),false);
            AddWindow(windows,"opus",10080,J.Obj(raw,"seven_day_opus"),false);
            var clean=new D{
                ["at"]=at,
                ["status"]="ok",
                ["plan"]=Plans.Contains(plan)?plan:"unknown",
                ["windows"]=windows.ToArray()
            };
            AddExtra(clean,J.Obj(raw,"extra_usage"),false);
            if(windows.Count==0&&!clean.ContainsKey("extra"))
                throw new ClaudeException("unavailable");
            return clean;
        }

        internal static D Restore(D src){
            if(src==null||src.Count==0)return new D();
            string code=J.Str(src,"status");
            var clean=new D();
            if(Codes.Contains(code))clean["status"]=code;
            double atNum=J.Num(src,"at",0);
            long at=atNum>0&&atNum<=Snapshot.Clock+60000&&atNum==Math.Floor(atNum)?(long)atNum:0;
            bool keepPrior=code=="ok"||Identity.Temporary(code)||code=="rateLimit";
            if(at<=0||!keepPrior)return code=="ok"?new D():clean;
            clean["at"]=at;
            string plan=J.Str(src,"plan","unknown");
            clean["plan"]=Plans.Contains(plan)?plan:"unknown";
            var windows=new List<D>();
            foreach(var row in J.Arr(src,"windows").OfType<D>().Take(8)){
                string id=J.Str(row,"id");
                if(!WindowIds.Contains(id)||windows.Any(w=>J.Str(w,"id")==id))continue;
                int mins=id=="5h"?300:10080;
                AddWindow(windows,id,mins,row,true);
            }
            clean["windows"]=windows.ToArray();
            AddExtra(clean,J.Obj(src,"extra"),true);
            return clean;
        }

        internal static D[] Windows(D info)=>J.Arr(info,"windows").OfType<D>().ToArray();
        internal static bool Expired(D row,long now)=>J.Num(row,"resetAt")>0&&J.Num(row,"resetAt")<=now;

        internal static long Next(D usage,long now,long interval=Snapshot.Interval){
            long at=(long)J.Num(usage,"at");
            if(at<=0||J.Str(usage,"status")!="ok")return now;
            long due=at+interval;
            foreach(var w in Windows(usage)){
                long reset=(long)J.Num(w,"resetAt");
                if(reset>at&&reset<due)due=reset+5000;
            }
            return Math.Max(now+60000,due);
        }

        internal static string FormatMoney(double cents,string currency){
            double amount=cents/100.0;
            string symbol=currency=="EUR"?"€":currency=="GBP"?"£":currency=="JPY"||currency=="CNY"?"¥":"$";
            return symbol+amount.ToString(amount%1==0?"0":"0.00",CultureInfo.InvariantCulture);
        }
    }
}
