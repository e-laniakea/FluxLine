using System;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using App=System.Windows.Application;
using Forms=System.Windows.Forms;
using D=System.Collections.Generic.Dictionary<string,object>;

namespace Laniakea {
    // Dependencies are replaceable for the isolated window tests. Production
    // never accepts a caller-provided executable, browser route or command.
    internal sealed class TrayServices {
        internal Func<IQuotaLink> CreateLink=()=>new BrowserLink();
        internal Func<bool,Func<bool>,Task> Login=QuotaProfile.SignInAsync;
        internal Func<IQuotaSession> CreateIndependent=()=>new IndependentSession();
        internal Func<CancellationToken,Action<D>,string,Action<string>,Task<D>> Chat=CodexClient.ReadAsync;
        internal Func<CancellationToken,Task<D>> Cli=AgyUsage.ReadAsync;
        internal Func<SetupInfo> Detect=SetupInfo.Detect;
        internal Action<bool> Register=ChromeSetup.Register;
        internal Action RestoreFiles=ChromeSetup.PrepareFiles;
    }

    internal sealed partial class Tray:IDisposable {
        internal static Icon LoadIcon(int size) {
            using(var stream=typeof(Tray).Assembly.GetManifestResourceStream("icon.ico"))return new Icon(stream,size,size);
        }
        readonly TrayServices services;
        IQuotaLink browser;
        readonly EventWaitHandle activate;
        readonly UsageStore store;
        readonly Preferences settings;
        readonly Dispatcher dispatcher=Dispatcher.CurrentDispatcher;
        readonly Forms.NotifyIcon icon=new Forms.NotifyIcon();
        readonly TrayMenu menu=new TrayMenu();
        readonly Panel window=new Panel();
        readonly DispatcherTimer timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(400)};
        Sources Enabled=>settings.Enabled;
        Sources visible;
        Icon star;
        DesktopTheme currentTheme;
        long checkTheme,displayAfter;
        bool quitting,changing,connected,hasGrants,saveFailed;
        bool Connected=>browser?.Connected==true;

        internal Tray(string path,EventWaitHandle activate,TrayServices services=null){
            this.services=services??new TrayServices();
            this.activate=activate;store=new UsageStore(path,true);settings=new Preferences(path);
            window.Refresh=RefreshGoogle;window.ChatRefresh=RefreshChat;window.QueryWeb=OnDemand;
            window.QueryGrants=RefreshGrants;window.Exit=Quit;window.ShowSettings=()=>{if(CanChangeSettings())Setup();};
            window.Accounts=OpenIndependent;
            window.MusicLogin=()=>{_=SignInAsync(true);};
            window.UseBrowser=UseBrowserAccount;
            window.UsingDedicated=()=>Independent;
            window.ApplySettings=Apply;window.SaveChoice=SaveChoice;window.ResetSettings=Reset;
            window.RefreshAfterSetup=()=>Update(true);
            window.Connect=Register;window.Probe=ConnectionHint;
            window.Closing+=(s,e)=>{if(!quitting){e.Cancel=true;window.Hide();}};
            InstallCloud(path);InstallShare();
            menu.OpenItem.Click+=(s,e)=>OpenDashboard();
            menu.RefreshItem.Click+=(s,e)=>{if(!Busy&&!SigningIn)RefreshAll();};
            menu.PairItem.Click+=(s,e)=>OpenPairing();
            menu.SettingsItem.Click+=(s,e)=>{if(CanChangeSettings()){Setup();Open();}};
            menu.ExitItem.Click+=(s,e)=>Quit();
            SyncTheme();icon.ContextMenuStrip=menu;
            icon.MouseClick+=(s,e)=>{
                if(e.Button!=Forms.MouseButtons.Left)return;
                if(window.IsVisible)window.Hide();
                else if(Snapshot.Clock-window.HiddenAt>240)OpenDashboard();
            };
            timer.Tick+=(s,e)=>Tick();
        }
        internal void Start(bool open=true,bool refresh=false,bool chatFirst=false,bool refreshChat=false){
            var state=store.Dashboard(Enabled&Sources.Google);
            lastWebAt=(long)J.Num(state,"lastRun");
            string stop=J.Str(J.Obj(state,"webReport"),"stop");
            if(Independent&&settings.Paused&&(stop=="login"||stop=="redirected"))notice=LoginRequired;
            if(Independent&&QuotaProfile.Pending){
                notice=LoginRequired;
                if(!settings.Paused)PauseWeb();
            }
            window.EnabledSources=Enabled;
            window.Repository=ReleaseChannel.Publisher!=""?ReleaseChannel.Publisher:settings.Repository;
            window.Switch(Enabled.UseChat(chatFirst||J.Bool(state,"showChat")||Enabled.Any(Sources.Codex)&&!state.ContainsKey("showChat")));
            window.ChangedPlatform=()=>store.SelectChat(window.IsChat);
            if(open||settings.Configured)PreparePlugin();
            long start=Snapshot.Clock+(refresh||refreshChat?0:650);
            chatDue=cliDue=webDue=grantDue=start;
            Update();icon.Visible=true;timer.Start();
            // An explicit --refresh behaves like pressing refresh on the board.
            // Ordinary startup must preserve a deliberate pause.
            if(refresh&&settings.Configured&&settings.Paused&&Enabled.Any(Sources.Google)&&!QuotaProfile.Pending)
                StartWeb("common",true);
            if(open)Open();
        }
        internal void Tick(){
            if(quitting)return;
            if(activate.WaitOne(0))OpenDashboard();
            CloudTick();
            long t=Snapshot.Clock;
            if(t>=checkTheme)SyncTheme();
            if(changing)return;
            MaintainPlugin(t);
            if(connected!=Connected||windowSignal!=(browser?.WindowSignal??0)||hasGrants!=(browser?.HasGrants==true)||saveFailed!=store.SaveFailed||
                (window.IsVisible&&!window.Configuring&&t>=displayAfter))Update();
            if(!settings.Configured||Enabled==Sources.None)return;
            if(!Independent&&!SigningIn&&!CanReadPages&&Enabled.Any(Sources.Google)&&!settings.Paused&&t>=webDue&&!waitingForWindow){
                waitingForWindow=true;Update();
            }
            var due=Enabled.Automatic(webCancel==null&&CanReadPages,settings.Paused,t,chatDue,cliDue,webDue,
                !BillingBusy&&GrantReady,grantDue);
            if(due.Any(Sources.Grants))StartGrants(false);
            if(window.IsChat&&due.Any(Sources.Codex))StartChat();
            if(due.Any(Sources.Google))StartWeb("common",false);
            if(due.Any(Sources.Agy))StartCli();
            if(!window.IsChat&&due.Any(Sources.Codex))StartChat();
        }
        void SyncTheme(){
            checkTheme=Snapshot.Clock+4000;
            var theme=DesktopTheme.Read();
            if(star!=null&&currentTheme.Equals(theme))return;
            window.SetTheme(theme.AppDark,theme.Contrast);
            if(!menu.Visible)menu.SetTheme(theme.ShellDark,theme.Contrast);
            var previous=star;star=ThemeIcon.Create(theme.Pixels,theme.ShellDark,theme.Contrast);
            icon.Icon=star;previous?.Dispose();currentTheme=theme;
        }
        void OpenDashboard(){
            if(settings.Configured)window.ReturnToBoard();
            Open();
        }
        internal void OpenPairing(){
            if(!CanChangeSettings())return;
            Setup();
            if(settings.Configured&&Enabled!=Sources.None)window.OpenCloud();
            Open();
        }
        void Open(){
            if(quitting)return;
            SyncTheme();
            if(browser==null&&!settings.PluginOff)PreparePlugin();
            if(!settings.Configured&&!window.Configuring)Setup();
            Update(true);window.Reveal();
        }
        void Setup(){
            if(changing||quitting||SigningIn)return;
            window.OpenSetup(services.Detect(),!settings.Configured,Connected,settings.Paused,settings.IntervalMinutes);
        }
        bool CanChangeSettings(){
            if(changing||quitting)return false;
            if(!SigningIn)return true;
            window.SetupMessage("请先完成独立登录，再更改设置。",true);
            return false;
        }
        async void SaveChoice(Sources selected,int minutes){
            if(!CanChangeSettings())return;
            var removed=Enabled&~selected;
            window.SetupWorking(true);
            try{
                await SaveSources(selected,settings.Paused&&selected.Any(Sources.Chrome),settings.Repository,minutes,keepSetup:true);
                window.SetupWorking(false);
                window.SettingsSaved(Enabled,settings.IntervalMinutes,removed);
            }catch(Exception){window.SetupMessage("无法保存偏好，请检查本地目录的写入权限。",true);}
            finally{window.SetupWorking(false);Update();}
        }
        async void Apply(Sources selected,string repo){
            if(!CanChangeSettings())return;
            if(ReleaseChannel.Clean(repo)!=repo.Trim()){window.SetupMessage("仓库格式应为 账号/仓库名，或留空。",true);return;}
            window.SetupWorking(true);
            try{
                await SaveSources(selected,settings.Paused&&selected.Any(Sources.Chrome),repo);
            }catch(Exception){window.SetupMessage("无法保存偏好，请检查本地目录的写入权限。",true);}
            finally{window.SetupWorking(false);Update();}
        }
        async void Reset(){
            if(!CanChangeSettings())return;
            StopSharing();ClearCloud(true);changing=true;window.SetupWorking(true);
            bool failed=false;
            try{
                await StopJobs(Sources.All);
                if(quitting)return;
                try{settings.Reset();}catch{failed=true;}
                visible=Sources.None;StopPlugin();
                lastWebAt=0;
                try{services.Register(false);}catch{failed=true;}
                try{window.Login.Enabled=false;}catch{failed=true;}
                store.Clear();await store.FlushAsync();
                failed|=store.SaveFailed;
                window.EnabledSources=Sources.None;window.Repository=ReleaseChannel.Publisher;
                notice=progress=chatNotice=grantNotice=details=cliNotice="";
                window.OpenSetup(services.Detect(),true,false,false);
                window.SetupMessage(failed?"部分清理失败，请按说明核对本机文件。":"本版已重置，未更改账号登录。",failed);
            }catch{window.SetupMessage("清理失败，请按说明手动清理。",true);}
            finally{changing=false;window.SetupWorking(false);Update();}
        }
        // Update can run between timer ticks. Observe every link transition here
        // so an unrelated repaint cannot swallow the reconnect and miss a refresh.
        void ObserveBrowser(){
            bool ready=Connected;
            long signal=browser?.WindowSignal??0;
            if(signal!=windowSignal){
                windowSignal=signal;
                if(!Independent&&CanReadPages&&waitingForWindow&&!settings.Paused&&webCancel==null)webDue=Snapshot.Clock;
            }
            if(connected==ready)return;
            connected=ready;
            visible&=~Sources.Grants;
            grantNotice="";
            if(ready&&Enabled.Any(Sources.Grants))grantDue=Snapshot.Clock;
            if(Independent)return;
            if(!ready){
                notice=details="";
                return;
            }
            // A different browser profile may have taken over the native host.
            // Revalidate before making any current values visible again.
            visible&=~Sources.Google;
            if(Enabled.Any(Sources.Google)&&!settings.Paused&&webCancel==null)
                webDue=waitingForWindow?Snapshot.Clock:Snapshot.Clock+600;
        }
        void Update(bool opening=false){
            if(quitting)return;
            ObserveBrowser();hasGrants=browser?.HasGrants==true;saveFailed=store.SaveFailed;
            icon.Text="Laniakea 3.6 · "+(Busy?"正在刷新":"单击查看剩余额度");
            menu.RefreshItem.Text=Busy?"正在刷新…":"立即刷新";
            menu.RefreshItem.Enabled=Enabled!=Sources.None&&!Busy&&!changing&&!SigningIn;
            menu.PairItem.Enabled=menu.SettingsItem.Enabled=!changing&&!SigningIn;
            menu.PairItem.Available=settings.Configured&&Enabled!=Sources.None;
            menu.SettingsItem.Text=server==null?"设置":"设置 · 共享中";
            if(!opening&&!window.IsVisible)return;
            if(window.Configuring){window.SetConnected(connected);return;}
            long now=Snapshot.Clock;
            var data=new Snapshot(store.Dashboard(visible&Enabled,!connected&&!Independent),now,cliNotice!="",settings.WebInterval);
            string warning=!Enabled.Any(Sources.Google)?"":settings.Paused&&notice==""?"自动刷新已暂停":notice;
            if(waitingForWindow&&!CanReadPages&&!settings.Paused&&Enabled.Any(Sources.Google))warning=PendingReason;
            if(!connected&&!Independent&&warning==""&&data.Last>0)warning="上次读数 · "+Snapshot.Local(data.Last,"MM/dd HH:mm");
            window.BrowserReady=connected;
            window.WebPaused=settings.Paused;
            window.WebDetails=details;
            window.CliNotice=cliNotice;
            window.ChatBusy=chatCancel!=null;
            window.GrantBusy=BillingBusy;
            window.GrantHint=grantNotice!=""?grantNotice:settings.Paused?"自动刷新已暂停":
                !GrantReady?"浏览器打开后自动刷新":"";
            window.GrantDue=grantDue;
            window.ChatDue=chatDue==long.MaxValue?0:chatDue;
            window.ChatNotice=chatNotice;
            window.ChatHint=window.ChatBusy?"正在查询 Codex，点击停止":"立即刷新 ChatGPT 额度"+
                (window.ChatDue>0?"\n下次查询  "+Snapshot.Local(chatDue,"MM/dd HH:mm"):"");
            window.UpdateView(data,GoogleBusy,progress,warning,NextWebAt);
            if(saveFailed)window.ShowNote("无法保存缓存，读数仅在本次有效");
            displayAfter=now+30000;
        }
        async void Quit(){
            if(quitting)return;
            quitting=true;StopSharing();timer.Stop();icon.Visible=false;window.Hide();
            var disconnect=CloudOffline();
            await Task.WhenAny(StopJobs(Sources.All),Task.Delay(7000));
            await Task.WhenAny(store.FlushAsync(),Task.Delay(2500));
            await Task.WhenAny(disconnect,Task.Delay(2000));
            App.Current.Shutdown();
        }
        public void Dispose(){
            cloudStop.Cancel();StopSharing();timer.Stop();webCancel?.Cancel();grantCancel?.Cancel();cliCancel?.Cancel();chatCancel?.Cancel();
            browser?.Dispose();icon.Visible=false;icon.Dispose();menu.Dispose();star?.Dispose();
        }
    }
}
