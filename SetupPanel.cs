using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using static Laniakea.PanelTone;

namespace Laniakea {
    internal sealed class SetupInfo {
        internal bool Codex,Agy,Chrome,Extension,Moved;
        internal string Registration="";
        // Presence only. Do not run a CLI or read any login data in the wizard.
        internal static SetupInfo Detect(){
            var info=new SetupInfo {Codex=CodexClient.Installed(),Chrome=ChromeSetup.BrowserInstalled(),
                Extension=ChromeSetup.ExtensionAvailable(ChromeSetup.ExtensionFolder),Registration=ChromeSetup.Status()};
            try{info.Agy=File.Exists(AgyUsage.QueryInfo().FileName);}catch{}
            try{info.Moved=new LoginStart().Moved;}catch{}
            return info;
        }
    }
    internal sealed partial class Panel {
        enum SetupPage { Off,Home,Advanced,Browser,Updates,Reset,Share,Cloud,StopSync }
        SetupPage setup;
        internal bool Configuring=>setup!=SetupPage.Off;
        internal bool WaitingForChrome=>setup==SetupPage.Browser;
        internal Action<Sources,string> ApplySettings;
        internal Action<Sources,int> SaveChoice;
        internal Action ResetSettings,Accounts,MusicLogin,UseBrowser;
        internal Func<bool> UsingDedicated;
        internal Action<bool> Connect;
        internal Func<string> Probe;
        SetupInfo detected;
        Sources selected;
        bool welcome,linked,working,webStopped;
        int refreshMinutes;
        string channel="";
        TextBlock feedback,intervalText;
        DispatcherTimer intervalTimer;
        void StopIntervalTimer(){intervalTimer?.Stop();}
        void FlushIntervalTimer(){
            if(intervalTimer!=null&&intervalTimer.IsEnabled){
                intervalTimer.Stop();
                SaveChoice?.Invoke(EnabledSources,refreshMinutes);
            }
        }
        internal void OpenSetup(SetupInfo info,bool first,bool connected,bool stopped,int minutes=Preferences.DefaultMinutes){
            webStopped=stopped;refreshMinutes=minutes;
            detected=info;welcome=first;linked=connected;
            selected=first?Suggested(info,connected):EnabledSources;
            channel=Repository;available=null;footerNote="";
            SetupView(SetupPage.Home);
        }
        static Sources Suggested(SetupInfo info,bool linked){
            return (info.Codex?Sources.Codex:Sources.None)|(linked?Sources.Google:Sources.None);
        }
        internal void EndSetup(bool showChat){
            StopIntervalTimer();
            setup=SetupPage.Off;
            header.Height=82;footer.Height=28;
            feedback=cloudLine=intervalText=null;working=false;
            surfaceBody.IsEnabled=footer.IsEnabled=header.IsEnabled=true;
            scroll.VerticalScrollBarVisibility=Height<DesiredHeight?ScrollBarVisibility.Auto:ScrollBarVisibility.Hidden;
            header.Children.Clear();footer.Children.Clear();surfaceBody.Children.Clear();
            headerKey=layoutKey="";page=returnTo=0;chat=showChat;body=surfaceBody;
            FitSetup();
        }
        internal void SetupMessage(string text,bool error=false){
            if(feedback==null)return;
            feedback.Text=text;feedback.ToolTip=text;feedback.Foreground=B(error?Warning:Mint);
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
                if(removed.Any(Sources.Google))names.Add("Google 网页");
                if(removed.Any(Sources.Agy))names.Add("Antigravity");
                if(removed.Any(Sources.Grants))names.Add("API 赠金");
                SetupMessage("已关闭 "+string.Join("、",names)+"，并清除其读数");
            }else SetupMessage("已保存");
        }
        internal void SetConnected(bool connected){
            if(linked==connected)return;
            linked=connected;
            if(setup==SetupPage.Home&&welcome&&!working){
                selected=Suggested(detected,connected);
                SetupView(SetupPage.Home);
            }
            if(setup==SetupPage.Home&&!welcome&&!working)SetupView(SetupPage.Home);
            if(WaitingForChrome){
                SetupView(SetupPage.Browser);
                SetupMessage(linked?"已识别扩展，可点击扩展图标选择来源":"请在扩展管理页核对扩展版本",!linked);
            }
        }
        internal void BrowserInstructions(string message){
            SetupView(SetupPage.Browser);
            SetupMessage(message);
        }
        void SetupBack(){
            if(working)return;
            FlushIntervalTimer();
            if(setup!=SetupPage.Home){
                if(!welcome&&(setup==SetupPage.Share||setup==SetupPage.Browser||setup==SetupPage.Reset||
                    setup==SetupPage.StopSync||setup==SetupPage.Updates))OpenAdvanced();
                else SetupView(SetupPage.Home);
                return;
            }
            if(welcome){Hide();return;}
            ReturnToBoard();
        }
        internal void ReturnToBoard(){
            if(!Configuring||welcome||working)return;
            FlushIntervalTimer();
            EndSetup(EnabledSources.UseChat(chat));
            if(IsVisible)RefreshAfterSetup?.Invoke();
        }
        internal Action RefreshAfterSetup;
        Border ChoiceButton(string caption,Action run,bool primary=false){
            var text=Txt(caption,primary?13:12.5,primary?Tick:Ink,true);
            text.HorizontalAlignment=HorizontalAlignment.Center;
            var b=Button(text,caption,run,primary?CheckFill:Tile);
            if(primary){
                // Keep contrast on hover and keyboard focus as the surface changes.
                b.MouseEnter+=(s,e)=>text.Foreground=B(Ink);
                b.MouseLeave+=(s,e)=>text.Foreground=B(b.IsKeyboardFocused?Ink:Tick);
                b.GotKeyboardFocus+=(s,e)=>text.Foreground=B(Ink);
                b.LostKeyboardFocus+=(s,e)=>text.Foreground=B(b.IsMouseOver?Ink:Tick);
            }
            return b;
        }
        void SectionTitle(string title){
            var t=Txt(title,12,Sub,true);
            t.Margin=M(1,10,1,4);
            body.Children.Add(t);
        }
        void DangerAction(string title,Action run){
            var row=Row(35,-1,20);row.Margin=M(12,0,8,0);
            Put(row,Txt(title,12.5,Warning,true));Put(row,Glyph("next",Warning,13),1,true);
            var b=Button(row,title,run,Tile);b.Margin=M(0,4,0,2);body.Children.Add(b);
        }
        void SetupView(SetupPage target){
            FlushIntervalTimer();
            setup=target;layoutKey=headerKey="";body=surfaceBody;cloudLine=intervalText=null;
            header.Height=49;
            bool main=target==SetupPage.Home;
            bool compactFooter=(main&&!welcome)||target==SetupPage.Advanced;
            footer.Height=compactFooter?36:83;
            header.Children.Clear();footer.Children.Clear();body.Children.Clear();
            scroll.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;scroll.ScrollToTop();
            bool showGemini=main&&welcome;
            var top=Put(header,Row(41,showGemini?24:33,-1,0,31));
            top.VerticalAlignment=VerticalAlignment.Top;
            if(showGemini)Put(top,Glyph("gemini",Lilac,18));
            else Put(top,ActionIcon("back",main?"返回看板":"返回上一页",SetupBack));
            string title=main?(welcome?"欢迎使用 Laniakea":"设置"):WaitingForChrome?"安装 Chrome 扩展":
                target==SetupPage.Cloud?"手机配对":target==SetupPage.Share?"局域网共享":target==SetupPage.Reset?"清空本地数据":
                target==SetupPage.Advanced?"高级设置":target==SetupPage.StopSync?"停止手机同步":"更新来源";
            Put(top,Txt(title,15,Ink,true),1);
            Put(top,Txt("v"+LocalRelease.Current.ToString(3),11.5,Sub),2).Margin=M(0,0,6);
            Put(top,ActionIcon("close","收起到托盘",Hide),3);
            var edge=Put(header,Rule(0,6));edge.VerticalAlignment=VerticalAlignment.Bottom;
            string apply=welcome?"开始使用":"返回看板";
            string back=welcome?"稍后配置":"收起";
            Action submit=()=>ApplySettings?.Invoke(selected,channel);
            Action secondary=SetupBack;
            if(main){
                if(welcome){
                    Welcome();
                    if(selected==Sources.None){apply="登录 Google";submit=()=>Accounts?.Invoke();}
                    secondary=()=>ApplySettings?.Invoke(Sources.None,channel);
                }else{
                    PreferencesView();
                }
            }else if(target==SetupPage.Cloud){
                CloudView(out apply,out submit,out back,out secondary);
            }else if(target==SetupPage.Advanced){
                AdvancedView();
            }else if(target==SetupPage.StopSync){
                ChatText("停止同步并清空云端快照？",Ink,14);
                ChatText("已配对的手机将无法查看新额度。电脑保留本地读数，恢复同步后原配对仍然有效。",Sub,6);
                ChatText("云端清空需要联网，手机已下载的内容可能仍有保留。",Warning,6);
                apply="确认停止并清空";back="取消";
                submit=()=>{if(CloudEnabled?.Invoke()==true)CloudSwitch?.Invoke();else OpenAdvanced();};
            }else if(target==SetupPage.Share){
                ShareContent(out apply,out submit);back="返回";
            }else if(WaitingForChrome){
                SetupBrowser();apply="完成";submit=SetupBack;back="返回";secondary=SetupBack;
            }else if(target==SetupPage.Updates){
                SetupAdvanced();apply="保存并返回";back="取消";
                secondary=()=>{channel=Repository;SetupBack();};
            }else{
                ChatText("确定重置 Laniakea 3.6？",Ink,20);
                ChatText("将停止所有查询，清除本版的额度、账号标记、来源和偏好，移除本版的开机启动项与本机连接。此操作无法撤销。",Warning);
                ChatText("不会退出官方账号、移除扩展或删除专用浏览器的登录资料。",Sub);
                submit=()=>ResetSettings?.Invoke();apply="确认清空 3.6 数据";back="取消";
            }
            var line=Put(footer,Rule());line.VerticalAlignment=VerticalAlignment.Top;
            feedback=Put(footer,Txt(main&&welcome?"只读查询 · 至少一项就绪即可开始":"",11.5,Dim));
            if(compactFooter){
                feedback.VerticalAlignment=VerticalAlignment.Center;
                feedback.Margin=M(0,2,0,0);
            }else{
                feedback.VerticalAlignment=VerticalAlignment.Top;feedback.Margin=M(0,8);
                var actions=Put(footer,Row(36,-1,8,103));
                actions.VerticalAlignment=VerticalAlignment.Bottom;actions.Margin=M(0,0,0,11);
                Put(actions,ChoiceButton(apply,submit,true));Put(actions,ChoiceButton(back,secondary),2);
            }
            FitSetup();
        }
        void ChecklistRow(string title,string detail,string statusText,PanelTone statusTone,string actionText,Action action){
            var row=Row(52,0,-1,0);row.Margin=M(12,0,10,0);
            var text=Put(row,new StackPanel{VerticalAlignment=VerticalAlignment.Center},1);
            text.Children.Add(Txt(title,13,Ink,true));
            text.Children.Add(Txt(detail,11.5,Sub));
            if(action!=null&&!string.IsNullOrEmpty(actionText)){
                var btn=ChoiceButton(actionText,action);
                btn.Height=28;btn.Padding=M(10,0,10,0);btn.VerticalAlignment=VerticalAlignment.Center;
                btn.BorderThickness=new Thickness(1);btn.BorderBrush=B(Divider);
                Put(row,btn,2,true);
            }else{
                Put(row,Txt(statusText,12,statusTone,true),2,true);
            }
            var card=new Border{Background=B(Tile),Child=row,CornerRadius=new CornerRadius(6),Margin=M(0,6,0,0)};
            body.Children.Add(card);
        }
        void Welcome(){
            ChatText("开始查看额度",Ink,16);
            ChatText("之后可在设置中随时调整来源和刷新间隔。",Sub,5);
            bool googleReady=linked||UsingDedicated?.Invoke()==true;
            ChecklistRow("Codex","本机客户端",detected.Codex?"✓ 已检测到":"未找到",detected.Codex?Mint:Dim,null,null);
            ChecklistRow("Google 账号",googleReady?"已就绪":"可选",googleReady?"✓ 已就绪":"",Mint,googleReady?null:"登录",googleReady?null:(Action)(()=>Accounts?.Invoke()));
            ChecklistRow("Chrome 扩展",linked?"已连接":"可选 · 用于 Google 网页和 API 赠金",linked?"✓ 已连接":"",Mint,linked?null:"安装",linked?null:(Action)(()=>BrowserInstructions(Probe?.Invoke()??"")));
            if(detected.Codex&&selected!=Sources.Codex)InlineAction("只看 Codex",()=>ApplySettings?.Invoke(Sources.Codex,channel));
        }
        void PreferenceItem(string icon,string title,string detail,Action invoke){
            var row=Row(52,32,-1,20);row.Margin=M(13,0,11,0);
            Put(row,Glyph(icon,Sky,18));
            var labels=Put(row,new StackPanel{VerticalAlignment=VerticalAlignment.Center},1);
            labels.Children.Add(Txt(title,13,Ink,true));
            labels.Children.Add(Txt(detail,11.5,Sub));
            Put(row,Glyph("next",Sub,14),2,true);
            var action=Button(row,title,invoke,Tile);action.Margin=M(0,0,0,6);body.Children.Add(action);
        }
        static string PeriodText(int minutes)=>minutes%60==0?(minutes==60?"每小时":"每 "+minutes/60+" 小时"):"每 "+minutes+" 分钟";
        void SourceToggleRow(Sources bit,string name,string title,string detail){
            bool on=EnabledSources.Any(bit);
            var row=Row(40,26,-1);row.Margin=M(11,0,11,0);
            var box=new Border{Width=15,Height=15,CornerRadius=new CornerRadius(3),
                Background=B(on?CheckFill:Tile),BorderBrush=B(on?CheckFill:CheckEdge),
                BorderThickness=new Thickness(1),HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Center};
            if(on)box.Child=Glyph("tick",Tick,12);
            Put(row,box);
            var labels=Put(row,new StackPanel{VerticalAlignment=VerticalAlignment.Center},1);
            labels.Children.Add(Txt(title,13,Ink,true));
            labels.Children.Add(Txt(detail,11,Sub));
            var btn=Button(row,name,()=>ToggleSource(bit),Tile);
            btn.Margin=M(0,0,0,4);
            body.Children.Add(btn);
        }
        void ToggleSource(Sources bit){
            bool turningOn=!EnabledSources.Any(bit);
            if(turningOn){
                if(bit==Sources.Codex&&!detected.Codex){SetupMessage("未找到 Codex 客户端",true);return;}
                if(bit==Sources.Agy&&!detected.Agy){SetupMessage("未找到 Antigravity 客户端",true);return;}
                if(bit==Sources.Google&&!linked&&UsingDedicated?.Invoke()!=true){Accounts?.Invoke();return;}
                if(bit==Sources.Grants&&!linked){SetupMessage("API 赠金需要先安装 Chrome 扩展",true);return;}
            }
            StopIntervalTimer();
            var nextSources=turningOn?(EnabledSources|bit):(EnabledSources&~bit);
            SaveChoice?.Invoke(nextSources,refreshMinutes);
        }
        void StepInterval(int delta){
            var presets=new[]{15,30,60,180,360,720,1440};
            var steps=presets.Contains(refreshMinutes)?presets:presets.Concat(new[]{refreshMinutes}).OrderBy(x=>x).ToArray();
            int idx=Array.IndexOf(steps,refreshMinutes);
            int nextIdx=Math.Max(0,Math.Min(steps.Length-1,idx+delta));
            if(steps[nextIdx]==refreshMinutes)return;
            refreshMinutes=steps[nextIdx];
            if(intervalText!=null)intervalText.Text=PeriodText(refreshMinutes);
            if(intervalTimer==null){
                intervalTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(700)};
                intervalTimer.Tick+=(s,e)=>{
                    intervalTimer.Stop();
                    SaveChoice?.Invoke(EnabledSources,refreshMinutes);
                };
            }
            intervalTimer.Stop();
            intervalTimer.Start();
        }
        void PreferencesView(){
            bool idle=EnabledSources==Sources.None;
            bool paused=webStopped&&EnabledSources.Any(Sources.Chrome);
            SectionTitle("数据来源");
            SourceToggleRow(Sources.Codex,"Codex 来源","Codex","本机客户端 · "+(detected.Codex?"已检测到":"未找到"));
            SourceToggleRow(Sources.Google,"Google 网页来源","Google 网页","Gemini、NotebookLM、Flow 等");
            SourceToggleRow(Sources.Agy,"Antigravity 来源","Antigravity","本机客户端 · "+(detected.Agy?"已检测到":"未找到"));
            SourceToggleRow(Sources.Grants,"API 赠金来源","API 赠金","OpenAI 组织余额 · 需要 Chrome 扩展");
            var row=Row(36,23,-1,30,0,30);row.Margin=M(1,4,1,0);
            Put(row,Glyph("clock",paused?Amber:idle?Sub:Mint,16));
            Put(row,Txt("自动刷新",13,Ink,true),1);
            Put(row,ActionIcon("back","缩短刷新间隔",()=>StepInterval(-1)),2);
            intervalText=Txt(PeriodText(refreshMinutes),12.5,paused?Amber:idle?Sub:Mint,true);
            intervalText.MinWidth=68;intervalText.TextAlignment=TextAlignment.Center;
            Put(row,intervalText,3);
            Put(row,ActionIcon("next","延长刷新间隔",()=>StepInterval(1)),4);
            body.Children.Add(row);
            if(paused){
                var warnRow=Row(32,-1,0);warnRow.Margin=M(1,2,1,0);
                Put(warnRow,Txt("网页自动刷新已暂停",12,Amber,true));
                var resumeBtn=ChoiceButton("恢复",()=>{webStopped=false;Refresh?.Invoke();SetupView(SetupPage.Home);});
                resumeBtn.Height=26;resumeBtn.Padding=M(10,0,10,0);
                Put(warnRow,resumeBtn,1,true);
                body.Children.Add(warnRow);
            }
            body.Children.Add(Rule(8,10));
            if(!idle)PreferenceItem("cloud","手机配对",CloudEnabled?.Invoke()==true?"已开启自动同步":CloudReady?.Invoke()==true?"同步已停止":"连接手机查看额度",OpenCloud);
            PreferenceItem("gemini","登录与换号","管理 Google 账号",()=>Accounts?.Invoke());
            var startupCard=new Border{Background=B(Tile),CornerRadius=new CornerRadius(6),Padding=M(13,3,11,3),Margin=M(0,0,0,6),
                Child=StartupCheck((msg,err)=>SetupMessage(msg,err))};
            body.Children.Add(startupCard);
            string updateDetail=checking?"正在检查…":available!=null?"发现新版 v"+available.Number.ToString(3)+"，点击查看":"v"+LocalRelease.Current.ToString(3);
            PreferenceItem("updates","检查更新",updateDetail,available!=null&&!checking?(Action)ShowRelease:CheckUpdates);
            PreferenceItem("settings","高级设置",!string.IsNullOrEmpty(SharedUrl?.Invoke())?"局域网正在共享":"共享、扩展与数据",OpenAdvanced);
        }
        internal void OpenAdvanced(){SetupView(SetupPage.Advanced);}
        void AdvancedView(){
            if(UsingDedicated?.Invoke()==true){
                SectionTitle("账号");
                if(!QuotaProfile.Pending)InlineAction("登录 Flow Music",()=>MusicLogin?.Invoke());
                InlineAction("改用日常浏览器的账号",()=>UseBrowser?.Invoke());
            }
            SectionTitle("共享与扩展");
            InlineAction("局域网共享",OpenSharing);
            InlineAction("Chrome 扩展安装说明",()=>BrowserInstructions(Probe?.Invoke()??""));
            InlineAction("更新来源",()=>SetupView(SetupPage.Updates));
            if(detected.Moved)InlineAction("修复开机启动项",()=>{
                try{Login.Enabled=true;SetupMessage("已修复开机启动项");}catch{SetupMessage("修复失败，请检查启动项权限。",true);}
            });
            SectionTitle("危险操作");
            if(!welcome)DangerAction("停用扩展支持",()=>Connect?.Invoke(false));
            if(CloudEnabled?.Invoke()==true)
                DangerAction("停止同步并清空云端快照",()=>SetupView(SetupPage.StopSync));
            DangerAction("清空本地数据",()=>SetupView(SetupPage.Reset));
        }
        void StepCard(int number,string text,UIElement controls){
            var grid=Row(0,30,-1);grid.Height=double.NaN;
            var badge=new Border{Width=22,Height=22,CornerRadius=new CornerRadius(11),Background=B(CheckFill),
                VerticalAlignment=VerticalAlignment.Top,Margin=M(0,1,0,0)};
            var num=Txt(number.ToString(),12,Tick,true);num.HorizontalAlignment=HorizontalAlignment.Center;
            badge.Child=num;
            Put(grid,badge);
            var right=new StackPanel();
            var label=Txt(text,12.5,Ink,true);label.TextWrapping=TextWrapping.Wrap;label.TextTrimming=TextTrimming.None;label.LineHeight=19;
            right.Children.Add(label);
            if(controls!=null){
                if(controls is FrameworkElement fe)fe.Margin=M(0,8,0,0);
                right.Children.Add(controls);
            }
            Put(grid,right,1);
            var card=new Border{Background=B(Tile),CornerRadius=new CornerRadius(6),Padding=M(12,10,12,10),Margin=M(0,8,0,0),Child=grid};
            body.Children.Add(card);
        }
        void SetupBrowser(){
            var copyAddr=ChoiceButton("复制地址",()=>{
                try{Clipboard.SetText("chrome://extensions/");SetupMessage("已复制，请粘贴到 Chrome 地址栏。");}
                catch{SetupMessage("复制失败，请手动输入地址。",true);}
            });
            copyAddr.Height=30;copyAddr.HorizontalAlignment=HorizontalAlignment.Left;copyAddr.Padding=M(12,0,12,0);
            copyAddr.BorderThickness=new Thickness(1);copyAddr.BorderBrush=B(Divider);
            StepCard(1,"打开 Chrome 扩展页，开启右上角的开发者模式",copyAddr);
            var dirRow=Row(30,-1,8,-1);
            var copyDir=ChoiceButton("复制目录",()=>{
                try{Clipboard.SetText(ChromeSetup.ExtensionFolder);SetupMessage("已复制，选择文件夹时粘贴路径即可。");}
                catch{SetupMessage("复制失败，可打开文件夹查看路径。",true);}
            },true);
            var openDir=ChoiceButton("打开目录",()=>{
                try{
                    string folder=ChromeSetup.ExtensionFolder;
                    if(!ChromeSetup.ExtensionAvailable(folder))throw new FileNotFoundException();
                    Process.Start(new ProcessStartInfo(folder){UseShellExecute=true});
                }catch{SetupMessage("扩展文件不可用，请重新打开新版看板。",true);}
            });
            openDir.BorderThickness=new Thickness(1);openDir.BorderBrush=B(Divider);
            Put(dirRow,copyDir);Put(dirRow,openDir,2);
            StepCard(2,"点「加载已解压的扩展程序」，粘贴扩展目录",dirRow);
            StepCard(3,"点 Chrome 工具栏的 Laniakea 图标，开启自动刷新",
                Txt(linked?"✓ 已连接":"等待连接…",12,linked?Mint:Dim,true));
            if(!linked)InlineAction("修复扩展支持",()=>Connect?.Invoke(true));
            ChatText("从安装版切换？先停用旧版扩展，再加载此目录。",Dim,8);
        }
        void SetupAdvanced(){
            ChatText("GitHub Releases  ·  可选",Ink);
            ChatText("只在点击检查更新时访问公开仓库。仅填写可信发布者的账号和仓库名，留空只检查本地版本。",Sub,3);
            var box=new TextBox{Text=channel,MaxLength=140,FontSize=13,Foreground=B(Ink),Background=B(Tile),
                BorderBrush=B(CheckEdge),Padding=M(9,6,9,6),IsReadOnly=ReleaseChannel.Publisher!="",CaretBrush=B(Ink),Margin=M(0,3,0,4)};
            AutomationProperties.SetName(box,"GitHub 发布仓库");
            box.TextChanged+=(s,e)=>channel=box.Text.Trim();body.Children.Add(box);
            ChatText("程序不会自动下载或运行更新。",Dim,3);
        }
    }
}
