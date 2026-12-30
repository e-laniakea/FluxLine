using System;
using System.IO;
using Microsoft.Win32;

namespace FluxLine {
    // Only write our own per-user value after the checkbox is clicked.
    internal sealed class LoginStart {
        const string Key=@"Software\Microsoft\Windows\CurrentVersion\Run";
        const string Name="FluxLine.Tray";
        readonly string command;
        readonly Func<string> read;
        readonly Action<string> write;
        internal LoginStart():this(typeof(LoginStart).Assembly.Location,Read,Write){}
        internal LoginStart(string program,Func<string> get,Action<string> set) {
            command="\""+program+"\" --startup";
            read=get;write=set;
        }
        static string Read(){
            using(var key=Registry.CurrentUser.OpenSubKey(Key))
                return key?.GetValue(Name,null,RegistryValueOptions.DoNotExpandEnvironmentNames)?.ToString();
        }
        static void Write(string value){
            using(var key=Registry.CurrentUser.CreateSubKey(Key)){
                if(value==null)key.DeleteValue(Name,false);
                else key.SetValue(Name,value,RegistryValueKind.String);
            }
        }
        bool Same(string s)=>string.Equals(s,command,StringComparison.OrdinalIgnoreCase);
        // Only offer a user-initiated repair for an exact FluxLine startup command.
        static bool Recognized(string value)=>!string.IsNullOrEmpty(value)&&value.Length<=32767&&
            System.Text.RegularExpressions.Regex.IsMatch(value,
                @"\A""[A-Za-z]:\\(?:[^""\\\r\n]+\\)*FluxLine-(?:Portable|[0-9]+\.[0-9]+\.[0-9]+-win-x64)\.exe"" --startup\z",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase|System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        internal bool Moved {
            get{
                string old=read();
                return !Same(old)&&Recognized(old);
            }
        }
        internal bool Enabled {
            get=>Same(read());
            set {
                string old=read();
                if(value==Same(old))return;
                if(value && command.Length>260)throw new IOException("启动路径过长");
                if(!string.IsNullOrEmpty(old)&&!Same(old)&&!Recognized(old))
                    throw new IOException("启动项名称已被占用");
                write(value?command:null);
                if(Enabled!=value)throw new IOException("写入启动项失败");
            }
        }
    }

    internal static class LocalRelease {
        internal static readonly Version Current=typeof(LocalRelease).Assembly.GetName().Version;
    }
}
