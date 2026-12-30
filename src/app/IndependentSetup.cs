using System;
using System.Threading.Tasks;

namespace FluxLine {
    internal sealed partial class Tray {
        bool SigningIn;

        internal void OpenSignIn(LoginTarget target){_=SignInAsync(target);}
        async Task SignInAsync(LoginTarget target){
            if(SigningIn||changing||quitting||(target==LoginTarget.FlowMusic&&QuotaProfile.Pending))return;
            bool restore=window.IsVisible;
            bool closed=false;
            SigningIn=true;
            try{
                if(restore)window.Hide();
                Update();
                if(webCancel!=null||grantCancel!=null)await StopJobs(Sources.Chrome);
                if(quitting)return;
                await services.Login(target,()=>quitting);
                if(quitting)return;
                closed=true;
                SigningIn=false;
                var add=target==LoginTarget.OpenAI?Sources.Grants:Sources.Google;
                await SaveSources(Enabled|add,false,settings.IntervalMinutes,deploy:true);
                if(!quitting){
                    Tick();
                    if(restore)Open();
                }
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
    }
}
