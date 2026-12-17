using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using static Laniakea.PanelTone;
using Forms=System.Windows.Forms;
using D=System.Collections.Generic.Dictionary<string,object>;

namespace Laniakea {
    internal enum PanelTone {
        Surface,Card,CardBorder,ControlBg,SegmentActive,Hover,Divider,Outline,Ink,Sub,Dim,GaugeRail,
        Accent,Good,Mid,Amber,Danger,Tick,CheckEdge,CheckFill
    }

    internal sealed partial class Panel:Window {
        internal Action Refresh,Exit,ChangedPlatform,ShowSettings,QueryGrants;
        internal Action<string> QueryWeb;
        internal Sources EnabledSources=Sources.All;
        internal bool WebPaused;
        internal string ActiveGroup="",CliNotice="",WebDetails="";
        bool chat;
        internal bool IsChat=>chat;
        internal long HiddenAt;
        internal bool Running;
        internal LoginStart Login=new LoginStart();
        string footerNote="";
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
        readonly Grid header=new Grid{Height=48};
        readonly Grid footer=new Grid{Height=0};
        bool onlyAvailable;
        const int PanelWidth=364;
        double dynamicHeight=420;
        readonly Dictionary<string,Geometry> icons=new Dictionary<string,Geometry>();
        readonly Dictionary<PanelTone,SolidColorBrush> brushes=new Dictionary<PanelTone,SolidColorBrush>();
        Brush B(PanelTone tone)=>brushes[tone];

        internal void SetTheme(bool dark,bool highContrast){
            Color paper=SystemColors.WindowColor,ink=SystemColors.WindowTextColor;
            Color shade=Color.FromRgb((byte)((paper.R*4+ink.R)/5),(byte)((paper.G*4+ink.G)/5),(byte)((paper.B*4+ink.B)/5));
            void Set(PanelTone tone,int night,int day,Color contrast){
                int rgb=dark?night:day;
                var color=highContrast?contrast:Color.FromRgb((byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb);
                if(!brushes.TryGetValue(tone,out var brush))brushes.Add(tone,new SolidColorBrush(color));
                else if(brush.Color!=color)brush.Color=color;
            }
            Set(Surface,       0x18181B,0xF5F5F7,paper);
            Set(Card,          0x222226,0xFFFFFF,paper);
            Set(CardBorder,    0x2D2D33,0xE4E4E7,ink);
            Set(ControlBg,     0x27272D,0xE8E8ED,shade);
            Set(SegmentActive, 0x35353E,0xFFFFFF,SystemColors.HighlightColor);
            Set(Hover,         0x2C2C33,0xEFEFF3,shade);
            Set(Divider,       0x2A2A31,0xECECF0,ink);
            Set(Outline,       0x33333C,0xD4D4D8,ink);
            Set(Ink,           0xF4F4F5,0x18181B,ink);
            Set(Sub,           0xA1A1AA,0x52525B,ink);
            Set(Dim,           0x71717A,0x71717A,ink);
            Set(GaugeRail,     0x2E2E36,0xE4E4E7,shade);
            Set(Accent,        0x38BDF8,0x0284C7,SystemColors.HighlightColor);
            Set(Good,          0x34D399,0x059669,ink);
            Set(Mid,           0x38BDF8,0x0284C7,ink);
            Set(Amber,         0xFBBF24,0xD97706,ink);
            Set(Danger,        0xF87171,0xDC2626,ink);
            Set(Tick,          0x09090B,0xFFFFFF,SystemColors.HighlightTextColor);
            Set(CheckEdge,     0x71717A,0xA1A1AA,ink);
            Set(CheckFill,     0x38BDF8,0x0284C7,SystemColors.HighlightColor);
        }

        static Thickness M(double l=0,double t=0,double r=0,double b=0)=>new Thickness(l,t,r,b);
        TextBlock Txt(string s,double size=13,PanelTone color=Ink,bool bold=false){
            return new TextBlock{Text=s,Foreground=B(color),FontSize=size,
                FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,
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
        Border Rule(double top=0,double bottom=0,double side=0)=>
            new Border{Height=1,Background=B(Divider),Margin=M(side,top,side,bottom)};
        Border Dot(PanelTone color,double size=6)=>
            new Border{Width=size,Height=size,CornerRadius=new CornerRadius(size/2),Background=B(color),
                VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Left};

        Border CardGroup(params UIElement[] rows){
            var stack=new StackPanel();
            bool first=true;
            foreach(var item in rows){
                if(item==null)continue;
                if(!first)stack.Children.Add(Rule(0,0,14));
                stack.Children.Add(item);
                first=false;
            }
            return new Border{Background=B(Card),BorderBrush=B(CardBorder),BorderThickness=new Thickness(1),
                CornerRadius=new CornerRadius(10),Child=stack,ClipToBounds=true};
        }
        FrameworkElement TogglePill(bool on){
            var track=new Border{Width=34,Height=18,CornerRadius=new CornerRadius(9),
                Background=B(on?Accent:GaugeRail),Padding=new Thickness(2),VerticalAlignment=VerticalAlignment.Center};
            var knob=new Border{Width=14,Height=14,CornerRadius=new CornerRadius(7),Background=B(on?Tick:Ink),
                HorizontalAlignment=on?HorizontalAlignment.Right:HorizontalAlignment.Left};
            track.Child=knob;
            return track;
        }
        PanelTone HealthTone(double ratio,bool stale,PanelTone normal){
            if(stale)return Amber;
            if(ratio<0)return Dim;
            if(ratio<10)return Danger;
            if(ratio<25)return Amber;
            return normal;
        }
        static string RelativeReset(double resetMs,long now){
            if(resetMs<=0)return "";
            if(resetMs<=now)return "已到期";
            long sec=(long)((resetMs-now)/1000);
            if(sec<60)return "即将重置";
            long min=sec/60;
            if(min<60)return min+" 分钟后重置";
            long hr=min/60;
            if(hr<24)return hr+" 小时后重置";
            var resetLocal=DateTimeOffset.FromUnixTimeMilliseconds((long)resetMs).ToLocalTime().Date;
            var todayLocal=DateTimeOffset.FromUnixTimeMilliseconds(now).ToLocalTime().Date;
            if(resetLocal==todayLocal.AddDays(1))return "明天 "+Snapshot.Local(resetMs,"HH:mm")+" 重置";
            return Snapshot.Local(resetMs,"MM/dd HH:mm")+" 重置";
        }

        FrameworkElement Glyph(string name,PanelTone color,double size=16){
            string d;
            switch(name){
                case "refresh":d="M20 10A8.3 8.3 0 0 0 5 6L3 9M3 4V9H8 M4 14A8.3 8.3 0 0 0 19 18L21 15 M21 20V15H16";break;
                case "stop":d="M8.5 7H15.5A1.5 1.5 0 0 1 17 8.5V15.5A1.5 1.5 0 0 1 15.5 17H8.5A1.5 1.5 0 0 1 7 15.5V8.5A1.5 1.5 0 0 1 8.5 7Z";break;
                case "settings":d="M12 15A3 3 0 1 0 12 9A3 3 0 1 0 12 15Z M10.5 2.5H13.5L14.1 5.0L15.9 5.8L18.1 4.4L19.6 5.9L18.2 8.1L19.0 9.9L21.5 10.5V13.5L19.0 14.1L18.2 15.9L19.6 18.1L18.1 19.6L15.9 18.2L14.1 19.0L13.5 21.5H10.5L9.9 19.0L8.1 18.2L5.9 19.6L4.4 18.1L5.8 15.9L5.0 14.1L2.5 13.5V10.5L5.0 9.9L5.8 8.1L4.4 5.9L5.9 4.4L8.1 5.8L9.9 5.0Z";break;
                case "next":d="M9 5L16 12 9 19";break;
                case "back":d="M14 5L7 12 14 19";break;
                case "gemini":d="M12 1 C13 8 16 11 23 12 C16 13 13 16 12 23 C11 16 8 13 1 12 C8 11 11 8 12 1 Z";break;
                case "tick":d="M5 12L10 17L19 6";break;
                case "cloud":d="M7 19H18A4.6 4.6 0 0 0 18 10A7 7 0 0 0 4.5 10A4.8 4.8 0 0 0 7 19Z";break;
                case "user":d="M12 12A4 4 0 1 0 12 4A4 4 0 1 0 12 12Z M5 20A7 7 0 0 1 19 20";break;
                case "startup":d="M12 3V12 M18.4 6.6A9 9 0 1 1 5.6 6.6";break;
                default:d="M2 12A10 10 0 1 0 22 12A10 10 0 1 0 2 12M12 6V12L16 14";break;
            }
            if(!icons.TryGetValue(name,out var shape)){
                shape=Geometry.Parse(d);shape.Freeze();icons.Add(name,shape);
            }
            var c=new Canvas{Width=24,Height=24};
            bool fill=name=="gemini"||name=="stop";
            c.Children.Add(new Path{Data=shape,Stroke=B(color),StrokeThickness=fill?1:1.8,
                StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,StrokeLineJoin=PenLineJoin.Round,
                Fill=fill?B(color):null});
            return new Viewbox{Width=size,Height=size,Child=c,HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Center};
        }

        Border Button(UIElement content,string description,Action run,PanelTone? bg=null,CornerRadius? radius=null){
            var normal=bg.HasValue?B(bg.Value):Brushes.Transparent;
            var border=new Border{Child=content,Cursor=Cursors.Hand,ToolTip=description,
                CornerRadius=radius??new CornerRadius(8),Focusable=true,Background=normal};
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
            var g=(FrameworkElement)Glyph(key,color,17);g.HorizontalAlignment=HorizontalAlignment.Center;
            var b=Button(g,hint,fn,null,new CornerRadius(7));b.Width=30;b.Height=30;b.VerticalAlignment=VerticalAlignment.Center;return b;
        }

        internal Panel(){
            body=surfaceBody;
            SetTheme(true,false);
            Title="Laniakea";ShowInTaskbar=false;Topmost=true;ResizeMode=ResizeMode.NoResize;
            WindowStyle=WindowStyle.None;AllowsTransparency=true;Background=Brushes.Transparent;
            Width=PanelWidth;Height=420;FontFamily=new FontFamily("Segoe UI, Microsoft YaHei UI, Microsoft YaHei");
            UseLayoutRounding=true;SnapsToDevicePixels=true;TextOptions.SetTextFormattingMode(this,TextFormattingMode.Display);
            var inner=new DockPanel{Margin=M(14,0,14,0)};
            DockPanel.SetDock(header,Dock.Top);DockPanel.SetDock(footer,Dock.Bottom);
            inner.Children.Add(header);inner.Children.Add(footer);
            scroll.Content=body;inner.Children.Add(scroll);
            host.Children.Add(new Border{Background=B(Surface),CornerRadius=new CornerRadius(12),
                Margin=new Thickness(8),Effect=new DropShadowEffect{BlurRadius=16,Opacity=.42,ShadowDepth=4,Color=Colors.Black}});
            var shell=new Border{Background=B(Surface),BorderBrush=B(Outline),BorderThickness=new Thickness(1),
                CornerRadius=new CornerRadius(12),Child=inner,Margin=new Thickness(8)};
            host.Children.Add(shell);Content=host;
            Deactivated+=(s,e)=>{if(IsVisible&&!Configuring)Hide();};
            IsVisibleChanged+=(s,e)=>{
                if(IsVisible)return;
                HiddenAt=Snapshot.Clock;
                if(setup==SetupPage.Cloud)ReturnToBoard();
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
            scroll.Resources["ThumbBrush"]=B(Outline);
            scroll.Resources[typeof(ScrollBar)]=(Style)System.Windows.Markup.XamlReader.Parse(
                @"<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='ScrollBar'>
                  <Setter Property='Width' Value='6'/><Setter Property='MinWidth' Value='6'/>
                  <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ScrollBar'>
                    <Track Name='PART_Track' IsDirectionReversed='True'>
                      <Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType='Thumb'>
                        <Border Background='{DynamicResource ThumbBrush}' CornerRadius='2.5' Margin='1,2'/>
                      </ControlTemplate></Thumb.Template></Thumb></Track.Thumb>
                    </Track>
                  </ControlTemplate></Setter.Value></Setter></Style>");
        }

        internal void ShowNote(string note){
            if(footerNote==note)return;
            footerNote=note;
            if(!Configuring)Footer();
        }
        void Footer(){
            if(Configuring)return;
            footer.Children.Clear();
            bool has=footerNote!="";
            footer.Height=has?24:0;
            if(has){
                var msg=Txt(footerNote,11.5,Amber);
                msg.ToolTip=footerNote;msg.Margin=M(2,0,2,6);
                footer.Children.Add(msg);
            }
            if(IsVisible||dynamicHeight>0)FitHeight();
        }

        internal void UpdateView(Snapshot snapshot,bool running,string action,string warning,long due){
            data=snapshot;Running=running;progress=action;homeNotice=warning;next=due;
            if(Configuring)return;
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
            int to=returnTo;returnTo=0;Navigate(to);
        }
        internal void Navigate(int to){
            returnTo=0;page=to;footerNote="";onlyAvailable=false;Draw(true);
        }
        internal double DesiredHeight=>Configuring&&setupHeight>0?setupHeight:dynamicHeight;
        internal void FitHeight(){
            if(Configuring){FitSetup();return;}
            surfaceBody.Measure(new Size(Width-44,double.PositiveInfinity));
            dynamicHeight=Math.Min(650,Math.Max(200,Math.Ceiling(surfaceBody.DesiredSize.Height)+header.Height+footer.Height+22));
            Height=dynamicHeight;
            scroll.VerticalScrollBarVisibility=dynamicHeight>=650?ScrollBarVisibility.Auto:ScrollBarVisibility.Hidden;
            if(IsVisible)Place(false);
        }

        Border SegmentTab(string label,bool active,Action run,string name){
            var t=Txt(label,12.5,active?Ink:Sub,active);
            t.HorizontalAlignment=HorizontalAlignment.Center;
            t.Margin=M(10,0,10,0);
            var b=Button(t,name,run,active?(PanelTone?)SegmentActive:null,new CornerRadius(6));
            b.Height=26;
            if(active)b.BorderBrush=B(CardBorder);
            return b;
        }
        void Header(){
            header.Children.Clear();
            header.Height=48;
            var row=Put(header,Row(48,-1,0));
            bool both=page==0&&EnabledSources.Any(Sources.GoogleTab)&&EnabledSources.Any(Sources.ChatTab);
            if(page!=0){
                var left=Put(row,Row(48,34,-1));
                Put(left,ActionIcon("back","返回",Back));
                string name=page==1?"Gemini API 限额":page==2?"AI Studio 与 Cloud":page==7?"API 赠金":"Codex 用量统计";
                Put(left,Txt(name,14,Ink,true),1).Margin=M(2,0,0,0);
            }else if(both){
                var pill=new Border{Background=B(ControlBg),CornerRadius=new CornerRadius(8),Padding=new Thickness(2),
                    HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Center};
                var seg=Row(26,0,2,0);
                Put(seg,SegmentTab("Google",!chat,()=>Switch(false),"切换到 Google"));
                Put(seg,SegmentTab("ChatGPT",chat,()=>Switch(true),"切换到 ChatGPT"),2);
                pill.Child=seg;
                Put(row,pill);
            }else{
                var brand=Row(48,22,-1);
                Put(brand,Glyph("gemini",Accent,15));
                Put(brand,Txt("Laniakea",13.5,Ink,true),1);
                Put(row,brand);
            }
            var actions=Put(row,Row(48,0,0),1,true);
            if(EnabledSources!=Sources.None){
                if(chat&&(page==7||!EnabledSources.Any(Sources.Codex))){
                    Put(actions,ActionIcon(GrantBusy?"stop":"refresh",GrantBusy?"停止账单查询":"查询组织赠金",
                        ()=>QueryGrants?.Invoke(),GrantBusy?Amber:Sub));
                }else if(chat){
                    string hint=string.IsNullOrEmpty(ChatHint)?(ChatBusy?"停止刷新":"立即刷新 ChatGPT 额度"):ChatHint;
                    Put(actions,ActionIcon(ChatBusy?"stop":"refresh",hint,()=>ChatRefresh?.Invoke(),ChatBusy?Amber:Sub));
                }else{
                    string hint=Running?"停止刷新":EnabledSources.Any(Sources.Google)?"立即刷新 Google 额度":"立即刷新 Antigravity 额度";
                    if(Running&&progress.Length!=0)hint=progress+"\n"+hint;
                    if(!Running&&notice.Length!=0)hint=notice+"\n"+hint;
                    if(data!=null&&!Running){
                        if(data.Last>0)hint+="\n上次刷新  "+Snapshot.Local(data.Last,"MM/dd HH:mm");
                        if(next>0)hint+="\n自动刷新  "+Snapshot.Local(next,"MM/dd HH:mm");
                    }
                    if(WebDetails!="")hint+="\n"+WebDetails;
                    if(!Running&&(page==1||page==2))hint=page==1?"查询项目请求数和模型限额":"查询 AI Studio 与 Cloud 赠金";
                    Put(actions,ActionIcon(Running?"stop":"refresh",hint,()=>{
                        if(!Running&&(page==1||page==2))QueryWeb?.Invoke(page==1?"project":"more");else Refresh?.Invoke();
                    },Running||WebPaused?Amber:Sub));
                }
            }
            if(page==0){
                var gear=ActionIcon("settings","设置",()=>ShowSettings?.Invoke());
                gear.Margin=M(4,0,0,0);
                Put(actions,gear,1);
            }
        }

        void GroupTitle(string title,double top=8){
            var t=Txt(title,11.5,Sub,true);
            t.Margin=M(2,top,2,4);
            body.Children.Add(t);
        }
        FrameworkElement BarTrack(double ratio,PanelTone tone,double height=4){
            var track=new Border{Height=height,CornerRadius=new CornerRadius(height/2),Background=B(GaugeRail)};
            if(ratio>0){
                var pct=Math.Min(ratio,100);
                var fill=Row(height,-pct,-(100-pct));
                if(pct>=100)fill.ColumnDefinitions[1].Width=new GridLength(0);
                Put(fill,new Border{Background=B(tone),CornerRadius=new CornerRadius(height/2)});
                track.Child=fill;
            }
            return track;
        }
        FrameworkElement CompactGauge(string span,Reading r,PanelTone normal){
            PanelTone color=HealthTone(r.Ratio,r.Old,normal);
            var stack=new StackPanel{ToolTip=r.Hint};
            var top=Row(18,0,-1);
            Put(top,Txt(span,11,Dim));
            Put(top,Txt(r.Valid?(r.Old?"~":"")+r.Text:"—",12,r.Valid?color:Dim,true),1,true);
            stack.Children.Add(top);
            var track=BarTrack(r.Valid?r.Ratio:-1,color,4);
            track.Margin=M(0,3,0,0);
            stack.Children.Add(track);
            return stack;
        }
        FrameworkElement MeterRow(string name,Reading shortR,Reading weekR,PanelTone shortTone=Mid,PanelTone weekTone=Good){
            var stack=new StackPanel{Margin=M(14,7,14,8)};
            stack.Children.Add(Txt(name,13,Ink,true));
            var cols=Row(26,-1,14,-1);cols.Margin=M(0,4,0,0);
            Put(cols,CompactGauge("5h",shortR,shortTone),0);
            Put(cols,CompactGauge("每周",weekR,weekTone),2);
            stack.Children.Add(cols);
            return stack;
        }
        string AutomaticStatus(Reading reading){
            if(reading.Reason!=""&&reading.Reason!="待查询")return reading.Reason;
            return WebPaused?"自动刷新已暂停":ActiveGroup=="common"?"刷新中…":"等待自动刷新";
        }
        FrameworkElement BalanceCell(string title,string id){
            var r=data.Web(id);
            var stack=new StackPanel{Margin=M(12,6,12,6),ToolTip=r.Valid?r.Hint:AutomaticStatus(r)};
            stack.Children.Add(Txt(title,11,Sub));
            var valRow=Row(22,0,-1);valRow.Margin=M(0,2,0,0);
            Put(valRow,Txt(r.Valid?(r.Old?"~":"")+r.Text:"—",r.Valid&&r.Text.Length>9?13:15.5,r.Old?Amber:r.Valid?Ink:Dim,true));
            if(r.Valid&&r.Unit.Length>0)Put(valRow,Txt(r.Unit,11,Sub),1).Margin=M(4,2);
            stack.Children.Add(valRow);
            return stack;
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
                    var dotColor=Running?Accent:WebPaused||(!WebSuccessful&&notice!="")?Amber:data.Last>0?Good:Dim;
                    var row=Row(22,12,-1,0);
                    Put(row,Dot(dotColor));
                    Put(row,Txt(shown,11.5,WebPaused?Amber:Sub),1);
                    bool resume=WebPaused&&!Running;
                    if(resume)Put(row,Txt("恢复",11.5,Accent,true),2,true);
                    else if(regular)Put(row,Txt("下次 "+Snapshot.Local(next,"HH:mm"),11.5,Dim),2,true);
                    var bar=resume?Button(row,"恢复自动刷新",()=>Refresh?.Invoke()):new Border{Child=row};
                    bar.ToolTip=(regular&&notice!=""?notice:shown)+(WebDetails!=""?"\n"+WebDetails:"")+(WebPaused?"\n已暂停，点击刷新恢复":"");
                    body.Children.Add(bar);
                }
                if(CliNotice!="")ChatText(CliNotice,Amber,2);
                else if(!google&&Running)ChatText("正在读取 Antigravity…",Accent,2);
            });
        }
        void Home(){
            bool google=EnabledSources.Any(Sources.Google),agy=EnabledSources.Any(Sources.Agy);
            var web=J.Obj(data.Raw,"web");var states=J.Obj(data.Raw,"webState");
            if(google)Section(string.Join("|",new[]{"gemini5","geminiWeek","notebook5","notebookWeek"}
                .Select(k=>J.Json(J.Obj(web,k))+J.Str(states,k)))+data.Now/60000,()=>{
                var m=data.Meters();
                GroupTitle("网页应用",6);
                body.Children.Add(CardGroup(
                    MeterRow("Gemini",m[0],m[1]),
                    MeterRow("NotebookLM",m[2],m[3])));
            });
            if(agy)Section(J.Json(J.Obj(data.Raw,"agy"))+CliNotice+data.Now/60000,()=>{
                var m=data.Meters();
                GroupTitle("Antigravity",10);
                body.Children.Add(CardGroup(
                    MeterRow("Gemini",m[4],m[5],Good,Good),
                    MeterRow("Claude / GPT",m[6],m[7],Mid,Good)));
            });
            if(google)Section(J.Json(web)+J.Json(states)+J.Json(J.Obj(data.Raw,"apiProject"))+ActiveGroup+WebPaused+data.Now/60000,GoogleBalances);
        }
        void GoogleBalances(){
            GroupTitle("可用余额",10);
            var grid=new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1)});
            grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            grid.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            grid.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1)});
            grid.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            var cells=new[]{
                new{C=0,R=0,Id="flow",Name="Flow"},
                new{C=2,R=0,Id="flowMusic",Name="Flow Music"},
                new{C=0,R=2,Id="colab",Name="Colab"},
                new{C=2,R=2,Id="credits",Name="Google AI 点数"}
            };
            foreach(var item in cells){
                var el=BalanceCell(item.Name,item.Id);
                Grid.SetColumn(el,item.C);Grid.SetRow(el,item.R);grid.Children.Add(el);
            }
            var vLine=new Border{Width=1,Background=B(Divider)};
            Grid.SetColumn(vLine,1);Grid.SetRowSpan(vLine,3);grid.Children.Add(vLine);
            var hLine=new Border{Height=1,Background=B(Divider)};
            Grid.SetRow(hLine,1);Grid.SetColumnSpan(hLine,3);grid.Children.Add(hLine);

            var storage=data.Web("storage");
            var sRow=Row(34,0,-1);sRow.Margin=M(14,0,14,0);
            Put(sRow,Txt("Google One",12.5,Ink,true));
            Put(sRow,Txt(storage.Valid?(storage.Old?"上次剩余 ":"剩余 ")+storage.Label:"—",12,storage.Old?Amber:storage.Valid?Sub:Dim),1,true);
            sRow.ToolTip=storage.Valid?storage.Hint:AutomaticStatus(storage);
            body.Children.Add(CardGroup(grid,sRow));

            var links=Row(36,-1,8,-1);links.Margin=M(0,8,0,2);
            var api=data.Project("limits");
            string apiBrief=data.Rows.Length>0?data.Rows.Length+" 项":Snapshot.State(J.Str(api,"state"));
            if(apiBrief=="待查询")apiBrief="自动刷新";
            Put(links,SmallLinkCard("Gemini API",apiBrief,"Gemini API · 查看详情",()=>Navigate(1)));
            var list=Others.Select(x=>data.Web(x[0])).ToList();int reported=list.Count(r=>r.Valid);
            string studioBrief=reported>0?reported+" 项":data.Last>0?"状态":"自动刷新";
            Put(links,SmallLinkCard("AI Studio",studioBrief,"其他额度 · 查看详情",()=>Navigate(2)),2);
            body.Children.Add(links);
        }
        Border SmallLinkCard(string title,string badge,string name,Action action){
            var row=Row(36,-1,0,14);row.Margin=M(12,0,10,0);
            Put(row,Txt(title,12.5,Ink,true));
            Put(row,Txt(badge,11.5,Sub),1,true).Margin=M(0,0,4,0);
            Put(row,Glyph("next",Dim,12),2,true);
            var card=Button(row,name,action,Card,new CornerRadius(10));
            card.BorderBrush=B(CardBorder);card.BorderThickness=new Thickness(1);
            return card;
        }

        static readonly string[][] Others={
            new[]{"cloudGrant","Cloud 赠金"},new[]{"studio","AI Studio · Playground"},new[]{"studioBuild","AI Studio · Build"}
        };
        void More(){
            DetailQuery("more","查询 AI Studio 与 Cloud 赠金 · 3 页");
            var rows=Others.Select(p=>{
                var r=data.Web(p[0]);
                var row=Row(44,-1,0);row.Margin=M(14,0,14,0);
                Put(row,Txt(p[1],13,Ink,true));
                Put(row,Txt(r.Valid?(r.Old?"上次剩余 ":"剩余 ")+r.Label:r.Reason,12,r.Old?Amber:r.Valid?Good:Sub),1,true);
                row.ToolTip=r.Hint;
                return (UIElement)row;
            }).ToArray();
            var card=CardGroup(rows);card.Margin=M(0,6,0,0);body.Children.Add(card);
            var note=Txt("官网未提供数值时仅显示状态，~ 为上次读数。",11.5,Dim);
            note.Margin=M(2,12,2,4);body.Children.Add(note);
        }
        void Project(){
            DetailQuery("project","查询当前项目请求数和模型限额 · 2 页");
            var limits=data.Project("limits");var usage=data.Project("usage");
            var info=Row(38,-1,0);info.Margin=M(2,4,2,0);
            string total=usage.ContainsKey("total")?Snapshot.Num(J.Num(usage,"total"))+" 次请求":Snapshot.State(J.Str(usage,"state"));
            Put(info,Txt("近 28 天 · "+total,13,J.Str(usage,"state")=="ok"&&!data.WebOld(J.Num(usage,"at"))?Ink:Amber,true));
            var filter=Txt(onlyAvailable?"显示全部":"仅看有额度",11.5,Accent,true);filter.Margin=M(10,4,10,4);
            var filterBtn=Button(filter,filter.Text,()=>{onlyAvailable=!onlyAvailable;scroll.ScrollToTop();Draw();},Card,new CornerRadius(7));
            filterBtn.BorderBrush=B(CardBorder);filterBtn.BorderThickness=new Thickness(1);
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
            var sub=Txt((old&&shown.Length>0?"上次读数 · ":"")+"峰值 / 上限 · "+shown.Length+" 项",11.5,old&&shown.Length>0?Amber:Sub);
            sub.Margin=M(2,0,2,8);body.Children.Add(sub);
            if(shown.Length==0){
                var desc=Txt(all.Length==0?Snapshot.State(J.Str(limits,"state")):"没有可用额度",13,Sub);
                desc.Margin=M(2,16);body.Children.Add(desc);return;
            }
            var items=shown.Select(r=>{
                var item=new StackPanel{Margin=M(14,9,14,9)};
                var name=Txt(J.Str(r,"model"),13,Ink,true);name.ToolTip=J.Str(r,"model")+" · "+J.Str(r,"category");
                item.Children.Add(name);
                var row=Row(22,-1,-1,-1);row.Margin=M(0,4,0,0);
                var fields=new[]{"rpm","tpm","rpd"};
                for(int i=0;i<3;i++){
                    string raw=J.Str(r,fields[i]).Replace("Unlimited","不限").Replace(" / ","/");
                    var title=Txt(fields[i].ToUpperInvariant()+" "+raw,11.5,raw.EndsWith("/0")?Dim:Sub);
                    title.ToolTip=new[]{"每分钟请求","每分钟令牌","每日请求"}[i]+" · "+raw;
                    Put(row,title,i);
                }
                item.Children.Add(row);
                return (UIElement)item;
            }).ToArray();
            body.Children.Add(CardGroup(items));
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
            if(!Configuring&&page!=0&&activate)Navigate(0);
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
