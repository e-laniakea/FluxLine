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

namespace FluxLine {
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
            const string newPath=@"C:\Some Folder\FluxLine-1.0.0-win-x64.exe";
            foreach(string previous in new[]{@"C:\Test Run\FluxLine-Portable.exe",@"D:\版本\FluxLine-1.0.1-win-x64.exe"}){
                string value="\""+previous+"\" --startup";
                var entry=new LoginStart(newPath,()=>value,x=>value=x);
                if(!entry.Moved||entry.Enabled)throw new Exception("Previous release registration");
                entry.Enabled=true;
                if(entry.Moved||!entry.Enabled||value!="\""+newPath+"\" --startup")throw new Exception("Failed startup migration");
                entry.Enabled=false;
                if(value!=null)throw new Exception("Current startup removal");
            }
            foreach(string other in new[]{"\"C:\\Test\\Laniakea-3.5.8-win-x64.exe\" --startup",
                "\"C:\\Test\\FluxLine-Portable.exe\" --startup --other","\"C:\\Other.exe\" --startup"}){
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
                        ||image.GetPixel(size-1,size-1).A!=0)
                        throw new Exception("Icon dimensions or background at "+size+"px, actual "+image.Size);
                    bool cyan=false,white=false;
                    for(int i=0;i<size;i++)for(int j=0;j<size;j++){
                        var c=image.GetPixel(i,j);
                        if(c.A==0)continue;
                        if(c.B>c.R+60&&c.G>c.R+30)cyan=true;
                        if(c.R>200&&c.G>200&&c.B>200)white=true;
                    }
                    if(!cyan||!white)throw new Exception("Missing prism star layers "+size);
                    image.Save(Path.Combine(dest,"star"+size+".png"),ImageFormat.Png);
                }
            }
            Console.WriteLine("OK  prism offset star (9 sizes, transparent corners and soft edges)");
        }
        internal static IEnumerable<DependencyObject> Tree(DependencyObject node){
            yield return node;
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)
              foreach(var obj in Tree(VisualTreeHelper.GetChild(node,i)))yield return obj;
        }
        public static async Task Buttons(Panel popup){
            string fakeValue=null;
            string exe=@"F:\Test Run\FluxLine-Portable.exe";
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
                    DependencyObject holder=VisualTreeHelper.GetParent(title);
                    if(!(holder is StackPanel card)||card.Focusable||card.Cursor==Cursors.Hand||
                        AutomationProperties.GetName(card).Contains("查询")||card.ToolTip as string!=expected||
                        !Tree(card).OfType<TextBlock>().Any(t=>t.Text=="—"&&t.ActualWidth>0&&t.ActualHeight>0))
                        throw new Exception(name+" must follow the shared refresh without a manual action: "+expected);
                }
                if(Tree(popup).OfType<TextBlock>().Any(t=>t.Text=="点击查询"||t.Text=="待查询"))
                    throw new Exception("Manual balance prompt remained");
            }
            Action<string> checkAction=label=>{
                popup.UpdateLayout();
                if(!Tree(popup).OfType<Border>().Any(b=>AutomationProperties.GetName(b)==label))
                    throw new Exception("Missing action "+label);
            };

            if(Tree(popup).OfType<TextBlock>().Any(t=>t.Text=="退出"||t.Text=="开机启动"))
                throw new Exception("Low-frequency footer controls leaked onto dashboard");
            CheckDashboard();
            click("切换到总览");CheckDashboard();
            click("切换界面风格");CheckDashboard();contains("配额总览");
            click("切换界面风格");CheckDashboard();contains("实时仪盘");
            click("切换界面风格");CheckDashboard();
            click("查看 Claude 详情");CheckDashboard();contains("Claude Code 额度");contains("36%");contains("78%");
            click("切换到 ChatGPT");contains("Codex 额度");contains("70%");contains("80%");
            contains("2 个启用 · 3 个暂停");contains("API 赠金");contains("$35.21");
            checkAction("查看计划任务");
            click("查看API 赠金");contains("$35.21");contains("$14.79");CheckDashboard();click("返回");
            bool refreshed=false;
            var originalRefresh=popup.ChatRefresh;
            popup.ChatRefresh=()=>refreshed=true;
            var refreshControl=Tree(popup).OfType<Border>().Single(b=>AutomationProperties.GetName(b).StartsWith("立即刷新 ChatGPT"));
            click(AutomationProperties.GetName(refreshControl));
            popup.ChatRefresh=originalRefresh;
            if(!refreshed)throw new Exception("Chat refresh not routed");
            click("查看额度详情");contains("已用 30%");contains("Token 用量");click("返回");contains("Codex 额度");
            click("查看Token 用量");contains("Token 用量");click("返回");contains("Codex 额度");
            click("切换到 Google");contains("网页应用");
            Console.WriteLine("OK  platform tabs, ChatGPT refresh routing, dashboard and details");
            // A missing provider must not replace refresh actions with setup flows.
            bool wasPaused=popup.WebPaused;
            string oldGroup=popup.ActiveGroup;
            var originalGoogle=popup.Refresh;
            var originalWeb=popup.QueryWeb;
            var originalGrant=popup.QueryGrants;
            var sources=popup.EnabledSources;
            var route=new List<string>();
            var blank=new Snapshot(new Dictionary<string,object>(),Snapshot.Clock);
            try{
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
                popup.EnabledSources=sources;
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
            click("返回看板");
            if(popup.Configuring)throw new Exception("Back button did not return to board");
            Console.WriteLine("OK  silent startup, checkbox (mock Run key) and settings entry");
            await Task.CompletedTask;
        }
    }
}
