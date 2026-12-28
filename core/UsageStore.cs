using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using D = System.Collections.Generic.Dictionary<string,object>;

namespace Laniakea
{
    // Copy-on-write projections. Each source replaces only its own section; a
    // previously published dictionary must not be modified by a later update.
    internal sealed partial class UsageStore
    {
        static readonly HashSet<string> Keys=new HashSet<string>(StringComparer.Ordinal) {
            "gemini5","geminiWeek","notebook5","notebookWeek","studio","studioBuild",
            "flow","flowMusic","colab","storage","opencode","credits","workspace",
            "images","videos","cloudGrant"
        };
        static readonly string[] FailureCodes={
            "login","unavailable","network","timeout","unsupported","closed","noBrowser","changed","noBilling",
            "redirected","skipped","mismatch","invalid","canceled"
        };
        static readonly string[] WebUnits={"%","点","美元","次","张","单元","GB","TB","MB","USD","$","count","¥","≈¥","≈$"};
        static readonly Regex Model=new Regex(@"\A(?:Gemini|Claude and GPT|Claude|GPT)(?: models?)?\z",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly string[] Windows={"5h","week","day","month"};
        readonly object sync=new object();
        readonly string path;
        readonly bool deferred;
        Task saving;
        bool dirty;
        internal volatile bool SaveFailed;
        internal string Salt {get;private set;}=Guid.NewGuid().ToString("N");
        static D Empty()=>new D {
            ["browser"]="chrome",["lastRun"]=0L,["web"]=new D(),["webState"]=new D(),
            ["apiProject"]=new D(),["agy"]=new D()
        };

        D state=Empty();
        internal UsageStore(string dataDir,bool deferWrites=false) {
            deferred=deferWrites;
            path=Path.Combine(dataDir,"tray_usage.json");
            try {
                if(!File.Exists(path) || new FileInfo(path).Length>1024*1024) return;
                var saved=J.Read(path);
                if(Guid.TryParseExact(J.Str(saved,"salt"),"N",out var salt))Salt=salt.ToString("N");
                Restore(saved);
                if(J.Bool(saved,"backgroundRun"))state["backgroundRun"]=true;
                var name=AccountLabel.Clean(J.Str(saved,"displayName"));
                if(name.Length>0&&J.Str(J.Obj(state,"webState"),"gemini5")!="login")state["displayName"]=name;
                string owner=Identity.Key(J.Str(saved,"webOwner"));
                if(owner!="")state["webOwner"]=owner;
                var report=BrowserMeter.Report.Restore(J.Obj(saved,"webReport"));
                if(report!=null)state["webReport"]=report;
            } catch(Exception e) when(e is FormatException || e is ArgumentException ||
                e is InvalidOperationException || e is IOException || e is UnauthorizedAccessException ||
                e is OverflowException) {
                state=Empty(); // Never resurrect an older version's unscoped cache.
            }
        }
        void Restore(D saved) {
            if(saved.TryGetValue("showChat",out var selection)&&selection is bool)state["showChat"]=selection;
            string tab=J.Str(saved,"activeTab");
            if(tab=="overview"||tab=="google"||tab=="chatgpt"||tab=="claude")state["activeTab"]=tab;
            var grants=GrantUsage.Restore(J.Obj(saved,"grants"));
            if(grants.Count>0)state["grants"]=grants;
            var chat=ChatUsage.Restore(J.Obj(saved,"chatgpt"));
            if(chat.Count>0)state["chatgpt"]=chat;
            var claude=ClaudeClient.Restore(J.Obj(saved,"claude"));
            if(claude.Count>0)state["claude"]=claude;
            var alerts=QuotaAlerts.Restore(J.Obj(saved,"alerts"));
            if(alerts.Count>0)state["alerts"]=alerts;
            if(J.Str(saved,"browser")=="edge") state["browser"]="edge";
            if(saved.ContainsKey("lastRun")) {
                try {
                    long last=Time(saved,"lastRun");
                    if(last<=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) state["lastRun"]=last;
                } catch(ArgumentException) { }
            }
            var values=J.Obj(state,"web");
            var statuses=J.Obj(state,"webState");
            foreach(var item in J.Obj(saved,"web")) {
                if(!Keys.Contains(item.Key)) continue;
                try {
                    var source=item.Value as D;
                    var clean=WebReading(source,0);
                    string owner=Identity.Key(J.Str(source,"owner"));
                    if(owner!="")clean["owner"]=owner;
                    values[item.Key]=clean;
                }
                catch(ArgumentException) { }
            }
            foreach(var item in J.Obj(saved,"webState")) {
                if(!Keys.Contains(item.Key)) continue;
                string code=item.Value as string;
                if(FailureCodes.Contains(code) || (code=="ok" && values.ContainsKey(item.Key)))
                    statuses[item.Key]=code;
            }
            foreach(string key in values.Keys.ToArray()){
                string code=J.Str(statuses,key);
                if(code!="ok"&&(!Identity.Temporary(code)||J.Str(J.Obj(values,key),"owner")==""))values.Remove(key);
            }
            foreach(string key in new[]{"limits","usage"}) {
                var item=J.Obj(J.Obj(saved,"apiProject"),key);
                if(item.Count==0) continue;
                var clean=ProjectValue(key,item);
                if(clean.Count!=0) {
                    try { clean["at"]=Time(item,"at"); }
                    catch(ArgumentException) { clean.Clear(); }
                }
                string code=J.Str(item,"state");
                if(code!="ok")clean.Clear();
                clean["state"]=FailureCodes.Contains(code) || (code=="ok" && clean.Count>0)
                    ?code:"unavailable";
                J.Obj(state,"apiProject")[key]=clean;
            }
            var agy=J.Obj(saved,"agy");
            if(agy.Count>0) {
                try { state["agy"]=Official(agy); }
                catch(ArgumentException) { }
            }
        }
        static double Number(D d,string key) {
            double n=J.Num(d,key,-1);
            if(n<0 || n>9007199254740991d) throw new ArgumentException("用量读数无效。");
            return n;
        }
        static long Time(D d,string key) {
            if(key=="resetAt" && !d.ContainsKey(key)) return 0;
            double n=Number(d,key);
            if(n>253402300799999d || n!=Math.Floor(n) || (key=="at" && (n==0||n>Laniakea.Snapshot.Clock+60000)))
                throw new ArgumentException("记录时间无效。");
            return (long)n;
        }
        // Project the parsed fields into a new object. Never persist page text,
        // browser identifiers, addresses, untrusted labels, or failure messages.
        static D WebReading(D input,long at) {
            if(input==null) throw new ArgumentException("网页用量格式无效。");
            string unit=J.Str(input,"unit");
            if(unit=="％") unit="%";
            if(!WebUnits.Contains(unit)) throw new ArgumentException("未知的网页用量单位。");
            var value=new D {["unit"]=unit,["at"]=at==0?Time(input,"at"):at};
            if(input.ContainsKey("remaining")) {
                double left=Number(input,"remaining");
                if(input.ContainsKey("used") || input.ContainsKey("limit") || (unit=="%" && left>100))
                    throw new ArgumentException("网页剩余额度无效。");
                value["remaining"]=left;
            } else {
                double used=Number(input,"used"),limit=Number(input,"limit");
                if(limit<=0 || (unit=="%" && (limit!=100 || used>100)))
                    throw new ArgumentException("网页用量或上限无效。");
                value["used"]=used;
                value["limit"]=limit;
            }
            return value;
        }
        static D Official(D data) {
            var rows=J.Arr(data,"rows");
            if(rows.Length==0 || rows.Length>32) throw new ArgumentException("没有可用的官方用量记录。");
            var clean=new List<D>();
            var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(object obj in rows) {
                var row=obj as D;
                string group=J.Str(row,"group"), period=J.Str(row,"period"), unit=J.Str(row,"unit");
                if(!Model.IsMatch(group) || !Windows.Contains(period) || !seen.Add(group+"\t"+period))
                    throw new ArgumentException("模型用量格式无效。");
                double left=Number(row,"remaining");
                if((unit!="%" && unit!="count") || (unit=="%" && left>100) ||
                    (unit=="count" && left!=Math.Floor(left)))
                    throw new ArgumentException("模型剩余额度无效。");
                clean.Add(new D { ["unit"]=unit,["remaining"]=left,["group"]=group,
                    ["period"]=period,["resetAt"]=Time(row,"resetAt") });
            }
            return new D {["at"]=Time(data,"at"),["rows"]=clean.ToArray()};
        }
        internal D Snapshot() {
            lock(sync) return J.Parse(J.Json(state));
        }
        void Write(D next) {
            next["salt"]=Salt;
            state=next;
            if(!deferred){J.Write(path,next);return;}
            dirty=true;
            if(saving==null)saving=SavePending();
        }
        async Task SavePending(){
            // Coalesce tab switches and bursts of supplementary results. Only one
            // writer may replace the file. Never hold sync during a disk flush.
            while(true){
                await Task.Delay(140).ConfigureAwait(false);
                D copy;
                lock(sync){copy=state;dirty=false;}
                try{J.Write(path,copy);SaveFailed=false;}
                catch(Exception){SaveFailed=true;}
                lock(sync){if(!dirty){saving=null;return;}}
            }
        }
        internal Task FlushAsync(){lock(sync)return saving??Task.CompletedTask;}
        internal void Clear(){
            lock(sync){Salt=Guid.NewGuid().ToString("N");Write(Empty());}
        }
        internal void SelectChat(bool selected){
            lock(sync)if(!state.ContainsKey("showChat")||J.Bool(state,"showChat")!=selected)
                Write(new D(state){["showChat"]=selected});
        }
        internal void SelectTab(string tab){
            if(tab!="overview"&&tab!="google"&&tab!="chatgpt"&&tab!="claude")return;
            lock(sync){
                bool isChat=tab=="chatgpt";
                if(J.Str(state,"activeTab")==tab&&state.ContainsKey("showChat")&&J.Bool(state,"showChat")==isChat)return;
                Write(new D(state){["activeTab"]=tab,["showChat"]=isChat});
            }
        }
        internal void SetClaude(D result){
            var current=ClaudeClient.Restore(result);
            if(J.Str(current,"status")!="ok"||J.Num(current,"at")<=0)throw new ArgumentException("无效的 Claude 额度记录");
            lock(sync)Write(new D(state){["claude"]=current});
        }
        internal void ClaudeFailed(string reason){
            lock(sync){
                var old=J.Obj(state,"claude");
                var prior=(Identity.Temporary(reason)||reason=="rateLimit")&&J.Num(old,"at")>0?new D(old):new D();
                prior["status"]=reason;
                Write(new D(state){["claude"]=ClaudeClient.Restore(prior)});
            }
        }
        internal D AlertsState(){
            lock(sync)return QuotaAlerts.Restore(J.Obj(state,"alerts"));
        }
        internal void SetAlertsState(D map){
            var clean=QuotaAlerts.Restore(map);
            lock(sync){
                if(J.Json(J.Obj(state,"alerts"))==J.Json(clean))return;
                var next=new D(state);
                if(clean.Count>0)next["alerts"]=clean;else next.Remove("alerts");
                Write(next);
            }
        }
        internal void SetGrants(D result){
            lock(sync){
                var fresh=GrantUsage.Restore(result);
                // The grants table has no trustworthy organization identifier.
                // Its last amount must not follow a user into another organization.
                Write(new D(state){["grants"]=fresh});
            }
        }
        internal void SetChat(D result){
            var current=ChatUsage.Restore(result);
            if(J.Str(current,"status")!="ok"||J.Num(current,"at")<=0)throw new ArgumentException("无效的额度记录");
            lock(sync)Write(new D(state){["chatgpt"]=current});
        }
        internal void ChatFailed(string reason,string owner=""){
            lock(sync){
                var old=J.Obj(state,"chatgpt");
                var prior=Identity.Temporary(reason)&&Identity.Key(owner)!=""&&owner==J.Str(old,"owner")?new D(old):new D();
                prior["status"]=reason;
                Write(new D(state){["chatgpt"]=ChatUsage.Restore(prior)});
            }
        }
        internal void AgyFailed(){lock(sync)Write(new D(state){["agy"]=new D()});}
        internal void SetAgy(D verified) {
            lock(sync) {
                D agy=Official(verified);
                if(J.Num(agy,"at")<J.Num(J.Obj(state,"agy"),"at")) return;
                Write(new D(state){["agy"]=agy});
            }
        }
        internal void SetWeb(string[] keys,D results,string failure,string displayName=null,string owner="",D previous=null) {
            if(keys==null || keys.Length==0 || keys.Any(key=>!Keys.Contains(key)))
                throw new ArgumentException("未知的网页资源。");
            if(string.IsNullOrEmpty(failure)) failure="unavailable";
            lock(sync) {
                owner=Identity.Key(owner);
                var next=new D(state);
                if(keys.Contains("gemini5")&&(failure=="login"||previous==null&&
                    (owner==""||owner!=J.Str(state,"webOwner"))))Remove(next,Sources.Google);
                if(owner!="")next["webOwner"]=owner;
                var values=new D(J.Obj(next,"web"));
                var statuses=new D(J.Obj(next,"webState"));
                long at=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                foreach(string key in keys) {
                    if(failure!="login"&&results!=null && results.TryGetValue(key,out var item)) {
                        var value=WebReading(item as D,at);
                        if(owner!="")value["owner"]=owner;
                        values[key]=value;
                        statuses[key]="ok";
                    } else {
                        if(!FailureCodes.Contains(failure)) throw new ArgumentException("未知的查询状态。");
                        var prior=J.Obj(J.Obj(previous??state,"web"),key);
                        values.Remove(key);
                        if(Identity.Temporary(failure)&&owner!=""&&J.Str(prior,"owner")==owner&&
                            J.Str(previous??state,"webOwner")==owner)values[key]=prior;
                        statuses[key]=failure;
                    }
                }
                next["web"]=values;next["webState"]=statuses;
                if(keys.Contains("gemini5")&&failure=="login")next.Remove("displayName");
                else if(displayName!=null){
                    string clean=AccountLabel.Clean(displayName);
                    if(clean.Length==0)next.Remove("displayName");
                    else next["displayName"]=clean;
                }
                Write(next);
            }
        }
        static readonly Regex ProjectLabel=new Regex(@"\A[A-Za-z0-9\u3400-\u9fff .+()（）\-]{1,100}\z",RegexOptions.CultureInvariant);
        const string RateNumber=@"[0-9]+(?:\.[0-9]+)?[KMBT]?";
        static readonly Regex RateCell=new Regex(@"\A(?:-|"+RateNumber+@" / (?:"+RateNumber+
            @"|Unlimited))\z",RegexOptions.CultureInvariant);
        static D ProjectValue(string key,D input) {
            var clean=new D();
            if(input==null) return clean;
            if(key=="usage") {
                int total=J.Int(input,"total",-1);
                if(total>=0) clean["total"]=total;
                return clean;
            }
            var rows=new List<D>();
            foreach(var item in J.Arr(input,"rows")) {
                if(!(item is D row)) continue;
                string model=J.Str(row,"model").Trim(),category=J.Str(row,"category").Trim();
                if(!ProjectLabel.IsMatch(model) || !ProjectLabel.IsMatch(category)) continue;
                string rpm=J.Str(row,"rpm").Trim(),tpm=J.Str(row,"tpm").Trim(),rpd=J.Str(row,"rpd").Trim();
                if(!new[]{rpm,tpm,rpd}.All(cell=>cell.Length<=64 && RateCell.IsMatch(cell))) continue;
                rows.Add(new D {["model"]=model,["category"]=category,["rpm"]=rpm,["tpm"]=tpm,["rpd"]=rpd});
                if(rows.Count==180) break;
            }
            if(rows.Count!=0) clean["rows"]=rows.ToArray();
            return clean;
        }
        internal void SetProject(string key,D value,string failure) {
            if(key!="limits" && key!="usage") throw new ArgumentException("未知的 API 项目用量类型。");
            lock(sync) {
                var project=new D(J.Obj(state,"apiProject"));
                var result=ProjectValue(key,value);
                if(result.Count==0) {
                    // A Google profile is not proof of the active Studio project.
                    // Do not reuse the previous project's limits or usage count.
                    result["state"]=FailureCodes.Contains(failure)?failure:"unavailable";
                } else {
                    result["at"]=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                    result["state"]="ok";
                }
                project[key]=result;
                Write(new D(state){["apiProject"]=project});
            }
        }
        internal void FinishRun(long at) {
            if(at<=0 || at>253402300799999L) throw new ArgumentException("刷新时间无效。");
            lock(sync) Write(new D(state){["lastRun"]=at,["backgroundRun"]=true});
        }
        static void Remove(D target,Sources mask){
            if(mask.Any(Sources.Codex))target.Remove("chatgpt");
            if(mask.Any(Sources.Grants))target.Remove("grants");
            if(mask.Any(Sources.Claude))target.Remove("claude");
            if(mask.Any(Sources.Agy))target["agy"]=new D();
            if(!mask.Any(Sources.Google))return;
            foreach(var key in new[]{"displayName","webOwner","webReport","backgroundRun"})target.Remove(key);
            target["lastRun"]=0L;
            target["web"]=new D();target["webState"]=new D();target["apiProject"]=new D();
        }
        // A window can disappear between availability detection and opening
        // the first tab. Keep only same-session, owner-verified history. Never
        // put a name, project, or unverified reading back on the dashboard.
        static void KeepWebHistory(D next,D prior) {
            string owner=Identity.Key(J.Str(prior,"webOwner"));
            var verified=new D();
            var statuses=new D();
            if(owner!="")foreach(var page in BrowserMeter.Common)foreach(var key in page.Keys){
                var value=J.Obj(J.Obj(prior,"web"),key);
                if(J.Str(value,"owner")!=owner)continue;
                verified[key]=value;statuses[key]="network";
            }
            long last=(long)J.Num(prior,"lastRun");
            Remove(next,Sources.Google);
            if(verified.Count!=0){
                next["webOwner"]=owner;next["web"]=verified;
                next["webState"]=statuses;next["lastRun"]=last;
            }
        }
        // On cold start the cache is only a potential fallback, not the current
        // user's dashboard. The tray reveals each source after a fresh check.
        internal D Dashboard(Sources visible,bool offline=false){
            lock(sync){
                var next=new D(state);
                Remove(next,Sources.All&~visible);
                if(offline){
                    next.Remove("grants");
                    KeepWebHistory(next,next);
                }
                return next;
            }
        }
        internal void Forget(Sources disabled){
            if(disabled==Sources.None)return;
            lock(sync){var next=new D(state);Remove(next,disabled);Write(next);}
        }
        internal D BeginWeb(BrowserMeter.Page[] scope,bool primary){
            lock(sync){
                var prior=state;
                var next=new D(state);
                // Detach all Google state BEFORE the first I/O, not after a
                // successful Gemini page. A canceled first request is safe too.
                if(primary)Remove(next,Sources.Google);
                else {
                    var web=new D(J.Obj(next,"web"));var statuses=new D(J.Obj(next,"webState"));
                    var project=new D(J.Obj(next,"apiProject"));
                    foreach(var p in scope){
                        // A one-off retry of a home balance can replace it only
                        // on success. Project-specific results still expire now.
                        foreach(var key in p.Keys)if(!BrowserMeter.HomeReading(key)){web.Remove(key);statuses.Remove(key);}
                        project.Remove(p.Id);
                    }
                    next["web"]=web;next["webState"]=statuses;next["apiProject"]=project;
                }
                Write(next);
                return prior;
            }
        }
        internal void EndWeb(BrowserMeter.Report report,D previous){
            // The saved report and lastRun always describe the home batch.
            if(!report.Primary)return;
            lock(sync){
                var next=new D(state);
                if(previous!=null&&report.Stop=="noBrowser"&&report.Attempted==1&&report.Parsed==0)
                    KeepWebHistory(next,previous);
                next["webReport"]=report.Save();
                if(report.Refreshed){next["lastRun"]=Laniakea.Snapshot.Clock;next["backgroundRun"]=true;}
                Write(next);
            }
        }
    }
}
