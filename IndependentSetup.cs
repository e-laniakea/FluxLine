using System;
using System.Threading.Tasks;

namespace Laniakea {
    internal sealed partial class Tray {
        bool SigningIn;

        // Both shortcuts acknowledge the click without holding the extension
        // message open for the duration of the user's login.
        internal void OpenIndependent(){_=SignInAsync(false);}
        async Task SignInAsync(bool music){
            if(SigningIn||changing||quitting||music&&(!Independent||QuotaProfile.Pending))return;
            bool restore=window.IsVisible;
            bool closed=false;
            StopSharing();SigningIn=true;
            try{
                if(restore)window.Hide();
                Update();
                if(webCancel!=null)await StopJobs(Sources.Google);
                if(quitting)return;
                await services.Login(music,()=>quitting);
                if(quitting)return;
                closed=true;
                SigningIn=false;
                await SetIndependent(true,settings.IntervalMinutes);
                if(!quitting&&restore)Open();
            }catch(Exception){
                if(!quitting){
                    SigningIn=false;
                    LoginFailure(closed?"无法保存登录设置，请检查本机目录权限。":
                        "请确认已安装 Chrome，并关闭专用登录窗口后重试。");
                }
            }finally{
                SigningIn=false;
                if(!quitting)Update();
            }
        }
        void LoginFailure(string message){
            Open();
            if(window.Configuring)window.SetupMessage(message,true);
            else window.ShowNote(message);
        }
        async void UseBrowserAccount(){
            if(!Independent||!CanChangeSettings())return;
            try{
                await SetIndependent(false,settings.IntervalMinutes);
                if(!quitting)Open();
            }catch(Exception){
                if(!quitting)LoginFailure("未能切回日常浏览器，请检查本机目录权限。");
            }
        }
    }
}
