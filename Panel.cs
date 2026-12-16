using System;
using System.Globalization;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Shapes;
using System.Windows.Controls.Primitives;
using System.Runtime.InteropServices;
using static Laniakea.PanelTone;
using Forms=System.Windows.Forms;
using D=System.Collections.Generic.Dictionary<string,object>;

namespace Laniakea {
    internal enum PanelTone {
        Surface,Outline,TitleBand,CaptionInk,Ink,Sub,Dim,Divider,Tile,Hover,GaugeRail,CheckEdge,CheckFill,Tick,
        Sky,Mint,Lilac,Amber,Warning,BookAccent,ClaudeAccent
    }
    internal sealed partial class Panel:Window {
        internal Action Refresh,Exit,ChangedPlatform,ShowSettings,QueryGrants;
        internal Action<string> QueryWeb;
        internal Sources EnabledSources=Sources.All;
        internal bool BrowserReady,WebPaused;
        internal string ActiveGroup="",CliNotice="",WebDetails="";
        bool chat;
        internal bool IsChat=>chat;
        internal long HiddenAt;
        internal bool Running;
        readonly Grid host=new Grid();
        Snapshot data;
        long next;
        string progress="",homeNotice="";
        internal string DetailNotice="",DetailGroup="";
        internal bool WebSuccessful;
        string notice=>page==1||page==2?(DetailGroup==(page==1?"project":"more")?DetailNotice:""):homeNotice;
        int page,returnTo;
        readonly StackPanel surfaceBody=new StackPanel();
        StackPanel body;
        readonly ScrollViewer scroll=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Hidden,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,CanContentScroll=false};
        readonly Grid header=new Grid{Height=82};
        readonly Grid footer=new Grid{Height=28};
        bool onlyAvailable;
        const int PanelWidth=388;
        readonly Dictionary<string,Geometry> icons=new Dictionary<string,Geometry>();
        // Update the shared brushes in place so a theme change preserves keyboard
        // focus, scroll position, selection, hover state and the current page.
        readonly Dictionary<PanelTone,SolidColorBrush> brushes=new Dictionary<PanelTone,SolidColorBrush>();
        Brush B(PanelTone tone)=>brushes[tone];
        internal void SetTheme(bool dark,bool highContrast){
            Color paper=SystemColors.WindowColor,ink=SystemColors.WindowTextColor;
            Color shade=Color.FromRgb((byte)((paper.R*4+ink.R)/5),(byte)((paper.G*4+ink.G)/5),(byte)((paper.B*4+ink.B)/5));
            void Set(PanelTone tone,int night,int day,Color contrast) {
                int rgb=dark?night:day;
                var color=highContrast?contrast:Color.FromRgb((byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb);
                if(!brushes.TryGetValue(tone,out var brush))brushes.Add(tone,new SolidColorBrush(color));
                else if(brush.Color!=color)brush.Color=color;
            }
            Set(Surface,    0x202020,0xF3F3F3,paper);
            Set(Outline,    0x494949,0xC7C7C7,ink);
            Set(TitleBand,  0x252525,0xF9F9F9,paper);
            Set(CaptionInk, 0xD0D0D0,0x414141,ink);
            Set(Ink,        0xF4F4F4,0x191919,ink);
            Set(Sub,        0xBFBFBF,0x505050,ink);
            Set(Dim,        0xAFAFAF,0x646464,ink);
            Set(Divider,    0x414141,0xD7D7D7,ink);
            Set(Tile,       0x303030,0xFFFFFF,paper);
            Set(Hover,      0x3D3D3D,0xE5E5E5,shade);
            Set(GaugeRail,  0x484848,0xD6D6D6,shade);
            Set(CheckEdge,  0x939393,0x777777,ink);
            Set(CheckFill,  0x56BEFA,0x006DB3,SystemColors.HighlightColor);
            Set(Tick,       0x000000,0xFFFFFF,SystemColors.HighlightTextColor);
            Set(Sky,        0x56BEFA,0x0069AD,ink);
            Set(Mint,       0x70DFBC,0x006F56,ink);
            Set(Lilac,      0xC3AAFF,0x6944A2,ink);
            Set(Amber,      0xFFCB7C,0x945300,ink);
            Set(Warning,    0xFF988B,0xB22C22,ink);
            Set(BookAccent, 0xADBCFF,0x4C59A7,ink);
            Set(ClaudeAccent,0xEFAC89,0xA44E22,ink);
        }
        static Thickness M(double l=0,double t=0,double r=0,double b=0)=>new Thickness(l,t,r,b);
        TextBlock Txt(string s,double size=13,PanelTone color=Ink,bool bold=false) {
            return new TextBlock {Text=s,Foreground=B(color),FontSize=size,FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,
              TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center};
        }
        static Grid Row(double h,params double[] widths){
            var g=new Grid{Height=h};
            foreach(var w in widths)g.ColumnDefinitions.Add(new ColumnDefinition{Width=w>0?
                new GridLength(w):w==0?GridLength.Auto:new GridLength(-w,GridUnitType.Star)});
            return g;
        }
        static T Put<T>(Grid g,T child,int col=0,bool right=false) where T:FrameworkElement{
            Grid.SetColumn(child,col);
            if(right)child.HorizontalAlignment=HorizontalAlignment.Right;
            g.Children.Add(child);return child;
        }
        Border Rule(double top=0,double bottom=0)=>new Border{Height=1,Background=B(Divider),Margin=M(0,top,0,bottom)};
        FrameworkElement Glyph(string name,PanelTone color,double size=16) {
            string d;
            switch(name) {
                case "wave":d="M3 10v4 M7 6v12 M11 3v18 M15 7v10 M19 5v14 M23 10v4";break;
                case "image":d="M6 3H18A3 3 0 0 1 21 6V18A3 3 0 0 1 18 21H6A3 3 0 0 1 3 18V6A3 3 0 0 1 6 3 M3 16L9 10L15 16L18 13L21 16 M16 7A1.5 1.5 0 1 0 16 10A1.5 1.5 0 1 0 16 7";break;
                case "trend":d="M4 19V13 M10 19V5 M16 19V10 M22 19V2";break;
                case "lens":d="M16 16L21 21 M17 10A7 7 0 1 1 3 10A7 7 0 1 1 17 10 M7 12V10M10 12V7M13 12V9";break;
                case "headphones":d="M3 14V11A9 9 0 0 1 21 11V15 M3 13H7V20H5A2 2 0 0 1 3 18Z M21 13H17V20H19A2 2 0 0 0 21 18Z";break;
                case "layers":d="M2 7L12 2 22 7 12 12Z M2 12L12 17 22 12 M2 17L12 22 22 17";break;
                case "calendar":d="M6 4H18A3 3 0 0 1 21 7V18A3 3 0 0 1 18 21H6A3 3 0 0 1 3 18V7A3 3 0 0 1 6 4 M8 2V6 M16 2V6 M3 9H21 M8 15L11 18 16 13";break;
                case "refresh":d="M20 10A8.3 8.3 0 0 0 5 6L3 9M3 4V9H8 M4 14A8.3 8.3 0 0 0 19 18L21 15 M21 20V15H16";break;
                case "close":d="M6 6L18 18M6 18L18 6";break;
                case "next":d="M9 5L16 12 9 19";break;
                case "back":d="M14 5L7 12 14 19";break;
                case "book":d="M12 6Q7 3 2 5V19Q7 17 12 20Q17 17 22 19V5Q17 3 12 6V20 M6 9L9 10 M6 13L9 14";break;
                case "gemini":d="M12 1 C13 8 16 11 23 12 C16 13 13 16 12 23 C11 16 8 13 1 12 C8 11 11 8 12 1 Z";break;
                case "terminal":d="M4 5L11 12 4 19 M12 19H21";break;
                case "claude":d="M12 2V22M2 12H22M5 5L19 19M5 19L19 5";break;
                case "flow":d="M2 7Q7 2 12 7T22 7 M2 12Q7 7 12 12T22 12 M2 17Q7 12 12 17T22 17";break;
                case "music":d="M9 17V6L20 3V14M9 10L20 7M9 17A3.3 2.8 0 1 1 2.4 17A3.3 2.8 0 1 1 9 17M20 14A3.3 2.8 0 1 1 13.4 14A3.3 2.8 0 1 1 20 14";break;
                case "colab":d="M10 8 A5 5 0 1 0 10 16L14 8A5 5 0 1 1 14 16L10 12";break;
                case "coins":d="M2 8A7 4 0 1 0 16 8A7 4 0 1 0 2 8M2 8V13C2 18 16 18 16 13V8M7 17C8 22 22 22 22 16V12Q22 9 16 9M16 15Q21 15 22 12";break;
                case "cloud":d="M7 19H18A4.6 4.6 0 0 0 18 10A7 7 0 0 0 4.5 10A4.8 4.8 0 0 0 7 19Z";break;
                case "api":d="M8 6L2 12 8 18 M16 6L22 12 16 18 M14 3L10 21";break;
                case "other":d="M3 4H10V11H3Z M14 4H21V11H14Z M3 15H10V22H3Z M14 15H21V22H14Z";break;
                case "stop":d="M8 7H16A1 1 0 0 1 17 8V16A1 1 0 0 1 16 17H8A1 1 0 0 1 7 16V8A1 1 0 0 1 8 7Z";break;
                case "messages":d="M6 4H18Q21 4 21 7V15Q21 18 18 18H12L6 22V18Q3 18 3 15V7Q3 4 6 4Z M8 9H16 M8 13H13";break;
                case "settings":d="M3 6H8 M13 6H21 M3 12H14 M19 12H21 M3 18H6 M11 18H21 M8 4H13V8H8Z M14 10H19V14H14Z M6 16H11V20H6Z";break;
                case "add":d="M4 12H20 M12 4V20";break;
                case "updates":d="M4 8H20L21 21H3Z M8 11V6A4 4 0 0 1 16 6V11";break;
                case "exit":d="M5 6A9 9 0 1 1 5 18 M1 12H14 M10 8L14 12L10 16";break;
                case "tick":d="M5 12L10 17L19 6";break;
                default:d="M2 12A10 10 0 1 0 22 12A10 10 0 1 0 2 12M12 6V12L16 14";break;
            }
            if(!icons.TryGetValue(name,out var shape)){
                shape=Geometry.Parse(d);shape.Freeze();icons.Add(name,shape);
            }
            var c=new Canvas{Width=24,Height=24};
            c.Children.Add(new Path{Data=shape,Stroke=B(color),StrokeThickness=name=="gemini"||name=="stop"?1:1.9,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,StrokeLineJoin=PenLineJoin.Round,Fill=name=="gemini"||name=="stop"?B(color):null});
            return new Viewbox{Width=size,Height=size,Child=c,HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Center};
        }
        Border Button(UIElement content,string description,Action run,PanelTone? bg=null){
            var normal=bg.HasValue?B(bg.Value):Brushes.Transparent;
            var border=new Border{Child=content,Cursor=Cursors.Hand,ToolTip=description,CornerRadius=new CornerRadius(6),Focusable=true,
                Background=normal};
            AutomationProperties.SetName(border,description);
            border.MouseEnter+=(s,e)=>border.Background=B(Hover);
            border.MouseLeave+=(s,e)=>border.Background=border.IsKeyboardFocused?B(Hover):normal;
            border.GotKeyboardFocus+=(s,e)=>border.Background=B(Hover);
            border.LostKeyboardFocus+=(s,e)=>border.Background=normal;
            border.MouseLeftButtonUp+=(s,e)=>{e.Handled=true;run();};
            border.KeyDown+=(s,e)=>{if(e.Key==Key.Enter||e.Key==Key.Space){e.Handled=true;run();}};
            return border;
        }
        Border ActionIcon(string key,string hint,Action fn,PanelTone color=Sub){
            var g=(FrameworkElement)Glyph(key,color,18);g.HorizontalAlignment=HorizontalAlignment.Center;
            var b=Button(g,hint,fn);b.Width=30;b.Height=30;b.VerticalAlignment=VerticalAlignment.Center;return b;
        }
        internal Panel(){
            body=surfaceBody;
            SetTheme(true,false);
            Title="Laniakea 3.6 · 剩余额度";ShowInTaskbar=false;Topmost=true;ResizeMode=ResizeMode.NoResize;
            WindowStyle=WindowStyle.None;AllowsTransparency=true;Background=Brushes.Transparent;
            Width=PanelWidth;Height=590;FontFamily=new FontFamily("Segoe UI, Microsoft YaHei UI, Microsoft YaHei");
            UseLayoutRounding=true;SnapsToDevicePixels=true;TextOptions.SetTextFormattingMode(this,TextFormattingMode.Display);
            var inner=new DockPanel{Margin=M(16,0,16,0)};
            DockPanel.SetDock(header,Dock.Top);DockPanel.SetDock(footer,Dock.Bottom);
            inner.Children.Add(header);inner.Children.Add(footer);
            scroll.Content=body;inner.Children.Add(scroll);
            host.Children.Add(new Border{Background=B(Surface),CornerRadius=new CornerRadius(9),
               Margin=new Thickness(7),Effect=new DropShadowEffect{BlurRadius=12,Opacity=.34,ShadowDepth=2,Color=Colors.Black}});
            var shell=new Border{Background=B(Surface),BorderBrush=B(Outline),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(9),Child=inner,
               Margin=new Thickness(7)};
            host.Children.Add(shell);Content=host;
            Deactivated+=(s,e)=>{if(IsVisible&&!Configuring)Hide();};
            IsVisibleChanged+=(s,e)=>{
                if(IsVisible)return;
                HiddenAt=Snapshot.Clock;
                // Do not redisplay a pairing secret when the tray is opened later.
                if(setup==SetupPage.Cloud||setup==SetupPage.Share)ReturnToBoard();
            };
            PreviewKeyDown+=(s,e)=>{
                if(Configuring){if(e.Key==Key.Escape){SetupBack();e.Handled=true;}return;}
                if(e.Key==Key.Escape){if(page>0)Back();else Hide();e.Handled=true;}
                else if((e.Key==Key.Left||e.Key==Key.Right)&&Keyboard.Modifiers==ModifierKeys.None&&
                        !(e.OriginalSource is TextBoxBase)){
                    Switch(e.Key==Key.Right);e.Handled=true;
                }
            };
            scroll.PreviewMouseWheel+=(s,e)=>{scroll.ScrollToVerticalOffset(scroll.VerticalOffset-e.Delta*.62);e.Handled=true;};
        }
        internal void UpdateView(Snapshot snapshot,bool running,string action,string warning,long due){
            data=snapshot;Running=running;progress=action;homeNotice=warning;next=due;
            if(Configuring)return;
            // The extension can change sources while a detail page is visible.
            bool nextChat=EnabledSources.UseChat(chat);
            if(nextChat!=chat||(page!=0&&!EnabledSources.Any(page==7?Sources.Grants:
                    page<=2?Sources.Google:Sources.Codex))){
                chat=nextChat;
                Navigate(0);
            }else Draw();
        }
        internal void Switch(bool useChat){
            if(Configuring)return;
            if(!EnabledSources.Any(useChat?Sources.ChatTab:Sources.GoogleTab))return;
            bool changed=chat!=useChat;
            chat=useChat;
            if(data!=null)Navigate(0);
            if(changed)ChangedPlatform?.Invoke();
        }
        void Back(){
            int to=returnTo;
            returnTo=0;
            Navigate(to);
        }
        internal void Navigate(int to){
            returnTo=chat&&((page==8&&(to==4||to==6||to==10||to==11||to==13||to==14))||
                (page==12&&to==11))?page:0;
            page=to;footerNote="";onlyAvailable=false;Draw(true);
        }
        // Both quota tabs keep the same baseline. Short utility pages fit their contents.
        internal double DesiredHeight=>Configuring&&setupHeight>0?setupHeight:608;
        double setupHeight;
        void FitSetup(){
            setupHeight=0;
            if(Configuring){
                surfaceBody.Measure(new Size(Width-50,double.PositiveInfinity));
                setupHeight=Math.Min(660,Math.Max(320,Math.Ceiling(surfaceBody.DesiredSize.Height)+168));
            }
            if(IsVisible)Place(false);
        }
        Border Tab(bool toChat){
            bool chosen=chat==toChat;
            string text=toChat?(EnabledSources.Any(Sources.Codex)?"ChatGPT":"API 赠金"):
                EnabledSources.Any(Sources.Google)?"Google":"Antigravity";
            var accent=toChat?Mint:Sky;
            var content=Row(30,toChat?27:23,0);
            content.HorizontalAlignment=HorizontalAlignment.Center;
            Put(content,Glyph(toChat?"messages":"gemini",chosen?accent:Dim,16));
            Put(content,Txt(text,13,chosen?Ink:Sub,true),1);
            var layer=new Grid();
            layer.Children.Add(content);
            if(chosen)layer.Children.Add(new Border{Height=2,Width=74,Background=B(accent),
                CornerRadius=new CornerRadius(1),VerticalAlignment=VerticalAlignment.Bottom});
            var b=Button(layer,"切换到 "+text,()=>Switch(toChat),chosen?(PanelTone?)Tile:null);
            b.CornerRadius=new CornerRadius(5);
            return b;
        }
        void Header() {
            header.Children.Clear();
            bool showTabs=EnabledSources!=Sources.None&&page==0;
            header.Height=showTabs?82:46;
            var titleBand=Put(header,new Grid{Height=38,VerticalAlignment=VerticalAlignment.Top});
            Put(titleBand,new Border{Background=B(TitleBand),CornerRadius=new CornerRadius(8,8,0,0),Margin=M(-16,0,-16,0)});
            var row=Put(titleBand,Row(36,page==0?0:32,-1,33,33,30));
            if(page!=0){
                Put(row,ActionIcon("back","返回",Back));
                string name=page==1?"Gemini API 限额":page==2?"其他额度":ChatTitle(page);
                Put(row,Txt(name,14,Ink,true),1);
            }else{
                Put(row,Txt("Laniakea",13,CaptionInk,true),1);
            }
            Put(row,ActionIcon("settings","设置",()=>ShowSettings?.Invoke()),3);
            Put(row,ActionIcon("close","收起到托盘",Hide),4);
            var line=Put(titleBand,Rule());line.Margin=M(-16,0,-16,0);line.VerticalAlignment=VerticalAlignment.Bottom;
            if(EnabledSources==Sources.None)return;
            if(chat&&(page==7||!EnabledSources.Any(Sources.Codex))){
                Put(row,ActionIcon(GrantBusy?"stop":"refresh",GrantBusy?"停止账单查询":"查询组织赠金",()=>QueryGrants?.Invoke(),GrantBusy?Amber:Sub),2);
            }else if(chat){
                string hint=string.IsNullOrEmpty(ChatHint)?(ChatBusy?"停止刷新":"立即刷新 ChatGPT 额度"):ChatHint;
                Put(row,ActionIcon(ChatBusy?"stop":"refresh",hint,()=>ChatRefresh?.Invoke(),ChatBusy?Amber:Sub),2);
            }else{
                string hint=Running?"停止刷新":EnabledSources.Any(Sources.Google)?"立即刷新 Google 额度":"立即刷新 Antigravity 额度";
                if(Running&&progress.Length!=0)hint=progress+"\n"+hint;
                if(!Running&&notice.Length!=0)hint=notice+"\n"+hint;
                if(data!=null&&!Running){
                    if(data.Last>0)hint+="\n上次检查  "+Snapshot.Local(data.Last,"MM/dd HH:mm");
                    if(next>0)hint+="\n自动刷新  "+Snapshot.Local(next,"MM/dd HH:mm");
                }
                if(WebDetails!="")hint+="\n"+WebDetails;
                if(!Running&&(page==1||page==2))hint=page==1?"查询项目请求数和模型限额":"查询 AI Studio 与 Cloud 赠金";
                Put(row,ActionIcon(Running?"stop":"refresh",hint,()=>{
                    if(!Running&&(page==1||page==2))QueryWeb?.Invoke(page==1?"project":"more");else Refresh?.Invoke();
                },Running||WebPaused?Amber:Sub),2);
            }
            if(!showTabs)return;
            bool both=EnabledSources.Any(Sources.GoogleTab)&&EnabledSources.Any(Sources.ChatTab);
            var tabs=Put(header,both?Row(32,-1,6,-1):Row(32,-1));
            tabs.VerticalAlignment=VerticalAlignment.Top;tabs.Margin=M(0,46);
            if(both){Put(tabs,Tab(false));Put(tabs,Tab(true),2);}
            else Put(tabs,Tab(chat));
        }
        FrameworkElement Gauge(Reading r,PanelTone ink){
            PanelTone color=r.Old?Amber:r.Ratio<0?Sub:r.Ratio<10?Warning:r.Ratio<25?Amber:ink;
            var grid=Row(31,-1,48);
            grid.Margin=M(7,0,0);
            grid.ToolTip=r.Hint;
            var track=Put(grid,new Border{Height=5,CornerRadius=new CornerRadius(3),Background=B(GaugeRail)});
            if(r.Ratio>0){
                var pct=Math.Min(r.Ratio,100);
                var fill=Row(5,-pct,-(100-pct));
                if(pct>=100)fill.ColumnDefinitions[1].Width=new GridLength(0);
                Put(fill,new Border{Background=B(color),CornerRadius=new CornerRadius(3)});
                track.Child=fill;
            }
            Put(grid,Txt((r.Old?"~":"")+r.Text,r.Old?11.5:13,r.Valid?color:Dim,true),1,true);
            return grid;
        }
        // Both platforms share the same quota groups, card anchors and bottom rows.
        const double QuotaRowHeight=31,CardHeight=59,CardGap=7;
        void BalanceSection(){
            body.Children.Add(Rule(7,0));
            var balanceHeading=Row(29,-1);
            Put(balanceHeading,Txt("可用余额",12,Sub,true));body.Children.Add(balanceHeading);
        }
        void BalanceRow(FrameworkElement left,FrameworkElement right,bool lower=false){
            var line=Row(CardHeight,-1,8,-1);
            if(lower)line.Margin=M(0,CardGap);
            Put(line,left);Put(line,right,2);body.Children.Add(line);
        }
        void BetweenGroups(){body.Children.Add(Rule(4,3));}
        void Heading(string title,string second="5 小时剩余",string third="每周剩余"){
            var row=Row(27,-1,105,105);
            Put(row,Txt(title,12,Sub,true));Put(row,Txt(second,11.5,Dim),1,true);Put(row,Txt(third,11.5,Dim),2,true);
            body.Children.Add(row);
        }
        void UsageRow(string name,string glyph,PanelTone accent,Reading[] rows,int i){
            var row=Row(QuotaRowHeight,24,-1,105,105);
            Put(row,Glyph(glyph,accent,16));Put(row,Txt(name,13,Ink,true),1);
            Put(row,Gauge(rows[i],Sky),2);Put(row,Gauge(rows[i+1],Mint),3);
            body.Children.Add(row);
        }
        string AutomaticStatus(Reading reading){
            if(reading.Reason!=""&&reading.Reason!="待查询")return reading.Reason;
            return WebPaused?"自动刷新已暂停":ActiveGroup=="common"?"刷新中…":"等待自动刷新";
        }
        Border Balance(string id,string title,string glyph,PanelTone color){
            var r=data.Web(id);
            var stack=new StackPanel();
            var label=Row(20,23,-1);
            Put(label,Glyph(glyph,color,16));Put(label,Txt(title,12,Sub),1);stack.Children.Add(label);
            var value=Row(30,0,-1);
            Put(value,Txt(r.Valid?(r.Old?"~":"")+r.Text:"—",
                r.Valid?(r.Text.Length>10?13:19):19,r.Old?Amber:r.Valid?Ink:Dim,true));
            if(r.Valid&&r.Unit.Length>0)Put(value,Txt(r.Unit,11.5,Sub),1).Margin=M(5,4);
            stack.Children.Add(value);
            return new Border{Background=B(Tile),Child=stack,CornerRadius=new CornerRadius(5),
                Padding=M(12,5,12,4),ToolTip=r.Valid?r.Hint:AutomaticStatus(r)};
        }
        void Home() {
            bool google=EnabledSources.Any(Sources.Google),agy=EnabledSources.Any(Sources.Agy);
            var web=J.Obj(data.Raw,"web");var states=J.Obj(data.Raw,"webState");
            if(google)Section(string.Join("|",new[]{"gemini5","geminiWeek","notebook5","notebookWeek"}
                .Select(k=>J.Json(J.Obj(web,k))+J.Str(states,k)))+data.Now/60000,()=>{
                var m=data.Meters();
                Heading("网页应用");
                UsageRow("Gemini","gemini",Sky,m,0);
                UsageRow("NotebookLM","book",BookAccent,m,2);
            });
            if(agy)Section(J.Json(J.Obj(data.Raw,"agy"))+CliNotice+data.Now/60000,()=>{
                var m=data.Meters();
                if(google)BetweenGroups();
                Heading("Antigravity");
                UsageRow("Gemini","terminal",Mint,m,4);
                UsageRow("Claude / GPT","claude",ClaudeAccent,m,6);
                if(!google&&CliNotice=="")ChatText("数据来自本机 Antigravity CLI。",Dim);
            });
            if(google)Section(J.Json(web)+J.Json(states)+J.Json(J.Obj(data.Raw,"apiProject"))+ActiveGroup+WebPaused+data.Now/60000,GoogleBalances);
        }
        void GoogleStatus(){
            bool google=EnabledSources.Any(Sources.Google);
            Section(ActiveGroup+progress+notice+WebDetails+CliNotice+WebPaused+Running+WebSuccessful+data.DisplayName+data.Last+"|"+next,()=>{
                if(google){
                    string hint=progress!=""?progress:notice!=""?notice:WebPaused?"自动刷新已暂停":
                        Running?"正在刷新…":data.Last>0?"更新于 "+Snapshot.Local(data.Last,"MM/dd HH:mm"):"等待刷新";
                    bool regular=!Running&&!WebPaused&&progress==""&&data.Last>0&&next>0&&(notice==""||WebSuccessful);
                    if(regular)hint="更新于 "+Snapshot.Local(data.Last,"MM/dd HH:mm");
                    string shown=(data.DisplayName!=""?data.DisplayName+" · ":"")+hint;
                    var row=Row(26,19,-1,0);
                    Put(row,Glyph(Running?"refresh":WebPaused?"stop":"clock",WebPaused?Amber:Dim,13));
                    Put(row,Txt(shown,11.5,WebPaused?Amber:Sub),1);
                    bool resume=WebPaused&&!Running;
                    if(resume)Put(row,Txt("恢复",11.5,Sky,true),2,true);
                    if(regular)Put(row,Txt("下次 "+Snapshot.Local(next,"MM/dd HH:mm"),11.5,Dim),2,true);
                    var bar=resume?Button(row,"恢复自动刷新",()=>Refresh?.Invoke()):new Border{Child=row};
                    bar.ToolTip=(regular&&notice!=""?notice:shown)+(WebDetails!=""?"\n"+WebDetails:"")+(WebPaused?"\n已暂停，点击刷新恢复":"");
                    body.Children.Add(bar);
                }
                if(CliNotice!="")ChatText(CliNotice,Amber,2);
                else if(!google&&Running)ChatText("正在读取 Antigravity…",Sky);
            });
        }
        void GoogleBalances(){
            BalanceSection();
            BalanceRow(Balance("flow","Flow","flow",Sky),Balance("flowMusic","Flow Music","music",Lilac));
            BalanceRow(Balance("colab","Colab","colab",Amber),Balance("credits","Google AI 点数","coins",Mint),true);
            var storage=data.Web("storage");
            var s=Row(30,24,-1,0);
            Put(s,Glyph("cloud",Sky));Put(s,Txt("Google One",13,Ink,true),1);
            Put(s,Txt(storage.Valid?(storage.Old?"上次剩余 ":"剩余 ")+storage.Label:"—",12,storage.Old?Amber:storage.Valid?Sub:Dim),2,true);
            s.ToolTip=storage.Valid?storage.Hint:AutomaticStatus(storage);body.Children.Add(s);
            body.Children.Add(Rule(0,3));
            var api=data.Project("limits");
            string brief=data.Rows.Length>0?(J.Str(api,"state")=="ok"&&!data.WebOld(J.Num(api,"at"))?"":"上次 ")+data.Rows.Length+" 项模型与工具":Snapshot.State(J.Str(api,"state"));
            Link("Gemini API","api",brief=="待查询"?"等待自动刷新":brief,1);
            var list=Others.Select(x=>data.Web(x[0])).ToList();int reported=list.Count(r=>r.Valid);
            Link("其他额度","other",reported>0?reported+" 项有读数":data.Last>0?"查看查询状态":"等待自动刷新",2);
        }
        void Link(string label,string symbol,string detail,int dest){
            var row=Row(31,24,-1,0,20);
            Put(row,Glyph(symbol,Sub));Put(row,Txt(label),1);Put(row,Txt(detail,12,Sub),2);Put(row,(FrameworkElement)Glyph("next",Dim,14),3,true);
            body.Children.Add(Button(row,label+" · 查看详情",()=>Navigate(dest)));
        }
        static readonly string[][] Others={
            new[]{"cloudGrant","Cloud 赠金"},new[]{"studio","AI Studio · Playground"},new[]{"studioBuild","AI Studio · Build"},
            new[]{"images","Nano Banana"},new[]{"videos","Veo"}
        };
        void More(){
            DetailQuery("more","查询 AI Studio 与 Cloud 赠金 · 3 页");
            foreach(var p in Others){
                var r=data.Web(p[0]);
                var row=Row(44,-1,0);
                Put(row,Txt(p[1],13,Ink,true));
                Put(row,Txt(r.Valid?(r.Old?"上次剩余 ":"剩余 ")+r.Label:r.Reason,12,r.Old?Amber:r.Valid?Mint:Sub),1);
                row.ToolTip=r.Hint;body.Children.Add(row);body.Children.Add(Rule());
            }
            var note=Txt("官网没有列出独立数字时，仅显示查询状态。\n标有 ~ 的数字是上次读数。",12,Sub);
            note.Margin=M(0,15);body.Children.Add(note);
        }
        void Project(){
            DetailQuery("project","查询当前项目请求数和模型限额 · 2 页");
            var limits=data.Project("limits");var usage=data.Project("usage");
            var info=Row(42,-1,0);
            string total=usage.ContainsKey("total")?Snapshot.Num(J.Num(usage,"total"))+" 次请求":Snapshot.State(J.Str(usage,"state"));
            Put(info,Txt("近 28 天 · "+total,13,J.Str(usage,"state")=="ok"&&!data.WebOld(J.Num(usage,"at"))?Ink:Amber,true));
            var filter=Txt(onlyAvailable?"显示全部":"仅看有额度",12,Sky);filter.Margin=M(8,3,8,3);
            var filterBtn=Button(filter,filter.Text,()=>{onlyAvailable=!onlyAvailable;scroll.ScrollToTop();Draw();},Tile);
            filterBtn.VerticalAlignment=VerticalAlignment.Center;
            Put(info,filterBtn,1);
            body.Children.Add(info);
            var all=data.Rows;
            var shown=all.Where(row=>{
                if(!onlyAvailable)return true;
                var caps=new[]{"rpm","tpm","rpd"}.Select(k=>J.Str(row,k)).Where(s=>s.Contains("/")).ToArray();
                return caps.Length>0 && !caps.Any(s=>s.EndsWith("/ 0"));
            }).ToArray();
            bool old=J.Str(limits,"state")!="ok" || data.WebOld(J.Num(limits,"at"));
            body.Children.Add(Txt((old&&shown.Length>0?"上次读数  ·  ":"")+"峰值 / 上限  ·  "+shown.Length+" 项",11.5,old&&shown.Length>0?Amber:Sub));
            if(shown.Length==0){
                var desc=Txt(all.Length==0?Snapshot.State(J.Str(limits,"state")):"没有可用额度",13,Sub);
                desc.Margin=M(0,20);body.Children.Add(desc);return;
            }
            foreach(var r in shown){
                body.Children.Add(Rule(10,7));
                var name=Txt(J.Str(r,"model"),13,Ink,true);name.ToolTip=J.Str(r,"model")+" · "+J.Str(r,"category");body.Children.Add(name);
                var row=Row(24,-1,-1,-1);
                var fields=new[]{"rpm","tpm","rpd"};
                for(int i=0;i<3;i++){
                    string raw=J.Str(r,fields[i]).Replace("Unlimited","不限").Replace(" / ","/");
                    var title=Txt(fields[i].ToUpperInvariant()+"  "+raw,11.5,raw.EndsWith("/0")?Dim:Sub);
                    title.ToolTip=new[]{"每分钟请求","每分钟令牌","每日请求"}[i]+" · "+raw;
                    Put(row,title,i);
                }
                body.Children.Add(row);
            }
        }
        [DllImport("user32.dll")]static extern bool SetWindowPos(IntPtr hwnd,IntPtr order,int x,int y,int w,int h,uint flags);
        [DllImport("user32.dll")]static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")]static extern IntPtr MonitorFromPoint(System.Drawing.Point point,int flags);
        [DllImport("shcore.dll")]static extern int GetDpiForMonitor(IntPtr monitor,int mode,out uint x,out uint y);
        internal void Reveal()=>Place(true);
        void Place(bool activate){
            var p=Forms.Cursor.Position;
            var screen=activate?Forms.Screen.FromPoint(p):Forms.Screen.FromHandle(new WindowInteropHelper(this).Handle);
            if(!activate)p=new System.Drawing.Point(screen.WorkingArea.Left+10,screen.WorkingArea.Top+10);
            var area=screen.WorkingArea;
            double scale=1;
            try{if(GetDpiForMonitor(MonitorFromPoint(p,2),0,out var dpi,out var dy)==0)scale=dpi/96.0;}catch(EntryPointNotFoundException){}catch(DllNotFoundException){}
            if(!Configuring&&page!=0)Navigate(0);
            Height=Math.Min(DesiredHeight,Math.Floor((area.Height-6)/scale));
            scroll.VerticalScrollBarVisibility=Configuring||Height<DesiredHeight?ScrollBarVisibility.Auto:ScrollBarVisibility.Hidden;
            var handle=new WindowInteropHelper(this).EnsureHandle();
            int w=(int)Math.Ceiling(Width*scale),h=(int)Math.Ceiling(Height*scale);
            int x=screen.Bounds.Left<area.Left?area.Left:area.Right-w;
            int y=screen.Bounds.Top<area.Top?area.Top:area.Bottom-h;
            SetWindowPos(handle,new IntPtr(-1),x,y,w,h,0x0010);
            if(activate){Show();SetWindowPos(handle,new IntPtr(-1),x,y,w,h,0x0010);Activate();SetForegroundWindow(handle);}
        }
    }
}
