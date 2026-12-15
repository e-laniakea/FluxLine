using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using D=System.Collections.Generic.Dictionary<string,object>;

namespace Laniakea {
    [Flags]
    internal enum Sources {
        None=0, Codex=1, Google=2, Agy=4, Grants=8,
        ChatTab=Codex|Grants, GoogleTab=Google|Agy, Chrome=Google|Grants, All=ChatTab|GoogleTab
    }

    internal static class SourceRules {
        internal static bool Any(this Sources selected,Sources mask)=>(selected&mask)!=0;
        internal static bool UseChat(this Sources selected,bool preferChat)=>
            selected.Any(Sources.ChatTab)&&(preferChat||!selected.Any(Sources.GoogleTab));

        // Organization billing can use the ordinary extension only. The seven
        // home and five Studio pages share a single Google refresh.
        internal static Sources Automatic(this Sources selected,bool linked,bool paused,long now,long chat,long cli,long web,bool billingReady,long grants){
            Sources due=Sources.None;
            if(now>=chat)due|=Sources.Codex;
            if(now>=cli)due|=Sources.Agy;
            if(linked&&!paused&&now>=web)due|=Sources.Google;
            if(billingReady&&!paused&&now>=grants)due|=Sources.Grants;
            return due&selected;
        }
    }

    // Absence, damage and unknown versions all mean no consent, never "enable all".
    internal sealed class Preferences {
        readonly string path;
        internal const int DefaultMinutes=360;
        internal static bool ValidInterval(object value)=>value is int minutes&&minutes>=5&&minutes<=1440;
        internal int IntervalMinutes {get;private set;}=DefaultMinutes;
        internal long WebInterval=>IntervalMinutes*60000L;
        internal Sources Enabled {get;private set;}
        internal bool Configured {get;private set;}
        internal bool Paused {get;private set;}
        internal bool Independent {get;private set;}
        internal bool PluginOff {get;private set;}
        internal string Repository {get;private set;}="";
        internal Preferences(string dir){
            path=Path.Combine(dir,"settings.json");
            try{
                var file=new FileInfo(path);
                if(!file.Exists||file.Length>4096)return;
                var d=J.Read(path);
                if(J.Int(d,"version")!=1||
                    !d.TryGetValue("sources",out var value)||!(value is int mask)||
                    (mask&~(int)Sources.All)!=0||!d.TryGetValue("paused",out var pause)||!(pause is bool))return;
                // 3.6.0/3.6.1 settings do not specify the Google interval.
                if(d.TryGetValue("intervalMinutes",out var minutes)){
                    if(!ValidInterval(minutes))return;
                    IntervalMinutes=(int)minutes;
                }
                if(d.TryGetValue("independent",out var independent)&&!(independent is bool))return;
                Enabled=(Sources)mask;Paused=(bool)pause;Configured=true;
                Independent=Enabled.Any(Sources.Google)&&J.Bool(d,"independent");
                PluginOff=J.Bool(d,"pluginOff")&&!Enabled.Any(Sources.Chrome);
                Repository=ReleaseChannel.Clean(J.Str(d,"repo"));
            }catch(Exception){ /* show the setup screen instead */ }
        }
        internal void Save(Sources enabled,bool paused,string repository=null,bool? pluginOff=null,int? intervalMinutes=null,bool? independent=null){
            if((enabled&~Sources.All)!=0)throw new ArgumentOutOfRangeException(nameof(enabled));
            int minutes=intervalMinutes??IntervalMinutes;
            if(!ValidInterval(minutes))throw new ArgumentOutOfRangeException(nameof(intervalMinutes));
            string repo=(repository??Repository).Trim();
            if(repo!=ReleaseChannel.Clean(repo))throw new ArgumentException("请输入 GitHub 账号名/仓库名，或留空。");
            bool off=(pluginOff??PluginOff)&&!enabled.Any(Sources.Chrome);
            bool separate=enabled.Any(Sources.Google)&&(independent??Independent);
            J.Write(path,new D{["version"]=1,["sources"]=(int)enabled,["paused"]=paused,["repo"]=repo,["pluginOff"]=off,
                ["intervalMinutes"]=minutes,["independent"]=separate});
            IntervalMinutes=minutes;
            Independent=separate;
            PluginOff=off;
            Repository=repo;
            Enabled=enabled;Paused=paused;Configured=true;
        }
        internal void Pause(){
            Paused=true; // Also stop in memory if this disk is read-only.
            Save(Enabled,true);
        }
        internal void Reset(){
            IntervalMinutes=DefaultMinutes;
            Enabled=Sources.None;Paused=false;Configured=false;Repository="";PluginOff=false;Independent=false;
            if(File.Exists(path))File.Delete(path);
        }
    }

    internal static class Identity {
        static readonly Regex Hash=new Regex(@"\A[a-f0-9]{64}\z",RegexOptions.CultureInvariant);
        internal static string Key(string candidate)=>candidate!=null&&Hash.IsMatch(candidate)?candidate:"";
        internal static bool Temporary(string code)=>code=="network"||code=="timeout";
        internal static string Codex(D account,string salt){
            // A workspace membership is not uniquely identified by its user's email.
            if(!Guid.TryParseExact(salt,"N",out _)||J.Str(account,"type")!="chatgpt")return "";
            string plan=J.Str(account,"planType").ToLowerInvariant();
            if(!Regex.IsMatch(plan,@"\A(?:free|go|plus|pro(?:[_-]?(?:lite|plus|100|200|500))?)\z"))return "";
            string email=J.Str(account,"email").Trim();
            if(email.Length>254||!Regex.IsMatch(email,@"\A[^@\s]+@[^@\s]+\z"))return "";
            using(var hash=SHA256.Create())return BitConverter.ToString(hash.ComputeHash(
                Encoding.UTF8.GetBytes(salt+"\ncodex\n"+plan+"\n"+email))).Replace("-","").ToLowerInvariant();
        }
    }
}
