using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Automation;
using System.Windows.Media;
using System.Drawing.Imaging;

namespace Laniakea {
    internal static class DesktopTests {
        [System.Runtime.InteropServices.DllImport("user32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
        static extern uint PrivateExtractIcons(string file,int start,int w,int h,out IntPtr icon,out uint id,uint count,uint flags);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool DestroyIcon(IntPtr icon);
        static System.Drawing.Icon ShellIcon(int size){
            IntPtr ptr;
            if(PrivateExtractIcons(typeof(DesktopTests).Assembly.Location,0,size,size,out ptr,out var id,1,0)!=1||ptr==IntPtr.Zero)
                throw new Exception("Shell icon failed");
            try{using(var icon=System.Drawing.Icon.FromHandle(ptr))return (System.Drawing.Icon)icon.Clone();}
            finally{DestroyIcon(ptr);}
        }
        public static void Run(string dest,string root){
            const string newPath=@"C:\Some Folder\Laniakea-3.6.9-win-x64.exe";
            foreach(string previous in new[]{@"C:\Test Run\Laniakea-Portable.exe",@"D:\版本\Laniakea-3.6.8-win-x64.exe"}){
                string value="\""+previous+"\" --startup";
                var entry=new LoginStart(newPath,()=>value,x=>value=x);
                if(!entry.Moved||entry.Enabled)throw new Exception("Previous release registration");
                entry.Enabled=true;
                if(entry.Moved||!entry.Enabled||value!="\""+newPath+"\" --startup")throw new Exception("Failed startup migration");
                entry.Enabled=false;
                if(value!=null)throw new Exception("Current startup removal");
            }
            foreach(string other in new[]{"\"C:\\Test\\Laniakea-3.5.8-win-x64.exe\" --startup",
                "\"C:\\Test\\Laniakea-Portable.exe\" --startup --other","\"C:\\Other.exe\" --startup"}){
                string value=other;
                var entry=new LoginStart(newPath,()=>value,x=>value=x);
                if(entry.Moved)throw new Exception("Unrelated command");
                try{entry.Enabled=true;throw new Exception("Unrelated startup overwritten");}
                catch(IOException){if(value!=other)throw;}
            }
            Console.WriteLine("OK  startup path repair and unrelated command protection");
            foreach(int size in new[]{16,20,24,32,40,48,64,128,256}){
                using(var icon=size<=64?Tray.LoadIcon(size):ShellIcon(size))
                // The shell renders the native HICON. Icon.ToBitmap on a stream
                // misreads PNG-compressed large frames on .NET Framework.
                using(var native=System.Drawing.Icon.FromHandle(icon.Handle))
                using(var image=native.ToBitmap()){
                    if(image.Width!=size||image.Height!=size||image.GetPixel(0,0).A!=0
                        ||image.GetPixel(size/2,size/2).A!=0)
                        throw new Exception("Icon dimensions or background at "+size+"px, actual "+image.Size);
                    bool purple=false,white=false;
                    for(int i=0;i<size;i++)for(int j=0;j<size;j++){
                        var c=image.GetPixel(i,j);
                        if(c.B>c.G+65&&c.B>c.R+40)purple=true;
                        if(c.R>165&&c.G>165&&c.B>165)white=true;
                    }
                    if(!purple||!white)throw new Exception("Missing star facets "+size);
                    image.Save(Path.Combine(dest,"star"+size+".png"),ImageFormat.Png);
                }
            }
            string staging=Directory.CreateDirectory(Path.Combine(root,"Laniakea-3.0","dist")).FullName;
            string newest=Directory.CreateDirectory(Path.Combine(root,"Laniakea-"+LocalRelease.Current.ToString(3),"dist")).FullName;
            File.Copy(typeof(DesktopTests).Assembly.Location,Path.Combine(newest,"Laniakea-Portable.exe"));
            var newer=LocalRelease.FindNewer(staging,new Version(3,0,0,0));
            if(newer?.Number!=LocalRelease.Current||newer.Folder!=newest||
                LocalRelease.FindNewer(staging,LocalRelease.Current)!=null)throw new Exception("Local release check");
            string olderZip=Directory.CreateDirectory(Path.Combine(root,"zips","Laniakea-3.5.0-Portable-win-x64")).FullName;
            string latestZip=Directory.CreateDirectory(Path.Combine(root,"zips","Laniakea-"+LocalRelease.Current.ToString(3)+"-Portable-win-x64")).FullName;
            File.Copy(typeof(DesktopTests).Assembly.Location,Path.Combine(latestZip,"Laniakea-Portable.exe"));
            if(LocalRelease.FindNewer(olderZip,new Version(3,5,0,0))?.Folder!=latestZip||
                LocalRelease.FindNewer(latestZip,LocalRelease.Current)!=null)throw new Exception("Extracted portable update check");
            Console.WriteLine("OK  star (9 sizes, transparent center and edges) and local version detection");
        }
        internal static IEnumerable<DependencyObject> Tree(DependencyObject node){
            yield return node;
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)
              foreach(var obj in Tree(VisualTreeHelper.GetChild(node,i)))yield return obj;
        }
        public static async Task Buttons(Panel popup){
            string fakeValue=null;
            string exe=@"F:\Test Run\Laniakea-Portable.exe";
            popup.Login=new LoginStart(exe,()=>fakeValue,value=>fakeValue=value);
            popup.Navigate(0);
            popup.UpdateLayout();
            Action<string> click=label=>{
                popup.UpdateLayout();
                var control=Tree(popup).OfType<Border>().Single(b=>AutomationProperties.GetName(b)==label);
                var key=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(control),0,Key.Enter){RoutedEvent=Keyboard.KeyDownEvent};
                control.RaiseEvent(key);
            };
            Action<string> contains=label=>{
                popup.UpdateLayout();
                if(!Tree(popup).OfType<TextBlock>().Any(t=>t.Text.Contains(label)))throw new Exception("Missing "+label);
            };
            void CheckDashboard(){
                popup.UpdateLayout();
                if(popup.Configuring)throw new Exception("Refresh opened preferences");
                foreach(var item in Tree(popup).OfType<FrameworkElement>()){
                    string label=(item as TextBlock)?.Text+" "+AutomationProperties.GetName(item)+" "+(item.ToolTip as string);
                    if(label.Contains("连接")||label.Contains("Chrome")||label.Contains("打开设置"))
                        throw new Exception("Setup wording leaked onto dashboard: "+label);
                }
            }
            void CheckAutomaticCards(string expected){
                CheckDashboard();
                foreach(string name in new[]{"Flow","Flow Music","Colab","Google AI 点数"}){
                    var title=Tree(popup).OfType<TextBlock>().Single(t=>t.Text==name);
                    DependencyObject holder=title;
                    while(holder!=null&&!(holder is Border))holder=VisualTreeHelper.GetParent(holder);
                    if(!(holder is Border card)||card.Focusable||card.Cursor==Cursors.Hand||
                        AutomationProperties.GetName(card).Contains("查询")||card.ToolTip as string!=expected||
                        !Tree(card).OfType<TextBlock>().Any(t=>t.Text=="—"&&t.ActualWidth>0&&t.ActualHeight>0))
                        throw new Exception(name+" must follow the shared refresh without a manual action: "+expected);
                }
                if(Tree(popup).OfType<TextBlock>().Any(t=>t.Text=="点击查询"||t.Text=="待查询"))
                    throw new Exception("Manual balance prompt remained");
            }
            double BalanceTop(){
                popup.UpdateLayout();
                var label=Tree(popup).OfType<TextBlock>().Single(t=>t.Text=="可用余额");
                return label.TranslatePoint(new Point(),popup).Y;
            }

            if(Tree(popup).OfType<TextBlock>().Any(t=>t.Text=="退出"||t.Text=="开机启动"))
                throw new Exception("Low-frequency footer controls leaked onto dashboard");
            double anchor=BalanceTop();
            CheckDashboard();
            click("切换到 ChatGPT");contains("Codex 额度");contains("70%");contains("80%");
            if(Math.Abs(anchor-BalanceTop())>1)throw new Exception("Balance section shifted between platforms");
            contains("2 个启用 · 3 个暂停");contains("重置时间");contains("API 赠金");contains("$35.21");
            click("查看计划任务");contains("已启用 2 个");contains("已暂停 3 个");contains("管理计划任务");click("返回");
            click("查看API 赠金");contains("$35.21");contains("$14.79");CheckDashboard();click("返回");
            click("查看额外点数");contains("点数与重置券");click("返回");
            click("查看可用重置券");contains("点数与重置券");click("返回");
            bool refreshed=false;
            var originalRefresh=popup.ChatRefresh;
            popup.ChatRefresh=()=>refreshed=true;
            var refreshControl=Tree(popup).OfType<Border>().Single(b=>AutomationProperties.GetName(b).StartsWith("立即刷新 ChatGPT"));
            click(AutomationProperties.GetName(refreshControl));
            popup.ChatRefresh=originalRefresh;
            if(!refreshed)throw new Exception("Chat refresh not routed");
            click("查看额度详情");contains("已用 30%");
            click("查看Token 用量");contains("Token 用量");click("返回");contains("已用 30%");click("返回");
            click("更多资源 · 查看详情");contains("使用统计");contains("功能与规则");
            if(Tree(popup).OfType<TextBlock>().Any(t=>t.Text.Contains("API 赠金")))
                throw new Exception("Duplicate API grants entry in resources");
            foreach(string title in new[]{"使用统计","Pro 模型","语音","图片生成","深度研究","文件库"}){
                click("查看"+title);contains(title=="使用统计"?"Token 用量":title);
                click("返回");contains("更多资源");contains("使用统计");
            }
            click("返回");contains("Codex 额度");
            click("切换到 Google");contains("网页应用");
            Console.WriteLine("OK  platform tabs, ChatGPT refresh routing, dashboard and details");
            // A missing provider must not replace refresh actions with setup flows.
            bool wasReady=popup.BrowserReady,wasPaused=popup.WebPaused;
            string oldGroup=popup.ActiveGroup;
            var originalGoogle=popup.Refresh;
            var originalWeb=popup.QueryWeb;
            var originalGrant=popup.QueryGrants;
            var sources=popup.EnabledSources;
            var route=new List<string>();
            var blank=new Snapshot(new Dictionary<string,object>(),Snapshot.Clock);
            try{
                popup.BrowserReady=false;
                popup.Refresh=()=>route.Add("common");
                popup.QueryWeb=group=>route.Add(group);
                popup.QueryGrants=()=>route.Add("grants");
                popup.WebPaused=true;
                popup.UpdateView(blank,false,"","",0);CheckAutomaticCards("自动刷新已暂停");
                popup.WebPaused=false;
                popup.ActiveGroup="common";
                popup.UpdateView(blank,true,"","",0);CheckAutomaticCards("刷新中…");
                popup.ActiveGroup="";
                popup.UpdateView(blank,false,"","",0);CheckAutomaticCards("等待自动刷新");
                click("立即刷新 Google 额度");
                click("Gemini API · 查看详情");CheckDashboard();
                click("查询当前项目请求数和模型限额 · 2 页");click("返回");
                click("其他额度 · 查看详情");CheckDashboard();
                click("查询 AI Studio 与 Cloud 赠金 · 3 页");click("返回");
                click("切换到 ChatGPT");CheckDashboard();
                click("查看API 赠金");CheckDashboard();
                if(!route.SequenceEqual(new[]{"common","project","more"}))
                    throw new Exception("Opening a scheduled grant detail must not start a duplicate request");
                click("查询当前组织赠金");
                if(!route.SequenceEqual(new[]{"common","project","more","grants"}))
                    throw new Exception("Missing or duplicate offline action");
                popup.EnabledSources=Sources.Codex;
                popup.UpdateView(blank,false,"","",0);
                popup.Switch(false);CheckDashboard();
                if(!popup.IsChat||Tree(popup).OfType<TextBlock>().Any(t=>t.Text=="API 赠金"||t.Text=="Google"))
                    throw new Exception("Disabled sources still accessible after changing preferences");
            }finally{
                popup.BrowserReady=wasReady;popup.EnabledSources=sources;
                popup.WebPaused=wasPaused;popup.ActiveGroup=oldGroup;
                popup.Refresh=originalGoogle;popup.QueryWeb=originalWeb;popup.QueryGrants=originalGrant;
                popup.Switch(false);
            }
            Console.WriteLine("OK  four automatic balance cards, refresh routes, no connection prompts, source changes during detail view");
            click("设置");
            if(!popup.Configuring)throw new Exception("Settings button did not open preferences");
            popup.UpdateLayout();
            string version="v"+LocalRelease.Current.ToString(3);
            if(!Tree(popup).OfType<TextBlock>().Any(t=>t.Text==version))throw new Exception("Missing "+version);
            Func<CheckBox> startup=()=>{popup.UpdateLayout();return Tree(popup).OfType<CheckBox>().Single();};
            Action toggle=()=>{
                var box=startup();
                if(box.ActualWidth<60||box.ActualHeight<15)throw new Exception("Checkbox clipped");
                box.IsChecked=!box.IsChecked;
                box.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            };
            if(startup().IsChecked!=false)throw new Exception("Unexpected default");
            toggle();
            if(fakeValue!="\""+exe+"\" --startup"||startup().IsChecked!=true)throw new Exception("Autostart command");
            toggle();
            if(fakeValue!=null||startup().IsChecked!=false)throw new Exception("Autostart removal");
            click("检查更新");
            await Task.Delay(550);contains("本地无新版");
            click("返回看板");
            if(popup.Configuring)throw new Exception("Back button did not return to board");
            Console.WriteLine("OK  silent startup, checkbox (mock Run key), updates and settings entry");
        }
    }
}
