using System;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using D=System.Collections.Generic.Dictionary<string,object>;

namespace FluxLine {
    // Read-only projection. Do not serialize the snapshot, page text, user names,
    // project identifiers, account fingerprints, exception messages or URLs.
    internal static class SharePage {
        const string Head=@"<!doctype html>
<html lang=""zh-CN""><head><meta charset=""utf-8"">
<meta name=""application-name"" content=""FluxLine"">
<meta name=""viewport"" content=""width=device-width, initial-scale=1"">
<meta name=""referrer"" content=""no-referrer"">
<meta name=""robots"" content=""noindex,nofollow,noarchive"">
<meta http-equiv=""Content-Security-Policy"" content=""default-src 'none'; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'"">
<title>额度看板 · FluxLine</title>";
        const string Style=@"<style>
:root{color-scheme:light dark;--bg:#F5F6F8;--card:#FFFFFF;--tile:#F1F3F7;--rail:#E4E7EE;--line:#E5E7EB;--ink:#111318;--sub:#525866;--calm:#181B22;--warn:#D97706;--danger:#DC2626;--accent:#181B22;--face:#111318;--fold:#0284C7;--fold-a:.52}
@media(prefers-color-scheme:dark){
:root{--bg:#12141A;--card:#1A1D25;--tile:#212530;--rail:#2B303D;--line:#282D3A;--ink:#F4F5F8;--sub:#9AA2B2;--calm:#E5E7EB;--warn:#F59E0B;--danger:#EF4444;--accent:#E5E7EB;--face:#F8FAFC;--fold:#38BDF8;--fold-a:.58}}
*{box-sizing:border-box}
body{margin:0;background:var(--bg);color:var(--ink);font:15px/1.5 -apple-system,BlinkMacSystemFont,'SF Pro Text','Segoe UI Variable','Segoe UI','PingFang SC','Microsoft YaHei UI',sans-serif;font-variant-numeric:tabular-nums;-webkit-text-size-adjust:100%;overflow-wrap:anywhere}
.wrap{max-width:960px;margin:auto;padding:18px 16px 36px}
header,.line,summary,h1,h2,.mode{display:flex;align-items:center;justify-content:space-between;gap:10px}
h1,h2{margin:0;justify-content:flex-start;line-height:1.3}
h1{font-size:21px;letter-spacing:-.5px}h1 svg{width:30px;height:30px}
h2{font-size:16px;font-weight:650}h2:before{content:'';height:14px;width:3px;background:var(--accent);border-radius:3px}
h3{font-size:12px;color:var(--sub);font-weight:600;margin:14px 0 8px;letter-spacing:.2px}
.mode{font-size:11.5px;gap:6px;color:var(--sub);border:1px solid var(--line);background:var(--card);padding:4px 10px;border-radius:20px;white-space:nowrap}
.mode:before{content:'';width:6px;height:6px;border-radius:50%;background:var(--sub)}.live:before{background:#10B981}
small,footer,.note,.head,.meta{font-size:12px;color:var(--sub);font-weight:400}
.meta{margin:10px 2px 14px}
main{display:grid;align-items:start;gap:12px;grid-template-columns:minmax(0,1fr)}
main.single{max-width:560px;margin:auto}
section{display:grid;gap:12px;min-width:0}
article{--accent:var(--calm);min-width:0;padding:16px 17px;border:1px solid var(--line);border-radius:16px;background:var(--card)}
article.green{--accent:var(--calm)}
article.claude{--accent:var(--calm)}
.line>small{text-align:right}.line>b{font-weight:600}
.major{margin-bottom:13px}
.matrix{display:grid;align-items:center;grid-template-columns:1.15fr 1fr 1fr;gap:12px 10px;font-size:13.5px;font-weight:600}
.matrix>div{min-width:0}.matrix>div:not(:nth-child(3n+1)){text-align:right}
.matrix small,.box small{display:block;font-size:11px;margin-top:3px}
strong{font-weight:650;color:var(--accent)}
.rail{position:relative;height:5px;border-radius:6px;overflow:visible;background:var(--rail);margin-top:6px}
.rail i{background:var(--accent);display:block;border-radius:6px;height:100%}
.rail em{position:absolute;top:-2px;width:2px;height:9px;margin-left:-1px;border-radius:1px;background:var(--ink);opacity:.82}
.old,.old strong,.old small{color:var(--warn);--accent:var(--warn)}
.crit,.crit strong,.crit small{color:var(--danger);--accent:var(--danger)}
.missing{font-size:13px;font-weight:400;color:var(--sub)}
.rule{border-top:1px solid var(--line);margin:14px 0 10px}
.tiles{display:grid;grid-template-columns:repeat(2,minmax(0,1fr));gap:8px}
.box{padding:10px 12px;border-radius:11px;background:var(--tile);font-size:12.5px;min-width:0}
.box>span{display:block;color:var(--sub)}.box b{display:block;font-size:17px;font-weight:650;line-height:1.35;margin-top:3px}
.box .missing{display:block;margin-top:4px;font-size:13px;color:var(--sub)}
.row{font-size:13.5px;padding:6px 0}.row>span:last-child{text-align:right}
.hero{font-size:24px;line-height:1.25;letter-spacing:-.5px}
.meter{margin:12px 0 14px}.meter .line{align-items:baseline}.meter small{display:block;margin-top:5px}
.meter .rail{height:6px}.meter .line small{margin-top:0}
details{border-top:1px solid var(--line);margin-top:10px;padding-top:4px}
summary{list-style:none;cursor:pointer;min-height:40px;font-size:13.5px;font-weight:600}
summary::-webkit-details-marker{display:none}
summary small{margin-left:auto;text-align:right}
summary:after{content:'';width:6px;height:6px;border-right:1.6px solid var(--sub);border-bottom:1.6px solid var(--sub);transform:rotate(45deg);margin:0 3px 3px 0;flex-shrink:0}
details[open]>summary:after{transform:rotate(225deg);margin-top:5px}
details:last-child:not([open]){margin-bottom:-8px}
.models{max-height:55vh;overflow:auto;padding:0 3px 0 0}
.model{border-top:1px solid var(--line);padding:8px 0;font-size:13px;font-weight:600}
.limit{display:grid;grid-template-columns:repeat(3,minmax(0,1fr));gap:6px;margin-top:5px;font-size:12px;font-weight:500}
.limit small{display:block;font-size:11px}
.note{margin:7px 0 0}.empty{padding:14px 0;color:var(--sub)}
footer{text-align:center;margin-top:18px;font-size:11.5px}
@media(min-width:830px){main.dual{grid-template-columns:repeat(2,minmax(0,1fr))}.wrap{padding-top:28px}}
@media(max-width:829px){.wrap{max-width:568px;padding:12px 12px 28px}.meta{margin:8px 2px 12px}header{margin:0 2px}main,section{gap:10px}article{padding:15px 14px}}
@media(max-width:369px){.matrix{gap:10px 7px;font-size:13px}.box{padding:9px}.box b{font-size:16px}.line{gap:6px}article{padding:14px 12px}.matrix small{font-size:10px}}
@media(print){:root{--bg:white;--card:white;--ink:black;--sub:#444}article{break-inside:avoid}.models{overflow:visible;max-height:none}}
</style></head><body><div class='wrap'><header><h1>";
        static string Star(){
            return "<svg viewBox='0 0 100 100' aria-hidden='true'>"
                +"<path fill='var(--fold)' fill-opacity='var(--fold-a)' d='M53.6 17.8 Q55.0 14.0 56.4 17.8 L62.1 33.1 Q63.8 37.9 68.9 38.1 L85.2 38.7 Q89.2 38.9 86.0 41.4 L73.3 51.5 Q69.3 54.6 70.6 59.5 L75.1 75.2 Q76.2 79.1 72.8 76.9 L59.2 67.8 Q55.0 65.0 50.8 67.8 L37.2 76.9 Q33.8 79.1 34.9 75.2 L39.4 59.5 Q40.7 54.6 36.7 51.5 L24.0 41.4 Q20.8 38.9 24.8 38.7 L41.1 38.1 Q46.2 37.9 47.9 33.1 Z'/>"
                +"<path fill='var(--face)' d='M43.6 22.8 Q45.0 19.0 46.4 22.8 L52.1 38.1 Q53.8 42.9 58.9 43.1 L75.2 43.7 Q79.2 43.9 76.0 46.4 L63.3 56.5 Q59.3 59.6 60.6 64.5 L65.1 80.2 Q66.2 84.1 62.8 81.9 L49.2 72.8 Q45.0 70.0 40.8 72.8 L27.2 81.9 Q23.8 84.1 24.9 80.2 L29.4 64.5 Q30.7 59.6 26.7 56.5 L14.0 46.4 Q10.8 43.9 14.8 43.7 L31.1 43.1 Q36.2 42.9 37.9 38.1 Z'/>"
                +"</svg>";
        }

        internal static string Render(Snapshot snap,Sources enabled){
            if(snap==null)throw new ArgumentNullException(nameof(snap));
            var b=new StringBuilder(16384);
            b.Append(Head).Append(Style).Append(Star()).Append("FluxLine</h1>")
             .Append("<span class='mode'>云端快照")
             .Append("</span></header><div class='meta line'><span>额度看板</span><span>更新于 ")
             .Append(E(Snapshot.Local(snap.Now,"yyyy/MM/dd HH:mm")))
             .Append("</span></div>");
            bool left=enabled.Any(Sources.GoogleTab),right=enabled.Any(Sources.ChatTab)||enabled.Any(Sources.Claude);
            b.Append(left&&right?"<main class='dual'>":"<main class='single'>");
            if(left){
                b.Append("<section>");
                if(enabled.Any(Sources.Google))Google(b,snap);
                if(enabled.Any(Sources.Agy))Antigravity(b,snap);
                if(enabled.Any(Sources.Google))Studio(b,snap);
                b.Append("</section>");
            }
            if(right){
                b.Append("<section>");
                if(enabled.Any(Sources.Claude))Claude(b,snap);
                if(enabled.Any(Sources.Codex))Codex(b,snap);
                if(enabled.Any(Sources.Grants))Grants(b,snap);
                b.Append("</section>");
            }
            if(!left&&!right)b.Append("<article><h2>未启用额度来源</h2><div class='empty'>请在电脑端选择要查询的服务。</div></article>");
            b.Append("</main><footer>云端保存的最近读数 · 时间以电脑为准</footer></div></body></html>");
            return b.ToString();
        }

        static string E(string text)=>WebUtility.HtmlEncode(text??"");
        static string Num(double n)=>Snapshot.Num(Math.Round(n,2));
        static string Time(double at)=>Snapshot.Local(at,"MM/dd HH:mm");
        static string Stamp(double at,bool old)=>at<=0?"待查询":(old?"上次 ":"")+Time(at);
        static void Begin(StringBuilder b,string title,string status,bool warn=false,bool green=false,string cls=null){
            string tag=cls!=null?"<article class='"+cls+"'>":green?"<article class='green'>":"<article>";
            b.Append(tag).Append("<div class='line major'><h2>").Append(E(title))
             .Append("</h2>").Append(warn?"<small class='old'>":"<small>").Append(E(status)).Append("</small></div>");
        }
        static void Row(StringBuilder b,string title,string value,string hint="",bool old=false){
            b.Append("<div class='line row'><span>").Append(E(title)).Append("</span><span")
             .Append(old?" class='old'":"").Append(">").Append(E(value));
            if(hint!="")b.Append("<br><small>").Append(E(hint)).Append("</small>");
            b.Append("</span></div>");
        }
        static void Tile(StringBuilder b,string title,string value,string hint="",bool old=false,bool missing=false){
            b.Append(old?"<div class='box old'>":"<div class='box'>").Append("<span>").Append(E(title))
             .Append("</span>").Append(missing?"<b class='missing'>":"<b>").Append(E(value)).Append("</b>");
            if(hint!="")b.Append("<small>").Append(E(hint)).Append("</small>");
            b.Append("</div>");
        }
        static void Expand(StringBuilder b,string title,string right=""){
            b.Append("<details><summary>").Append(E(title)).Append("<small>").Append(E(right)).Append("</small></summary>");
        }
        static void Bar(StringBuilder b,double percent,double pace=-1){
            if(percent<0||double.IsNaN(percent)||double.IsInfinity(percent))return;
            b.Append("<div class='rail' aria-hidden='true'><i style='width:")
             .Append(Math.Min(100,percent).ToString("0.##",CultureInfo.InvariantCulture)).Append("%'></i>");
            if(pace>=0&&pace<=100)
                b.Append("<em style='left:").Append(pace.ToString("0.##",CultureInfo.InvariantCulture)).Append("%'></em>");
            b.Append("</div>");
        }
        static void Meter(StringBuilder b,string title,string value,double percent,string hint,bool stale=false,double pace=-1,bool fast=false){
            string cls=percent<=10?"meter crit":(stale||fast||percent<=25)?"meter old":"meter";
            b.Append("<div class='").Append(cls).Append("'>")
             .Append("<div class='line'><b>").Append(E(title)).Append("</b><strong class='hero'>")
             .Append(E(value)).Append("</strong></div>");
            Bar(b,percent,pace);
            if(hint!="")b.Append("<small>").Append(E(hint)).Append("</small>");
            b.Append("</div>");
        }
        static void Cell(StringBuilder b,string value,double pct,string when,bool stale,bool missing=false){
            b.Append(stale?"<div class='old'>":"<div>");
            if(missing)b.Append("<span class='missing'>").Append(E(value)).Append("</span>");
            else{
                b.Append("<strong>").Append(E(value)).Append("</strong>");
                Bar(b,pct);
            }
            if(when!="")b.Append("<small>").Append(E(when)).Append("</small>");
            b.Append("</div>");
        }

        static readonly string[] Units={"%","点","美元","次","张","单元","GB","TB","MB","USD","$","count","¥","≈¥","≈$"};
        static string Failure(string status)=>status==""?"未返回":status;
        static Reading Web(Snapshot s,string key,out string hint){
            var raw=J.Obj(J.Obj(s.Raw,"web"),key);
            var r=s.Web(key);
            hint="";
            if(!r.Valid)return r;
            // r.Text is produced locally from numbers. Do not copy unrecognized
            // labels, even when a caller supplies an unvalidated test snapshot.
            if(!Units.Contains(J.Str(raw,"unit"))||(!raw.ContainsKey("remaining")&&!raw.ContainsKey("used")))
                return new Reading{Reason="读数无效"};
            double at=J.Num(raw,"at");
            long baseAt=s.Last>0?s.Last:s.Now;
            if(r.Old||at<=0||Math.Abs(at-baseAt)>600000){
                hint=Stamp(at,r.Old);
                if(r.Old&&!string.IsNullOrEmpty(r.Reason))hint+=" · "+r.Reason;
            }
            return r;
        }
        static void WebCell(StringBuilder b,Snapshot s,string key){
            var r=Web(s,key,out var at);
            Cell(b,r.Valid?r.Label:Failure(r.Reason),r.Ratio,at,r.Old,!r.Valid);
        }
        static void WebAmount(StringBuilder b,Snapshot s,string key,string name,bool tile=false){
            var r=Web(s,key,out var at);
            string value=r.Valid?r.Label:Failure(r.Reason);
            if(tile)Tile(b,name,value,at,r.Old,!r.Valid);else Row(b,name,value,at,r.Old);
        }
        static void Google(StringBuilder b,Snapshot s){
            var stop=J.Str(J.Obj(s.Raw,"webReport"),"stop");
            Begin(b,"Google",stop==""?"可用额度":Snapshot.State(stop),stop!="");
            b.Append("<div class='matrix'><div class='head'>网页应用</div><div class='head'>5 小时</div><div class='head'>每周</div>");
            foreach(string id in new[]{"gemini","notebook"}){
                b.Append(id=="gemini"?"<div>Gemini</div>":"<div>NotebookLM</div>");
                WebCell(b,s,id+"5");WebCell(b,s,id+"Week");
            }
            b.Append("</div><h3>可用余额</h3><div class='tiles'>");
            WebAmount(b,s,"flow","Flow",true);
            WebAmount(b,s,"flowMusic","Flow Music",true);
            WebAmount(b,s,"colab","Colab",true);
            WebAmount(b,s,"credits","Google AI 点数",true);
            b.Append("</div>");
            WebAmount(b,s,"storage","Google One");
            b.Append("</article>");
        }
        static void Antigravity(StringBuilder b,Snapshot s){
            var d=J.Obj(s.Raw,"agy");
            double at=J.Num(d,"at");
            bool old=s.CliFailed||s.Old(at);
            Begin(b,"Antigravity",s.CliFailed?"查询失败":Stamp(at,old),old&&at>0||s.CliFailed);
            var rows=J.Arr(d,"rows").OfType<D>().Take(32).ToArray();
            bool haveRows=false;
            foreach(string period in new[]{"5h","week","day","month"}){
                foreach(var r in rows.Where(row=>J.Str(row,"period")==period)){
                    string type;
                    switch(J.Str(r,"group").ToLowerInvariant().Replace(" models","").Replace(" model","")){
                        case "gemini":type="Gemini";break;
                        case "claude and gpt":type="Claude / GPT";break;
                        case "gpt":type="GPT";break;
                        case "claude":type="Claude";break;
                        default:continue;
                    }
                    bool pct=J.Str(r,"unit")=="%";
                    double n=J.Num(r,"remaining",-1),reset=J.Num(r,"resetAt");
                    if(n<0||at<=0||!(pct||J.Str(r,"unit")=="count")||pct&&n>100)continue;
                    string span=period=="5h"?"5 小时":period=="week"?"每周":period=="day"?"每日":"每月";
                    bool expired=reset>0&&reset<=s.Now;
                    string hint=expired?"已过重置时间":reset>0?Time(reset)+" 重置":"";
                    string value=expired?"等待更新":Num(n)+(pct?"%":" 次");
                    b.Append(old||expired?"<div class='old'>":"<div>");
                    Row(b,type+" · "+span,value,hint);
                    if(pct&&!expired)Bar(b,n);
                    b.Append("</div>");haveRows=true;
                }
            }
            if(!haveRows)b.Append("<div class='note'>尚无可用读数</div>");
            b.Append("</article>");
        }

        // Only tokens from public model families, variants, version numbers
        // and sizes can appear in the model table. No free-form project names.
        static readonly Regex Family=new Regex(@"\A(?:gemini|gemma|imagen|veo|lyria|nano|embedding|chirp|learnlm|medgemma|paligemma|aqa|deep|text|multimodal|computer|google|robotics|live|image|video|music|search|maps|code|file|url|batch|grounding|context|rag|tuning|speech|audio|model|tool)\z",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly Regex Variant=new Regex(@"\A(?:\d{1,4}[bmkt]?|[ae]\d{1,3}b?|it|v\d{1,3}|pro|plus|ultra|flash|lite|thinking|fast|preview|exp|experimental|stable|latest|beta|neon|transcribe|banana|native|tts|generation|generate|embeddings|use|on|with|research|data|agent|agents|premium|standard|basic|small|medium|large|in|out|vision|stream|realtime|streaming|execution|retrieval|cache|caching|中文)\z",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static string ModelName(D row,int index){
            var name=J.Str(row,"model").Trim();
            if(name.Length>0&&name.Length<=90&&Regex.IsMatch(name,@"\A[A-Za-z0-9中文 .+()（）\-]+\z")){
                var words=Regex.Split(name,@"[ .+()（）\-]+").Where(w=>w!="").ToArray();
                if(words.Length>0&&Family.IsMatch(words[0])&&words.All(w=>Family.IsMatch(w)||Variant.IsMatch(w)))
                    return name;
            }
            return "模型或工具 "+index;
        }
        const string Number=@"[0-9]{1,16}(?:\.[0-9]{1,6})?[KMBT]?";
        static readonly Regex Rate=new Regex(@"\A"+Number+@" / (?:"+Number+@"|Unlimited)\z",RegexOptions.CultureInvariant);
        static void Studio(StringBuilder b,Snapshot s){
            var usage=s.Project("usage");var limits=s.Project("limits");
            double at=J.Num(usage,"at"),lat=J.Num(limits,"at");
            bool ok=J.Str(usage,"state")=="ok"&&at>0&&J.Int(usage,"total",-1)>=0;
            Begin(b,"Google AI Studio","当前项目");
            string count=ok?Num(J.Num(usage,"total"))+" 次":Failure(Snapshot.State(J.Str(usage,"state")));
            Row(b,"近 28 天请求",count,ok?Stamp(at,s.WebOld(at)):"",ok&&s.WebOld(at));
            var rows=s.Rows.Take(180).ToArray();
            if(J.Str(limits,"state")=="ok"&&lat>0&&rows.Length>0){
                Expand(b,"模型与工具 · "+rows.Length+" 项",Stamp(lat,s.WebOld(lat)));
                b.Append("<p class='note'>峰值 / 上限 · 每分钟请求、每分钟 Token、每日请求</p><div class='models' tabindex='0'>");
                int index=0;
                foreach(var row in rows){
                    b.Append("<div class='model'>").Append(E(ModelName(row,++index))).Append("<div class='limit'>");
                    foreach(var key in new[]{"rpm","tpm","rpd"}){
                        var raw=J.Str(row,key);
                        string value=raw.Length<=64&&Rate.IsMatch(raw)?raw.Replace("Unlimited","不限").Replace(" / ","/"):"—";
                        b.Append("<span><small>").Append(key.ToUpperInvariant()).Append("</small>").Append(E(value)).Append("</span>");
                    }
                    b.Append("</div></div>");
                }
                b.Append("</div></details>");
            }else Row(b,"模型与工具",Failure(Snapshot.State(J.Str(limits,"state"))));
            b.Append("<div class='rule'></div>");
            WebAmount(b,s,"cloudGrant","Cloud 赠金");
            WebAmount(b,s,"studio","Playground");
            WebAmount(b,s,"studioBuild","Build");
            b.Append("</article>");
        }

        static void Claude(StringBuilder b,Snapshot s){
            var d=ClaudeClient.Restore(J.Obj(s.Raw,"claude"));
            string state=J.Str(d,"status");
            double at=J.Num(d,"at");
            bool old=s.Old(at)||state!="ok";
            string badge=ClaudeClient.Badge(d);
            Begin(b,"Claude"+(badge=="Claude"?"":" · "+badge),at>0?Stamp(at,old):ClaudeClient.Explain(state),
                old&&(at>0||state!=""),false,"claude");
            if(at<=0){
                b.Append("<div class='note'>尚无可用的 Claude 读数</div></article>");
                return;
            }
            if(state!="ok")b.Append("<div class='old'>").Append(E(ClaudeClient.Explain(state))).Append("</div>");
            var windows=ClaudeClient.Windows(d);
            foreach(var row in windows){
                string id=J.Str(row,"id");
                string title=ClaudeClient.WindowTitle(id);
                double used=J.Num(row,"used"),reset=J.Num(row,"resetAt");
                if(ClaudeClient.Expired(row,s.Now))Row(b,title,"等待更新","已过重置时间",true);
                else{
                    double leftPct=100-used;
                    int mins=J.Int(row,"minutes",id=="five_hour"?300:10080);
                    double pace=QuotaAlerts.PaceMark(reset,mins,s.Now);
                    string pHint=QuotaAlerts.PaceHint(leftPct,reset,mins,s.Now);
                    string hint=(pHint!=""?pHint:"已用 "+Num(used)+"%")+(reset>0?" · "+Time(reset)+" 重置":"");
                    Meter(b,title,Num(leftPct)+"%",leftPct,hint,old,pace,pHint.StartsWith("偏快"));
                }
            }
            if(windows.Length==0)Row(b,"Claude Code 额度","未返回");
            var extra=J.Obj(d,"extra");
            if(J.Bool(extra,"enabled")){
                string cur=J.Str(extra,"currency","USD");
                double used=J.Num(extra,"used"),limit=J.Num(extra,"limit");
                Row(b,"额外按量计费",ClaudeClient.FormatMoney(used,cur)+(limit>0?" / "+ClaudeClient.FormatMoney(limit,cur):""),"",old);
            }
            b.Append("</article>");
        }
        static string Resource(D row){
            string id=J.Str(row,"id");
            switch(id){
                case "codex":case "chatgpt":case "codex_review":case "code_review":case "codex_code_review":
                case "codex_other":case "codex_spark":return ChatUsage.Resource(id);
                default:return "其他额度";
            }
        }
        static void Codex(StringBuilder b,Snapshot s){
            var source=J.Obj(s.Raw,"chatgpt");
            var d=ChatUsage.Restore(source);
            string state=J.Str(d,"status");
            double at=J.Num(d,"at");
            bool old=s.Old(at)||state!="ok";
            string badge=ChatUsage.Badge(d);
            Begin(b,"ChatGPT"+(badge=="Codex"?"":" · "+badge),at>0?Stamp(at,old):ChatUsage.Explain(state),
                old&&(at>0||state!=""),true);
            if(at<=0){
                b.Append("<div class='note'>尚无可用的 Codex 读数</div></article>");
                return;
            }
            if(state!="ok")b.Append("<div class='old'>").Append(E(ChatUsage.Explain(state))).Append("</div>");
            var windows=ChatUsage.Windows(d).OrderBy(w=>ChatUsage.Expired(w,s.Now))
                .ThenByDescending(w=>J.Str(w,"id")=="codex").ThenByDescending(w=>J.Int(w,"minutes")==10080).ToArray();
            foreach(var row in windows){
                int minutes=J.Int(row,"minutes");
                string title=Resource(row)+" · "+ChatUsage.Period(minutes)+"剩余";
                double used=J.Num(row,"used"),reset=J.Num(row,"resetAt");
                if(ChatUsage.Expired(row,s.Now))Row(b,title,"等待更新","已过重置时间",true);
                else{
                    double leftPct=100-used;
                    double pace=QuotaAlerts.PaceMark(reset,minutes,s.Now);
                    string pHint=QuotaAlerts.PaceHint(leftPct,reset,minutes,s.Now);
                    string hint=(pHint!=""?pHint:"已用 "+Num(used)+"%")+(reset>0?" · "+Time(reset)+" 重置":"");
                    Meter(b,title,Num(leftPct)+"%",leftPct,hint,old,pace,pHint.StartsWith("偏快"));
                }
            }
            if(windows.Length==0)Row(b,"Codex 额度","未返回");
            b.Append("<div class='tiles'>");
            bool balance=J.Bool(d,"unlimited")||d.ContainsKey("balance"),resets=d.ContainsKey("resets");
            Tile(b,"额外点数",J.Bool(d,"unlimited")?"不限":balance?Num(J.Num(d,"balance"))+" 点":"未返回","",old,!balance);
            Tile(b,"可用重置券",resets?Num(J.Num(d,"resets"))+" 张":"未返回","",old,!resets);
            b.Append("</div>");
            var tasks=J.Obj(d,"tasks");
            var taskInfo=J.Obj(source,"tasks");
            double taskAt=J.Num(taskInfo,"at",at);
            bool taskOld=old||J.Bool(taskInfo,"stale")||s.Old(taskAt);
            Row(b,"计划任务",tasks.Count>0?"启用 "+J.Int(tasks,"active")+" 个 · 暂停 "+J.Int(tasks,"paused")+" 个":"未返回",
                tasks.Count>0?Stamp(taskAt,taskOld):"",taskOld);
            Statistics(b,d,old);
            b.Append("</article>");
        }
        static void Statistics(StringBuilder b,D d,bool old){
            var days=J.Arr(d,"days").OfType<D>().ToArray();
            string total=d.ContainsKey("lifetimeTokens")?"累计 "+Num(J.Num(d,"lifetimeTokens"))+" Token":"";
            Expand(b,"使用统计",total);
            if(days.Length>0){
                var end=DateTime.ParseExact(J.Str(days.Last(),"date"),"yyyy-MM-dd",CultureInfo.InvariantCulture);
                Row(b,"最近统计日",end.ToString("yyyy/MM/dd",CultureInfo.InvariantCulture));
                foreach(int span in new[]{7,30}){
                    string start=end.AddDays(1-span).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
                    var group=days.Where(x=>string.CompareOrdinal(J.Str(x,"date"),start)>=0).ToArray();
                    long sum=group.Sum(x=>(long)J.Num(x,"tokens"));
                    Row(b,"近 "+span+" 天",sum.ToString("N0",CultureInfo.InvariantCulture)+" Token",
                        group.Length==span?"":"含 "+group.Length+" 天读数",old);
                }
            }
            void Metric(string key,string title,string unit){
                if(d.ContainsKey(key))Row(b,title,Num(J.Num(d,key))+unit,"",old);
            }
            Metric("peakDailyTokens","单日峰值"," Token");
            Metric("currentStreakDays","连续使用"," 天");
            Metric("longestStreakDays","最长连续使用"," 天");
            Metric("longestRunningTurnSec","最长单次任务"," 秒");
            if(days.Length==0&&total=="")b.Append("<p class='note'>未返回每日 Token 读数</p>");
            b.Append("</details>");
        }
        static void Grants(StringBuilder b,Snapshot s){
            var g=new GrantUsage(GrantUsage.Restore(J.Obj(s.Raw,"grants")),s.Now);
            bool old=s.WebOld(g.At);
            Begin(b,"API 赠金",g.At>0?Stamp(g.At,old):Failure(Snapshot.State(g.Status)),
                old&&(g.At>0||g.Status!=""),true);
            if(!g.HasValue){
                b.Append(g.Expired?"<div class='old'>已过到期日，等待新读数</div>":"<div class='note'>尚无可用的组织赠金读数</div>");
            }else if(g.Rows.Length==0){
                Row(b,"当前组织","暂无可用赠金");
            }else{
                double pct=g.Total>0?100.0*g.Left/g.Total:0;
                Meter(b,"可用余额",GrantUsage.Money(g.Left),pct,"已用 "+GrantUsage.Money(g.Total-g.Left)+
                    " · 发放 "+GrantUsage.Money(g.Total)+" · 剩余 "+Num(pct)+"%",old);
                Expand(b,"赠金明细",g.Expiry==""?"":"最近到期 "+g.Expiry);
                foreach(var grant in g.Rows){
                    string expiry=J.Str(grant,"expires");
                    Row(b,J.Str(grant,"issued")+" 发放",GrantUsage.Money((long)J.Num(grant,"cents"))+" / "+
                        GrantUsage.Money((long)J.Num(grant,"total")),expiry==""?"未列到期日":expiry+" 到期",old);
                }
                b.Append("</details>");
            }
            b.Append("</article>");
        }
    }
}
