using System;
using System.Drawing;
using Microsoft.Win32;
using Forms=System.Windows.Forms;

namespace Laniakea {
    internal struct DesktopTheme {
        const string Personalize=@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        internal bool AppDark,ShellDark,Contrast;
        internal int Pixels,Paper,Ink;
        internal static DesktopTheme Resolve(object app,object shell,bool contrast,bool fallbackDark,int pixels){
            bool? Dark(object v)=>Equals(v,0)?true:Equals(v,1)?false:(bool?)null;
            return new DesktopTheme{
                AppDark=Dark(app)??Dark(shell)??fallbackDark,
                ShellDark=Dark(shell)??Dark(app)??fallbackDark,
                Contrast=contrast,Pixels=pixels,Paper=SystemColors.Window.ToArgb(),Ink=SystemColors.WindowText.ToArgb()
            };
        }
        internal static DesktopTheme Read(){
            object app=null,shell=null;
            try{
                using(var key=Registry.CurrentUser.OpenSubKey(Personalize)){
                    app=key?.GetValue("AppsUseLightTheme");
                    shell=key?.GetValue("SystemUsesLightTheme");
                }
            }catch(System.Security.SecurityException){}catch(UnauthorizedAccessException){}catch(System.IO.IOException){}
            return Resolve(app,shell,Forms.SystemInformation.HighContrast,
                SystemColors.Window.GetBrightness()<.5f,Forms.SystemInformation.SmallIconSize.Width);
        }
    }
}
