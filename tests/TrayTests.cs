using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Threading;
using System.Threading.Tasks;
using D=System.Collections.Generic.Dictionary<string,object>;
namespace Laniakea {
    internal static class Tests {
        static string SampleDay(long at,int offset)=>DateTimeOffset.FromUnixTimeMilliseconds(at)
            .AddDays(offset).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
        static D SampleGrants(long at)=>new D{
            ["status"]="ok",["at"]=at,["rows"]=new[]{
                new D{["issued"]=SampleDay(at,-14),["expires"]=SampleDay(at,2),["cents"]=3521,["total"]=5000}
            }
        };
        static D SampleChat(long at)=>new D{
            ["at"]=at,["status"]="ok",["plan"]="pro",["balance"]=10,["resets"]=1,
            ["tasks"]=new D{["active"]=2,["paused"]=3,["at"]=at},
            ["windows"]=new[]{
                new D{["id"]="codex",["minutes"]=300,["used"]=20,["resetAt"]=at+14400000},
                new D{["id"]="codex",["minutes"]=10080,["used"]=30,["resetAt"]=at+86400000}
            },
            ["lifetimeTokens"]=12345678,["currentStreakDays"]=4,["longestStreakDays"]=9,
            ["days"]=Enumerable.Range(0,14).Select(i=>new D{
                ["date"]=SampleDay(at,i-13),["tokens"]=10000*((i*7+3)%11)
            }).ToArray()
        };
        [STAThread] static int Main(string[] args) {
            string temp=Path.GetFullPath(Path.GetTempPath());
            string folderName="laniakea-tray-"+Guid.NewGuid().ToString("N");
            string root=Path.GetFullPath(Path.Combine(temp,folderName));
            if(!string.Equals(root,Path.Combine(temp,folderName),StringComparison.OrdinalIgnoreCase)||Directory.Exists(root))return 1;
            Directory.CreateDirectory(root);
            try{
                if(args.Contains("--cloud-smoke"))return CloudSmoke.Run(root);
                TaskCountsTests.Run();CodexClientTests.Run();AccountLabelTests.Run();AgyTests.Run();WebReadingsTests.Run();TrayStoreTests.Run(root);
                var mock=new D{["lastRun"]=Snapshot.Clock,["webState"]=new D{["gemini5"]="ok",["geminiWeek"]="ok"},["web"]=new D{
                    ["gemini5"]=new D{["used"]=18,["limit"]=100,["unit"]="%",["at"]=Snapshot.Clock},
                    ["geminiWeek"]=new D{["used"]=7,["limit"]=100,["unit"]="%",["at"]=Snapshot.Clock}}};
                var sample=new Snapshot(mock,Snapshot.Clock);
                if(sample.Minimum!=82||sample.Due-sample.Last!=6*3600000 || new Snapshot(mock,Snapshot.Clock+7*3600000).Minimum!=-1)
                    throw new Exception("Remaining percentage or stale reading");
                Console.WriteLine("OK  six hours and lowest non-stale percentage");
                var dest=Directory.CreateDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"checks")).FullName;
                CloudTests.Run(dest,sample);
                MenuTests.Run(dest);ThemeIconTests.Run(dest);
                DesktopTests.Run(dest,root);
                string extracted=ExtensionBundle.Extract(Path.Combine(root,"standalone"));
                if(!ExtensionBundle.Matches(extracted)||!ChromeSetup.ExtensionAvailable(extracted)||
                    !ExtensionBundle.Matches(ChromeSetup.ExtensionFolder))
                    throw new Exception("Packaged Chrome resources differ from source");
                File.WriteAllText(Path.Combine(extracted,"popup.js"),"broken");
                if(ExtensionBundle.Matches(extracted)||ExtensionBundle.Extract(Path.Combine(root,"standalone"))!=extracted||
                    !ExtensionBundle.Matches(extracted))throw new Exception("Unpacked extension repair");
                Console.WriteLine("OK  standalone EXE, exact embedded extension, stable path and repair");
                if(args.Contains("--cache")){
                    var folder=ChromeSetup.DataDir;
                    string name="tray_usage.json";
                    File.Copy(Path.Combine(folder,name),Path.Combine(root,name));
                }
                var store=new UsageStore(root);
                GrantTests.Run(root);BrowserMeterTests.Run(root);BrowserLinkTests.Run();TrialServices.Policies(root);
                IndependentTests.Boundaries(root);SharePageTests.Run();ShareQrTests.Run();ShareServerTests.Run();
                if(args.Contains("--agy-live")){
                    var fresh=AgyUsage.ReadAsync(CancellationToken.None).GetAwaiter().GetResult();
                    store.SetAgy(fresh);
                    var saved=J.Obj(new UsageStore(root).Snapshot(),"agy");
                    if(J.Num(saved,"at")!=J.Num(fresh,"at"))throw new Exception("Live CLI cache was not updated");
                    Console.WriteLine("Live signed CLI readings: "+J.Arr(saved,"rows").Length);
                }
                var live=args.Contains("--chat-live");
                if(live){
                    var source=CodexClient.ReadAsync(CancellationToken.None).GetAwaiter().GetResult();
                    var clean=ChatUsage.Parse(source,Snapshot.Clock);
                    store.SetChat(clean);
                    var read=J.Obj(new UsageStore(root).Snapshot(),"chatgpt");
                    Console.WriteLine("Official: plan="+ChatUsage.Badge(read)+" windows="+ChatUsage.Windows(read).Length+
                        " credits="+read.ContainsKey("balance")+" resets="+read.ContainsKey("resets")+
                        " activity days="+J.Arr(read,"days").Length);
                    var counts=J.Obj(read,"tasks");
                    Console.WriteLine("Task counters: active="+J.Int(counts,"active",-1)+" paused="+J.Int(counts,"paused",-1));
                    if(args.Contains("--task-live")&&(J.Int(counts,"active",-1)<0||J.Int(counts,"paused",-1)<0||J.Bool(counts,"stale")))
                        throw new Exception("Live task counts unavailable");
                    if(ChatUsage.Windows(read).Length==0)throw new Exception("Live account returned no quota window");
                }
                var snap=new Snapshot(store.Snapshot(),Snapshot.Clock);
                Console.WriteLine("Web="+J.Obj(snap.Raw,"web").Count+" Models="+snap.Rows.Length+" Min="+snap.Minimum);
                Console.WriteLine("Has display name="+(snap.DisplayName.Length>0));
                var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
                if(args.Contains("--onboarding"))return OnboardingTests.Run(app,root);
                if(args.Contains("--window"))return CheckWindow(app,root);
                // Preview the actual layout without putting a real name into the documentation.
                snap.Raw["displayName"]="林晓";
                // Use synthetic readings only for isolated previews. Never mix them into live or cached captures.
                if(!live&&!args.Contains("--cache")&&!args.Contains("--agy-live")){
                    var mockLink=new TrialServices();
                    new BrowserMeter(store,_=>{},mockLink.Exchange).Run(CancellationToken.None,BrowserMeter.Select("common")).GetAwaiter().GetResult();
                    snap=new Snapshot(store.Snapshot(),Snapshot.Clock);snap.Raw["displayName"]="林晓";
                    snap.Raw["agy"]=AgyUsage.Parse("Gemini Models\tWeekly Limit Remaining\t94%\nGemini Models\tFive Hour Limit Remaining\t81%\nClaude and GPT models\tWeekly Limit Remaining\t63%\nClaude and GPT models\tFive Hour Limit Remaining\t97%");
                    snap.Raw["chatgpt"]=SampleChat(snap.Now);
                    snap.Raw["grants"]=SampleGrants(snap.Now);
                    File.WriteAllText(Path.Combine(dest,"Laniakea-demo.html"),SharePage.Render(snap,Sources.All,false)
                        .Replace("离线快照","演示数据"));
                }
                var p=new Panel{BrowserReady=true};
                if(args.Contains("--cache")){
                    // Show the installed program's actual startup state, not Check.exe's.
                    const string run=@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run";
                    string exe=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Laniakea-Portable.exe");
                    p.Login=new LoginStart(exe,()=>Microsoft.Win32.Registry.GetValue(run,"Laniakea.Tray.v36",null) as string,
                        _=>{throw new InvalidOperationException("Capture is read only");});
                }
                p.UpdateView(snap,false,"","",snap.Due);
                p.Height=p.DesiredHeight;
                Action<string> capture=name=>{
                    var host=(FrameworkElement)p.Content;
                    var size=new Size(p.Width,p.Height);
                    host.Measure(size);host.Arrange(new Rect(size));host.UpdateLayout();
                    const double scale=1.5;
                    var output=new RenderTargetBitmap((int)Math.Ceiling(size.Width*scale),(int)Math.Ceiling(size.Height*scale),
                        96*scale,96*scale,PixelFormats.Pbgra32);
                    output.Render(host);
                    if(name=="tray"||name=="tray-light"||name=="tray-restored"){
                        byte[] bg=new byte[4];
                        output.CopyPixels(new Int32Rect(17,370,1,1),bg,4,0);
                        int level=name=="tray-light"?0xF3:0x20;
                        if(bg[0]!=level||bg[1]!=level||bg[2]!=level||bg[3]!=255)throw new Exception("Theme mismatch on "+name);
                    }
                    var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(output));
                    using(var file=File.Create(Path.Combine(dest,name+".png")))enc.Save(file);
                };
                capture("tray");
                p.SetTheme(false,false);capture("tray-light");
                p.Navigate(1);capture("limits-light");
                p.SetTheme(true,false);p.Navigate(0);capture("tray-restored");
                p.SetTheme(false,true);capture("tray-contrast");p.SetTheme(true,false);
                var env=new SetupInfo{Codex=true,Chrome=true,Extension=true,Registration="未注册本机连接"};
                p.OpenSetup(env,true,false,false);capture("welcome");
                p.SetTheme(false,false);capture("welcome-light");p.SetTheme(true,false);
                p.CloudReady=p.CloudEnabled=()=>true;
                p.CloudStatus=()=>"已连接 · 最近同步 15:30";
                p.CloudLink=()=>"https://laniakea-0123456789ab.example.workers.dev/#"+new string('A',43);
                p.OpenSetup(env,false,false,false);
                p.Height=p.DesiredHeight;capture("settings");
                p.OpenAdvanced();
                p.Height=p.DesiredHeight;capture("advanced");
                p.OpenCloud();p.Height=p.DesiredHeight;capture("pairing-test");
                p.OpenSetup(env,false,false,false);
                p.BrowserInstructions("请在扩展管理页核对版本号");p.Height=p.DesiredHeight;capture("browser");
                p.EndSetup(false);p.UpdateView(snap,false,"","",snap.Due);
                p.Height=p.DesiredHeight;
                p.Navigate(1);capture("limits");p.Navigate(2);capture("more");
                p.Switch(true);capture("chat");
                p.SetTheme(false,false);capture("chat-light");p.SetTheme(true,false);
                foreach(int id in new[]{4,5,6,7,8,9,10,11,12,13,14}){
                    p.Navigate(id);capture("chat-"+id);
                }
                p.EnabledSources=Sources.Codex;p.Navigate(0);capture("codex-only");
                p.UpdateView(new Snapshot(new D{["chatgpt"]=new D{["status"]="login"}},Snapshot.Clock),false,"","",0);
                capture("chat-login");
                p.EnabledSources=Sources.All;
                p.Switch(false);
                p.Navigate(0);p.UpdateView(new Snapshot(new D(),Snapshot.Clock),true,"正在检查 Google One","",0);
                capture("pending");
                p.Close();app.Shutdown();
                Console.WriteLine("OK  WPF quota, project, pending and detailed states");return 0;
            } catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
            finally {
                try{
                    if(Directory.Exists(root)&&NoLinks(new DirectoryInfo(root)))Directory.Delete(root,true);
                }catch(Exception e){Console.Error.WriteLine("Test directory cleanup failed: "+e.Message);}
            }
        }
        static bool NoLinks(DirectoryInfo dir){
            return (dir.Attributes&FileAttributes.ReparsePoint)==0&&
                dir.EnumerateFileSystemInfos().All(i=>(i.Attributes&FileAttributes.ReparsePoint)==0&&
                    (!(i is DirectoryInfo subdir)||NoLinks(subdir)));
        }
        static int CheckWindow(Application app,string root) {
            // Use the tested native event loop and a private activation event.
            // All clients and Chrome are replaced with local fakes in this mode.
            new Preferences(root).Save(Sources.All,true);
            var state=new UsageStore(root);
            long at=Snapshot.Clock;
            state.FinishRun(at);
            state.SelectChat(false);
            state.SetChat(SampleChat(at));
            state.SetAgy(new D{["at"]=Snapshot.Clock,["rows"]=new[]{new D{["group"]="Gemini",["period"]="5h",["unit"]="%",["remaining"]=80}}});
            int code=1;
            using(var show=new EventWaitHandle(false,EventResetMode.AutoReset))
            using(var tray=new Tray(root,show,TrialServices.Offline(at))) {
                app.Startup+=async(s,e)=>{
                    Panel popup=null;
                    try {
                        tray.Start(false);
                        await Task.Delay(150);
                        if(app.Windows.OfType<Panel>().Any(w=>w.IsVisible))throw new Exception("Startup should be quiet");
                        show.Set();
                        await Task.Delay(800);
                        popup=app.Windows.OfType<Panel>().Single();
                        Console.WriteLine("Popup visible="+popup.IsVisible+" position="+popup.Left+","+popup.Top+
                            " dimensions="+popup.ActualWidth+"x"+popup.ActualHeight+" taskbar="+popup.ShowInTaskbar);
                        if(!popup.IsVisible || popup.ActualWidth<315 || popup.ActualHeight<300 || popup.ShowInTaskbar)
                            throw new Exception("Invalid popup dimensions or visibility");
                        // Inject the fictitious $35.21 into the view only, never the account cache.
                        var sample=new Snapshot(state.Snapshot(),Snapshot.Clock);
                        sample.Raw["grants"]=SampleGrants(at);
                        popup.UpdateView(sample,false,"","",sample.Due);
                        await DesktopTests.Buttons(popup);
                        popup.Navigate(1);
                        popup.Close();
                        if(popup.IsVisible)throw new Exception("Popup did not hide");
                        show.Set();
                        await Task.Delay(850);
                        if(!popup.IsVisible)throw new Exception("Reopen failed");
                        Console.WriteLine("OK  tray popup, collapse and activation");
                        code=0; // shutdown below
                    }catch(Exception err){Console.Error.WriteLine(err);}
                    finally{if(popup!=null)popup.Exit();else app.Shutdown();}
                };
                app.Run();
            }
            return code;
        }
    }
}
