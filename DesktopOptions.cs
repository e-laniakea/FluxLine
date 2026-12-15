using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace Laniakea {
    // Only write our own per-user value after the checkbox is clicked.
    internal sealed class LoginStart {
        const string Key=@"Software\Microsoft\Windows\CurrentVersion\Run";
        const string Name="Laniakea.Tray.v36";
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
        // Only offer a user-initiated repair for an exact Laniakea startup command.
        static bool Recognized(string value)=>!string.IsNullOrEmpty(value)&&value.Length<=32767&&
            System.Text.RegularExpressions.Regex.IsMatch(value,
                @"\A""[A-Za-z]:\\(?:[^""\\\r\n]+\\)*Laniakea-(?:Portable|3\.6\.[0-9]{1,5}-win-x64)\.exe"" --startup\z",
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

    internal sealed class LocalRelease {
        internal static readonly Version Current=typeof(LocalRelease).Assembly.GetName().Version;
        internal static string Location=>AppDomain.CurrentDomain.BaseDirectory;
        internal Version Number;
        internal string Folder;
        static bool Regular(FileSystemInfo item)=>item.Exists&&(item.Attributes&FileAttributes.ReparsePoint)==0;
        static bool ReadFolderVersion(string name,out Version version){
            version=null;
            const string prefix="Laniakea-",suffix="-Portable-win-x64";
            if(!name.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))return false;
            string text=name.Substring(prefix.Length);
            if(text.EndsWith(suffix,StringComparison.OrdinalIgnoreCase))text=text.Substring(0,text.Length-suffix.Length);
            return Version.TryParse(text,out version);
        }

        // Read version metadata only. Never execute an installer or a discovered binary.
        internal static LocalRelease FindNewer(string location,Version current) {
            var dir=new DirectoryInfo(location);
            var parent=dir.Parent;
            if(dir.Name.Equals("dist",StringComparison.OrdinalIgnoreCase)&&parent!=null&&
                ReadFolderVersion(parent.Name,out _)&&parent.Parent!=null)
                dir=parent.Parent;
            else if(parent!=null&&ReadFolderVersion(dir.Name,out _))dir=parent;
            var best=new LocalRelease{Number=current};
            foreach(var project in dir.EnumerateDirectories("Laniakea-*").Take(128)){
                if(!ReadFolderVersion(project.Name,out var named)||!Regular(project))continue;
                var folder=File.Exists(Path.Combine(project.FullName,"Laniakea-Portable.exe"))?project:
                    new DirectoryInfo(Path.Combine(project.FullName,"dist"));
                var file=new FileInfo(Path.Combine(folder.FullName,"Laniakea-Portable.exe"));
                if(!Regular(folder)||!Regular(file)||file.Length>=50000000)continue;
                var info=FileVersionInfo.GetVersionInfo(file.FullName);
                if(info.ProductName!="Laniakea"||!Version.TryParse(info.FileVersion,out var v)||
                   named.Major!=v.Major||named.Minor!=v.Minor||(named.Build>=0&&named.Build!=v.Build)||v<=best.Number)continue;
                best.Number=v;best.Folder=folder.FullName;
            }
            return best.Folder==null?null:best;
        }
    }
}
