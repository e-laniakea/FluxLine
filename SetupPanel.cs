using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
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
        internal Action ResetSettings,Accounts,MusicLogin,UseBrowser;
        internal Func<bool> UsingDedicated;
        internal Action<bool> Connect;
        internal Func<string> Probe;
        SetupInfo detected;
        Sources selected;
        bool welcome,linked,working,webStopped;
        int refreshMinutes;
        string channel="";
        TextBlock feedback;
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
            setup=SetupPage.Off;
            header.Height=82;footer.Height=81;
            feedback=cloudLine=null;working=false;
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
        internal void SetConnected(bool connected){
            if(linked==connected)return;
            linked=connected;
            if(setup==SetupPage.Home&&welcome&&!working){
                selected=Suggested(detected,connected);
                SetupView(SetupPage.Home);
            }
            if(WaitingForChrome)SetupMessage(linked?"已识别插件，可点击星标选择来源":"请在扩展管理页核对插件版本",!linked);
        }
        internal void BrowserInstructions(string message){
            SetupView(SetupPage.Browser);
            SetupMessage(message);
        }
        void SetupBack(){
            if(working)return;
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
        void SetupView(SetupPage target){
            setup=target;layoutKey=headerKey="";body=surfaceBody;cloudLine=null;
            header.Height=49;footer.Height=83;
            header.Children.Clear();footer.Children.Clear();body.Children.Clear();
            scroll.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;scroll.ScrollToTop();
            bool main=target==SetupPage.Home;
            var top=Put(header,Row(41,main?24:33,-1,0,31));
            top.VerticalAlignment=VerticalAlignment.Top;
            if(main)Put(top,Glyph("gemini",Lilac,18));else Put(top,ActionIcon("back","返回上一页",SetupBack));
            string title=main?(welcome?"欢迎使用 Laniakea":"设置"):WaitingForChrome?"安装浏览器插件":
                target==SetupPage.Cloud?"手机配对":target==SetupPage.Share?"局域网共享":target==SetupPage.Reset?"清空本地数据":
                target==SetupPage.Advanced?"高级设置":target==SetupPage.StopSync?"停止手机同步":"更新来源";
            Put(top,Txt(title,15,Ink,true),1);
            Put(top,Txt("v"+LocalRelease.Current.ToString(3),11.5,Sub),2).Margin=M(0,0,6);
            Put(top,ActionIcon("close","收起到托盘",Hide),3);
            var edge=Put(header,Rule(0,6));edge.VerticalAlignment=VerticalAlignment.Bottom;
            string apply=welcome?"开始自动采集":"返回看板";
            string back=welcome?"稍后配置":"收起";
            Action submit=()=>ApplySettings?.Invoke(selected,channel);
            Action secondary=SetupBack;
            if(main){
                if(welcome){
                    Welcome();
                    if(selected==Sources.None){apply="登录 Google";submit=()=>Accounts?.Invoke();}
                    secondary=()=>ApplySettings?.Invoke(Sources.None,channel);
                }else{
                    PreferencesView();submit=SetupBack;secondary=Hide;
                }
            }else if(target==SetupPage.Cloud){
                CloudView(out apply,out submit,out back,out secondary);
            }else if(target==SetupPage.Advanced){
                AdvancedView();apply="返回看板";submit=ReturnToBoard;back="返回";
            }else if(target==SetupPage.StopSync){
                ChatText("停止同步并清空云端快照？",Ink,14);
                ChatText("已配对的手机将无法查看新额度。电脑保留本地读数，恢复同步后原配对仍然有效。",Sub,6);
                ChatText("云端清空需要联网，手机已下载的内容可能仍有保留。",Warning,6);
                apply="确认停止并清空";back="取消";
                submit=()=>{if(CloudEnabled?.Invoke()==true)CloudSwitch?.Invoke();else OpenAdvanced();};
            }else if(target==SetupPage.Share){
                ShareContent(out apply,out submit);back="返回";
            }else if(WaitingForChrome){
                SetupBrowser();apply="复制插件目录";back="返回";
                submit=()=>{
                    try{Clipboard.SetText(ChromeSetup.ExtensionFolder);SetupMessage("已复制，选择文件夹时粘贴路径即可。");}
                    catch{SetupMessage("复制失败，可打开文件夹查看路径。",true);}
                };
            }else if(target==SetupPage.Updates){
                SetupAdvanced();apply="保存并返回";back="取消";
                secondary=()=>{channel=Repository;SetupBack();};
            }else{
                ChatText("确定重置 Laniakea 3.6？",Ink,20);
                ChatText("将停止所有查询，清除本版的额度、账号标记、来源和偏好，移除本版的开机启动项与本机连接。此操作无法撤销。",Warning);
                ChatText("不会退出官方账号、移除插件或删除专用浏览器的登录资料。",Sub);
                submit=()=>ResetSettings?.Invoke();apply="确认清空 3.6 数据";back="取消";
            }
            var line=Put(footer,Rule());line.VerticalAlignment=VerticalAlignment.Top;
            feedback=Put(footer,Txt(main&&welcome?"只读查询 · 按需启用额度来源":"",11.5,Dim));
            feedback.VerticalAlignment=VerticalAlignment.Top;feedback.Margin=M(0,8);
            var actions=Put(footer,Row(36,-1,8,103));
            actions.VerticalAlignment=VerticalAlignment.Bottom;actions.Margin=M(0,0,0,11);
            Put(actions,ChoiceButton(apply,submit,true));Put(actions,ChoiceButton(back,secondary),2);
            FitSetup();
        }
        void Welcome(){
            ChatText("开始查看额度",Ink,16);
            string names=selected==Sources.None?"":selected==Sources.Codex?"Codex":selected==Sources.Google?"Google":"Google 和 Codex";
            ChatText(names==""?"登录后即可查看额度。":"已识别 "+names+"。开始后，看板会在托盘自动刷新。",Sub,5);
            if(linked)ChatText("刷新间隔和其他来源可在插件里调整。",Sub,3);
            if(!linked)InlineAction("首次加载插件",()=>BrowserInstructions(Probe?.Invoke()??""));
            if(selected!=Sources.None)InlineAction("登录 Google · 关闭浏览器也能刷新",()=>Accounts?.Invoke());
            if(detected.Codex&&selected!=Sources.Codex)InlineAction("只看 Codex",()=>ApplySettings?.Invoke(Sources.Codex,channel));
        }
        void PreferenceItem(string icon,string title,string detail,Action invoke){
            var row=Row(56,32,-1,20);row.Margin=M(13,0,11,0);
            Put(row,Glyph(icon,Sky,18));
            var labels=Put(row,new StackPanel{VerticalAlignment=VerticalAlignment.Center},1);
            labels.Children.Add(Txt(title,13,Ink,true));
            labels.Children.Add(Txt(detail,11.5,Sub));
            Put(row,Glyph("next",Sub,14),2,true);
            var action=Button(row,title,invoke,Tile);action.Margin=M(0,0,0,8);body.Children.Add(action);
        }
        void PreferencesView(){
            bool idle=EnabledSources==Sources.None;
            string period=refreshMinutes%60==0?(refreshMinutes==60?"每小时":"每 "+refreshMinutes/60+" 小时"):"每 "+refreshMinutes+" 分钟";
            bool paused=webStopped&&EnabledSources.Any(Sources.Chrome);
            var row=Row(36,23,-1,0);row.Margin=M(1,8,1,0);
            Put(row,Glyph("clock",paused?Amber:idle?Sub:Mint,16));
            Put(row,Txt("后台刷新",13,Ink,true),1);
            Put(row,Txt(idle?"未启用":paused?"网页已暂停":period,12.5,paused?Amber:idle?Sub:Mint),2,true);
            body.Children.Add(row);
            ChatText(idle?"登录 Google 或在浏览器插件中启用来源。":
                paused?"在浏览器插件中恢复网页刷新。":"收起窗口后仍会自动查询已启用的额度。",Sub,0);
            body.Children.Add(Rule(10,16));
            if(!idle)PreferenceItem("cloud","手机配对",CloudEnabled?.Invoke()==true?"已开启自动同步":CloudReady?.Invoke()==true?"同步已停止":"连接手机查看额度",OpenCloud);
            PreferenceItem("gemini","登录与换号","管理 Google 账号",()=>Accounts?.Invoke());
            PreferenceItem("settings","高级设置",!string.IsNullOrEmpty(SharedUrl?.Invoke())?"局域网正在共享":"账号选项、插件与数据",OpenAdvanced);
        }
        internal void OpenAdvanced(){SetupView(SetupPage.Advanced);}
        void AdvancedView(){
            if(UsingDedicated?.Invoke()==true){
                if(!QuotaProfile.Pending)InlineAction("登录 Flow Music",()=>MusicLogin?.Invoke());
                InlineAction("改用日常浏览器的账号",()=>UseBrowser?.Invoke());
                body.Children.Add(Rule(10,6));
            }
            InlineAction("局域网共享",OpenSharing);
            InlineAction("查看插件目录与安装说明",()=>BrowserInstructions(Probe?.Invoke()??""));
            InlineAction("更新来源",()=>SetupView(SetupPage.Updates));
            if(detected.Moved)InlineAction("修复开机启动项",()=>{
                try{Login.Enabled=true;SetupMessage("已修复开机启动项");}catch{SetupMessage("修复失败，请检查启动项权限。",true);}
            });
            body.Children.Add(Rule(12,6));
            if(CloudEnabled?.Invoke()==true)
                InlineAction("停止同步并清空云端快照",()=>SetupView(SetupPage.StopSync));
            InlineAction("清空本地数据",()=>SetupView(SetupPage.Reset));
        }
        void SetupBrowser(){
            ChatText("免安装版已内置插件",Ink,4);
            ChatText("从安装版切换时，请停用旧星标，再从下方提供的目录加载新版。若已使用此目录，点一次「重新加载」即可。",Sub);
            ChatText("1   打开 chrome://extensions/ ，开启开发者模式，点击「加载已解压的扩展程序」。",Ink,12);
            var links=Row(32,-1,7,-1);links.Margin=M(0,4);
            Put(links,ChoiceButton("复制扩展页地址",()=>{
                try{Clipboard.SetText("chrome://extensions/");SetupMessage("已复制，请粘贴到 Chrome 地址栏。");}
                catch{SetupMessage("复制失败，请手动输入地址。",true);}
            }));
            Put(links,ChoiceButton("打开插件目录",()=>{
                try{
                    string folder=ChromeSetup.ExtensionFolder;
                    if(!ChromeSetup.ExtensionAvailable(folder))throw new FileNotFoundException();
                    Process.Start(new ProcessStartInfo(folder){UseShellExecute=true});
                }catch{SetupMessage("插件文件不可用，请重新打开新版看板。",true);}
            }),2);body.Children.Add(links);
            ChatText("2   点击下方「复制插件目录」，把路径粘贴到文件夹选择框。只在一个常用浏览器资料里加载。",Ink,10);
            ChatText("3   点击插件星标，选择「开启自动采集」。如果已开启，直接查看看板即可。",Ink,10);
            if(!linked)InlineAction("修复插件支持",()=>Connect?.Invoke(true));
            if(!welcome)InlineAction("停用插件支持",()=>Connect?.Invoke(false));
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
