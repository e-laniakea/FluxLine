using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using Forms=System.Windows.Forms;
using D=System.Collections.Generic.Dictionary<string,object>;

namespace FluxLine {
    // Draggable always-on-top compact floating pill (Option D).
    // Displays live remaining % per enabled platform with zero-click glanceability.
    internal sealed class StripWindow:Window {
        internal Action<string> OpenBoard;
        internal Action RefreshAll,HideRequested;
        internal Action<double,double> PositionChanged;

        readonly Border pill=new Border{
            CornerRadius=new CornerRadius(16),
            BorderThickness=new Thickness(1),
            Padding=new Thickness(9,4,6,4),
            SnapsToDevicePixels=true
        };
        readonly StackPanel row=new StackPanel{
            Orientation=Orientation.Horizontal,
            VerticalAlignment=VerticalAlignment.Center
        };
        readonly Dictionary<string,SolidColorBrush> brushes=new Dictionary<string,SolidColorBrush>();
        readonly Geometry refreshShape,stopShape;

        bool darkTheme=true,contrastTheme,positioned,dragging,mouseDown;
        System.Drawing.Point dragStartScreen;
        double origLeft,origTop;
        string pendingTab;

        Brush B(string key)=>brushes[key];

        internal StripWindow(){
            refreshShape=Geometry.Parse("M20 10A8.3 8.3 0 0 0 5 6L3 9M3 4V9H8 M4 14A8.3 8.3 0 0 0 19 18L21 15 M21 20V15H16");
            refreshShape.Freeze();
            stopShape=Geometry.Parse("M8.5 7H15.5A1.5 1.5 0 0 1 17 8.5V15.5A1.5 1.5 0 0 1 15.5 17H8.5A1.5 1.5 0 0 1 7 15.5V8.5A1.5 1.5 0 0 1 8.5 7Z");
            stopShape.Freeze();

            SetTheme(true,false);
            Title="FluxLine 悬浮条";
            ShowInTaskbar=false;
            Topmost=true;
            ResizeMode=ResizeMode.NoResize;
            WindowStyle=WindowStyle.None;
            AllowsTransparency=true;
            Background=Brushes.Transparent;
            SizeToContent=SizeToContent.WidthAndHeight;
            FontFamily=new FontFamily("Segoe UI Variable, Segoe UI, Microsoft YaHei UI, Microsoft YaHei");
            UseLayoutRounding=true;
            SnapsToDevicePixels=true;
            TextOptions.SetTextFormattingMode(this,TextFormattingMode.Ideal);
            TextOptions.SetTextRenderingMode(this,TextRenderingMode.ClearType);

            pill.Child=row;
            pill.Effect=new DropShadowEffect{BlurRadius=12,Opacity=0.35,ShadowDepth=2,Color=Colors.Black};
            var outer=new Grid{Margin=new Thickness(6)};
            outer.Children.Add(pill);
            Content=outer;

            var ctx=new ContextMenu();
            var mOpen=new MenuItem{Header="打开看板"};mOpen.Click+=(s,e)=>OpenBoard?.Invoke(null);
            var mRef=new MenuItem{Header="立即刷新"};mRef.Click+=(s,e)=>RefreshAll?.Invoke();
            var mHide=new MenuItem{Header="隐藏悬浮条"};mHide.Click+=(s,e)=>HideRequested?.Invoke();
            ctx.Items.Add(mOpen);ctx.Items.Add(mRef);ctx.Items.Add(new Separator());ctx.Items.Add(mHide);
            pill.ContextMenu=ctx;

            pill.MouseLeftButtonDown+=OnPillDown;
            pill.MouseMove+=OnPillMove;
            pill.MouseLeftButtonUp+=OnPillUp;
            pill.LostMouseCapture+=(s,e)=>{mouseDown=false;dragging=false;};
        }

        internal void SetTheme(bool dark,bool highContrast){
            darkTheme=dark;contrastTheme=highContrast;
            Color paper=SystemColors.WindowColor,ink=SystemColors.WindowTextColor;
            void Set(string k,int n,int d,Color hc,byte alpha=255){
                int rgb=dark?n:d;
                var c=highContrast?hc:Color.FromArgb(alpha,(byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb);
                if(!brushes.TryGetValue(k,out var b)||b.IsFrozen)brushes[k]=new SolidColorBrush(c);
                else if(b.Color!=c)b.Color=c;
            }
            Set("bg",     0x16181F,0xFFFFFF,paper,244);
            Set("border", 0x333846,0xD4D8E2,ink);
            Set("hover",  0x282D38,0xECEFF5,paper);
            Set("div",    0x2E3340,0xE2E5EE,ink);
            Set("ink",    0xF4F6FA,0x14161B,ink);
            Set("sub",    0x9CA3B2,0x525866,ink);
            Set("dim",    0x6E7687,0x7A8291,ink);
            Set("good",   0xE5E7EB,0x181B22,ink);
            Set("mid",    0xE5E7EB,0x181B22,ink);
            Set("amber",  0xFBBF24,0xD97706,ink);
            Set("danger", 0xF87171,0xDC2626,ink);
            Set("claude", 0xE5E7EB,0x181B22,ink);

            pill.Background=B("bg");
            pill.BorderBrush=B("border");
        }
        internal void SetStyle(string style){
            pill.CornerRadius=new CornerRadius(style=="bento"?12:16);
        }

        string HealthKey(double ratio,bool stale,bool fast){
            if(stale)return "amber";
            if(ratio<0)return "dim";
            if(ratio<10)return "danger";
            if(ratio<25||fast)return "amber";
            return "ink";
        }
        static bool FastWindow(D raw,long now,bool isClaude){
            var wins=isClaude?ClaudeClient.Windows(raw):ChatUsage.Windows(raw);
            foreach(var w in wins){
                if(isClaude?ClaudeClient.Expired(w,now):ChatUsage.Expired(w,now))continue;
                string hint=QuotaAlerts.PaceHint(100-J.Num(w,"used"),J.Num(w,"resetAt"),J.Int(w,"minutes"),now);
                if(hint.Contains("偏快")||hint.Contains("耗尽"))return true;
            }
            return false;
        }

        UIElement Grip(){
            var grid=new Grid{Width=8,Height=12,Margin=new Thickness(0,0,7,0),VerticalAlignment=VerticalAlignment.Center,Cursor=Cursors.SizeAll};
            for(int r=0;r<3;r++)for(int c=0;c<2;c++){
                var dot=new Ellipse{Width=2,Height=2,Fill=B("dim"),HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top,
                    Margin=new Thickness(c*4,r*4+1,0,0)};
                grid.Children.Add(dot);
            }
            return grid;
        }

        UIElement Chip(string code,string value,string toneKey,string tabId,string tooltip){
            var sp=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
            if(toneKey=="amber"||toneKey=="danger"){
                sp.Children.Add(new Ellipse{Width=6,Height=6,Fill=B(toneKey),VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,5,0)});
            }
            var lbl=new TextBlock{Text=code,FontSize=11,FontWeight=FontWeights.SemiBold,Foreground=B(toneKey=="amber"||toneKey=="danger"?toneKey:"sub"),
                VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,4,0)};
            var val=new TextBlock{Text=value,FontSize=12.5,FontWeight=FontWeights.SemiBold,Foreground=B(toneKey),
                VerticalAlignment=VerticalAlignment.Center};
            Typography.SetNumeralAlignment(val,FontNumeralAlignment.Tabular);
            sp.Children.Add(lbl);sp.Children.Add(val);
            var chip=new Border{Child=sp,Padding=new Thickness(5,2,5,2),CornerRadius=new CornerRadius(8),
                Background=Brushes.Transparent,Cursor=Cursors.Hand,ToolTip=tooltip,Tag=tabId};
            AutomationProperties.SetName(chip,tooltip);
            chip.MouseEnter+=(s,e)=>chip.Background=B("hover");
            chip.MouseLeave+=(s,e)=>chip.Background=Brushes.Transparent;
            return chip;
        }

        UIElement RefreshButton(bool busy){
            var c=new Canvas{Width=24,Height=24};
            c.Children.Add(new Path{
                Data=busy?stopShape:refreshShape,
                Stroke=B(busy?"amber":"sub"),
                Fill=busy?B("amber"):null,
                StrokeThickness=busy?1:2,
                StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,StrokeLineJoin=PenLineJoin.Round
            });
            var vb=new Viewbox{Width=13,Height=13,Child=c,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
            var btn=new Border{Width=22,Height=22,CornerRadius=new CornerRadius(11),Child=vb,
                Background=Brushes.Transparent,Cursor=Cursors.Hand,ToolTip=busy?"刷新中":"立即刷新全部",Tag="refresh"};
            AutomationProperties.SetName(btn,busy?"刷新中":"悬浮条刷新");
            btn.MouseEnter+=(s,e)=>btn.Background=B("hover");
            btn.MouseLeave+=(s,e)=>btn.Background=Brushes.Transparent;
            btn.MouseLeftButtonDown+=(s,e)=>{e.Handled=true;};
            btn.MouseLeftButtonUp+=(s,e)=>{e.Handled=true;RefreshAll?.Invoke();};
            return btn;
        }

        internal void UpdateStrip(Snapshot snap,Sources enabled,bool busy){
            row.Children.Clear();
            row.Children.Add(Grip());

            var items=new List<UIElement>();
            if(enabled.Any(Sources.Claude)){
                bool st=false;
                double v=snap!=null?snap.ClaudeRemaining(enabled,out st):-1;
                bool fast=snap!=null&&!st&&FastWindow(J.Obj(snap.Raw,"claude"),snap.Now,true);
                string txt=v>=0?(st?"~":"")+Snapshot.Num(Math.Round(v,0))+"%":"—";
                items.Add(Chip("CL",txt,HealthKey(v,st,fast),"claude","Claude 剩余 "+txt+" · 点击打开"));
            }
            if(enabled.Any(Sources.ChatTab)){
                if(enabled.Any(Sources.Codex)){
                    bool st=false;
                    double v=snap!=null?snap.ChatRemaining(enabled,out st):-1;
                    bool fast=snap!=null&&!st&&FastWindow(J.Obj(snap.Raw,"chatgpt"),snap.Now,false);
                    string txt=v>=0?(st?"~":"")+Snapshot.Num(Math.Round(v,0))+"%":"—";
                    items.Add(Chip("CO",txt,HealthKey(v,st,fast),"chatgpt","Codex 剩余 "+txt+" · 点击打开"));
                }else{
                    var g=snap!=null?new GrantUsage(J.Obj(snap.Raw,"grants"),snap.Now):null;
                    string txt=g!=null&&g.HasValue?GrantUsage.Money(g.Left):"—";
                    items.Add(Chip("API",txt,g!=null&&g.HasValue?"ink":"dim","chatgpt","API 赠金 "+txt));
                }
            }
            if(enabled.Any(Sources.GoogleTab)){
                bool st=false;
                double v=snap!=null?snap.GoogleRemaining(enabled,out st):-1;
                string txt=v>=0?(st?"~":"")+Snapshot.Num(Math.Round(v,0))+"%":"—";
                items.Add(Chip("GE",txt,HealthKey(v,st,false),"google","Google 剩余 "+txt+" · 点击打开"));
            }

            if(items.Count==0){
                row.Children.Add(new TextBlock{Text="FluxLine",FontSize=12,FontWeight=FontWeights.SemiBold,
                    Foreground=B("sub"),VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(2,0,4,0)});
            }else{
                for(int i=0;i<items.Count;i++){
                    if(i>0)row.Children.Add(new TextBlock{Text="·",FontSize=12,Foreground=B("dim"),
                        VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(1,0,1,1)});
                    row.Children.Add(items[i]);
                }
            }

            row.Children.Add(new Border{Width=1,Height=14,Background=B("div"),Margin=new Thickness(6,0,5,0),VerticalAlignment=VerticalAlignment.Center});
            row.Children.Add(RefreshButton(busy));
        }

        internal void Place(double savedLeft,double savedTop){
            UpdateLayout();
            double w=ActualWidth>0?ActualWidth:220;
            double h=ActualHeight>0?ActualHeight:40;
            double scale=GetScale();
            if(Preferences.ValidCoord(savedLeft)&&Preferences.ValidCoord(savedTop)){
                int px=(int)Math.Round(savedLeft*scale),py=(int)Math.Round(savedTop*scale);
                bool onAny=false;
                foreach(var sc in Forms.Screen.AllScreens){
                    var a=sc.WorkingArea;
                    if(px+40>=a.Left&&px<=a.Right-24&&py+20>=a.Top&&py<=a.Bottom-20){onAny=true;break;}
                }
                if(onAny){
                    Left=savedLeft;Top=savedTop;positioned=true;return;
                }
            }
            var primary=Forms.Screen.PrimaryScreen.WorkingArea;
            Left=Math.Max(primary.Left/scale+12,primary.Right/scale-w-16);
            Top=Math.Max(primary.Top/scale+12,primary.Bottom/scale-h-14);
            positioned=true;
        }

        internal void EnsurePlaced(double savedLeft,double savedTop){
            if(!positioned)Place(savedLeft,savedTop);
        }

        void OnPillDown(object sender,MouseButtonEventArgs e){
            pendingTab=FindTabTag(e.OriginalSource as DependencyObject);
            if(pendingTab=="refresh")return;
            mouseDown=true;dragging=false;
            dragStartScreen=Forms.Cursor.Position;
            origLeft=Left;origTop=Top;
            pill.CaptureMouse();
            e.Handled=true;
        }

        void OnPillMove(object sender,MouseEventArgs e){
            if(!mouseDown)return;
            var cur=Forms.Cursor.Position;
            int dx=cur.X-dragStartScreen.X,dy=cur.Y-dragStartScreen.Y;
            if(!dragging&&(Math.Abs(dx)>4||Math.Abs(dy)>4))dragging=true;
            if(dragging){
                double scale=GetScale();
                Left=origLeft+dx/scale;
                Top=origTop+dy/scale;
            }
        }

        void OnPillUp(object sender,MouseButtonEventArgs e){
            if(!mouseDown)return;
            mouseDown=false;
            pill.ReleaseMouseCapture();
            if(dragging){
                dragging=false;
                ClampToScreen();
                PositionChanged?.Invoke(Left,Top);
            }else{
                OpenBoard?.Invoke(pendingTab);
            }
            e.Handled=true;
        }

        void ClampToScreen(){
            double scale=GetScale();
            var pt=new System.Drawing.Point((int)((Left+ActualWidth/2)*scale),(int)((Top+ActualHeight/2)*scale));
            var area=Forms.Screen.FromPoint(pt).WorkingArea;
            double minX=area.Left/scale+4,maxX=area.Right/scale-ActualWidth-4;
            double minY=area.Top/scale+4,maxY=area.Bottom/scale-ActualHeight-4;
            if(maxX>=minX)Left=Math.Max(minX,Math.Min(maxX,Left));
            if(maxY>=minY)Top=Math.Max(minY,Math.Min(maxY,Top));
        }

        static string FindTabTag(DependencyObject d){
            while(d!=null){
                if(d is FrameworkElement fe&&fe.Tag is string tag)return tag;
                d=VisualTreeHelper.GetParent(d);
            }
            return null;
        }

        [DllImport("user32.dll")]static extern IntPtr MonitorFromPoint(System.Drawing.Point point,int flags);
        [DllImport("shcore.dll")]static extern int GetDpiForMonitor(IntPtr monitor,int mode,out uint x,out uint y);
        double GetScale(){
            try{
                var p=Forms.Cursor.Position;
                if(GetDpiForMonitor(MonitorFromPoint(p,2),0,out var dpi,out _)==0&&dpi>=96)return dpi/96.0;
            }catch{}
            return 1.0;
        }
    }
}
