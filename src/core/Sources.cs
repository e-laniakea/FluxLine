using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using D=System.Collections.Generic.Dictionary<string,object>;

namespace Laniakea {
    [Flags]
    internal enum Sources {
        None=0, Codex=1, Google=2, Agy=4, Grants=8, Claude=16,
        ChatTab=Codex|Grants, GoogleTab=Google|Agy, Chrome=Google|Grants, All=ChatTab|GoogleTab|Claude
    }

    internal static class SourceRules {
        internal static bool Any(this Sources selected,Sources mask)=>(selected&mask)!=0;
        internal static int PlatformCount(this Sources selected)=>
            (selected.Any(Sources.GoogleTab)?1:0)+(selected.Any(Sources.ChatTab)?1:0)+(selected.Any(Sources.Claude)?1:0);
        internal static bool MultiPlatform(this Sources selected)=>selected.PlatformCount()>=2;
        internal static bool UseChat(this Sources selected,bool preferChat)=>
            selected.Any(Sources.ChatTab)&&(preferChat||(!selected.Any(Sources.GoogleTab)&&!selected.Any(Sources.Claude)));

        internal static Sources Automatic(this Sources selected,bool webReady,bool paused,long now,long chat,long cli,long web,long grants,long claude=long.MaxValue){
            Sources due=Sources.None;
            if(now>=chat)due|=Sources.Codex;
            if(now>=cli)due|=Sources.Agy;
            if(now>=claude)due|=Sources.Claude;
            if(webReady&&!paused&&now>=web)due|=Sources.Google;
            if(webReady&&!paused&&now>=grants)due|=Sources.Grants;
            return due&selected;
        }
    }

    // Absence, damage and unknown versions all mean no consent, never "enable all".
    internal sealed class Preferences {
        readonly string path;
        internal const int DefaultMinutes=360;
        internal const string DefaultStyle="bento";
        internal static bool ValidInterval(object value)=>value is int minutes&&minutes>=5&&minutes<=1440;
        internal static bool ValidCoord(double value)=>!double.IsNaN(value)&&!double.IsInfinity(value)&&value>=-32768&&value<=32768;
        internal static bool ValidStyle(string value)=>value=="control"||value=="ring"||value=="bento";
        internal int IntervalMinutes {get;private set;}=DefaultMinutes;
        internal long WebInterval=>IntervalMinutes*60000L;
        internal Sources Enabled {get;private set;}
        internal bool Configured {get;private set;}
        internal bool Paused {get;private set;}
        internal bool StripVisible {get;private set;}
        internal bool AlertsEnabled {get;private set;}=true;
        internal string UiStyle {get;private set;}=DefaultStyle;
        internal double StripLeft {get;private set;}=double.NaN;
        internal double StripTop {get;private set;}=double.NaN;

        internal Preferences(string dir){
            path=Path.Combine(dir,"settings.json");
            try{
                var file=new FileInfo(path);
                if(!file.Exists||file.Length>4096)return;
                var d=J.Read(path);
                if(J.Int(d,"version")!=1||
                    !d.TryGetValue("sources",out var value)||!(value is int mask)||
                    (mask&~(int)Sources.All)!=0||!d.TryGetValue("paused",out var pause)||!(pause is bool))return;
                if(d.TryGetValue("intervalMinutes",out var minutes)){
                    if(!ValidInterval(minutes))return;
                    IntervalMinutes=(int)minutes;
                }
                if(d.TryGetValue("strip",out var strip)&&strip is bool sv)StripVisible=sv;
                if(d.TryGetValue("alerts",out var alerts)&&alerts is bool av)AlertsEnabled=av;
                if(d.TryGetValue("uiStyle",out var st)&&st is string sv2&&ValidStyle(sv2))UiStyle=sv2;
                if(d.TryGetValue("stripX",out _)&&d.TryGetValue("stripY",out _)){
                    double x=J.Num(d,"stripX",double.NaN),y=J.Num(d,"stripY",double.NaN);
                    if(ValidCoord(x)&&ValidCoord(y)){StripLeft=x;StripTop=y;}
                }
                Enabled=(Sources)mask;Paused=(bool)pause;Configured=true;
            }catch(Exception){ /* show the setup screen instead */ }
        }
        D Build(Sources enabled,bool paused,int minutes){
            var d=new D{
                ["version"]=1,["sources"]=(int)enabled,["paused"]=paused,["intervalMinutes"]=minutes,
                ["strip"]=StripVisible,["alerts"]=AlertsEnabled,["uiStyle"]=UiStyle
            };
            if(ValidCoord(StripLeft)&&ValidCoord(StripTop)){
                d["stripX"]=Math.Round(StripLeft,1);
                d["stripY"]=Math.Round(StripTop,1);
            }
            return d;
        }
        internal void Save(Sources enabled,bool paused,int? intervalMinutes=null){
            if((enabled&~Sources.All)!=0)throw new ArgumentOutOfRangeException(nameof(enabled));
            int minutes=intervalMinutes??IntervalMinutes;
            if(!ValidInterval(minutes))throw new ArgumentOutOfRangeException(nameof(intervalMinutes));
            J.Write(path,Build(enabled,paused,minutes));
            IntervalMinutes=minutes;
            Enabled=enabled;Paused=paused;Configured=true;
        }
        internal void SaveUi(bool? strip=null,bool? alerts=null,double? x=null,double? y=null,string style=null){
            if(strip.HasValue)StripVisible=strip.Value;
            if(alerts.HasValue)AlertsEnabled=alerts.Value;
            if(!string.IsNullOrEmpty(style)&&ValidStyle(style))UiStyle=style;
            if(x.HasValue&&y.HasValue&&ValidCoord(x.Value)&&ValidCoord(y.Value)){
                StripLeft=x.Value;StripTop=y.Value;
            }
            if(Configured)J.Write(path,Build(Enabled,Paused,IntervalMinutes));
        }
        internal void Pause(){
            Paused=true; // Also stop in memory if this disk is read-only.
            Save(Enabled,true);
        }
        internal void Reset(){
            IntervalMinutes=DefaultMinutes;
            Enabled=Sources.None;Paused=false;Configured=false;
            StripVisible=false;AlertsEnabled=true;UiStyle=DefaultStyle;StripLeft=double.NaN;StripTop=double.NaN;
            if(File.Exists(path))File.Delete(path);
        }
    }

    internal static class Identity {
        static readonly Regex Hash=new Regex(@"\A[a-f0-9]{64}\z",RegexOptions.CultureInvariant);
        internal static string Key(string candidate)=>candidate!=null&&Hash.IsMatch(candidate)?candidate:"";
        internal static bool Temporary(string code)=>code=="network"||code=="timeout";
        internal static string Codex(D account,string salt){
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
