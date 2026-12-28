using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using D=System.Collections.Generic.Dictionary<string,object>;

namespace Laniakea {
    internal sealed class QuotaAlert {
        internal string Key,Title,Body,TargetTab;
        internal bool Critical,IsReset;
    }

    // Pure, zero-PII quota threshold & reset alert evaluator.
    // Tracks per-window alert levels and lowest observed remaining % across restarts.
    internal static class QuotaAlerts {
        static readonly Regex SafeKey=new Regex(@"\A[a-z0-9_]{2,32}\z",RegexOptions.CultureInvariant);
        const long MaxTime=253402300799999L;

        internal static D Restore(D raw){
            var clean=new D();
            if(raw==null)return clean;
            foreach(var kv in raw.Take(24)){
                if(!SafeKey.IsMatch(kv.Key)||!(kv.Value is D item))continue;
                int level=J.Int(item,"level",0);
                double reset=J.Num(item,"reset",0);
                double min=J.Num(item,"min",100);
                double last=J.Num(item,"last",-1);
                if(level<0||level>2)level=0;
                if(reset<0||reset>MaxTime||reset!=Math.Floor(reset))reset=0;
                if(min<0||min>100||double.IsNaN(min))min=100;
                if(last<-1||last>100||double.IsNaN(last))last=-1;
                clean[kv.Key]=new D{
                    ["level"]=level,["reset"]=(long)reset,["min"]=Math.Round(min,2),["last"]=Math.Round(last,2)
                };
            }
            return clean;
        }

        internal static double PaceMark(double resetMs,int minutes,long now){
            if(resetMs<=now||minutes<=0)return -1;
            double spanMs=minutes*60000.0;
            double pct=(resetMs-now)/spanMs*100.0;
            if(pct<=0||pct>=100)return -1;
            return Math.Max(1,Math.Min(99,pct));
        }

        internal static string PaceHint(double leftPct,double resetMs,int minutes,long now){
            if(leftPct<0||leftPct>100||resetMs<=now||minutes<=0)return "";
            double spanMs=minutes*60000.0;
            double remTimeMs=resetMs-now;
            double elapsedMs=spanMs-remTimeMs;
            double elapsedPct=elapsedMs/spanMs*100.0;
            double usedPct=100.0-leftPct;
            if(elapsedPct<4||usedPct<1)return "刚重置";
            double remTimePct=remTimeMs/spanMs*100.0;
            double diff=remTimePct-leftPct; // positive => burning faster than time passes
            if(diff>=12){
                double burnPerMs=usedPct/elapsedMs;
                double etaMs=leftPct/burnPerMs;
                if(etaMs<remTimeMs&&etaMs>0)return "偏快 · 约 "+ShortSpan(etaMs)+"后耗尽";
                return "消耗偏快";
            }
            if(diff>=5)return "略快";
            if(diff<=-12)return "充裕";
            return "平稳";
        }

        internal static string ShortSpan(double ms){
            long min=Math.Max(1,(long)Math.Round(ms/60000.0));
            if(min<60)return min+" 分钟";
            double hrs=min/60.0;
            if(hrs<24)return hrs.ToString(hrs>=10?"0":"0.0",CultureInfo.InvariantCulture)+" 小时";
            double days=hrs/24.0;
            return days.ToString("0.0",CultureInfo.InvariantCulture)+" 天";
        }

        internal static bool Evaluate(Snapshot snap,Sources enabled,D state,out List<QuotaAlert> fired){
            var results=new List<QuotaAlert>();
            fired=results;
            if(snap==null||state==null||enabled==Sources.None)return false;
            bool changed=false;

            void Check(string key,string label,double leftPct,double resetAt,int minutes,string tab){
                if(leftPct<0||leftPct>100||double.IsNaN(leftPct))return;
                // Bucket reset timestamps to 5-minute granularity to absorb minor server jitter.
                long resetBucket=resetAt>0?(long)Math.Round(resetAt/300000.0)*300000L:0L;
                bool hasPrev=state.TryGetValue(key,out var obj)&&obj is D;
                var prev=hasPrev?(D)obj:new D();
                int prevLevel=hasPrev?J.Int(prev,"level",0):0;
                long prevReset=hasPrev?(long)J.Num(prev,"reset",0):0;
                double prevMin=hasPrev?J.Num(prev,"min",100):100;
                double prevLast=hasPrev?J.Num(prev,"last",-1):-1;

                bool newWindow=resetBucket>0&&prevReset>0&&resetBucket>prevReset+60000;
                bool rolledReset=newWindow&&leftPct>=95&&prevMin<=70;
                bool jumpReset=resetBucket==0&&prevLast>=0&&prevLast<=65&&leftPct>=98;

                if(rolledReset||jumpReset){
                    results.Add(new QuotaAlert{
                        Key=key,
                        Title=label+" 额度已重置",
                        Body="当前剩余 "+Snapshot.Num(Math.Round(leftPct,1))+"%，可以继续满速使用。",
                        TargetTab=tab,
                        IsReset=true
                    });
                    prevLevel=0;
                    prevMin=leftPct;
                }else if(newWindow){
                    prevLevel=0;
                    prevMin=leftPct;
                }

                int level=leftPct<=10?2:leftPct<=20?1:0;
                if(level>prevLevel){
                    string pace=PaceHint(leftPct,resetAt,minutes,snap.Now);
                    string detail="";
                    if(pace.Contains("耗尽"))detail=pace;
                    else if(resetAt>snap.Now)detail="约 "+ShortSpan(resetAt-snap.Now)+"后重置";
                    else detail="请注意控制消耗节奏";
                    results.Add(new QuotaAlert{
                        Key=key,
                        Title=label+(level==2?" 额度告急":" 额度偏低")+" · 剩 "+Snapshot.Num(Math.Round(leftPct,1))+"%",
                        Body=detail+"（点击打开看板查看）",
                        TargetTab=tab,
                        Critical=level==2
                    });
                    prevLevel=level;
                }

                double nextMin=Math.Min(prevMin,leftPct);
                double roundedMin=Math.Round(nextMin,2);
                double roundedLast=Math.Round(leftPct,2);
                if(!hasPrev||prevLevel!=J.Int(prev,"level",0)||resetBucket!=prevReset||
                    Math.Abs(roundedMin-J.Num(prev,"min",100))>0.01||Math.Abs(roundedLast-J.Num(prev,"last",-1))>0.01){
                    state[key]=new D{["level"]=prevLevel,["reset"]=resetBucket,["min"]=roundedMin,["last"]=roundedLast};
                    changed=true;
                }
            }

            if(enabled.Any(Sources.Claude)){
                var c=J.Obj(snap.Raw,"claude");
                if(J.Str(c,"status")=="ok"&&!snap.Old(J.Num(c,"at"))){
                    foreach(var w in ClaudeClient.Windows(c)){
                        if(ClaudeClient.Expired(w,snap.Now))continue;
                        string id=J.Str(w,"id");
                        string lbl=id=="5h"?"Claude 5h":id=="week"?"Claude 每周":id=="sonnet"?"Claude Sonnet":"Claude Opus";
                        Check("claude_"+id,lbl,100-J.Num(w,"used"),J.Num(w,"resetAt"),J.Int(w,"minutes"),"claude");
                    }
                }
            }
            if(enabled.Any(Sources.Codex)){
                var c=J.Obj(snap.Raw,"chatgpt");
                if(J.Str(c,"status")=="ok"&&!snap.Old(J.Num(c,"at"))){
                    var wins=ChatUsage.Windows(c);
                    var w5=wins.Where(w=>J.Int(w,"minutes")<10080&&!ChatUsage.Expired(w,snap.Now))
                        .OrderByDescending(w=>J.Str(w,"id")=="codex").FirstOrDefault();
                    var w7=wins.Where(w=>J.Int(w,"minutes")==10080&&!ChatUsage.Expired(w,snap.Now))
                        .OrderByDescending(w=>J.Str(w,"id")=="codex").FirstOrDefault();
                    if(w5!=null)Check("codex_5h","Codex 5h",100-J.Num(w5,"used"),J.Num(w5,"resetAt"),J.Int(w5,"minutes"),"chatgpt");
                    if(w7!=null)Check("codex_week","Codex 每周",100-J.Num(w7,"used"),J.Num(w7,"resetAt"),J.Int(w7,"minutes"),"chatgpt");
                }
            }
            if(enabled.Any(Sources.Google)){
                var g5=snap.Web("gemini5");
                if(g5.Valid&&!g5.Old&&g5.Ratio>=0)Check("gemini_5h","Gemini 5h",g5.Ratio,0,0,"google");
                var gw=snap.Web("geminiWeek");
                if(gw.Valid&&!gw.Old&&gw.Ratio>=0)Check("gemini_week","Gemini 每周",gw.Ratio,0,0,"google");
            }
            if(enabled.Any(Sources.Agy)){
                var ag5=snap.Cli(true,"5h");
                if(ag5.Valid&&!ag5.Old&&ag5.Ratio>=0)Check("agy_g5","Antigravity Gemini 5h",ag5.Ratio,ag5.ResetAt,ag5.Minutes,"google");
                var agw=snap.Cli(true,"week");
                if(agw.Valid&&!agw.Old&&agw.Ratio>=0)Check("agy_gw","Antigravity Gemini 每周",agw.Ratio,agw.ResetAt,agw.Minutes,"google");
                var ac5=snap.Cli(false,"5h");
                if(ac5.Valid&&!ac5.Old&&ac5.Ratio>=0)Check("agy_c5","Antigravity Claude/GPT 5h",ac5.Ratio,ac5.ResetAt,ac5.Minutes,"google");
                var acw=snap.Cli(false,"week");
                if(acw.Valid&&!acw.Old&&acw.Ratio>=0)Check("agy_cw","Antigravity Claude/GPT 每周",acw.Ratio,acw.ResetAt,acw.Minutes,"google");
            }
            return changed;
        }
    }
}
