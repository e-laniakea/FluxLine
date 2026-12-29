using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using D=System.Collections.Generic.Dictionary<string,object>;

namespace Laniakea {
    internal sealed class TrialServices {
        sealed class Session:IQuotaSession {
            readonly TrialServices owner;
            bool disposed;
            internal Session(TrialServices owner){this.owner=owner;}
            public Task<string> Exchange(string json,CancellationToken token){
                if(disposed)throw new ObjectDisposedException("mock session");
                return owner.Exchange(json,token);
            }
            public void Dispose(){
                if(disposed)return;
                disposed=true;
                owner.Closes++;
            }
        }
        public int Starts,Closes,Chats,Clis,Claudes,Logins,ExchangeDelayMs;
        public string Interrupt="",GrantInterrupt="";
        public string Credits="300";
        public string GrantCents="3521";
        public readonly List<string> Requests=new List<string>();
        public readonly List<LoginTarget> LoginTargets=new List<LoginTarget>();
        public readonly List<QuotaAlert> FiredAlerts=new List<QuotaAlert>();
        public bool SimulateSlowChat,BlockWeb;
        public readonly TaskCompletionSource<bool> Supplement=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        public IQuotaSession OpenSession(){Starts++;return new Session(this);}
        public async Task<string> Exchange(string json,CancellationToken token){
            var d=J.Parse(json);
            var page=J.Str(d,"page");
            lock(Requests)Requests.Add(page);
            token.ThrowIfCancellationRequested();
            if(BlockWeb)await Task.Delay(10000,token);
            if(ExchangeDelayMs>0)await Task.Delay(ExchangeDelayMs,token).ConfigureAwait(false);
            if(page=="grants"){
                if(GrantInterrupt!="")d["state"]=GrantInterrupt;
                else{
                    d["state"]="ok";
                    if(int.TryParse(GrantCents,out int cents)&&cents>0)
                        d["rows"]=new[]{new D{["issued"]="2026-01-01",["expires"]="2098-12-31",["cents"]=cents,["total"]=Math.Max(cents,5000)}};
                    else d["rows"]=new D[0];
                }
                return J.Json(d);
            }
            if(Interrupt!="")d["state"]=Interrupt;
            else if(page=="gemini"||page=="notebook")d["lines"]=new[]{"Current usage","25% used","Weekly limit","10% used"};
            else if(page=="credits")d["lines"]=new[]{"AI credits",Credits};
            else if(page=="storage")d["lines"]=new[]{"1 GB of 15 GB used"};
            else if(page=="flow")d["lines"]=new[]{"Google Flow credits 150"};
            else if(page=="music")d["lines"]=new[]{"250 credits"};
            else if(page=="colab")d["lines"]=new[]{"Available: 123 compute units"};
            else if(page=="limits")d["lines"]=new[]{"Example model","Text-out models","0 / 5","0 / 5K","0 / 30"};
            else if(page=="usage")d["lines"]=new[]{"Total requests 5"};
            else if(page=="billing")d["lines"]=new[]{"Gemini API credits remaining","$0.25"};
            else if(page=="studio")d["lines"]=new[]{"Daily quota","20 of 500 requests used"};
            else if(page=="build")d["lines"]=new[]{"Daily usage: 85% remaining"};
            return J.Json(d);
        }
        internal TrayServices Create(long at)=>new TrayServices{
            Login=(target,quitting)=>{Logins++;LoginTargets.Add(target);return Task.CompletedTask;},
            CreateSession=OpenSession,
            Detect=()=>new SetupInfo{Codex=true,Agy=true,Claude=true,Chrome=true,Moved=false,Profile=true},
            Notify=alert=>FiredAlerts.Add(alert),
            Cli=token=>{
                Clis++;return Task.FromResult(AgyUsage.Parse("Gemini Models\tWeekly Limit Remaining\t90%"));
            },
            Claude=token=>{
                Claudes++;
                return Task.FromResult(new D{
                    ["at"]=at,["status"]="ok",["plan"]="max_20x",
                    ["windows"]=new[]{
                        new D{["id"]="5h",["used"]=64.0,["minutes"]=300,["resetAt"]=at+118*60000L},
                        new D{["id"]="week",["used"]=22.0,["minutes"]=10080,["resetAt"]=at+4*86400000L},
                        new D{["id"]="sonnet",["used"]=14.0,["minutes"]=10080,["resetAt"]=at+4*86400000L}
                    },
                    ["extra"]=new D{["enabled"]=true,["used"]=1250.0,["limit"]=5000.0,["currency"]="USD"}
                });
            },
            Chat=async(token,publish,salt,id)=>{
                Chats++;
                var raw=new D{["rateLimits"]=new D{["planType"]="pro",["secondary"]=new D{
                    ["usedPercent"]=30,["windowDurationMins"]=10080,["resetsAt"]=(at+86400000)/1000}}};
                publish(raw);
                if(SimulateSlowChat)await Task.WhenAny(Supplement.Task,Task.Delay(9000,token));
                token.ThrowIfCancellationRequested();
                return new D(raw){["tasks"]=new D{["active"]=2,["paused"]=3},["activity"]=new D{["summary"]=new D{["lifetimeTokens"]=1200}}};
            }
        };
        internal static TrayServices Offline(long at)=>new TrialServices().Create(at);

        internal static void Policies(string root){
            string dir=Path.Combine(root,"prefs");
            var preferences=new Preferences(dir);
            if(preferences.Configured||preferences.Enabled!=Sources.None)throw new Exception("First run must be quiet");
            string path=Path.Combine(dir,"settings.json");
            var legacy=new D{["version"]=1,["sources"]=2,["paused"]=false};
            J.Write(path,legacy);
            preferences=new Preferences(dir);
            if(preferences.Enabled!=Sources.Google||preferences.IntervalMinutes!=360)
                throw new Exception("Legacy settings must default interval cleanly");
            J.Write(path,new D(legacy){["independent"]=true,["repository"]="owner/old"});
            preferences=new Preferences(dir);
            if(!preferences.Configured||preferences.Enabled!=Sources.Google||preferences.IntervalMinutes!=360)
                throw new Exception("Legacy extra fields must not break loading");
            preferences.Save(Sources.Google,false,intervalMinutes:23);
            preferences.Save(Sources.Google|Sources.Grants,false);
            preferences.Pause();
            preferences=new Preferences(dir);
            if(!preferences.Paused||preferences.IntervalMinutes!=23)
                throw new Exception("Interval lost on pause or restart");
            foreach(int value in new[]{5,19,1440}){
                preferences.Save(Sources.Google,false,intervalMinutes:value);
                preferences.Save(Sources.Google|Sources.Codex,false);
                preferences.Pause();
                var read=new Preferences(dir);
                if(read.IntervalMinutes!=value||read.WebInterval!=value*60000L||!read.Paused)
                    throw new Exception("Interval lost on preference edit or restart");
            }
            foreach(var bad in new object[]{null,-1,0,4,1441,12.4,true,"15",new D()}){
                J.Write(path,new D(legacy){["intervalMinutes"]=bad});
                if(new Preferences(dir).Configured)throw new Exception("Invalid interval accepted");
            }
            preferences.Reset();
            if(preferences.IntervalMinutes!=360||preferences.Configured)throw new Exception("Reset must clear interval");
            for(int i=0;i<32;i++){
                var choices=(Sources)i;
                preferences.Save(choices,false);
                var read=new Preferences(dir);
                if(read.Enabled!=choices||!read.Configured||read.Paused)throw new Exception("Lost sources");
                var automatic=choices.Automatic(true,false,10,1,1,1,1,1);
                if(automatic!=choices)throw new Exception("An unselected service would run");
                if(choices.Automatic(false,false,10,1,1,1,1,1).Any(Sources.Chrome)||choices.Automatic(true,true,10,1,1,1,1,1).Any(Sources.Chrome))
                    throw new Exception("Headless browser must respect pause and readiness");
            }
            preferences.Save(Sources.All,false);
            preferences.SaveUi(strip:true,alerts:false,x:120.5,y:240.5,style:"ring");
            var uiRead=new Preferences(dir);
            if(!uiRead.StripVisible||uiRead.AlertsEnabled||uiRead.UiStyle!="ring"||Math.Abs(uiRead.StripLeft-120.5)>0.2||Math.Abs(uiRead.StripTop-240.5)>0.2)
                throw new Exception("Strip/alert/style preferences did not persist");
            if(Sources.All.Automatic(true,false,10,12,13,11,10,14)!=Sources.Grants||
                Sources.All.Automatic(true,false,10,12,13,11,11,14)!=Sources.None||
                Sources.All.Automatic(false,false,10,12,13,11,10,14)!=Sources.None)
                throw new Exception("Billing and web clocks must follow readiness");
            preferences.Pause();
            if(!new Preferences(dir).Paused)throw new Exception("Takeover forgotten after restart");
            File.WriteAllText(Path.Combine(dir,"settings.json"),"{\"version\":1,\"sources\":99,\"paused\":false}");
            if(new Preferences(dir).Configured)throw new Exception("Unknown sources accepted");
            File.WriteAllText(Path.Combine(dir,"settings.json"),"{bad");
            if(new Preferences(dir).Configured)throw new Exception("Broken preferences should show setup");
            preferences.Reset();
            if(new Preferences(dir).Configured||preferences.StripVisible||!preferences.AlertsEnabled)throw new Exception("Reset preferences");
            Console.WriteLine("OK  32 consent combinations, strip/alert prefs, legacy compatibility, custom intervals, pause, and reset");
        }
    }
}
