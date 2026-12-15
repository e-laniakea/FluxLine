using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly:AssemblyTitle("Laniakea Setup")]
[assembly:AssemblyProduct("Laniakea 3.6")]
namespace Laniakea {
    // The bootstrapper does not fetch anything. Windows Installer owns package
    // rollback, upgrades, Start menu shortcut and uninstall registration.
    internal sealed class Setup:Form {
        static readonly string Target=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","Laniakea-3.6");
        static readonly string Exe=Path.Combine(Target,"Laniakea-Portable.exe");
        static readonly Version Version=typeof(Setup).Assembly.GetName().Version;
        readonly Button install=new Button{Text="安装并打开",AutoSize=true,Height=36,Width=125};
        readonly Button cancel=new Button{Text="取消",AutoSize=true,DialogResult=DialogResult.Cancel,Height=36,Width=84};
        readonly Label note=new Label{AutoSize=true,MaximumSize=new Size(426,0),Margin=new Padding(0,10,0,14)};
        bool running;

        [STAThread] static int Main(string[] args){
            if(args.Length==1&&args[0]=="--self-check"){
                try{CheckPayload();return 0;}catch{return 3;}
            }
            if(args.Length!=0)return 2;
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            try{
                if(!Environment.Is64BitOperatingSystem||Convert.ToInt32(Registry.GetValue(
                    @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full","Release",0))<528040){
                    MessageBox.Show("请先安装 .NET Framework 4.8 或更高版本，并使用 64 位 Windows。","Laniakea 3.6");return 3;
                }
                using(var dialog=new Setup())Application.Run(dialog);
                return 0;
            }catch(Exception){MessageBox.Show("无法打开安装程序。请重新下载完整文件，或选择便携版。","Laniakea 3.6");return 4;}
        }
        Setup(){
            Text="安装 Laniakea "+Version.ToString(3);Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            StartPosition=FormStartPosition.CenterScreen;AutoScaleMode=AutoScaleMode.Dpi;
            AutoSize=true;AutoSizeMode=AutoSizeMode.GrowAndShrink;Padding=new Padding(24,20,24,20);
            FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=false;MinimizeBox=false;
            Font=new Font("Microsoft YaHei UI",10);BackColor=SystemColors.Window;ForeColor=SystemColors.WindowText;
            var stack=new FlowLayoutPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,FlowDirection=FlowDirection.TopDown,WrapContents=false,Margin=Padding.Empty,Location=new Point(24,20)};
            stack.Controls.Add(new Label{Text="Laniakea  ·  "+Version.ToString(3),Font=new Font(Font.FontFamily,17,FontStyle.Bold),AutoSize=true,Margin=new Padding(0,0,0,10)});
            stack.Controls.Add(new Label{AutoSize=true,MaximumSize=new Size(426,0),Margin=Padding.Empty,
                Text="安装到当前 Windows 用户，并创建开始菜单快捷方式。\n不会覆盖 3.5。首次打开时选择要查看的额度。\n\n"+Target});
            note.Text="升级前请从托盘退出 3.6。升级后在 Chrome 重新加载扩展，点星标里的「一键部署」。";
            stack.Controls.Add(note);
            var actions=new FlowLayoutPanel{Width=426,Height=47,FlowDirection=FlowDirection.RightToLeft,Margin=Padding.Empty};
            actions.Controls.Add(install);actions.Controls.Add(cancel);stack.Controls.Add(actions);Controls.Add(stack);
            AcceptButton=install;CancelButton=cancel;
            FormClosing+=(s,e)=>{if(running)e.Cancel=true;};
            install.Click+=async(s,e)=>{
                running=true;install.Enabled=cancel.Enabled=false;note.Text="正在验证安装包…";
                try{
                    if(Mutex.TryOpenExisting(@"Local\Laniakea.Tray.v36",out var existing)){
                        existing.Dispose();note.Text="请先从任务栏托盘退出正在运行的 3.6。";return;
                    }
                    note.Text="正在安装，Windows 会自动管理升级和卸载…";
                    var result=await Task.Run(()=>Install());
                    if(result==1602){note.Text="已取消安装。";return;}
                    if(result==3010){note.Text="请重启 Windows 后从开始菜单打开 Laniakea。";return;}
                    if(result!=0){note.Text="安装未完成（Windows Installer "+result+"）。请检查是否有更新版本或另一个安装正在运行。";return;}
                    if(File.Exists(Exe)&&FileVersionInfo.GetVersionInfo(Exe).FileVersion==Version.ToString()&&Matches(Exe,Payload.AppHash)){
                        Process.Start(new ProcessStartInfo(Exe){UseShellExecute=false,WorkingDirectory=Target});
                        running=false;Close();
                    }else note.Text="安装文件校验失败，未自动打开。请重新下载安装包。";
                }catch(InvalidOperationException ex){note.Text=ex.Message;}
                catch{note.Text="安装失败。请检查安装路径与可用空间，或改用便携版。";}
                finally{running=false;install.Enabled=cancel.Enabled=true;}
            };
        }
        static string Sum(Stream file){using(var hash=SHA256.Create())return BitConverter.ToString(hash.ComputeHash(file)).Replace("-","");}
        static bool Matches(string path,string expected){using(var file=File.OpenRead(path))return Sum(file)==expected;}
        static Stream Package()=>typeof(Setup).Assembly.GetManifestResourceStream("Laniakea.msi");
        static void CheckPayload(){
            using(var source=Package())if(source==null||source.Length<4096||Sum(source)!=Payload.MsiHash)throw new InvalidDataException();
        }
        static int Install(){
            CheckPayload();
            foreach(string part in new[]{Path.GetDirectoryName(Target),Target,Path.Combine(Target,"browser")}){
                if(Directory.Exists(part)&&(File.GetAttributes(part)&FileAttributes.ReparsePoint)!=0)
                    throw new InvalidOperationException("安装路径含重定向，请改用便携版。");
            }
            if(Directory.Exists(Target)&&Directory.GetFileSystemEntries(Target).Length!=0){
                var owner=Registry.GetValue(@"HKEY_CURRENT_USER\Software\Laniakea\Installer36","Dashboard",null) as string;
                if(!string.Equals(owner?.TrimEnd('\\'),Target,StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("目标文件夹已存在且不属于安装版。请先移走其中的文件。");
            }
            string dir=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"Laniakea-"+Guid.NewGuid().ToString("N"))).FullName;
            string file=Path.Combine(dir,"Laniakea.msi");
            try{
                using(var package=Package())using(var output=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None))package.CopyTo(output);
                using(var locked=File.Open(file,FileMode.Open,FileAccess.Read,FileShare.Read)){
                    if(Sum(locked)!=Payload.MsiHash)throw new InvalidDataException();
                    var info=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"msiexec.exe"),"/i \""+file+"\" /qb- /norestart"){
                        WorkingDirectory=Environment.SystemDirectory,UseShellExecute=false};
                    using(var child=Process.Start(info)){child.WaitForExit();return child.ExitCode;}
                }
            }finally{
                try{File.Delete(file);Directory.Delete(dir,false);}catch(IOException){}catch(UnauthorizedAccessException){}
            }
        }
    }
}
