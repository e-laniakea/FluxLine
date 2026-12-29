using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using static Laniakea.PanelTone;

namespace Laniakea {
    internal sealed class SetupInfo {
        internal bool Codex,Agy,Claude,Chrome,Moved,Profile;
        internal static SetupInfo Detect(){
            var info=new SetupInfo{
                Codex=CodexClient.Installed(),
                Claude=ClaudeClient.Installed(),
                Chrome=QuotaProfile.BrowserInstalled(),
                Profile=QuotaProfile.HasProfile
            };
            try{info.Agy=File.Exists(AgyUsage.QueryInfo().FileName);}catch{}
            try{info.Moved=new LoginStart().Moved;}catch{}
            return info;
        }
    }

    internal sealed partial class Panel {
        enum SetupPage { Off,Home,Cloud,StopSync,Reset }
        enum SetupTab { General,Resources }
        SetupPage setup;
        SetupTab setupTab;
        internal bool Configuring=>setup!=SetupPage.Off;
        internal Action<Sources> ApplySettings;
        internal Action<Sources,int> SaveChoice;
        internal Action ResetSettings,Accounts,MusicLogin,OpenAILogin;
        SetupInfo detected;
        Sources selected;
        bool welcome,working,webStopped;
        int refreshMinutes;
        TextBlock feedback;
        internal Action RefreshAfterSetup;

        internal void OpenSetup(SetupInfo info,bool first,bool stopped,int minutes=Preferences.DefaultMinutes){
            webStopped=stopped;refreshMinutes=minutes;
            detected=info;welcome=first;
            selected=first?Suggested(info):EnabledSources;
            setupTab=EnabledSources==Sources.None?SetupTab.Resources:SetupTab.General;
            footerNote="";
            SetupView(SetupPage.Home);
        }
        static Sources Suggested(SetupInfo info)=>
            (info.Codex?Sources.Codex:Sources.None)|(info.Agy?Sources.Agy:Sources.None)|
            (info.Claude?Sources.Claude:Sources.None)|(info.Profile?Sources.Google:Sources.None);
        internal void OpenResources(){
            setupTab=SetupTab.Resources;
            if(Configuring)SetupView(SetupPage.Home);
        }
        internal void EndSetup(bool showChat)=>EndSetup(showChat?"chatgpt":"google");
        internal void EndSetup(string tabId){
            setup=SetupPage.Off;
            header.Height=50;footer.Height=0;
            feedback=cloudLine=null;working=false;
            surfaceBody.IsEnabled=footer.IsEnabled=header.IsEnabled=true;
            header.Children.Clear();footer.Children.Clear();surfaceBody.Children.Clear();
            headerKey=layoutKey="";page=returnTo=0;activeTab=ResolveTab(tabId);body=surfaceBody;
            FitHeight();
        }
        internal void SetupMessage(string text,bool error=false){
            if(feedback==null)return;
            feedback.Text=text;feedback.ToolTip=text;feedback.Foreground=B(error?Danger:Good);
            if(footer.Height==0){footer.Height=26;FitSetup();}
        }
        internal void SetupWorking(bool enabled){
            working=enabled;
            surfaceBody.IsEnabled=footer.IsEnabled=header.IsEnabled=!working;
        }
        internal void SettingsSaved(Sources s,int minutes,Sources removed=Sources.None){
            refreshMinutes=minutes;selected=s;
            if(Configuring&&setup==SetupPage.Home)SetupView(SetupPage.Home);
            if(removed!=Sources.None){
                var names=new List<string>();
                if(removed.Any(Sources.Codex))names.Add("Codex");
                if(removed.Any(Sources.Claude))names.Add("Claude");
                if(removed.Any(Sources.Google))names.Add("Google 网页");
                if(removed.Any(Sources.Agy))names.Add("Antigravity");
                if(removed.Any(Sources.Grants))names.Add("API 赠金");
                SetupMessage("已关闭 "+string.Join("、",names)+"，并清除其读数");
            }else SetupMessage("已保存");
        }
        void SetupBack(){
            if(working)return;
            if(setup!=SetupPage.Home){SetupView(SetupPage.Home);return;}
            if(welcome){Hide();return;}
            ReturnToBoard();
        }
        internal void ReturnToBoard(){
            if(!Configuring||welcome||working)return;
            EndSetup(ResolveTab(activeTab));
            if(IsVisible)RefreshAfterSetup?.Invoke();
        }
        Border ChoiceButton(string caption,Action run,bool primary=false){
            var text=Txt(caption,primary?13:12.5,primary?Tick:Ink,true);
            text.HorizontalAlignment=HorizontalAlignment.Center;
            var b=Button(text,caption,run,primary?Accent:Card,new CornerRadius(8));
            if(!primary){b.BorderBrush=B(CardBorder);b.BorderThickness=new Thickness(1);}
            if(primary){
                b.MouseEnter+=(s,e)=>text.Foreground=B(Ink);
                b.MouseLeave+=(s,e)=>text.Foreground=B(b.IsKeyboardFocused?Ink:Tick);
                b.GotKeyboardFocus+=(s,e)=>text.Foreground=B(Ink);
                b.LostKeyboardFocus+=(s,e)=>text.Foreground=B(b.IsMouseOver?Ink:Tick);
            }
            return b;
        }
        void FitSetup(){
            setupHeight=0;
            if(Configuring){
                surfaceBody.Measure(new Size(Width-44,double.PositiveInfinity));
                setupHeight=Math.Min(680,Math.Max(220,Math.Ceiling(surfaceBody.DesiredSize.Height)+header.Height+footer.Height+24));
                Height=setupHeight;
                scroll.VerticalScrollBarVisibility=setupHeight>=680?ScrollBarVisibility.Auto:ScrollBarVisibility.Hidden;
            }
            if(IsVisible)Place(false);
        }
        double setupHeight;

        void SetupView(SetupPage target){
            setup=target;layoutKey=headerKey="";body=surfaceBody;cloudLine=null;
            header.Height=44;
            bool main=target==SetupPage.Home;
            bool hasActionButtons=(main&&welcome)||target==SetupPage.Cloud||target==SetupPage.StopSync||target==SetupPage.Reset;
            footer.Height=hasActionButtons?74:18;
            header.Children.Clear();footer.Children.Clear();body.Children.Clear();
            scroll.ScrollToTop();
            bool showBrand=main&&welcome;
            bool showTabs=main&&!welcome;
            var top=Put(header,Row(44,showBrand?26:34,-1,0));
            if(showBrand)Put(top,BrandMark(19));
            else Put(top,ActionIcon("back",main?"返回看板":"返回上一页",SetupBack));
            if(showTabs){
                var segPill=new Border{
                    Background=B(ControlBg),BorderBrush=B(CardBorder),BorderThickness=new Thickness(1),
                    CornerRadius=new CornerRadius(10),Padding=new Thickness(2),
                    HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center
                };
                var sp=new StackPanel{Orientation=Orientation.Horizontal};
                var genBtn=SegmentTab("常规",setupTab==SetupTab.General,()=>{
                    if(setupTab!=SetupTab.General){setupTab=SetupTab.General;SetupView(SetupPage.Home);}
                },"切换到常规设置");
                int onCount=CountEnabledSources();
                var resBtn=SegmentTab("资源 "+onCount+"/5",setupTab==SetupTab.Resources,()=>{
                    if(setupTab!=SetupTab.Resources){setupTab=SetupTab.Resources;SetupView(SetupPage.Home);}
                },"切换到资源管理");
                resBtn.Margin=M(2,0,0,0);
                sp.Children.Add(genBtn);sp.Children.Add(resBtn);
                segPill.Child=sp;
                Put(top,segPill,1);
            }else{
                string title=main?"欢迎使用 Laniakea":target==SetupPage.Cloud?"手机同步":
                    target==SetupPage.StopSync?"停止手机同步":"清空本地数据";
                Put(top,Txt(title,14.5,Ink,true),1).Margin=M(2,0,0,0);
            }
            Put(top,Txt("v"+LocalRelease.Current.ToString(3),11.5,Dim),2,true);

            string apply=welcome?"开始使用":"返回看板",back=welcome?"稍后配置":"取消";
            Action submit=()=>ApplySettings?.Invoke(selected),secondary=SetupBack;
            if(main){
                if(welcome){
                    Welcome();
                    if(selected==Sources.None){apply="登录 Google";submit=()=>Accounts?.Invoke();}
                    secondary=()=>ApplySettings?.Invoke(Sources.None);
                }else PreferencesView();
            }else if(target==SetupPage.Cloud){
                CloudView(out apply,out submit,out back,out secondary);
            }else if(target==SetupPage.StopSync){
                body.Children.Add(CardGroup(new StackPanel{Margin=M(16,14,16,14),Children={
                    Txt("暂停同步并清空云端快照？",14,Ink,true),
                    new TextBlock{Text="手机端将无法查看新额度。电脑保留本地读数与 GitHub 登录状态，恢复后可继续同步。",
                        Foreground=B(Sub),FontSize=12,TextWrapping=TextWrapping.Wrap,Margin=M(0,8,0,0),LineHeight=19},
                    new TextBlock{Text="清空 Gist 快照需要联网，手机本地缓存可能仍有保留。",
                        Foreground=B(Amber),FontSize=12,TextWrapping=TextWrapping.Wrap,Margin=M(0,6,0,0),LineHeight=19}
                }}));
                apply="确认停止并清空";back="取消";
                submit=()=>{if(CloudEnabled?.Invoke()==true)CloudSwitch?.Invoke();else SetupView(SetupPage.Home);};
            }else{
                body.Children.Add(CardGroup(new StackPanel{Margin=M(16,14,16,14),Children={
                    Txt("确定重置 Laniakea 3.6？",14,Ink,true),
                    new TextBlock{Text="将停止所有查询，清除本版的额度、账号标记、来源和偏好，移除开机启动项。此操作无法撤销。",
                        Foreground=B(Danger),FontSize=12,TextWrapping=TextWrapping.Wrap,Margin=M(0,8,0,0),LineHeight=19},
                    new TextBlock{Text="不会退出官方账号或删除专用浏览器的登录资料。",
                        Foreground=B(Sub),FontSize=12,TextWrapping=TextWrapping.Wrap,Margin=M(0,6,0,0),LineHeight=19}
                }}));
                submit=()=>ResetSettings?.Invoke();apply="确认清空 3.6 数据";back="取消";
            }

            feedback=Put(footer,Txt(main&&welcome?"只读查询 · 至少一项就绪即可开始":"",11.5,Dim));
            if(hasActionButtons){
                feedback.VerticalAlignment=VerticalAlignment.Top;feedback.Margin=M(2,4,2,0);
                var actions=Put(footer,Row(36,-1,8,100));
                actions.VerticalAlignment=VerticalAlignment.Bottom;actions.Margin=M(0,0,0,10);
                Put(actions,ChoiceButton(apply,submit,true));Put(actions,ChoiceButton(back,secondary),2);
            }else{
                feedback.VerticalAlignment=VerticalAlignment.Center;
                feedback.HorizontalAlignment=HorizontalAlignment.Center;
            }
            FitSetup();
        }

        void Welcome(){
            var sub=Txt("选择或登录需要查看的额度来源，之后可在设置中随时调整。",12.5,Sub);
            sub.TextWrapping=TextWrapping.Wrap;sub.TextTrimming=TextTrimming.None;sub.Margin=M(2,2,2,10);
            body.Children.Add(sub);
            UIElement CheckRow(string title,string detail,string status,PanelTone tone,string btnText,Action act){
                var row=Row(46,-1,0);row.Margin=M(14,0,12,0);
                var left=Put(row,new StackPanel{VerticalAlignment=VerticalAlignment.Center});
                left.Children.Add(Txt(title,13,Ink,true));
                left.Children.Add(Txt(detail,11,Sub));
                if(act!=null&&!string.IsNullOrEmpty(btnText)){
                    var btn=ChoiceButton(btnText,act);
                    btn.Height=28;btn.Padding=M(12,0,12,0);btn.VerticalAlignment=VerticalAlignment.Center;
                    Put(row,btn,1,true);
                }else Put(row,Txt(status,12,tone,true),1,true);
                return row;
            }
            body.Children.Add(CardGroup(
                CheckRow("Codex","本机客户端",detected.Codex?"✓ 已检测到":"未找到",detected.Codex?Good:Dim,null,null),
                CheckRow("Claude Code","本机 OAuth 凭证",detected.Claude?"✓ 已检测到":"未找到",detected.Claude?Good:Dim,null,null),
                CheckRow("Antigravity","本机客户端",detected.Agy?"✓ 已检测到":"未找到",detected.Agy?Good:Dim,null,null),
                CheckRow("Google 账号",detected.Profile?"已登录专用资料":"可选 · 自动静默刷新","✓ 已就绪",Good,
                    detected.Profile?null:"登录",detected.Profile?null:(Action)(()=>Accounts?.Invoke()))));
            if(detected.Codex&&selected!=Sources.Codex)InlineAction("只看 Codex",()=>ApplySettings?.Invoke(Sources.Codex));
        }

        int CountEnabledSources(){
            int n=0;
            if(EnabledSources.Any(Sources.Codex))n++;
            if(EnabledSources.Any(Sources.Claude))n++;
            if(EnabledSources.Any(Sources.Google))n++;
            if(EnabledSources.Any(Sources.Agy))n++;
            if(EnabledSources.Any(Sources.Grants))n++;
            return n;
        }

        void GroupHeader(string title,string hint,double top=6){
            var row=AutoRow(-1,0);row.Margin=M(2,top,2,5);
            Put(row,Txt(title,11.5,Sub,true));
            if(!string.IsNullOrEmpty(hint))Put(row,Txt(hint,10.5,Dim),1,true);
            body.Children.Add(row);
        }

        void PreferencesView(){
            if(setupTab==SetupTab.Resources){ResourcesView();return;}
            GeneralView();
        }

        void GeneralView(){
            bool idle=EnabledSources==Sources.None;

            GroupTitle("显示与提醒",2);
            var displayItems=new List<UIElement>();
            var styleRow=Row(36,0,-1);styleRow.Margin=M(14,0,10,0);
            Put(styleRow,Txt("界面风格",12.5,Ink,true));
            var stylePills=new Border{Background=B(ControlBg),CornerRadius=new CornerRadius(8),Padding=new Thickness(2),
                HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Center};
            var styleSeg=Row(24,0,0,0);
            var styles=new[]{new{Id="control",L="控制中心"},new{Id="ring",L="精密星环"},new{Id="bento",L="焦点看板"}};
            for(int i=0;i<styles.Length;i++){
                var st=styles[i];
                bool active=uiStyle==st.Id;
                var lbl=Txt(st.L,11.5,active?Ink:Sub,active);lbl.Margin=M(7,0,7,0);lbl.HorizontalAlignment=HorizontalAlignment.Center;
                var b=Button(lbl,"界面风格 "+st.L,()=>{
                    if(uiStyle!=st.Id){
                        SetStyle(st.Id,true);
                        SetupMessage("已切换为 "+st.L);
                    }
                },active?(PanelTone?)SegmentActive:null,new CornerRadius(6));
                b.Height=22;
                Put(styleSeg,b,i);
            }
            stylePills.Child=styleSeg;Put(styleRow,stylePills,1,true);
            displayItems.Add(styleRow);
            if(!idle){
                displayItems.Add(SettingToggleRow("strip","桌面悬浮条","置顶迷你剩余额度条",StripEnabled?.Invoke()==true,on=>{
                    ToggleStrip?.Invoke(on);
                    SetupView(SetupPage.Home);
                    SetupMessage(on?"已开启桌面悬浮条":"已隐藏桌面悬浮条");
                }));
                displayItems.Add(SettingToggleRow("bell","预警与重置通知","剩 20% / 10% 与重置提醒",AlertsEnabled?.Invoke()!=false,on=>{
                    ToggleAlerts?.Invoke(on);
                    SetupView(SetupPage.Home);
                    SetupMessage(on?"已开启额度提醒通知":"已关闭额度提醒通知");
                }));
            }
            body.Children.Add(CardGroup(displayItems.ToArray()));

            GroupTitle("刷新与系统",8);
            var sysItems=new List<UIElement>();
            var freqRow=Row(36,0,-1);freqRow.Margin=M(14,0,10,0);
            string customLabel=Array.IndexOf(new[]{30,60,180,360,720},refreshMinutes)<0?" ("+refreshMinutes+"m)":"";
            Put(freqRow,Txt("刷新间隔"+customLabel,12.5,Ink,true));
            var pills=new Border{Background=B(ControlBg),CornerRadius=new CornerRadius(8),Padding=new Thickness(2),
                HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Center};
            var seg=Row(24,0,0,0,0,0);
            var options=new[]{new{M=30,L="30m"},new{M=60,L="1h"},new{M=180,L="3h"},new{M=360,L="6h"},new{M=720,L="12h"}};
            for(int i=0;i<options.Length;i++){
                var opt=options[i];
                bool active=refreshMinutes==opt.M;
                var lbl=Txt(opt.L,11.5,active?Ink:Sub,active);lbl.Margin=M(6,0,6,0);lbl.HorizontalAlignment=HorizontalAlignment.Center;
                var b=Button(lbl,"刷新间隔 "+opt.M+" 分钟",()=>{
                    if(refreshMinutes!=opt.M)SaveChoice?.Invoke(EnabledSources,opt.M);
                },active?(PanelTone?)SegmentActive:null,new CornerRadius(6));
                b.Height=22;
                Put(seg,b,i);
            }
            pills.Child=seg;Put(freqRow,pills,1,true);
            sysItems.Add(freqRow);

            if(!idle){
                bool syncOn=CloudEnabled?.Invoke()==true,syncReady=CloudReady?.Invoke()==true;
                string syncUser=CloudUser?.Invoke()??"";
                string syncSub=!string.IsNullOrEmpty(syncUser)?"@"+syncUser+" · GitHub 私有 Gist":"GitHub 私有 Gist 零部署同步";
                string syncState=syncOn?"已开启":syncReady?"已暂停":"未登录";
                sysItems.Add(SettingSubNavRow("cloud","手机同步",syncSub,syncState,syncOn?Good:Sub,"手机同步",OpenCloud));
            }
            sysItems.Add(StartupSettingRow());
            if(detected.Moved)
                sysItems.Add(SettingNavRow("startup","修复开机启动项","更新启动路径","修复开机启动项",()=>{
                    try{Login.Enabled=true;SetupMessage("已修复开机启动项");}
                    catch{SetupMessage("修复失败，请检查启动项权限。",true);}
                }));
            body.Children.Add(CardGroup(sysItems.ToArray()));

            var resetTxt=Txt("重置本地数据",12,Danger,true);
            resetTxt.HorizontalAlignment=HorizontalAlignment.Center;
            var resetBtn=Button(resetTxt,"清空本地数据",()=>SetupView(SetupPage.Reset));
            resetBtn.Margin=M(0,8,0,2);resetBtn.Padding=M(12,4,12,4);
            body.Children.Add(resetBtn);
        }

        void ResourcesView(){
            bool paused=webStopped&&EnabledSources.Any(Sources.Chrome);
            if(paused){
                var warnRow=Row(34,-1,0);warnRow.Margin=M(14,0,10,0);
                Put(warnRow,Txt("网页自动刷新已暂停",12,Amber,true));
                var resumeBtn=ChoiceButton("恢复",()=>{webStopped=false;Refresh?.Invoke();SetupView(SetupPage.Home);});
                resumeBtn.Height=24;resumeBtn.Padding=M(10,0,10,0);
                Put(warnRow,resumeBtn,1,true);
                var warnCard=CardGroup(warnRow);warnCard.Margin=M(0,2,0,6);body.Children.Add(warnCard);
            }

            GroupHeader("本机自动读取","免登录 · 自动探测",2);
            body.Children.Add(CardGroup(
                SourceRow(Sources.Codex,"Codex 来源","Codex",detected.Codex?"本机客户端 · 已检测到":"本机客户端 · 未找到",detected.Codex),
                SourceRow(Sources.Claude,"Claude 来源","Claude Code",detected.Claude?"本机 OAuth · 已检测到":"本机 OAuth · 未找到凭证",detected.Claude),
                SourceRow(Sources.Agy,"Antigravity 来源","Antigravity",detected.Agy?"本机客户端 · 已检测到":"本机客户端 · 未找到",detected.Agy)));

            GroupHeader("网页与账单渠道","账号就地管理",8);
            var googleChips=EnabledSources.Any(Sources.Google)?new[]{
                InlineChip("user",detected.Profile?"Google 账号 · 换号":"Google 账号 · 登录","登录与换号",Accent,()=>Accounts?.Invoke()),
                InlineChip("gemini","Flow Music 登录","登录 Flow Music",Sub,()=>MusicLogin?.Invoke())
            }:null;
            var grantChips=EnabledSources.Any(Sources.Grants)?new[]{
                InlineChip("user","OpenAI 账单 · 登录 / 换号","登录 OpenAI",Accent,()=>OpenAILogin?.Invoke())
            }:null;
            body.Children.Add(CardGroup(
                SourceWithChips(Sources.Google,"Google 网页来源","Google 网页","Gemini、NotebookLM、Flow 等",googleChips),
                SourceWithChips(Sources.Grants,"API 赠金来源","OpenAI API 赠金","OpenAI Platform 组织余额",grantChips)));
        }

        UIElement SourceRow(Sources bit,string name,string title,string detail,bool ready){
            bool on=EnabledSources.Any(bit);
            var row=Row(40,-1,0);row.Margin=M(14,0,12,0);
            var left=Put(row,new StackPanel{VerticalAlignment=VerticalAlignment.Center});
            left.Children.Add(Txt(title,12.5,Ink,true));
            left.Children.Add(Txt(detail,10.5,ready?Sub:Dim));
            Put(row,TogglePill(on),1,true);
            return Button(row,name,()=>ToggleSource(bit),null,new CornerRadius(0));
        }
        UIElement SourceWithChips(Sources bit,string name,string title,string detail,UIElement[] chips){
            var box=new StackPanel();
            bool on=EnabledSources.Any(bit);
            var row=Row(40,-1,0);row.Margin=M(14,0,12,0);
            var left=Put(row,new StackPanel{VerticalAlignment=VerticalAlignment.Center});
            left.Children.Add(Txt(title,12.5,Ink,true));
            left.Children.Add(Txt(detail,10.5,Sub));
            Put(row,TogglePill(on),1,true);
            box.Children.Add(Button(row,name,()=>ToggleSource(bit),null,new CornerRadius(0)));
            if(chips!=null&&chips.Length>0){
                var bar=new WrapPanel{Margin=M(14,0,12,10)};
                foreach(var c in chips)bar.Children.Add(c);
                box.Children.Add(bar);
            }
            return box;
        }
        Border InlineChip(string icon,string caption,string autoName,PanelTone iconTone,Action run){
            var sp=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
            var g=(FrameworkElement)Glyph(icon,iconTone,12);
            g.Margin=M(0,0,5,0);
            sp.Children.Add(g);
            sp.Children.Add(Txt(caption,11.5,Ink,true));
            var chip=Button(sp,autoName,run,SubCard,new CornerRadius(8));
            chip.BorderBrush=B(CardBorder);chip.BorderThickness=new Thickness(1);
            chip.Padding=M(9,4,10,4);chip.Margin=M(0,2,7,2);
            return chip;
        }
        UIElement SettingSubNavRow(string icon,string title,string sub,string status,PanelTone statusTone,string name,Action invoke){
            var row=Row(42,22,-1,0,14);row.Margin=M(14,0,12,0);
            Put(row,Glyph(icon,Sub,14));
            var mid=Put(row,new StackPanel{VerticalAlignment=VerticalAlignment.Center},1);
            mid.Children.Add(Txt(title,12.5,Ink,true));
            mid.Children.Add(Txt(sub,10.5,Sub));
            Put(row,Txt(status,11.5,statusTone,true),2,true).Margin=M(6,0,5,0);
            Put(row,Glyph("next",Dim,11),3,true);
            return Button(row,name,invoke,null,new CornerRadius(0));
        }
        void ToggleSource(Sources bit){
            bool turningOn=!EnabledSources.Any(bit);
            if(turningOn){
                if(bit==Sources.Codex&&!detected.Codex){SetupMessage("未找到 Codex 客户端",true);return;}
                if(bit==Sources.Claude&&!detected.Claude){SetupMessage("未找到 Claude Code 登录凭证",true);return;}
                if(bit==Sources.Agy&&!detected.Agy){SetupMessage("未找到 Antigravity 客户端",true);return;}
                if((bit==Sources.Google||bit==Sources.Grants)&&!detected.Chrome){SetupMessage("请先安装正式版 Google Chrome",true);return;}
                if(bit==Sources.Google&&!detected.Profile){Accounts?.Invoke();return;}
                if(bit==Sources.Grants&&!detected.Profile){OpenAILogin?.Invoke();return;}
            }
            var nextSources=turningOn?(EnabledSources|bit):(EnabledSources&~bit);
            SaveChoice?.Invoke(nextSources,refreshMinutes);
        }
        UIElement SettingNavRow(string icon,string title,string detail,string name,Action invoke){
            var row=Row(32,22,-1,0,14);row.Margin=M(14,0,12,0);
            Put(row,Glyph(icon,Sub,14));
            Put(row,Txt(title,12.5,Ink,true),1);
            Put(row,Txt(detail,11,Sub),2,true).Margin=M(0,0,5,0);
            Put(row,Glyph("next",Dim,11),3,true);
            return Button(row,name,invoke,null,new CornerRadius(0));
        }
        UIElement SettingToggleRow(string icon,string title,string detail,bool on,Action<bool> toggle){
            var row=Row(42,22,-1,0);row.Margin=M(14,0,12,0);
            Put(row,Glyph(icon,Sub,14));
            var mid=Put(row,new StackPanel{VerticalAlignment=VerticalAlignment.Center},1);
            mid.Children.Add(Txt(title,12.5,Ink,true));
            mid.Children.Add(Txt(detail,10.5,Sub));
            Put(row,TogglePill(on),2,true);
            return Button(row,title,()=>toggle(!on),null,new CornerRadius(0));
        }
        UIElement StartupSettingRow(){
            bool enabled=false,valid=true;
            try{enabled=Login.Enabled;}catch{valid=false;}
            var row=Row(38,22,-1,0);row.Margin=M(14,0,12,0);
            Put(row,Glyph("startup",Sub,14));
            Put(row,Txt("开机静默启动",12.5,valid?Ink:Dim,true),1);
            var pillHolder=Put(row,new ContentControl{Content=TogglePill(enabled)},2,true);
            var check=new CheckBox{Content=row,Cursor=Cursors.Hand,IsEnabled=valid,IsChecked=enabled,
                HorizontalContentAlignment=HorizontalAlignment.Stretch,
                Template=new ControlTemplate(typeof(CheckBox)){VisualTree=new FrameworkElementFactory(typeof(ContentPresenter))},
                ToolTip=valid?"登录 Windows 后自动在托盘运行":"无法读取 Windows 启动项"};
            AutomationProperties.SetName(check,"开机启动");
            check.Click+=(s,e)=>{
                bool ok=true;string msg;
                try{
                    Login.Enabled=check.IsChecked==true;
                    enabled=Login.Enabled;
                    pillHolder.Content=TogglePill(enabled);
                    msg=enabled?"已开启静默启动":"已关闭开机启动";
                }catch{ok=false;msg="无法更改启动项";}
                SetupMessage(msg,!ok);
            };
            return check;
        }
    }
}
