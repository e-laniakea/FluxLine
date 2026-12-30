using System;
using System.IO;
using System.Reflection;
using System.Threading;
using App=System.Windows.Application;
[assembly:AssemblyTitle("FluxLine")]
[assembly:AssemblyProduct("FluxLine")]
[assembly:AssemblyDescription("多平台 AI 额度看板")]
[assembly:AssemblyVersion("1.0.0.0")]
[assembly:AssemblyFileVersion("1.0.0.0")]

namespace FluxLine {
    internal static class Program {
        static bool HasResource(string name){
            using(var s=typeof(Program).Assembly.GetManifestResourceStream(name))return s!=null&&s.Length>0;
        }
        [STAThread] static void Main(string[] args) {
            GitHubTransport.EnsureTls();
            if(args.Length==1&&args[0]=="--self-check"){
                try{
                    using(var icon=Tray.LoadIcon(32)){
                        if(icon.Width!=32||!HasResource("readers.read-page.js")||!HasResource("readers.grant-page.js"))
                            Environment.ExitCode=3;
                    }
                }catch{Environment.ExitCode=3;}
                return;
            }
            if(ProcessElevation.TryRelaunchUnelevated(args))return;
            bool silent=Array.Exists(args,s=>string.Equals(s,"--startup",StringComparison.OrdinalIgnoreCase));
            CleanupLegacyNativeHost();
            using(var mutex=new Mutex(true,@"Local\FluxLine.Tray.v1",out bool first))
            using(var show=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\FluxLine.Tray.v1.Show."+LocalRelease.Current,out bool newChannel)){
                if(!first){
                    if(silent)return;
                    if(!newChannel)show.Set();
                    else System.Windows.MessageBox.Show("另一版本的 FluxLine 仍在运行。请右键托盘图标，选择「退出」，再双击这个免安装文件。","FluxLine "+LocalRelease.Current.ToString(3));
                    return;
                }
                var path=QuotaProfile.DataDir;
                try{
                    Directory.CreateDirectory(path);
                    MigrateLegacyData(path);
                    var app=new App{ShutdownMode=System.Windows.ShutdownMode.OnExplicitShutdown};
                    using(var tray=new Tray(path,show)){
                        app.Startup+=(s,e)=>{
                            tray.Start(!silent,Array.Exists(args,arg=>arg=="--refresh"),Array.Exists(args,arg=>arg=="--chatgpt"),Array.Exists(args,arg=>arg=="--refresh-chat"));
                        };
                        app.Run();
                    }
                }catch(Exception err){System.Windows.MessageBox.Show("看板启动失败。\n"+err.Message,"FluxLine");}
            }
        }
        static void MigrateLegacyData(string dest){
            try{
                if(File.Exists(Path.Combine(dest,"settings.json"))||File.Exists(Path.Combine(dest,GitHubSyncConfig.FileName)))return;
                string legacy=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Laniakea","3.6");
                if(!Directory.Exists(legacy))return;
                foreach(string file in new[]{"settings.json","tray_usage.json",GitHubSyncConfig.FileName}){
                    string src=Path.Combine(legacy,file),dst=Path.Combine(dest,file);
                    if(File.Exists(src)&&!File.Exists(dst))File.Copy(src,dst,false);
                }
            }catch{}
        }
        static void CleanupLegacyNativeHost(){
            try{
                using(var hosts=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Google\Chrome\NativeMessagingHosts",true))
                    hosts?.DeleteSubKeyTree("app.laniakea.quota.v36",false);
            }catch{}
            try{
                string legacyHost=Path.Combine(QuotaProfile.DataDir,"chrome-host.json");
                if(File.Exists(legacyHost))File.Delete(legacyHost);
            }catch{}
        }
    }
}
