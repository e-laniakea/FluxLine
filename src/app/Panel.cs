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
using System.Windows.Documents;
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
        Surface,Card,SubCard,CardBorder,ControlBg,SegmentActive,Hover,Divider,Outline,Ink,Sub,Dim,GaugeRail,
        BarCalm,Accent,Good,Mid,Amber,Danger,HeroWarnBg,HeroWarnBorder,HeroCalmBg,HeroCalmBorder,
        ClaudeTone,PaceMarker,Tick,CheckEdge,CheckFill
    }

    internal sealed partial class Panel:Window {
        internal Action Refresh,RefreshAll,Exit,ChangedPlatform,ShowSettings,QueryGrants;
        internal Action<string> QueryWeb,ChangeStyle;
        internal Func<bool> StripEnabled,AlertsEnabled;
        internal Action<bool> ToggleStrip,ToggleAlerts;
        internal Sources EnabledSources=Sources.All;
        internal bool WebPaused;
        internal string ActiveGroup="",CliNotice="",WebDetails="";
        string activeTab="google";
        string uiStyle=Preferences.DefaultStyle;
        internal string UiStyle=>uiStyle;
        internal string ActiveTabId=>activeTab;
        internal bool IsChat=>activeTab=="chatgpt";
        internal bool IsClaude=>activeTab=="claude";
        internal bool IsOverview=>activeTab=="overview";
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
        readonly Grid header=new Grid{Height=52};
        readonly Grid footer=new Grid{Height=0};
        bool onlyAvailable;
        bool isDarkTheme=true,isContrastTheme;
        const int PanelWidth=392;
        double dynamicHeight=440;
        readonly Dictionary<string,Geometry> icons=new Dictionary<string,Geometry>();
        readonly Dictionary<PanelTone,SolidColorBrush> brushes=new Dictionary<PanelTone,SolidColorBrush>();
        Brush B(PanelTone tone)=>brushes[tone];

        internal static string StyleName(string style){
            switch(style){
                case "control":return "控制中心";
                case "ring":return "精密星环";
                default:return "焦点看板";
            }
        }
        internal static string NextStyle(string style){
            switch(style){
                case "control":return "ring";
                case "ring":return "bento";
                default:return "control";
            }
        }
        internal void SetStyle(string style,bool notify=false){
            string clean=Preferences.ValidStyle(style)?style:Preferences.DefaultStyle;
            if(uiStyle==clean)return;
            uiStyle=clean;
            if(notify)ChangeStyle?.Invoke(clean);
            if(Configuring&&setup==SetupPage.Home)SetupView(SetupPage.Home);
            else if(data!=null&&!Configuring)Draw(false);
        }
        internal void CycleStyle()=>SetStyle(NextStyle(uiStyle),true);

        internal void SetTheme(bool dark,bool highContrast){
            isDarkTheme=dark;isContrastTheme=highContrast;
            Color paper=SystemColors.WindowColor,ink=SystemColors.WindowTextColor;
            Color shade=Color.FromRgb((byte)((paper.R*4+ink.R)/5),(byte)((paper.G*4+ink.G)/5),(byte)((paper.B*4+ink.B)/5));
            void Set(PanelTone tone,int night,int day,Color contrast){
                int rgb=dark?night:day;
                var color=highContrast?contrast:Color.FromRgb((byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb);
                if(!brushes.TryGetValue(tone,out var brush)||brush.IsFrozen)brushes[tone]=new SolidColorBrush(color);
                else if(brush.Color!=color)brush.Color=color;
            }
            // Stitch Apple HIG / Fluent 2 frosted obsidian & light glass tokens.
            Set(Surface,        0x16181F,0xF5F6F8,paper);
            Set(Card,           0x1F222B,0xFFFFFF,paper);
            Set(SubCard,        0x181B23,0xF1F3F7,paper);
            Set(CardBorder,     0x2C303B,0xE3E6EE,ink);
            Set(ControlBg,      0x0F1117,0xE7E9F0,shade);
            Set(SegmentActive,  0x2E3340,0xFFFFFF,SystemColors.HighlightColor);
            Set(Hover,          0x282D38,0xECEFF5,shade);
            Set(Divider,        0x272B35,0xE8EBF2,ink);
            Set(Outline,        0x333846,0xD4D8E2,ink);
            Set(Ink,            0xF4F6FA,0x14161B,ink);
            Set(Sub,            0x9CA3B2,0x525866,ink);
            Set(Dim,            0x6E7687,0x7A8291,ink);
            Set(GaugeRail,      0x2B303C,0xE2E5EE,shade);
            Set(BarCalm,        0xE5E7EB,0x181B22,ink);
            Set(Accent,         0x38BDF8,0x0284C7,SystemColors.HighlightColor);
            Set(Good,           0x34D399,0x059669,ink);
            Set(Mid,            0xE5E7EB,0x181B22,ink);
            Set(Amber,          0xFBBF24,0xD97706,ink);
            Set(Danger,         0xF87171,0xDC2626,ink);
            Set(HeroWarnBg,     0x241F15,0xFFFBEB,paper);
            Set(HeroWarnBorder, 0x5A471B,0xF59E0B,ink);
            Set(HeroCalmBg,     0x222631,0xFFFFFF,paper);
            Set(HeroCalmBorder, 0x383F4E,0xCFD5E2,ink);
            Set(ClaudeTone,     0xE5E7EB,0x181B22,ink);
            Set(PaceMarker,     0xFFFFFF,0x14161B,ink);
            Set(Tick,           0x090A0F,0xFFFFFF,SystemColors.HighlightTextColor);
            Set(CheckEdge,      0x71717A,0xA1A1AA,ink);
            Set(CheckFill,      0x38BDF8,0x0284C7,SystemColors.HighlightColor);
            scroll.Resources["ThumbBrush"]=new SolidColorBrush(brushes[Outline].Color);
        }

        static Thickness M(double l=0,double t=0,double r=0,double b=0)=>new Thickness(l,t,r,b);
        TextBlock Txt(string s,double size=13,PanelTone color=Ink,bool bold=false){
            var tb=new TextBlock{Text=s,Foreground=B(color),FontSize=size,
                FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,
                TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center};
            Typography.SetNumeralAlignment(tb,FontNumeralAlignment.Tabular);
            return tb;
        }
        static Grid Row(double h,params double[] widths){
            var g=new Grid{Height=h};
            foreach(var w in widths)g.ColumnDefinitions.Add(new ColumnDefinition{Width=w>0?
                new GridLength(w):w==0?GridLength.Auto:new GridLength(-w,GridUnitType.Star)});
            return g;
        }
        static Grid AutoRow(params double[] widths){
            var g=new Grid();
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
                CornerRadius=new CornerRadius(14),Child=stack,ClipToBounds=true};
        }
        Border TagPill(string text,PanelTone fg=Sub){
            var pill=new Border{
                Background=B(ControlBg),BorderBrush=B(CardBorder),BorderThickness=new Thickness(1),
                CornerRadius=new CornerRadius(6),Padding=M(6,1.5,6,1.5),
                Margin=M(7,0,0,0),VerticalAlignment=VerticalAlignment.Center
            };
            pill.Child=Txt(text,11,fg,true);
            return pill;
        }
        FrameworkElement TogglePill(bool on){
            var track=new Border{Width=34,Height=18,CornerRadius=new CornerRadius(9),
                Background=B(on?Accent:GaugeRail),Padding=new Thickness(2),VerticalAlignment=VerticalAlignment.Center};
            var knob=new Border{Width=14,Height=14,CornerRadius=new CornerRadius(7),Background=B(on?Tick:Ink),
                HorizontalAlignment=on?HorizontalAlignment.Right:HorizontalAlignment.Left};
            track.Child=knob;
            return track;
        }
        // Calm monochrome-first semantic palette: healthy stays frosted platinum/obsidian,
        // lighting up vividly in amber or red only when fast-burning, low, or stale.
        PanelTone HealthTone(double ratio,bool stale,PanelTone normal=BarCalm,bool fastPace=false){
            if(stale)return Amber;
            if(ratio<0)return Dim;
            if(ratio<10)return Danger;
            if(ratio<25||fastPace)return Amber;
            return normal;
        }
        static bool IsFastPace(string paceHint)=>!string.IsNullOrEmpty(paceHint)&&(paceHint.Contains("偏快")||paceHint.Contains("耗尽"));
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
            long days=(long)Math.Max(1,Math.Round((resetMs-now)/86400000.0));
            if(days<=7)return days+" 天后重置";
            return Snapshot.Local(resetMs,"MM/dd HH:mm")+" 重置";
        }
        static string ShortReset(double resetMs,long now){
            if(resetMs<=0)return "";
            if(resetMs<=now)return "已到期";
            long min=Math.Max(1,(long)((resetMs-now)/60000));
            if(min<60)return min+" 分钟后重置";
            long hr=min/60;
            if(hr<24)return hr+"h 后重置";
            var resetLocal=DateTimeOffset.FromUnixTimeMilliseconds((long)resetMs).ToLocalTime().Date;
            var todayLocal=DateTimeOffset.FromUnixTimeMilliseconds(now).ToLocalTime().Date;
            if(resetLocal==todayLocal.AddDays(1))return "明天重置";
            long days=(long)Math.Max(1,Math.Round((resetMs-now)/86400000.0));
            return days+" 天后重置";
        }

        FrameworkElement Glyph(string name,PanelTone color,double size=16){
            string d;
            switch(name){
                case "refresh":d="M20 10A8.3 8.3 0 0 0 5 6L3 9M3 4V9H8 M4 14A8.3 8.3 0 0 0 19 18L21 15 M21 20V15H16";break;
                case "stop":d="M8.5 7H15.5A1.5 1.5 0 0 1 17 8.5V15.5A1.5 1.5 0 0 1 15.5 17H8.5A1.5 1.5 0 0 1 7 15.5V8.5A1.5 1.5 0 0 1 8.5 7Z";break;
                case "settings":d="M12 15A3 3 0 1 0 12 9A3 3 0 1 0 12 15Z M10.5 2.5H13.5L14.1 5.0L15.9 5.8L18.1 4.4L19.6 5.9L18.2 8.1L19.0 9.9L21.5 10.5V13.5L19.0 14.1L18.2 15.9L19.6 18.1L18.1 19.6L15.9 18.2L14.1 19.0L13.5 21.5H10.5L9.9 19.0L8.1 18.2L5.9 19.6L4.4 18.1L5.8 15.9L5.0 14.1L2.5 13.5V10.5L5.0 9.9L5.8 8.1L4.4 5.9L5.9 4.4L8.1 5.8L9.9 5.0Z";break;
                case "style_control":d="M4 7H20 M4 12H20 M4 17H14";break;
                case "style_ring":d="M12 3A9 9 0 1 1 5.6 18.4 M12 7A5 5 0 1 1 8.5 15.5";break;
                case "style_bento":d="M4 5.5A1.5 1.5 0 0 1 5.5 4H18.5A1.5 1.5 0 0 1 20 5.5V10.5A1.5 1.5 0 0 1 18.5 12H5.5A1.5 1.5 0 0 1 4 10.5Z M4 15.5A1.5 1.5 0 0 1 5.5 14H10.5A1.5 1.5 0 0 1 12 15.5V18.5A1.5 1.5 0 0 1 10.5 20H5.5A1.5 1.5 0 0 1 4 18.5Z M14.5 14H18.5A1.5 1.5 0 0 1 20 15.5V18.5A1.5 1.5 0 0 1 18.5 20H14.5A1.5 1.5 0 0 1 14 18.5V15.5A1.5 1.5 0 0 1 14.5 14Z";break;
                case "next":d="M9 5L16 12 9 19";break;
                case "back":d="M14 5L7 12 14 19";break;
                case "gemini":d="M12 1 C13 8 16 11 23 12 C16 13 13 16 12 23 C11 16 8 13 1 12 C8 11 11 8 12 1 Z";break;
                case "tick":d="M5 12L10 17L19 6";break;
                case "cloud":d="M7 19H18A4.6 4.6 0 0 0 18 10A7 7 0 0 0 4.5 10A4.8 4.8 0 0 0 7 19Z";break;
                case "user":d="M12 12A4 4 0 1 0 12 4A4 4 0 1 0 12 12Z M5 20A7 7 0 0 1 19 20";break;
                case "startup":d="M12 3V12 M18.4 6.6A9 9 0 1 1 5.6 6.6";break;
                case "strip":d="M4 9H20A3 3 0 0 1 20 15H4A3 3 0 0 1 4 9Z";break;
                case "bell":d="M18 8A6 6 0 0 0 6 8C6 15 3 17 3 17H21C21 17 18 15 18 8 M13.7 21A2 2 0 0 1 10.3 21";break;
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
        FrameworkElement BrandMark(double size=18){
            const string backD="M53.6 17.8 Q55.0 14.0 56.4 17.8 L62.1 33.1 Q63.8 37.9 68.9 38.1 L85.2 38.7 Q89.2 38.9 86.0 41.4 L73.3 51.5 Q69.3 54.6 70.6 59.5 L75.1 75.2 Q76.2 79.1 72.8 76.9 L59.2 67.8 Q55.0 65.0 50.8 67.8 L37.2 76.9 Q33.8 79.1 34.9 75.2 L39.4 59.5 Q40.7 54.6 36.7 51.5 L24.0 41.4 Q20.8 38.9 24.8 38.7 L41.1 38.1 Q46.2 37.9 47.9 33.1 Z";
            const string frontD="M43.6 22.8 Q45.0 19.0 46.4 22.8 L52.1 38.1 Q53.8 42.9 58.9 43.1 L75.2 43.7 Q79.2 43.9 76.0 46.4 L63.3 56.5 Q59.3 59.6 60.6 64.5 L65.1 80.2 Q66.2 84.1 62.8 81.9 L49.2 72.8 Q45.0 70.0 40.8 72.8 L27.2 81.9 Q23.8 84.1 24.9 80.2 L29.4 64.5 Q30.7 59.6 26.7 56.5 L14.0 46.4 Q10.8 43.9 14.8 43.7 L31.1 43.1 Q36.2 42.9 37.9 38.1 Z";
            if(!icons.TryGetValue("brand_b",out var gb)){gb=Geometry.Parse(backD);gb.Freeze();icons["brand_b"]=gb;}
            if(!icons.TryGetValue("brand_f",out var gf)){gf=Geometry.Parse(frontD);gf.Freeze();icons["brand_f"]=gf;}
            var c=new Canvas{Width=100,Height=100};
            c.Children.Add(new Path{Data=gb,Fill=B(Accent),Opacity=0.62});
            c.Children.Add(new Path{Data=gf,Fill=B(Ink)});
            return new Viewbox{Width=size,Height=size,Child=c,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        }

        Border Button(UIElement content,string description,Action run,PanelTone? bg=null,CornerRadius? radius=null){
            var normal=bg.HasValue?B(bg.Value):Brushes.Transparent;
            var border=new Border{Child=content,Cursor=Cursors.Hand,ToolTip=description,
                CornerRadius=radius??new CornerRadius(10),Focusable=true,Background=normal};
            AutomationProperties.SetName(border,description);
            border.MouseEnter+=(s,e)=>border.Background=B(Hover);
            border.MouseLeave+=(s,e)=>border.Background=border.IsKeyboardFocused?B(Hover):normal;
            border.GotKeyboardFocus+=(s,e)=>border.Background=B(Hover);
            border.LostKeyboardFocus+=(s,e)=>border.Background=normal;
            border.MouseLeftButtonUp+=(s,e)=>{e.Handled=true;run();};
            border.KeyDown+=(s,e)=>{if(e.Key==Key.Enter||e.Key==Key.Space){e.Handled=true;run();}};
            return border;
        }
        Border ActionIcon(string key,string hint,Action fn,PanelTone color=Sub,string autoName=null){
            var g=(FrameworkElement)Glyph(key,color,16);g.HorizontalAlignment=HorizontalAlignment.Center;
            var b=Button(g,autoName??hint,fn,null,new CornerRadius(8));
            b.ToolTip=hint;
            b.Width=28;b.Height=28;b.VerticalAlignment=VerticalAlignment.Center;return b;
        }

        internal Panel(){
            body=surfaceBody;
            SetTheme(true,false);
            Title="Laniakea";ShowInTaskbar=false;Topmost=true;ResizeMode=ResizeMode.NoResize;
            WindowStyle=WindowStyle.None;AllowsTransparency=true;Background=Brushes.Transparent;
            Width=PanelWidth;Height=440;FontFamily=new FontFamily("Segoe UI Variable, Segoe UI, Microsoft YaHei UI, Microsoft YaHei");
            UseLayoutRounding=true;SnapsToDevicePixels=true;
            TextOptions.SetTextFormattingMode(this,TextFormattingMode.Ideal);
            TextOptions.SetTextRenderingMode(this,TextRenderingMode.ClearType);

            var inner=new DockPanel{Margin=M(14,2,14,4)};
            DockPanel.SetDock(header,Dock.Top);DockPanel.SetDock(footer,Dock.Bottom);
            inner.Children.Add(header);inner.Children.Add(footer);
            scroll.Content=body;inner.Children.Add(scroll);

            host.Children.Add(new Border{Background=B(Surface),CornerRadius=new CornerRadius(20),
                Margin=new Thickness(8),Effect=new DropShadowEffect{BlurRadius=18,Opacity=.46,ShadowDepth=5,Color=Colors.Black}});
            var shell=new Border{Background=B(Surface),BorderBrush=B(Outline),BorderThickness=new Thickness(1),
                CornerRadius=new CornerRadius(20),Child=inner,Margin=new Thickness(8)};
            host.Children.Add(shell);Content=host;
            Deactivated+=(s,e)=>{if(IsVisible&&!Configuring)Hide();};
            IsVisibleChanged+=(s,e)=>{
                if(IsVisible)return;
                HiddenAt=Snapshot.Clock;
                if(setup==SetupPage.Cloud&&CloudBusy?.Invoke()!=true)ReturnToBoard();
            };
            PreviewKeyDown+=(s,e)=>{
                if(Configuring){
                    if(e.Key==Key.Escape){SetupBack();e.Handled=true;}
                    else if(setup==SetupPage.Home&&!welcome&&(e.Key==Key.Left||e.Key==Key.Right)&&
                            Keyboard.Modifiers==ModifierKeys.None&&!(e.OriginalSource is TextBoxBase)){
                        setupTab=setupTab==SetupTab.General?SetupTab.Resources:SetupTab.General;
                        SetupView(SetupPage.Home);
                        e.Handled=true;
                    }
                    return;
                }
                if(e.Key==Key.Escape){if(page>0)Back();else Hide();e.Handled=true;}
                else if((e.Key==Key.Left||e.Key==Key.Right)&&Keyboard.Modifiers==ModifierKeys.None&&
                        !(e.OriginalSource is TextBoxBase)){
                    StepTab(e.Key==Key.Right?1:-1);e.Handled=true;
                }
            };
            scroll.PreviewMouseWheel+=(s,e)=>{scroll.ScrollToVerticalOffset(scroll.VerticalOffset-e.Delta*.62);e.Handled=true;};
            scroll.Resources["ThumbBrush"]=new SolidColorBrush(brushes[Outline].Color);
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

        List<string> VisibleTabs(){
            var list=new List<string>();
            if(EnabledSources.MultiPlatform())list.Add("overview");
            if(EnabledSources.Any(Sources.GoogleTab))list.Add("google");
            if(EnabledSources.Any(Sources.ChatTab))list.Add("chatgpt");
            if(EnabledSources.Any(Sources.Claude))list.Add("claude");
            return list;
        }
        string ResolveTab(string desired){
            var tabs=VisibleTabs();
            if(tabs.Count==0)return "google";
            if(tabs.Contains(desired))return desired;
            if(tabs.Contains("overview"))return "overview";
            return tabs[0];
        }
        void StepTab(int delta){
            var tabs=VisibleTabs();
            if(tabs.Count<=1)return;
            int idx=tabs.IndexOf(activeTab);
            if(idx<0)idx=0;
            int nextIdx=(idx+delta+tabs.Count)%tabs.Count;
            SelectTab(tabs[nextIdx]);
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
            string nextTab=ResolveTab(activeTab);
            if(nextTab!=activeTab||(page!=0&&!EnabledSources.Any(page==7?Sources.Grants:
                    page<=2?Sources.Google:Sources.Codex))){
                activeTab=nextTab;
                Navigate(0);
            }else Draw();
        }
        internal void Switch(bool useChat)=>SelectTab(useChat?"chatgpt":"google");
        internal void SelectTab(string tabId){
            if(Configuring)return;
            string resolved=ResolveTab(tabId);
            if(tabId!=resolved&&(tabId=="chatgpt"||tabId=="google"||tabId=="claude"||tabId=="overview")){
                if(VisibleTabs().Contains(activeTab))return;
            }
            bool changed=activeTab!=resolved;
            activeTab=resolved;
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
            dynamicHeight=Math.Min(656,Math.Max(220,Math.Ceiling(surfaceBody.DesiredSize.Height)+header.Height+footer.Height+28));
            Height=dynamicHeight;
            scroll.VerticalScrollBarVisibility=dynamicHeight>=656?ScrollBarVisibility.Auto:ScrollBarVisibility.Hidden;
            if(IsVisible)Place(false);
        }

        // Pure Apple SegmentedControl pill — calm, legible, zero noisy micro-bars.
        Border SegmentTab(string label,bool active,Action run,string name,bool compact=false){
            var t=Txt(label,compact?11.5:12,active?Ink:Sub,active);
            t.HorizontalAlignment=HorizontalAlignment.Center;
            t.VerticalAlignment=VerticalAlignment.Center;
            t.Margin=M(compact?7:9,0,compact?7:9,0);
            var b=Button(t,name,run,active?(PanelTone?)SegmentActive:null,new CornerRadius(7));
            b.Height=26;
            if(active){b.BorderBrush=B(CardBorder);b.BorderThickness=new Thickness(1);}
            return b;
        }
        bool AnyBusy=>Running||ChatBusy||GrantBusy||ClaudeBusy;
        void Header(){
            header.Children.Clear();
            header.Height=52;
            var row=Put(header,Row(52,-1,0));
            var tabs=VisibleTabs();
            if(page!=0){
                var left=Put(row,Row(52,32,-1));
                Put(left,ActionIcon("back","返回",Back));
                string name=page==1?"Gemini API 限额":page==2?"AI Studio 与 Cloud":page==7?"API 赠金":"Codex 用量统计";
                Put(left,Txt(name,14,Ink,true),1).Margin=M(4,0,0,0);
            }else if(tabs.Count>1){
                bool compact=tabs.Count>=4;
                var left=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
                var badge=new Border{
                    Width=28,Height=28,CornerRadius=new CornerRadius(9),
                    Background=B(Card),BorderBrush=B(CardBorder),BorderThickness=new Thickness(1),
                    Margin=M(0,0,7,0),Child=BrandMark(16),Cursor=Cursors.Hand,ToolTip="Laniakea 总览"
                };
                badge.MouseLeftButtonUp+=(s,e)=>{e.Handled=true;SelectTab("overview");};
                left.Children.Add(badge);

                var pill=new Border{
                    Background=B(ControlBg),BorderBrush=B(CardBorder),BorderThickness=new Thickness(1),
                    CornerRadius=new CornerRadius(10),Padding=new Thickness(2),
                    HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Center
                };
                var sp=new StackPanel{Orientation=Orientation.Horizontal};
                for(int i=0;i<tabs.Count;i++){
                    string id=tabs[i];
                    Border tabBtn;
                    if(id=="overview")tabBtn=SegmentTab("总览",activeTab=="overview",()=>SelectTab("overview"),"切换到总览",compact);
                    else if(id=="google")tabBtn=SegmentTab("Google",activeTab=="google",()=>SelectTab("google"),"切换到 Google",compact);
                    else if(id=="chatgpt")tabBtn=SegmentTab("ChatGPT",activeTab=="chatgpt",()=>SelectTab("chatgpt"),"切换到 ChatGPT",compact);
                    else tabBtn=SegmentTab("Claude",activeTab=="claude",()=>SelectTab("claude"),"切换到 Claude",compact);
                    if(i>0)tabBtn.Margin=M(2,0,0,0);
                    sp.Children.Add(tabBtn);
                }
                pill.Child=sp;
                left.Children.Add(pill);
                Put(row,left);
            }else{
                var brand=Row(52,32,-1);
                var badge=new Border{
                    Width=26,Height=26,CornerRadius=new CornerRadius(8),
                    Background=B(Card),BorderBrush=B(CardBorder),BorderThickness=new Thickness(1),
                    Child=BrandMark(15),VerticalAlignment=VerticalAlignment.Center
                };
                Put(brand,badge);
                string title=activeTab=="claude"?"Claude":activeTab=="chatgpt"?"ChatGPT":"Laniakea";
                Put(brand,Txt(title,14,Ink,true),1).Margin=M(4,0,0,0);
                Put(row,brand);
            }
            var actions=Put(row,Row(52,0,0,0),1,true);
            int col=0;
            if(page==0&&EnabledSources!=Sources.None){
                string styleGlyph=uiStyle=="control"?"style_control":uiStyle=="ring"?"style_ring":"style_bento";
                string styleTip="切换界面风格 · 当前："+StyleName(uiStyle)+"\n点击切换：控制中心 / 精密星环 / 焦点看板";
                var styleBtn=ActionIcon(styleGlyph,styleTip,CycleStyle,Sub,"切换界面风格");
                styleBtn.Margin=M(0,0,2,0);
                Put(actions,styleBtn,col++);
            }
            if(EnabledSources!=Sources.None){
                if(activeTab=="overview"){
                    string hint=AnyBusy?"停止全部刷新":"立即刷新全部额度";
                    Put(actions,ActionIcon(AnyBusy?"stop":"refresh",hint,()=>RefreshAll?.Invoke(),AnyBusy?Amber:Sub),col++);
                }else if(activeTab=="claude"){
                    string hint=ClaudeBusy?"正在查询 Claude，点击停止":"立即刷新 Claude 额度"+
                        (ClaudeDue>0?"\n下次刷新  "+Snapshot.Local(ClaudeDue,"MM/dd HH:mm"):"");
                    Put(actions,ActionIcon(ClaudeBusy?"stop":"refresh",hint,()=>ClaudeRefresh?.Invoke(),ClaudeBusy?Amber:Sub),col++);
                }else if(activeTab=="chatgpt"&&(page==7||!EnabledSources.Any(Sources.Codex))){
                    Put(actions,ActionIcon(GrantBusy?"stop":"refresh",GrantBusy?"停止账单查询":"查询组织赠金",
                        ()=>QueryGrants?.Invoke(),GrantBusy?Amber:Sub),col++);
                }else if(activeTab=="chatgpt"){
                    string hint=string.IsNullOrEmpty(ChatHint)?(ChatBusy?"停止刷新":"立即刷新 ChatGPT 额度"):ChatHint;
                    Put(actions,ActionIcon(ChatBusy?"stop":"refresh",hint,()=>ChatRefresh?.Invoke(),ChatBusy?Amber:Sub),col++);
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
                    },Running||WebPaused?Amber:Sub),col++);
                }
            }
            if(page==0){
                var gear=ActionIcon("settings","设置",()=>ShowSettings?.Invoke());
                gear.Margin=M(2,0,0,0);
                Put(actions,gear,col);
            }
        }

        void GroupTitle(string title,double top=8){
            var t=Txt(title,11.5,Sub,true);
            t.Margin=M(2,top,2,5);
            body.Children.Add(t);
        }
        FrameworkElement BarTrack(double ratio,PanelTone tone,double height=5,double paceMark=-1){
            bool showPace=paceMark>1&&paceMark<99;
            var box=new Grid{Height=showPace?height+6:height,VerticalAlignment=VerticalAlignment.Center};
            var track=new Border{Height=height,CornerRadius=new CornerRadius(height/2),Background=B(GaugeRail),VerticalAlignment=VerticalAlignment.Center};
            if(ratio>0){
                var pct=Math.Min(ratio,100);
                var fill=Row(height,-pct,-(100-pct));
                if(pct>=100)fill.ColumnDefinitions[1].Width=new GridLength(0);
                Put(fill,new Border{Background=B(tone),CornerRadius=new CornerRadius(height/2)});
                track.Child=fill;
            }
            box.Children.Add(track);
            if(showPace){
                var markerGrid=Row(height+6,-paceMark,-(100-paceMark));
                markerGrid.IsHitTestVisible=false;
                var tick=new Border{
                    Width=2,Height=height+6,CornerRadius=new CornerRadius(1),
                    Background=B(PaceMarker),HorizontalAlignment=HorizontalAlignment.Right,
                    VerticalAlignment=VerticalAlignment.Center,Margin=M(0,0,-1,0)
                };
                Put(markerGrid,tick,0);
                box.Children.Add(markerGrid);
            }
            return box;
        }
        // Precision Apple-Watch / Telemetry radial ring gauge with optional radial Pace tick.
        FrameworkElement RadialRing(double ratio,double paceMark,PanelTone tone,double diameter=46,double thickness=4.2,bool showText=true,bool stale=false){
            var root=new Grid{Width=diameter,Height=diameter,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};
            var canvas=new Canvas{Width=diameter,Height=diameter};
            double cx=diameter/2.0, cy=diameter/2.0;
            double rad=(diameter-thickness)/2.0-1.5;

            var bgRing=new Ellipse{
                Width=rad*2,Height=rad*2,
                Stroke=B(GaugeRail),StrokeThickness=thickness
            };
            Canvas.SetLeft(bgRing,cx-rad);Canvas.SetTop(bgRing,cy-rad);
            canvas.Children.Add(bgRing);

            if(ratio>0){
                double pct=Math.Min(100,ratio);
                if(pct>=99.5){
                    var full=new Ellipse{Width=rad*2,Height=rad*2,Stroke=B(tone),StrokeThickness=thickness};
                    Canvas.SetLeft(full,cx-rad);Canvas.SetTop(full,cy-rad);
                    canvas.Children.Add(full);
                }else{
                    double startAngle=-Math.PI/2.0;
                    double endAngle=startAngle+pct/100.0*2.0*Math.PI;
                    var p0=new Point(cx+rad*Math.Cos(startAngle),cy+rad*Math.Sin(startAngle));
                    var p1=new Point(cx+rad*Math.Cos(endAngle),cy+rad*Math.Sin(endAngle));
                    var seg=new ArcSegment(p1,new Size(rad,rad),0,pct>50.0,SweepDirection.Clockwise,true);
                    var fig=new PathFigure(p0,new PathSegment[]{seg},false);
                    var geo=new PathGeometry(new[]{fig});
                    canvas.Children.Add(new Path{
                        Data=geo,Stroke=B(tone),StrokeThickness=thickness,
                        StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round
                    });
                }
            }

            if(paceMark>1&&paceMark<99){
                double pa=(-90.0+paceMark*3.6)*Math.PI/180.0;
                double rInner=Math.Max(2,rad-thickness*0.9);
                double rOuter=rad+thickness*0.9;
                canvas.Children.Add(new Line{
                    X1=cx+rInner*Math.Cos(pa),Y1=cy+rInner*Math.Sin(pa),
                    X2=cx+rOuter*Math.Cos(pa),Y2=cy+rOuter*Math.Sin(pa),
                    Stroke=B(PaceMarker),StrokeThickness=1.8,
                    StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round
                });
            }

            root.Children.Add(canvas);
            if(showText){
                string label=ratio>=0?(stale?"~":"")+Snapshot.Num(Math.Round(ratio,0))+"%":"—";
                var txt=Txt(label,diameter>=44?11.5:10,ratio>=0?(tone==BarCalm?Ink:tone):Dim,true);
                txt.HorizontalAlignment=HorizontalAlignment.Center;
                txt.VerticalAlignment=VerticalAlignment.Center;
                root.Children.Add(txt);
            }
            return root;
        }
        FrameworkElement CompactGauge(string span,Reading r,PanelTone normal=BarCalm){
            double pace=r.Valid&&!r.Old&&r.ResetAt>0&&r.Minutes>0?QuotaAlerts.PaceMark(r.ResetAt,r.Minutes,data.Now):-1;
            string pHint=pace>0?QuotaAlerts.PaceHint(r.Ratio,r.ResetAt,r.Minutes,data.Now):"";
            PanelTone color=HealthTone(r.Ratio,r.Old,normal,IsFastPace(pHint));
            string tip=r.Hint+(pHint!=""?"\n消耗节奏  "+pHint:"");
            var stack=new StackPanel{ToolTip=tip};
            var top=Row(20,0,-1);
            Put(top,Txt(span,11.5,Sub));
            Put(top,Txt(r.Valid?(r.Old?"~":"")+r.Text:"—",12.5,r.Valid?(color==BarCalm?Ink:color):Dim,true),1,true);
            stack.Children.Add(top);
            var track=BarTrack(r.Valid?r.Ratio:-1,color,4.5,pace);
            track.Margin=M(0,pace>0?1:3,0,0);
            stack.Children.Add(track);
            return stack;
        }
        FrameworkElement MeterRow(string name,Reading shortR,Reading weekR){
            var stack=new StackPanel{Margin=M(14,8,14,9)};
            stack.Children.Add(Txt(name,13,Ink,true));
            var cols=Row(30,-1,14,-1);cols.Margin=M(0,4,0,0);
            Put(cols,CompactGauge("5h",shortR),0);
            Put(cols,CompactGauge("每周",weekR),2);
            stack.Children.Add(cols);
            return stack;
        }

        string AutomaticStatus(Reading reading){
            if(reading.Reason!=""&&reading.Reason!="待查询")return reading.Reason;
            return WebPaused?"自动刷新已暂停":ActiveGroup=="common"?"刷新中…":"等待自动刷新";
        }
        FrameworkElement BalanceCell(string title,string id){
            var r=data.Web(id);
            var stack=new StackPanel{Margin=M(12,7,12,7),ToolTip=r.Valid?r.Hint:AutomaticStatus(r)};
            stack.Children.Add(Txt(title,11.5,Sub));
            var valRow=Row(22,0,-1);valRow.Margin=M(0,2,0,0);
            Put(valRow,Txt(r.Valid?(r.Old?"~":"")+r.Text:"—",r.Valid&&r.Text.Length>9?13:15.5,r.Old?Amber:r.Valid?Ink:Dim,true));
            if(r.Valid&&r.Unit.Length>0)Put(valRow,Txt(r.Unit,11.5,Sub),1).Margin=M(4,2);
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
                    var row=Row(24,12,-1,0);
                    Put(row,Dot(dotColor));
                    Put(row,Txt(shown,12,WebPaused?Amber:Sub),1);
                    bool resume=WebPaused&&!Running;
                    if(resume)Put(row,Txt("恢复",12,Accent,true),2,true);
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
                    MeterRow("Gemini",m[4],m[5]),
                    MeterRow("Claude / GPT",m[6],m[7])));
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
            var sRow=Row(36,0,-1);sRow.Margin=M(14,0,14,0);
            Put(sRow,Txt("Google One",12.5,Ink,true));
            Put(sRow,Txt(storage.Valid?(storage.Old?"上次剩余 ":"剩余 ")+storage.Label:"—",12,storage.Old?Amber:storage.Valid?Sub:Dim),1,true);
            sRow.ToolTip=storage.Valid?storage.Hint:AutomaticStatus(storage);
            body.Children.Add(CardGroup(grid,sRow));

            var links=Row(38,-1,8,-1);links.Margin=M(0,8,0,2);
            var api=data.Project("limits");
            string apiBrief=data.Rows.Length>0?data.Rows.Length+" 项":Snapshot.State(J.Str(api,"state"));
            if(apiBrief=="待查询")apiBrief="按需查询";
            Put(links,SmallLinkCard("Gemini API",apiBrief,"Gemini API · 查看详情",()=>Navigate(1)));
            var list=Others.Select(x=>data.Web(x[0])).ToList();int reported=list.Count(r=>r.Valid);
            string studioBrief=reported>0?reported+" 项":"按需查询";
            Put(links,SmallLinkCard("AI Studio",studioBrief,"其他额度 · 查看详情",()=>Navigate(2)),2);
            body.Children.Add(links);
        }
        Border SmallLinkCard(string title,string badge,string name,Action action){
            var row=Row(38,-1,0,14);row.Margin=M(12,0,10,0);
            Put(row,Txt(title,12.5,Ink,true));
            Put(row,Txt(badge,11.5,Sub),1,true).Margin=M(0,0,4,0);
            Put(row,Glyph("next",Dim,12),2,true);
            var card=Button(row,name,action,Card,new CornerRadius(12));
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
                Put(row,Txt(r.Valid?(r.Old?"上次剩余 ":"剩余 ")+r.Label:r.Reason,12,r.Old?Amber:r.Valid?Ink:Sub),1,true);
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
            var filterBtn=Button(filter,filter.Text,()=>{onlyAvailable=!onlyAvailable;scroll.ScrollToTop();Draw();},Card,new CornerRadius(8));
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
