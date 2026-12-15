using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using D=System.Collections.Generic.Dictionary<string,object>;

namespace Laniakea {
    internal sealed class TrialServices : IQuotaLink {
        public Func<string,Task<string>> Control {get;set;}
        public bool Connected {get;set;}
        public bool HasGrants=>Connected;
        public bool SilentTabs {get;set;}=true;
        public long WindowSignal {get;set;}
        public bool WindowAvailable {get;set;}=true;
        public int Starts,Chats,Clis,Registrations;
        public string Interrupt="";
        public string Credits="300";
        public readonly List<string> Requests=new List<string>();
        public bool SimulateSlowChat;
        public bool BlockWeb;
        public readonly TaskCompletionSource<bool> Supplement=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        public void Start(){Starts++;Connected=true;}
        public void Dispose(){Connected=false;}
        public async Task<string> Exchange(string json,CancellationToken token){
            var d=J.Parse(json);
            var page=J.Str(d,"page");Requests.Add(page);
            token.ThrowIfCancellationRequested();
            if(BlockWeb)await Task.Delay(10000,token);
            if(page=="grants"){d["state"]="ok";d["rows"]=new D[0];}
            else if(Interrupt!="")d["state"]=Interrupt;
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
            CreateLink=()=>this,RestoreFiles=()=>{},
            CreateIndependent=()=>throw new InvalidOperationException("Unexpected independent browser in an offline test"),
            Register=enable=>Registrations+=enable?1:-1,
            Detect=()=>new SetupInfo{Codex=true,Chrome=true,Extension=true,Registration=Registrations>0?"":"未注册本机连接"},
            Cli=token=>{
                Clis++;return Task.FromResult(AgyUsage.Parse("Gemini Models\tWeekly Limit Remaining\t90%"));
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
            if(preferences.Enabled!=Sources.Google||preferences.IntervalMinutes!=360||preferences.Independent)
                throw new Exception("Legacy settings must not enable a new browser session");
            foreach(var bad in new object[]{null,1,"true",new D()}){
                J.Write(path,new D(legacy){["independent"]=bad});
                if(new Preferences(dir).Independent)throw new Exception("Invalid independent login consent");
            }
            preferences.Save(Sources.Google,false,intervalMinutes:23,independent:true);
            preferences.Save(Sources.Google|Sources.Grants,false);
            preferences.Pause();
            preferences=new Preferences(dir);
            if(!preferences.Independent||!preferences.Paused||preferences.IntervalMinutes!=23)
                throw new Exception("Independent mode lost on pause or restart");
            preferences.Save(Sources.Grants,false);
            preferences.Save(Sources.Google,false);
            if(new Preferences(dir).Independent)throw new Exception("Re-enabling Google must not restore independent consent");
            preferences.Save(Sources.Google,false,independent:true);
            preferences.Reset();
            if(preferences.Independent||new Preferences(dir).Independent)throw new Exception("Independent consent survived reset");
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
            for(int i=0;i<16;i++){
                var choices=(Sources)i;
                preferences.Save(choices,false);
                var read=new Preferences(dir);
                if(read.Enabled!=choices||!read.Configured||read.Paused)throw new Exception("Lost sources");
                var automatic=choices.Automatic(true,false,10,1,1,1,true,1);
                if(automatic!=choices)throw new Exception("An unselected service would run");
                if(choices.Automatic(false,false,10,1,1,1,false,1).Any(Sources.Chrome)||choices.Automatic(true,true,10,1,1,1,true,1).Any(Sources.Chrome))
                    throw new Exception("Browser must remain idle");
            }
            if(Sources.All.Automatic(true,false,10,12,13,11,true,10)!=Sources.Grants||
                Sources.All.Automatic(true,false,10,12,13,11,false,9)!=Sources.None||
                Sources.All.Automatic(false,false,10,12,13,11,true,9)!=Sources.Grants)
                throw new Exception("Billing must follow its own clock and the ordinary extension");
            preferences.Pause();
            if(!new Preferences(dir).Paused)throw new Exception("Takeover forgotten after restart");
            File.WriteAllText(Path.Combine(dir,"settings.json"),"{\"version\":1,\"sources\":99,\"paused\":false}");
            if(new Preferences(dir).Configured)throw new Exception("Unknown sources accepted");
            File.WriteAllText(Path.Combine(dir,"settings.json"),"{bad");
            if(new Preferences(dir).Configured)throw new Exception("Broken preferences should show setup");
            foreach(string repo in new[]{"foo","https://example.org/r","user/..","aa/b?x=y","user/repo.git","a/b/c","/repo","owner/repo@host"})
                if(ReleaseChannel.Clean(repo)!="")throw new Exception("Invalid repository accepted");
            preferences.Save(Sources.Google,true,"owner/sample");
            if(ReleaseChannel.Page(new Preferences(dir).Repository)!="https://github.com/owner/sample/releases/latest")throw new Exception("Wrong channel");
            string release=J.Json(new D{["tag_name"]="v3.7.0",["draft"]=false,["prerelease"]=false,["html_url"]="https://unrelated.invalid/"});
            if(ReleaseChannel.Parse(release)!=new Version(3,7,0,0))throw new Exception("Release version");
            foreach(string bad in new[]{"{}",release.Replace("false","true"),release.Replace("v3.7.0","v3.7.0-rc")}){
                try{ReleaseChannel.Parse(bad);throw new Exception("Invalid or preview build accepted");}catch(InvalidDataException){}
            }
            var config=J.Parse(ChromeSetup.Config(@"C:\Demo Path\额度\Laniakea-Portable.exe"));
            if(!ChromeSetup.Matches(config,@"C:\Demo Path\额度\Laniakea-Portable.exe")||ChromeSetup.Matches(config,@"C:\moved.exe")||
                ChromeSetup.IsCaller(new[]{"chrome-extension://oooojiahdmejoikbcniiophhnpfhbdic/"})||!ChromeSetup.IsCaller(new[]{ChromeSetup.Origin})||
                !ChromeSetup.ExtensionAvailable(ChromeSetup.ExtensionFolder))throw new Exception("Host compatibility, origin or path");
            preferences.Reset();
            if(new Preferences(dir).Configured)throw new Exception("Reset preferences");
            Console.WriteLine("OK  16 consent combinations, independent opt-in, legacy & custom intervals, pause, reset, Chrome path, GitHub channel and version validation");
        }
    }
}
