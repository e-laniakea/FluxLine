using System;
using System.Globalization;
using System.Linq;
using D=System.Collections.Generic.Dictionary<string,object>;

namespace Laniakea {
    internal sealed class Reading {
        internal string Text="—", Unit="", Hint="等待检查", Reason="";
        internal bool Old,Valid;
        internal double Ratio=-1,ResetAt;
        internal int Minutes;
        internal string Label=>Text+(Unit.Length>0?" "+Unit:"");
    }

    internal sealed class Snapshot {
        internal const long Interval=Preferences.DefaultMinutes*60000L;
        readonly long webInterval;
        internal readonly D Raw;
        internal readonly long Now,Last,Due;
        internal readonly bool CliFailed;
        internal string DisplayName=>AccountLabel.Clean(J.Str(Raw,"displayName"));
        internal static long Clock=>DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        internal static string Num(double n)=>n.ToString("#,0.####",CultureInfo.InvariantCulture);
        internal static string Storage(double gb,out string unit){
            if(gb>=1024){unit="TB";return Num(Math.Round(gb/1024.0,1));}
            unit="GB";return Num(gb);
        }
        internal static string Local(double ms,string format="HH:mm")=>ms<=0||ms>253402300799999d?"—":
            DateTimeOffset.FromUnixTimeMilliseconds((long)ms).ToLocalTime().ToString(format,CultureInfo.InvariantCulture);
        internal Snapshot(D d,long now,bool error=false,long webInterval=Interval) {
            this.webInterval=webInterval;
            Raw=d; Now=now; Last=(long)J.Num(d,"lastRun");Due=Last>0?Last+webInterval:0;CliFailed=error;
        }
        internal static string State(string state) {
            switch(state) {
                case "ok":return "";
                case "noBilling":return "未开通结算";
                case "login":return "需登录";
                case "network":return "网络异常";
                case "timeout":return "超时";
                case "unsupported":return "暂不支持";
                case "closed":return "标签已接管或关闭";
                case "canceled":return "已停止";
                case "skipped":return "未更新";
                case "redirected":return "网页跳转，请检查登录";
                case "mismatch":return "账号不一致";
                case "invalid":return "读数无效";
                case "noBrowser":return "暂无可用窗口";
                case "changed":return "页面已变化";
                case "unavailable":return "未提供读数";
                default:return "待查询";
            }
        }
        internal bool WebOld(double at)=>at<=0||Now-at>webInterval+90000||at>Now+60000;
        internal bool Old(double at)=>WebOld(at);
        internal Reading Web(string key) {
            var info=J.Obj(J.Obj(Raw,"web"),key);
            var status=State(J.Str(J.Obj(Raw,"webState"),key));
            double at=J.Num(info,"at"),cap=J.Num(info,"limit");
            var r=new Reading{Reason=status,Hint=status};
            if(at<=0||status!=""&&(!Identity.Temporary(J.Str(J.Obj(Raw,"webState"),key))||
                Identity.Key(J.Str(info,"owner"))==""||J.Str(info,"owner")!=J.Str(Raw,"webOwner")))return r;
            r.Valid=true; r.Old=status!=""||WebOld(at);
            r.Hint=(r.Old?"上次读数  ":"官网  ")+Local(at,"MM/dd HH:mm")+(status!=""?" · "+status:"");
            string unit=J.Str(info,"unit");
            if(cap>0) {
                double used=J.Num(info,"used");
                double left=Math.Max(0,cap-used);
                r.Ratio=100*left/cap;
                if(unit=="%"){r.Text=Num(Math.Round(r.Ratio,2))+"%";return r;}
                if(key=="storage"&&unit=="GB")r.Text=Storage(left,out r.Unit);
                else{r.Text=Num(left);r.Unit=unit;}
                r.Hint+="\n已用 "+Num(used)+" / "+Num(cap)+" "+unit;
            } else {
                if(key=="storage"&&unit=="GB")r.Text=Storage(J.Num(info,"remaining"),out r.Unit);
                else{
                    r.Text=Num(J.Num(info,"remaining"));
                    if(unit=="¥"||unit=="≈¥"||unit=="≈$")r.Text=unit+r.Text;
                    else r.Unit=unit;
                }
            }
            return r;
        }
        internal Reading Cli(bool gemini,string period) {
            var agy=J.Obj(Raw,"agy");
            var entry=J.Arr(agy,"rows").OfType<D>().FirstOrDefault(e=>
               J.Str(e,"group").StartsWith("Gemini",StringComparison.OrdinalIgnoreCase)==gemini && J.Str(e,"period")==period);
            if(entry==null)return new Reading{Hint=CliFailed?"未读取到 Antigravity CLI 用量":"等待检查"};
            double reset=J.Num(entry,"resetAt"),at=J.Num(agy,"at"),left=J.Num(entry,"remaining");
            bool percent=J.Str(entry,"unit")=="%";
            bool old=CliFailed||Old(at)||reset>0&&reset<=Now;
            int mins=period=="5h"?300:period=="week"?10080:period=="day"?1440:0;
            return new Reading{Valid=true,Old=old,Ratio=percent?left:-1,ResetAt=reset,Minutes=mins,
                Text=Num(left)+(percent?"%":" 次"),
                Hint=(old?"上次读数  ":"Antigravity  ")+Local(at,"MM/dd HH:mm")+
                    (reset>0?"\n"+(reset<=Now?"已过重置时间":"重置于 "+Local(reset,"MM/dd HH:mm")):"")};
        }
        internal Reading[] Meters()=>new[]{Web("gemini5"),Web("geminiWeek"),Web("notebook5"),Web("notebookWeek"),
            Cli(true,"5h"),Cli(true,"week"),Cli(false,"5h"),Cli(false,"week")};
        internal int Minimum=>Meters().Where(x=>x.Valid&&!x.Old&&x.Ratio>=0)
            .Select(x=>(int)Math.Floor(x.Ratio)).DefaultIfEmpty(-1).Min();
        internal double GoogleRemaining(Sources enabled,out bool stale){
            stale=false;
            var list=new System.Collections.Generic.List<Reading>();
            if(enabled.Any(Sources.Google)){list.Add(Web("gemini5"));list.Add(Web("geminiWeek"));list.Add(Web("notebook5"));list.Add(Web("notebookWeek"));}
            if(enabled.Any(Sources.Agy)){list.Add(Cli(true,"5h"));list.Add(Cli(true,"week"));list.Add(Cli(false,"5h"));list.Add(Cli(false,"week"));}
            var fresh=list.Where(x=>x.Valid&&!x.Old&&x.Ratio>=0).ToArray();
            if(fresh.Length>0)return fresh.Min(x=>x.Ratio);
            var any=list.Where(x=>x.Valid&&x.Ratio>=0).ToArray();
            if(any.Length>0){stale=true;return any.Min(x=>x.Ratio);}
            return -1;
        }
        internal double ChatRemaining(Sources enabled,out bool stale){
            stale=false;
            if(!enabled.Any(Sources.Codex))return -1;
            var d=J.Obj(Raw,"chatgpt");
            if(J.Num(d,"at")<=0)return -1;
            bool old=J.Str(d,"status")!="ok"||Old(J.Num(d,"at"));
            var wins=ChatUsage.Windows(d).Where(w=>!ChatUsage.Expired(w,Now)).ToArray();
            if(wins.Length==0)return -1;
            stale=old;
            return wins.Min(w=>Math.Max(0,100-J.Num(w,"used")));
        }
        internal double ClaudeRemaining(Sources enabled,out bool stale){
            stale=false;
            if(!enabled.Any(Sources.Claude))return -1;
            var d=J.Obj(Raw,"claude");
            if(J.Num(d,"at")<=0)return -1;
            bool old=J.Str(d,"status")!="ok"||Old(J.Num(d,"at"));
            var wins=ClaudeClient.Windows(d).Where(w=>!ClaudeClient.Expired(w,Now)).ToArray();
            if(wins.Length==0)return -1;
            stale=old;
            return wins.Min(w=>Math.Max(0,100-J.Num(w,"used")));
        }
        internal double PrimaryMinimum(Sources enabled){
            double best=double.MaxValue;
            double g=GoogleRemaining(enabled,out bool gs);if(g>=0&&!gs&&g<best)best=g;
            double c=ChatRemaining(enabled,out bool cs);if(c>=0&&!cs&&c<best)best=c;
            double cl=ClaudeRemaining(enabled,out bool cls);if(cl>=0&&!cls&&cl<best)best=cl;
            return best==double.MaxValue?-1:best;
        }
        internal D Project(string key)=>J.Obj(J.Obj(Raw,"apiProject"),key);
        internal D[] Rows=>J.Arr(Project("limits"),"rows").OfType<D>().ToArray();
    }
}
