using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using D=System.Collections.Generic.Dictionary<string,object>;

namespace Laniakea {
    internal sealed partial class Tray {
        GitHubSyncConfig cloud;
        string cloudFolder,cloudHint="尚未登录 GitHub 同步",cloudEtag="",cloudDeviceCodeText="",cloudDeviceUri="";
        bool cloudPaused,cloudClearing,cloudSending,cloudConnecting,wasBusy,refill;
        long cloudNext,cloudLast,cloudRemote,cloudChanged,cloudLastHeartbeat;
        Sources cloudFresh;
        int cloudVersion;
        readonly CancellationTokenSource cloudStop=new CancellationTokenSource();
        CancellationTokenSource deviceCancel;
        SemaphoreSlim deviceCheckNow;
        internal Func<GitHubSyncConfig,bool,D,string,CancellationToken,Task<GitHubSyncReply>> SendCloud=GitHubTransport.Sync;
        string PauseFile=>Path.Combine(cloudFolder,"cloud.paused");
        string ClearFile=>Path.Combine(cloudFolder,"cloud.clear");

        void InstallCloud(string folder){
            cloudFolder=folder;
            try{
                cloud=GitHubSyncConfig.Load(folder);
                cloudPaused=File.Exists(PauseFile);
                cloudClearing=File.Exists(ClearFile);
                if(cloud!=null)cloudHint=cloudPaused?"同步已暂停":"正在连接 GitHub";
            }catch{cloudHint="登录凭据不可用，请重新登录 GitHub";}
            window.CloudLink=()=>cloud==null||cloudPaused?"":cloud.Link;
            window.CloudUser=()=>cloud==null?"":cloud.User;
            window.CloudReady=()=>cloud!=null;
            window.CloudEnabled=()=>cloud!=null&&!cloudPaused;
            window.CloudStatus=()=>cloudHint;
            window.CloudBusy=()=>cloudConnecting;
            window.CloudDeviceCode=()=>cloudDeviceCodeText;
            window.CloudDeviceUri=()=>cloudDeviceUri;
            window.CloudSwitch=ToggleCloud;
            window.CloudLoginToken=LoginGitHubToken;
            window.CloudLoginDevice=StartGitHubDeviceLogin;
            window.CloudCheckDevice=TriggerGitHubDeviceCheck;
            window.CloudCancelDevice=CancelGitHubDeviceLogin;
            window.CloudSignOut=SignOutGitHub;
        }
        void CloudNote(string text){
            cloudHint=text;
            window.CloudNote(text);
        }
        void TriggerGitHubDeviceCheck(){
            if(!cloudConnecting||deviceCheckNow==null)return;
            CloudNote("正在立即向 GitHub 确认授权结果…");
            try{if(deviceCheckNow.CurrentCount==0)deviceCheckNow.Release();}catch{}
        }
        void CancelGitHubDeviceLogin(){
            deviceCancel?.Cancel();deviceCancel?.Dispose();deviceCancel=null;
            deviceCheckNow?.Dispose();deviceCheckNow=null;
            cloudConnecting=false;cloudDeviceCodeText=cloudDeviceUri="";
            CloudNote("已取消登录");
            window.OpenCloud();
        }
        async void StartGitHubDeviceLogin(){
            if(cloudConnecting||quitting)return;
            string clientId=GitHubTransport.ActiveClientId;
            if(string.IsNullOrEmpty(clientId)){
                window.SetupMessage("尚未内置 OAuth Client ID，请使用下方口令快捷登录。",true);
                return;
            }
            cloudConnecting=true;cloudDeviceCodeText=cloudDeviceUri="";
            deviceCancel?.Cancel();deviceCancel?.Dispose();
            deviceCheckNow?.Dispose();
            deviceCancel=CancellationTokenSource.CreateLinkedTokenSource(cloudStop.Token);
            deviceCheckNow=new SemaphoreSlim(0,1);
            var ct=deviceCancel.Token;
            var checkNow=deviceCheckNow;
            CloudNote("正在向 GitHub 请求授权码…");
            window.OpenCloud();
            try{
                var code=await GitHubTransport.RequestDeviceCode(clientId,ct);
                cloudDeviceCodeText=code.UserCode;cloudDeviceUri=code.VerificationUri;
                try{System.Windows.Clipboard.SetText(code.UserCode);}catch{}
                try{System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(code.VerificationUri){UseShellExecute=true});}catch{}
                CloudNote("已复制授权码 "+code.UserCode+"，请在浏览器确认授权…");
                window.OpenCloud();
                string token=await GitHubTransport.PollDeviceToken(clientId,code,ct,checkNow);
                CloudNote("授权已通过，正在初始化云端同步空间…");
                var cfg=await GitHubTransport.Connect(token,ct);
                ActivateGitHubConfig(cfg,true);
            }catch(OperationCanceledException){
                CloudNote(ct.IsCancellationRequested?"已取消登录":"连接 GitHub 超时，请检查网络后重试");
                if(!ct.IsCancellationRequested)window.SetupMessage(cloudHint,true);
            }catch(Exception ex){
                CloudNote(GitHubTransport.DescribeError(ex));
                window.SetupMessage(cloudHint,true);
            }finally{
                cloudConnecting=false;cloudDeviceCodeText=cloudDeviceUri="";
                deviceCancel?.Dispose();deviceCancel=null;
                deviceCheckNow?.Dispose();deviceCheckNow=null;
                window.OpenCloud();
            }
        }
        async void LoginGitHubToken(string raw){
            if(cloudConnecting||quitting)return;
            string token=(raw??"").Trim(),preferredGist=null;
            if(GitHubSyncConfig.ParseQuickLink(token,out var gid,out var tok)){token=tok;preferredGist=gid;}
            if(!GitHubSyncConfig.ValidToken(token)){
                window.SetupMessage("请粘贴有效的 GitHub Token（勾选 gist 权限）",true);
                return;
            }
            cloudConnecting=true;
            CloudNote("正在验证 GitHub 账号并初始化同步空间…");
            window.OpenCloud();
            try{
                var cfg=await GitHubTransport.Connect(token,cloudStop.Token,preferredGist);
                ActivateGitHubConfig(cfg,false);
            }catch(Exception ex){
                CloudNote(GitHubTransport.DescribeError(ex));
                window.SetupMessage(cloudHint,true);
            }finally{
                cloudConnecting=false;
                window.OpenCloud();
            }
        }
        void ActivateGitHubConfig(GitHubSyncConfig cfg,bool revealQr){
            cfg.Save(cloudFolder);
            try{if(File.Exists(PauseFile))File.Delete(PauseFile);}catch{}
            try{if(File.Exists(ClearFile))File.Delete(ClearFile);}catch{}
            cloud=cfg;cloudPaused=false;cloudClearing=false;cloudEtag="";cloudVersion++;
            cloudFresh=Enabled;cloudChanged=Snapshot.Clock;cloudNext=0;cloudLastHeartbeat=0;
            CloudNote("已登录 @"+cfg.User+" · 正在同步首批数据");
            window.SetupMessage("已登录 @"+cfg.User+"，手机扫码或登录同一账号即可同步");
            if(revealQr){
                window.OpenCloud();
                if(!window.IsVisible)window.Reveal();
            }
            CloudTick();
        }
        async void SignOutGitHub(){
            if(cloud==null||quitting)return;
            var old=cloud;
            cloud=null;cloudPaused=false;cloudClearing=false;cloudEtag="";cloudVersion++;cloudRemote=0;cloudFresh=Sources.None;
            try{GitHubSyncConfig.Delete(cloudFolder);}catch{}
            try{if(File.Exists(PauseFile))File.Delete(PauseFile);}catch{}
            try{if(File.Exists(ClearFile))File.Delete(ClearFile);}catch{}
            CloudNote("已退出 GitHub 账号");
            window.OpenCloud();
            window.SetupMessage("已退出 GitHub 同步");
            try{using(var cts=new CancellationTokenSource(5000))await SendCloud(old,true,new D(),"",cts.Token);}catch{}
        }
        void ToggleCloud(){
            if(cloud==null||changing||quitting||SigningIn)return;
            try{
                if(!cloudPaused){
                    ClearCloud(true);
                }else{
                    if(File.Exists(PauseFile))File.Delete(PauseFile);
                    cloudPaused=false;cloudNext=0;cloudLastHeartbeat=0;
                    CloudNote("正在恢复 GitHub 同步");
                    refill=true;
                }
                window.OpenCloud();
            }catch{window.SetupMessage("无法保存同步设置。",true);}
        }
        void ClearCloud(bool pause){
            if(cloud==null)return;
            pause=pause||cloudPaused;
            cloudVersion++;cloudRemote=0;cloudFresh=Sources.None;cloudLast=0;
            cloudNext=0;cloudClearing=true;refill=false;
            if(pause)cloudPaused=true;
            CloudNote("正在清除云端快照");
            try{
                if(pause)File.WriteAllText(PauseFile,"1");
                File.WriteAllText(ClearFile,"1");
            }catch{CloudNote("清理标记未保存，请保持联网");}
        }
        void CloudFinished(Sources source,bool ok){
            if(cloud==null||cloudPaused||quitting)return;
            if(ok)cloudFresh|=source;
            cloudChanged=Snapshot.Clock;
        }
        void StartRemoteQueries(Sources requested=Sources.All){
            if(changing||quitting||SigningIn||!settings.Configured)return;
            var selected=Enabled&requested;
            if(selected.Any(Sources.Claude)&&claudeCancel==null)StartClaude();
            if(selected.Any(Sources.Codex)&&chatCancel==null){retriedStats=false;StartChat();}
            if(selected.Any(Sources.Agy)&&cliCancel==null)StartCli();
            if(!settings.Paused){
                if(selected.Any(Sources.Grants)&&!BillingBusy&&CanReadPages)StartGrants(false);
                if(selected.Any(Sources.Google)&&webCancel==null&&CanReadPages)StartWeb("common",false);
            }
        }
        internal void CloudTick(){
            if(cloud==null||cloudSending||quitting||changing||SigningIn)return;
            long now=Snapshot.Clock;
            if(!cloudClearing&&(cloudPaused||!settings.Configured||Enabled==Sources.None))return;
            if(refill&&!cloudClearing&&!cloudPaused){
                refill=false;
                StartRemoteQueries(Enabled&~cloudFresh);
            }
            if(Busy!=wasBusy){
                wasBusy=Busy;
                if(Busy)cloudNext=0;
                else {cloudChanged=now;cloudNext=Math.Min(cloudNext,now+1750);}
            }
            if(now<cloudNext)return;
            cloudSending=true;
            _=CloudStep(now);
        }
        async Task CloudStep(long now){
            int version=cloudVersion;
            var cfg=cloud;
            bool clear=cloudClearing;
            bool busy=Busy||now-cloudChanged<1500;
            long finish=busy||clear?0:cloudRemote;
            var fresh=busy||clear?Sources.None:cloudFresh&Enabled;
            if(!busy&&!clear)cloudFresh=Sources.None;
            long changed=cloudChanged;
            // Poll every 30s with ETag (0 quota cost on 304); write heartbeat only every 5 min when idle.
            cloudNext=now+30000;
            try{
                var msg=new D();
                if(!clear){
                    msg["busy"]=busy;
                    if(fresh!=Sources.None){
                        var snapshot=new Snapshot(store.Dashboard(visible&Enabled,false),now,cliNotice!="",settings.WebInterval);
                        msg["html"]=SharePage.Render(snapshot,Enabled);
                        cloudLastHeartbeat=now;
                    }else if(now-cloudLastHeartbeat>=300000){
                        msg["heartbeat"]=true;
                        cloudLastHeartbeat=now;
                    }
                    if(finish>0){
                        msg["done"]=finish;
                        msg["result"]=fresh==Sources.None?"failed":fresh==Enabled?"ok":"partial";
                        cloudLastHeartbeat=now;
                    }
                }
                var reply=await SendCloud(cfg,clear,msg,cloudEtag,cloudStop.Token);
                if(quitting||version!=cloudVersion)return;
                if(!string.IsNullOrEmpty(reply.ETag))cloudEtag=reply.ETag;
                if(clear){
                    try{if(File.Exists(ClearFile))File.Delete(ClearFile);}catch{}
                    cloudClearing=false;refill=!cloudPaused;
                    CloudNote(cloudPaused?"同步已停止 · 云端已清空":"等待本次查询完成");
                    cloudNext=0;return;
                }
                if(finish!=0)cloudRemote=0;
                if(!reply.NotModified){
                    if(reply.UpdatedAt>0)cloudLast=reply.UpdatedAt;
                    if(reply.Requested>reply.Done&&cloudRemote==0&&reply.Requested>0){
                        cloudRemote=reply.Requested;
                        cloudFresh=Sources.None;cloudChanged=Snapshot.Clock;
                        StartRemoteQueries();
                        cloudNext=0;
                    }else if(cloudRemote!=0&&reply.Done>=cloudRemote)cloudRemote=0;
                }
                if(!busy&&changed==cloudChanged)cloudChanged=0;
                CloudNote(cloudRemote>0?"已收到手机刷新请求 · 正在查询":
                    cloudLast>0?"@"+cfg.User+" · 最近同步 "+Snapshot.Local(cloudLast,"MM/dd HH:mm"):
                    "@"+cfg.User+" · 已连接，等待首轮读数");
            }catch(GitHubAuthException ex){
                if(version==cloudVersion){
                    cloudNext=Snapshot.Clock+120000;
                    CloudNote(ex.Message+" · 请重新登录");
                }
            }catch(GitHubGistMissingException){
                if(version==cloudVersion){
                    cloudNext=Snapshot.Clock+60000;
                    CloudNote("同步 Gist 已被删除 · 请重新登录恢复");
                }
            }catch{
                if(!quitting&&version==cloudVersion){
                    cloudFresh|=fresh;
                    cloudNext=Snapshot.Clock+30000;
                    CloudNote(clear?"待联网清除 · 30 秒后重试":"GitHub 暂不可达 · 30 秒后重试");
                }
            }finally{cloudSending=false;}
        }
        internal async Task CloudOffline(){
            deviceCancel?.Cancel();
            cloudStop.Cancel();
            if(cloud==null||cloudPaused&&!cloudClearing)return;
            try{
                using(var exit=new CancellationTokenSource(2500))
                    await SendCloud(cloud,cloudClearing,cloudClearing?new D():new D{["busy"]=false,["offline"]=true},"",exit.Token);
            }catch{/* Offline heartbeat expires naturally on mobile. */}
        }
    }
}
