using System;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using D=System.Collections.Generic.Dictionary<string,object>;

namespace FluxLine {
    // A deliberately small projection of the official app-server responses.
    // Never serialize the account object, conversations, errors, or reset IDs.
    internal static class ChatUsage {
        static readonly string[] Plans={"pro","prolite","proplus","pro100","pro200","pro500","free","go","plus","team","business","enterprise","edu","unknown"};
        static readonly string[] Metrics={"lifetimeTokens","peakDailyTokens","longestRunningTurnSec","currentStreakDays","longestStreakDays"};
        static readonly string[] Codes={"ok","network","invalid","timeout","unavailable","missing","login","untrusted","storage","canceled"};
        static readonly Regex SafeId=new Regex(@"\A[a-z][a-z0-9_.-]{0,38}\z",RegexOptions.CultureInvariant);
        const long MaxTime=253402300799999L;
        static long Whole(D d,string key,long max=9007199254740991L){
            double n=J.Num(d,key,-1);
            return n<0||n>max||n!=Math.Floor(n)?-1:(long)n;
        }
        static string Plan(string value){
            var plan=(value??"").Replace("_","").Replace("-","").ToLowerInvariant();
            return Plans.Contains(plan)?plan:"unknown";
        }
        internal static string Badge(D usage){
            switch(Plan(J.Str(usage,"plan"))){
                case "pro":case "prolite":case "proplus":return "Pro";
                case "pro100":return "Pro 100";
                case "pro200":return "Pro 200";
                case "pro500":return "Pro 500";
                case "plus":return "Plus";case "free":return "Free";case "go":return "Go";
                case "team":case "business":return "Business";
                case "enterprise":return "Enterprise";case "edu":return "Edu";
                default:return "Codex";
            }
        }
        internal static string Explain(string code){
            switch(code){
                case "ok":return "已更新";
                case "network":return "网络异常";
                case "timeout":return "查询超时";
                case "invalid":return "读数格式异常";
                case "login":return "请登录 Codex";
                case "missing":return "未找到 Codex";
                case "untrusted":return "未通过签名验证";
                case "canceled":return "刷新已停止";
                case "storage":return "无法保存读数";
                case "unavailable":return "未返回用量";
                default:return "等待读取";
            }
        }
        internal static string Period(int minutes){
            if(minutes<=0)return "当前周期";
            if(minutes==10080)return "每周";
            if(minutes==1440)return "每日";
            if(minutes%1440==0)return minutes/1440+" 天";
            if(minutes%60==0)return minutes/60+" 小时";
            return minutes+" 分钟";
        }
        internal static string Resource(string id){
            switch(id){
                case "codex":return "Codex";
                case "chatgpt":return "ChatGPT";
                case "codex_review":case "code_review":case "codex_code_review":return "代码审查";
                case "codex_other":return "其他 Codex 用量";
                case "codex_spark":return "Codex Spark";
                default:return id.Replace('_',' ');
            }
        }
        static string Id(string raw){
            raw=(raw??"").ToLowerInvariant();
            if(!SafeId.IsMatch(raw)||Regex.IsMatch(raw,@"(?:token|secret|bearer|password|sk-|[a-z0-9]{22}|\d{8})"))return "";
            return raw;
        }
        static void Window(List<D> windows,string id,D row,bool cache){
            if(windows.Count>=48||id.Length==0||row.Count==0)return;
            double n=J.Num(row,cache?"used":"usedPercent",-1);
            if(n<0||n>100)return;
            long span=Whole(row,cache?"minutes":"windowDurationMins",5256000);
            long reset=Whole(row,cache?"resetAt":"resetsAt",cache?MaxTime:MaxTime/1000);
            if(!cache&&reset>0)reset*=1000;
            span=Math.Max(0,span);
            if(reset<946684800000L)reset=0;
            if(windows.Any(w=>J.Str(w,"id")==id&&J.Num(w,"minutes")==span&&J.Num(w,"resetAt")==reset))return;
            windows.Add(new D{["id"]=id,["used"]=n,["minutes"]=span,["resetAt"]=reset});
        }
        static void Activity(D output,D src,bool cache){
            var summary=cache?src:J.Obj(src,"summary");
            foreach(var key in Metrics){
                long n=Whole(summary,key);
                if(n>=0)output[key]=n;
            }
            var byDate=new SortedDictionary<string,long>(StringComparer.Ordinal);
            foreach(var d in J.Arr(src,cache?"days":"dailyUsageBuckets").OfType<D>().Take(4096)){
                var s=J.Str(d,cache?"date":"startDate");
                long n=Whole(d,"tokens");
                if(n>=0&&DateTime.TryParseExact(s,"yyyy-MM-dd",CultureInfo.InvariantCulture,
                    DateTimeStyles.None,out var dt)&&dt.Year>=2000&&dt<=DateTime.UtcNow.Date.AddDays(1))
                    byDate[s]=n;
            }
            if(byDate.Count>0)output["days"]=byDate.Skip(Math.Max(0,byDate.Count-30))
                .Select(pair=>new D{["date"]=pair.Key,["tokens"]=pair.Value}).ToArray();
        }
        static void TaskTotals(D output,D src){
            // Keep only verified counts. Never preserve the returned task list.
            var totals=J.Obj(src,"tasks");
            long active=Whole(totals,"active",100000),paused=Whole(totals,"paused",100000);
            if(active>=0&&paused>=0)output["tasks"]=new D{["active"]=active,["paused"]=paused};
        }
        static void Credits(D output,D src){
            if(J.Bool(src,"unlimited")){output["unlimited"]=true;return;}
            double balance=J.Num(src,"balance",-1);
            if(balance>=0&&balance<=9007199254740991d)output["balance"]=balance;
        }
        internal static D Parse(D response,long at){
            var first=J.Obj(response,"rateLimits");
            var buckets=J.Obj(response,"rateLimitsByLimitId");
            var main=J.Obj(buckets,"codex");
            if(main.Count==0)main=first;
            var plan=Plan(J.Str(main,"planType",J.Str(first,"planType")));
            var clean=new D{["at"]=at,["status"]="ok",["plan"]=plan};
            string owner=Identity.Key(J.Str(response,"owner"));
            if(owner!="")clean["owner"]=owner;
            var windows=new List<D>();
            void AddBucket(D bucket,string fallback){
                var id=Id(J.Str(bucket,"limitId",fallback));
                Window(windows,id,J.Obj(bucket,"primary"),false);
                Window(windows,id,J.Obj(bucket,"secondary"),false);
            }
            AddBucket(main,"codex");
            foreach(var kv in buckets.Take(48)){
                if(kv.Value is D b&&!object.ReferenceEquals(main,b))AddBucket(b,kv.Key);
            }
            if(!object.ReferenceEquals(first,main))AddBucket(first,"codex");
            clean["windows"]=windows.ToArray();
            var credits=J.Obj(main,"credits");
            Credits(clean,credits);
            if(!clean.ContainsKey("balance")&&!clean.ContainsKey("unlimited"))Credits(clean,J.Obj(first,"credits"));
            var count=Whole(J.Obj(response,"rateLimitResetCredits"),"availableCount",1000000);
            if(count>=0)clean["resets"]=count;
            Activity(clean,J.Obj(response,"activity"),false);
            TaskTotals(clean,response);
            if(windows.Count==0&&!clean.ContainsKey("balance")&&!clean.ContainsKey("unlimited")&&!clean.ContainsKey("resets"))
                throw new CodexException(first.Count==0&&buckets.Count==0?"unavailable":"invalid");
            return clean;
        }
        internal static D Restore(D src){
            string code=J.Str(src,"status");
            var clean=new D();
            if(Codes.Contains(code))clean["status"]=code;
            var at=Whole(src,"at",MaxTime);
            string owner=Identity.Key(J.Str(src,"owner"));
            if(at<=0||at>Snapshot.Clock+60000||code!="ok"&&(!Identity.Temporary(code)||owner==""))return code=="ok"?new D():clean;
            if(owner!="")clean["owner"]=owner;
            clean["at"]=at;clean["plan"]=Plan(J.Str(src,"plan"));
            var windows=new List<D>();
            foreach(var row in J.Arr(src,"windows").OfType<D>().Take(48))Window(windows,Id(J.Str(row,"id")),row,true);
            clean["windows"]=windows.ToArray();
            Credits(clean,src);
            var count=Whole(src,"resets",1000000);
            if(count>=0)clean["resets"]=count;
            Activity(clean,src,true);
            TaskTotals(clean,src);
            return clean;
        }
        internal static D[] Windows(D info)=>J.Arr(info,"windows").OfType<D>().ToArray();
        internal static bool Expired(D row,long now)=>J.Num(row,"resetAt")>0&&J.Num(row,"resetAt")<=now;
        internal static long Next(D usage,long now){
            long at=(long)J.Num(usage,"at");
            if(at<=0||J.Str(usage,"status")!="ok")return now;
            long due=at+Snapshot.Interval;
            foreach(var w in Windows(usage)){
                long reset=(long)J.Num(w,"resetAt");
                if(reset>at&&reset<due)due=reset+5000;
            }
            return due;
        }
    }
}
