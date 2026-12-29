using System;
using System.Collections.Generic;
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
        internal Func<LoginTarget,Func<bool>,Task> Login=QuotaProfile.SignInAsync;
        internal Func<IQuotaSession> CreateSession=()=>new IndependentSession();
        internal Func<CancellationToken,Action<D>,string,Action<string>,Task<D>> Chat=CodexClient.ReadAsync;
        internal Func<CancellationToken,Task<D>> Cli=AgyUsage.ReadAsync;
        internal Func<CancellationToken,Task<D>> Claude=ClaudeClient.ReadAsync;
        internal Func<SetupInfo> Detect=SetupInfo.Detect;
        internal Action<QuotaAlert> Notify=null;
    }

    internal sealed partial class Tray:IDisposable {
        internal static Icon LoadIcon(int size) {
            using(var stream=typeof(Tray).Assembly.GetManifestResourceStream("icon.ico"))return new Icon(stream,size,size);
        }
        readonly TrayServices services;
        readonly EventWaitHandle activate;
        readonly UsageStore store;
        readonly Preferences settings;
        readonly Dispatcher dispatcher=Dispatcher.CurrentDispatcher;
        readonly Forms.NotifyIcon icon=new Forms.NotifyIcon();
        readonly TrayMenu menu=new TrayMenu();
        readonly Panel window=new Panel();
        readonly StripWindow strip=new StripWindow();
        readonly DispatcherTimer timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(400)};
        Sources Enabled=>settings.Enabled;
        Sources visible;
        Icon star;
        DesktopTheme currentTheme;
        int iconAlertLevel;
        long checkTheme,displayAfter;
        bool quitting,changing,saveFailed;
        string lastAlertTab="";

        internal Tray(string path,EventWaitHandle activate,TrayServices services=null){
            this.services=services??new TrayServices();
            this.activate=activate;store=new UsageStore(path,true);settings=new Preferences(path);
            window.Refresh=RefreshGoogle;window.ChatRefresh=RefreshChat;window.ClaudeRefresh=RefreshClaude;
            window.RefreshAll=RefreshAll;window.QueryWeb=OnDemand;
            window.QueryGrants=RefreshGrants;window.Exit=Quit;window.ShowSettings=()=>{if(CanChangeSettings())Setup();};
            window.Accounts=()=>OpenSignIn(LoginTarget.Google);
            window.MusicLogin=()=>OpenSignIn(LoginTarget.FlowMusic);
            window.OpenAILogin=()=>OpenSignIn(LoginTarget.OpenAI);
            window.ApplySettings=Apply;window.SaveChoice=SaveChoice;window.ResetSettings=Reset;
            window.RefreshAfterSetup=()=>Update(true);
            window.StripEnabled=()=>settings.StripVisible;
            window.ToggleStrip=SetStripVisible;
            window.AlertsEnabled=()=>settings.AlertsEnabled;
            window.ToggleAlerts=SetAlertsEnabled;
            window.ChangeStyle=SetUiStyle;
            window.Closing+=(s,e)=>{if(!quitting){e.Cancel=true;window.Hide();}};

            strip.OpenBoard=tab=>OpenDashboard(tab);
            strip.RefreshAll=()=>{if(!Busy&&!SigningIn)RefreshAll();};
            strip.HideRequested=()=>SetStripVisible(false);
            strip.PositionChanged=(x,y)=>{try{settings.SaveUi(x:x,y:y);}catch{}};
            strip.Closing+=(s,e)=>{if(!quitting){e.Cancel=true;strip.Hide();}};

            InstallCloud(path);
            menu.OpenItem.Click+=(s,e)=>OpenDashboard();
            menu.RefreshItem.Click+=(s,e)=>{if(!Busy&&!SigningIn)RefreshAll();};
            menu.StripItem.Click+=(s,e)=>SetStripVisible(!settings.StripVisible);
            menu.PairItem.Click+=(s,e)=>OpenPairing();
            menu.SettingsItem.Click+=(s,e)=>{if(CanChangeSettings()){Setup();Open();}};
            menu.ExitItem.Click+=(s,e)=>Quit();
            SyncTheme();icon.ContextMenuStrip=menu;
            icon.BalloonTipClicked+=(s,e)=>OpenDashboard(lastAlertTab);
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
            if(settings.Paused&&(stop=="login"||stop=="redirected"))notice=LoginRequired;
            if(QuotaProfile.Pending){
                notice=LoginRequired;
                if(!settings.Paused)PauseWeb();
            }
            window.EnabledSources=Enabled;
            window.SetStyle(settings.UiStyle);
            strip.SetStyle(settings.UiStyle);
            string savedTab=J.Str(store.Snapshot(),"activeTab");
            string initialTab=chatFirst?"chatgpt":
                savedTab!=""?savedTab:
                Enabled.MultiPlatform()?"overview":
                Enabled.UseChat(J.Bool(state,"showChat")||Enabled.Any(Sources.Codex)&&!state.ContainsKey("showChat"))?"chatgpt":
                Enabled.Any(Sources.Claude)?"claude":"google";
            window.SelectTab(initialTab);
            window.ChangedPlatform=()=>store.SelectTab(window.ActiveTabId);
            long start=Snapshot.Clock+(refresh||refreshChat?0:650);
            chatDue=cliDue=webDue=grantDue=claudeDue=start;
            Update();icon.Visible=true;timer.Start();
            if(settings.Configured&&settings.StripVisible&&Enabled!=Sources.None)ShowStrip();
            if(refresh&&settings.Configured&&settings.Paused&&Enabled.Any(Sources.Google)&&!QuotaProfile.Pending)
                StartWeb("common",true);
            if(open)Open();
        }
        void SetStripVisible(bool on){
            if(quitting)return;
            try{settings.SaveUi(strip:on);}catch{}
            if(on&&settings.Configured&&Enabled!=Sources.None)ShowStrip();
            else if(strip.IsVisible)strip.Hide();
            Update();
        }
        void SetAlertsEnabled(bool on){
            if(quitting)return;
            try{settings.SaveUi(alerts:on);}catch{}
        }
        void SetUiStyle(string style){
            if(quitting)return;
            try{settings.SaveUi(style:style);}catch{}
            strip.SetStyle(settings.UiStyle);
        }
        void ShowStrip(){
            if(quitting)return;
            SyncTheme();
            long now=Snapshot.Clock;
            var snap=new Snapshot(store.Dashboard(visible&Enabled,false),now,cliNotice!="",settings.WebInterval);
            strip.UpdateStrip(snap,Enabled,Busy);
            strip.EnsurePlaced(settings.StripLeft,settings.StripTop);
            if(!strip.IsVisible)strip.Show();
        }
        internal void Tick(){
            if(quitting)return;
            if(activate.WaitOne(0))OpenDashboard();
            CloudTick();
            long t=Snapshot.Clock;
            if(t>=checkTheme)SyncTheme();
            if(changing)return;
            if(saveFailed!=store.SaveFailed||((window.IsVisible&&!window.Configuring||strip.IsVisible)&&t>=displayAfter))Update();
            if(!settings.Configured||Enabled==Sources.None)return;
            var due=Enabled.Automatic(webCancel==null&&grantCancel==null&&CanReadPages,settings.Paused,t,chatDue,cliDue,webDue,grantDue,claudeDue);
            if(window.ActiveTabId=="claude"){
                if(due.Any(Sources.Claude))StartClaude();
                if(due.Any(Sources.Codex))StartChat();
                if(due.Any(Sources.Google))StartWeb("common",false);
                if(due.Any(Sources.Agy))StartCli();
                if(due.Any(Sources.Grants))StartGrants(false);
            }else if(window.IsChat){
                if(due.Any(Sources.Codex))StartChat();
                if(due.Any(Sources.Grants))StartGrants(false);
                if(due.Any(Sources.Claude))StartClaude();
                if(due.Any(Sources.Google))StartWeb("common",false);
                if(due.Any(Sources.Agy))StartCli();
            }else{
                if(due.Any(Sources.Claude))StartClaude();
                if(due.Any(Sources.Google))StartWeb("common",false);
                if(due.Any(Sources.Agy))StartCli();
                if(due.Any(Sources.Grants))StartGrants(false);
                if(due.Any(Sources.Codex))StartChat();
            }
        }
        void SyncTheme(int? alertOverride=null){
            checkTheme=Snapshot.Clock+4000;
            var theme=DesktopTheme.Read();
            int nextAlert=alertOverride??iconAlertLevel;
            if(star!=null&&currentTheme.Equals(theme)&&nextAlert==iconAlertLevel)return;
            window.SetTheme(theme.AppDark,theme.Contrast);
            strip.SetTheme(theme.AppDark,theme.Contrast);
            if(!menu.Visible)menu.SetTheme(theme.ShellDark,theme.Contrast);
            var previous=star;star=ThemeIcon.Create(theme.Pixels,theme.ShellDark,theme.Contrast,nextAlert);
            icon.Icon=star;previous?.Dispose();currentTheme=theme;iconAlertLevel=nextAlert;
        }
        void OpenDashboard(string targetTab=null){
            if(settings.Configured){
                window.ReturnToBoard();
                if(!string.IsNullOrEmpty(targetTab))window.SelectTab(targetTab);
            }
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
            if(!settings.Configured&&!window.Configuring)Setup();
            Update(true);window.Reveal();
        }
        void Setup(){
            if(changing||quitting||SigningIn)return;
            window.OpenSetup(services.Detect(),!settings.Configured,settings.Paused,settings.IntervalMinutes);
        }
        bool CanChangeSettings(){
            if(changing||quitting)return false;
            if(!SigningIn)return true;
            window.SetupMessage("请先完成浏览器登录，再更改设置。",true);
            return false;
        }
        internal async Task SaveSources(Sources selected,bool paused,int? intervalMinutes=null,bool deploy=false,bool keepSetup=false){
            changing=true;
            try{
                var previous=Enabled;
                int oldMinutes=settings.IntervalMinutes;
                bool wasPaused=settings.Paused;
                var removed=previous&~selected;
                await StopJobs(removed|(paused?Sources.Chrome:Sources.None));
                if(quitting)return;
                settings.Save(selected,paused,intervalMinutes);
                if(removed!=Sources.None)ClearCloud(false);
                visible&=selected&~removed;
                store.Forget(removed);
                if(!selected.Any(Sources.Google))lastWebAt=0;
                if(!selected.Any(Sources.Google)||paused||!previous.Any(Sources.Google)||wasPaused)webFailures=0;
                if(!selected.Any(Sources.Google)||paused||!previous.Any(Sources.Google)||wasPaused){
                    window.DetailNotice="";
                    notice=details="";
                    if(webCancel==null)progress="";
                }
                if(!selected.Any(Sources.Agy))cliNotice="";
                if(!selected.Any(Sources.Grants)){grantNotice="";lastGrantAt=0;}
                if(!selected.Any(Sources.Codex))chatNotice="";
                if(!selected.Any(Sources.Claude))claudeNotice="";
                window.EnabledSources=selected;
                long now=Snapshot.Clock;
                if(!previous.Any(Sources.Codex))chatDue=now;
                if(!previous.Any(Sources.Agy))cliDue=now;
                if(!previous.Any(Sources.Claude))claudeDue=now;
                if(oldMinutes!=settings.IntervalMinutes){
                    chatDue=Math.Min(chatDue,now+settings.WebInterval);
                    cliDue=Math.Min(cliDue,now+settings.WebInterval);
                    claudeDue=Math.Min(claudeDue,now+settings.WebInterval);
                }
                if(paused||!selected.Any(Sources.Grants))grantDue=long.MaxValue;
                else if(!previous.Any(Sources.Grants)||wasPaused||deploy)grantDue=now;
                else if(oldMinutes!=settings.IntervalMinutes&&!BillingBusy)
                    grantDue=Math.Max(now,lastGrantAt+settings.WebInterval);
                if(paused||!selected.Any(Sources.Google))webDue=long.MaxValue;
                else if(!previous.Any(Sources.Google)||wasPaused||deploy)webDue=now;
                else if(oldMinutes!=settings.IntervalMinutes&&webCancel==null)
                    webDue=Math.Max(now,lastWebAt+settings.WebInterval);
                if(selected==Sources.None&&strip.IsVisible)strip.Hide();
                if(!keepSetup){
                    string targetTab;
                    if(selected.MultiPlatform())
                        targetTab=!previous.MultiPlatform()||(window.IsChat&&!selected.Any(Sources.Codex)&&previous.Any(Sources.Codex))?"overview":window.ActiveTabId;
                    else if(selected.Any(Sources.Claude))targetTab="claude";
                    else{
                        bool preferChat=selected.Any(Sources.Codex)?window.IsChat||!previous.Any(Sources.Codex):
                            window.IsChat&&!previous.Any(Sources.Codex)&&previous.Any(Sources.Grants);
                        targetTab=selected.UseChat(preferChat)?"chatgpt":"google";
                    }
                    window.EndSetup(targetTab);
                    store.SelectTab(window.ActiveTabId);
                }
            }finally{changing=false;Update();}
        }
        async void SaveChoice(Sources selected,int minutes){
            if(!CanChangeSettings())return;
            var removed=Enabled&~selected;
            window.SetupWorking(true);
            try{
                await SaveSources(selected,settings.Paused&&selected.Any(Sources.Chrome),minutes,keepSetup:true);
                window.SetupWorking(false);
                window.SettingsSaved(Enabled,settings.IntervalMinutes,removed);
            }catch(Exception){window.SetupMessage("无法保存偏好，请检查本地目录的写入权限。",true);}
            finally{window.SetupWorking(false);Update();}
        }
        async void Apply(Sources selected){
            if(!CanChangeSettings())return;
            window.SetupWorking(true);
            try{
                await SaveSources(selected,settings.Paused&&selected.Any(Sources.Chrome));
            }catch(Exception){window.SetupMessage("无法保存偏好，请检查本地目录的写入权限。",true);}
            finally{window.SetupWorking(false);Update();}
        }
        async void Reset(){
            if(!CanChangeSettings())return;
            ClearCloud(true);changing=true;window.SetupWorking(true);
            bool failed=false;
            try{
                await StopJobs(Sources.All);
                if(quitting)return;
                if(strip.IsVisible)strip.Hide();
                try{settings.Reset();}catch{failed=true;}
                visible=Sources.None;lastWebAt=0;lastGrantAt=0;
                try{window.Login.Enabled=false;}catch{failed=true;}
                store.Clear();await store.FlushAsync();
                failed|=store.SaveFailed;
                window.EnabledSources=Sources.None;
                window.SetStyle(settings.UiStyle);
                strip.SetStyle(settings.UiStyle);
                notice=progress=chatNotice=grantNotice=details=cliNotice=claudeNotice="";
                window.OpenSetup(services.Detect(),true,false);
                window.SetupMessage(failed?"部分清理失败，请按说明核对本机文件。":"本版已重置，未更改账号登录。",failed);
            }catch{window.SetupMessage("清理失败，请按说明手动清理。",true);}
            finally{changing=false;window.SetupWorking(false);Update();}
        }
        static string BuildTrayTooltip(Snapshot snap,Sources enabled,bool busy){
            var parts=new List<string>();
            if(snap!=null){
                if(enabled.Any(Sources.Claude)){
                    double v=snap.ClaudeRemaining(enabled,out _);
                    if(v>=0)parts.Add("CL "+Snapshot.Num(Math.Round(v,0))+"%");
                }
                if(enabled.Any(Sources.Codex)){
                    double v=snap.ChatRemaining(enabled,out _);
                    if(v>=0)parts.Add("CO "+Snapshot.Num(Math.Round(v,0))+"%");
                }
                if(enabled.Any(Sources.GoogleTab)){
                    double v=snap.GoogleRemaining(enabled,out _);
                    if(v>=0)parts.Add("GE "+Snapshot.Num(Math.Round(v,0))+"%");
                }
            }
            string text;
            if(parts.Count>0)text=(busy?"Laniakea · 刷新中 · ":"Laniakea · ")+string.Join(" · ",parts);
            else text="Laniakea 3.6 · "+(busy?"正在刷新":"单击查看剩余额度");
            // .NET Framework NotifyIcon.Text strictly rejects strings >= 64 chars.
            return text.Length>63?text.Substring(0,63):text;
        }
        void CheckAlerts(Snapshot snap){
            if(!settings.Configured||changing||quitting||Enabled==Sources.None||snap==null)return;
            var state=store.AlertsState();
            if(QuotaAlerts.Evaluate(snap,Enabled,state,out var fired))store.SetAlertsState(state);
            if(!settings.AlertsEnabled||fired.Count==0)return;
            // Deliver the highest-priority alert (critical > warning > reset) so bursts stay clean.
            QuotaAlert pick=fired[0];
            foreach(var a in fired)if(a.Critical&&!pick.Critical)pick=a;
            lastAlertTab=pick.TargetTab??"";
            if(services.Notify!=null){
                foreach(var a in fired)services.Notify(a);
            }else if(icon.Visible){
                try{
                    icon.ShowBalloonTip(6000,pick.Title,pick.Body,
                        pick.Critical?Forms.ToolTipIcon.Warning:Forms.ToolTipIcon.Info);
                }catch{}
            }
        }
        void Update(bool opening=false){
            if(quitting)return;
            saveFailed=store.SaveFailed;
            long now=Snapshot.Clock;
            var data=new Snapshot(store.Dashboard(visible&Enabled,false),now,cliNotice!="",settings.WebInterval);
            icon.Text=BuildTrayTooltip(data,Enabled,Busy);
            double minPct=data.PrimaryMinimum(Enabled);
            int nextAlert=minPct>=0&&minPct<10?2:minPct>=0&&minPct<25?1:0;
            if(nextAlert!=iconAlertLevel)SyncTheme(nextAlert);
            CheckAlerts(data);

            menu.RefreshItem.Text=Busy?"正在刷新…":"立即刷新";
            menu.RefreshItem.Enabled=Enabled!=Sources.None&&!Busy&&!changing&&!SigningIn;
            menu.StripItem.Text=settings.StripVisible?"✓ 桌面悬浮条":"桌面悬浮条";
            menu.StripItem.Enabled=settings.Configured&&Enabled!=Sources.None&&!changing&&!SigningIn;
            menu.PairItem.Enabled=menu.SettingsItem.Enabled=!changing&&!SigningIn;
            menu.PairItem.Available=settings.Configured&&Enabled!=Sources.None;

            window.Running=GoogleBusy;
            if(strip.IsVisible)strip.UpdateStrip(data,Enabled,Busy);
            if(!opening&&!window.IsVisible)return;
            if(window.Configuring)return;
            string warning=!Enabled.Any(Sources.Google)?"":settings.Paused&&notice==""?"自动刷新已暂停":notice;
            window.WebPaused=settings.Paused;
            window.WebDetails=details;
            window.CliNotice=cliNotice;
            window.ChatBusy=chatCancel!=null;
            window.GrantBusy=BillingBusy;
            window.GrantHint=grantNotice!=""?grantNotice:settings.Paused?"自动刷新已暂停":"";
            window.GrantDue=grantDue==long.MaxValue?0:grantDue;
            window.ChatDue=chatDue==long.MaxValue?0:chatDue;
            window.ChatNotice=chatNotice;
            window.ChatHint=window.ChatBusy?"正在查询 Codex，点击停止":"立即刷新 ChatGPT 额度"+
                (window.ChatDue>0?"\n下次刷新  "+Snapshot.Local(chatDue,"MM/dd HH:mm"):"");
            window.ClaudeBusy=claudeCancel!=null;
            window.ClaudeDue=claudeDue==long.MaxValue?0:claudeDue;
            window.ClaudeNotice=claudeNotice;
            window.UpdateView(data,GoogleBusy,progress,warning,NextWebAt);
            if(saveFailed)window.ShowNote("无法保存缓存，读数仅在本次有效");
            displayAfter=now+30000;
        }
        async void Quit(){
            if(quitting)return;
            quitting=true;timer.Stop();icon.Visible=false;window.Hide();strip.Hide();
            var disconnect=CloudOffline();
            await Task.WhenAny(StopJobs(Sources.All),Task.Delay(7000));
            await Task.WhenAny(store.FlushAsync(),Task.Delay(2500));
            await Task.WhenAny(disconnect,Task.Delay(2000));
            App.Current.Shutdown();
        }
        public void Dispose(){
            cloudStop.Cancel();timer.Stop();webCancel?.Cancel();grantCancel?.Cancel();cliCancel?.Cancel();chatCancel?.Cancel();claudeCancel?.Cancel();
            browserLock.Dispose();strip.Close();icon.Visible=false;icon.Dispose();menu.Dispose();star?.Dispose();
        }
    }
}
