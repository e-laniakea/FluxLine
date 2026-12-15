using System;
using System.IO;
using System.Reflection;
using System.Threading;
using App=System.Windows.Application;
[assembly:AssemblyTitle("Laniakea")]
[assembly:AssemblyProduct("Laniakea")]
[assembly:AssemblyDescription("额度看板")]
[assembly:AssemblyVersion("3.6.10.0")]
[assembly:AssemblyFileVersion("3.6.10.0")]

namespace Laniakea {
    internal static class Program {
        [STAThread] static void Main(string[] args) {
            if(args.Length==1&&args[0]=="--self-check"){
                try{
                    using(var icon=Tray.LoadIcon(32)){
                        if(icon.Width!=32||!ExtensionBundle.Valid()||
                            !ChromeSetup.Matches(J.Parse(ChromeSetup.Config(Assembly.GetExecutingAssembly().Location)),Assembly.GetExecutingAssembly().Location))Environment.ExitCode=3;
                    }
                }catch{Environment.ExitCode=3;}
                return;
            }
            if(ChromeSetup.IsCaller(args)){BrowserLink.Host();return;}
            if(args.Length>0&&args[0].StartsWith("chrome-extension:",StringComparison.OrdinalIgnoreCase))return;
            if(args.Length==1&&args[0]=="--remove-installed-connections"){
                // Only the per-user installed copy can detach its own integrations.
                // A matching registration for a portable copy is left alone.
                string installed=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Programs","Laniakea-3.6","Laniakea-Portable.exe");
                if(!string.Equals(installed,Assembly.GetExecutingAssembly().Location,StringComparison.OrdinalIgnoreCase)){
                    Environment.ExitCode=2;return;
                }
                try{if(ChromeSetup.Status()=="")ChromeSetup.Register(false);}catch{Environment.ExitCode=2;}
                try{var login=new LoginStart();if(login.Enabled)login.Enabled=false;}catch{Environment.ExitCode=2;}
                return;
            }
            if(args.Length==1&&(args[0]=="--register-chrome"||args[0]=="--unregister-chrome")){
                try{ChromeSetup.Register(args[0]=="--register-chrome");}
                catch(Exception){Environment.ExitCode=2;}
                return;
            }
            bool silent=Array.Exists(args,s=>string.Equals(s,"--startup",StringComparison.OrdinalIgnoreCase));
            using(var mutex=new Mutex(true,@"Local\Laniakea.Tray.v36",out bool first))
            using(var show=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\Laniakea.Tray.v36.Show."+LocalRelease.Current,out bool newChannel)){
                if(!first){
                    if(silent)return;
                    if(!newChannel)show.Set();
                    else System.Windows.MessageBox.Show("另一版本的 Laniakea 仍在运行。请右键托盘星标，选择「退出 Laniakea 3.6」，再双击这个免安装文件。","Laniakea "+LocalRelease.Current.ToString(3));
                    return;
                }
                var path=ChromeSetup.DataDir;
                try{
                    Directory.CreateDirectory(path);
                    try{ChromeSetup.PrepareFiles();}
                    catch(IOException){ /* Keep local-only sources usable on a read-only disk. */ }
                    catch(UnauthorizedAccessException){}
                    var app=new App{ShutdownMode=System.Windows.ShutdownMode.OnExplicitShutdown};
                    using(var tray=new Tray(path,show)){
                        app.Startup+=(s,e)=>{
                            bool setup=!silent&&args.Length==1&&args[0]=="--independent-setup";
                            tray.Start(!silent&&!setup,Array.Exists(args,arg=>arg=="--refresh"),Array.Exists(args,arg=>arg=="--chatgpt"),Array.Exists(args,arg=>arg=="--refresh-chat"));
                            if(setup)tray.OpenIndependent();
                        };
                        app.Run();
                    }
                } catch(Exception err){System.Windows.MessageBox.Show("看板启动失败。\n"+err.Message,"Laniakea");}
            }
        }
    }
}
