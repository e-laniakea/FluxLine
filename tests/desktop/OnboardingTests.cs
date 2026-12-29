using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace Laniakea {
    internal static class OnboardingTests {
        static void Assert(bool test,string message){if(!test)throw new Exception(message);}
        internal static int Run(Application app,string parent){
            string root=Directory.CreateDirectory(Path.Combine(parent,"wizard")).FullName;
            var fake=new TrialServices{SimulateSlowChat=true};
            int code=1;
            var services=fake.Create(Snapshot.Clock);
            var done=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            services.Login=(target,stop)=>{fake.Logins++;fake.LoginTargets.Add(target);return done.Task;};
            using(var show=new EventWaitHandle(false,EventResetMode.AutoReset))
            using(var tray=new Tray(root,show,services)){
                app.Startup+=async(s,e)=>{
                    Panel panel=null;
                    try{
                        tray.Start(true,true);
                        panel=app.Windows.OfType<Panel>().Single();
                        string autostart=null;
                        panel.Login=new LoginStart(@"C:\Test Run\Laniakea-Portable.exe",()=>autostart,value=>autostart=value);
                        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                        bool Has(string text){
                            panel.UpdateLayout();
                            return DesktopTests.Tree(panel).OfType<TextBlock>().Any(t=>t.Text.Contains(text));
                        }
                        void Click(string label){
                            panel.UpdateLayout();
                            var target=DesktopTests.Tree(panel).OfType<Border>().FirstOrDefault(c=>AutomationProperties.GetName(c)==label);
                            Assert(target!=null,"Missing action "+label);
                            target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(target),0,Key.Enter){RoutedEvent=Keyboard.KeyDownEvent});
                        }

                        tray.Tick();
                        Assert(Has("欢迎使用")&&fake.Starts==0&&fake.Chats==0&&fake.Clis==0&&fake.Requests.Count==0,"Detection must not run queries");
                        Click("只看 Codex");
                        var timer=Stopwatch.StartNew();tray.Tick();
                        await Dispatcher.Yield(DispatcherPriority.Render);
                        Assert(Has("70%")&&panel.ChatBusy&&!Has("2 个启用"),"Primary results must be visible before secondary data");
                        Console.WriteLine("Primary quota to WPF layout (mock client, ms): "+timer.ElapsedMilliseconds);
                        Assert(!Has("API 赠金")&&fake.Starts==0&&fake.Requests.Count==0&&fake.Chats==1&&fake.Clis==0,"Unexpected query in Codex-only mode");

                        var rebuilt=panel.RebuiltSections;
                        panel.Hide();fake.Supplement.SetResult(true);
                        await Task.Delay(200);tray.Tick();
                        Assert(panel.RebuiltSections==rebuilt,"Hidden window rebuilt");
                        show.Set();tray.Tick();
                        Assert(Has("2 个启用 · 3 个暂停")&&!panel.ChatBusy,"Supplementary counts not visible after reopening");

                        await tray.SaveSources(Sources.Google|Sources.Grants|Sources.Claude,false);
                        tray.Tick();
                        string[] pages={"gemini","notebook","credits","storage","flow","music","colab"};
                        var batch=pages.Concat(new[]{"grants"}).ToArray();
                        Assert(fake.Starts==2&&fake.Closes==2&&fake.Claudes==1&&fake.Requests.SequenceEqual(batch),"Wrong fast automatic batch sequence");
                        Click("切换到总览");
                        Assert(panel.IsOverview&&Has("Claude")&&Has("Google")&&Has("ChatGPT"),"Overview tab must show all enabled platforms");
                        Click("切换界面风格");
                        Assert(panel.UiStyle=="control"&&new Preferences(root).UiStyle=="control"&&Has("配额总览"),"Style switch A failed");
                        Click("切换界面风格");
                        Assert(panel.UiStyle=="ring"&&new Preferences(root).UiStyle=="ring"&&Has("实时仪盘"),"Style switch B failed");
                        Click("切换界面风格");
                        Assert(panel.UiStyle=="bento"&&new Preferences(root).UiStyle=="bento","Style switch C failed");
                        Click("查看 Claude 详情");
                        Assert(panel.IsClaude&&Has("Claude Code 额度")&&Has("Max 20x")&&Has("36%")&&Has("78%"),"Claude tab failed to render");
                        Click("切换到 Google");
                        Assert(!panel.IsChat&&Has("更新于")&&Has("下次 "),"Show latest and scheduled times on Google");
                        Assert(Has("300")&&Has("150")&&Has("250")&&Has("123")&&!Has("点击查询")&&!Has("Antigravity"),"Auto balances or source isolation");

                        int beforeDetails=fake.Requests.Count;
                        Click("其他额度 · 查看详情");
                        Click("查询 AI Studio 与 Cloud 赠金 · 3 页");
                        Assert(Has("0.25 美元")&&Has("480 次")&&Has("85%")&&fake.Requests.Skip(beforeDetails).SequenceEqual(new[]{"billing","studio","build"}),
                            "On-demand Studio balances failed");
                        Click("返回");Click("Gemini API · 查看详情");
                        int beforeProj=fake.Requests.Count;
                        Click("查询当前项目请求数和模型限额 · 2 页");
                        Assert(fake.Requests.Skip(beforeProj).SequenceEqual(new[]{"usage","limits"})&&Has("Example model")&&Has("5 次请求"),"On-demand Studio project");
                        Click("返回");Click("切换到 ChatGPT");
                        Assert(Has("$35.21")&&!Has("70%"),"Automatic grant must already be displayed on ChatGPT tab");
                        Click("查询当前组织赠金");
                        Assert(fake.Requests.Last()=="grants"&&Has("$35.21"),"Manual organization grant check failed");

                        Click("切换到 Google");
                        fake.Interrupt="noBrowser";panel.Refresh();tray.Tick();
                        Assert(!new Preferences(root).Paused&&Has("自动重试"),"Temporary missing browser paused refresh");
                        fake.Interrupt="login";panel.Refresh();tray.Tick();
                        Assert(new Preferences(root).Paused,"Expired login must pause refresh");
                        fake.Interrupt="";panel.Refresh();tray.Tick();
                        Assert(!new Preferences(root).Paused&&Has("更新于")&&Has("下次 "),"Manual resume from pause failed");

                        await Measure(panel,show,tray);
                        if(!panel.IsVisible){show.Set();tray.Tick();}
                        await IndependentTests.Verify(root,tray,panel,fake,pages,Has);

                        // Simulate real background I/O (ThreadPool continuation) with Google + Grants contending on browserLock.
                        fake.ExchangeDelayMs=15;
                        int asyncReqs=fake.Requests.Count;
                        await tray.SaveSources(Sources.Google|Sources.Grants,false,deploy:true);
                        tray.Tick();
                        for(int i=0;i<150&&(panel.Running||panel.GrantBusy);i++)await Task.Delay(25);
                        fake.ExchangeDelayMs=0;
                        Assert(!panel.Running&&!panel.GrantBusy&&!Has("网页查询暂时失败")&&
                            fake.Starts==fake.Closes&&fake.Requests.Skip(asyncReqs).Contains("grants")&&
                            pages.All(p=>fake.Requests.Skip(asyncReqs).Contains(p)),
                            "Concurrent Google + Grants on ThreadPool failed to stay on UI Dispatcher");
                        Click("切换到 Google");
                        Assert(Has("461"),"Concurrent Google credits missing");

                        panel.ShowSettings();
                        Assert(Has("常规")&&Has("资源 2/5")&&Has("显示与提醒")&&Has("刷新与系统")&&!Has("本机自动读取")&&!Has("高级设置")&&!Has("局域网共享"),
                            "General settings tab should be concise and exclude provider list");
                        int beforeSharing=fake.Requests.Count;
                        Click("手机同步");
                        Assert(Has("使用 GitHub 账号同步手机")&&Has("登录并开启同步")&&!Has("复制快捷链接"),"Do not share before GitHub login");
                        var ready=panel.CloudReady;var running=panel.CloudEnabled;var link=panel.CloudLink;var user=panel.CloudUser;
                        panel.CloudReady=panel.CloudEnabled=()=>true;
                        panel.CloudUser=()=>"e-laniakea";
                        panel.CloudLink=()=>"https://e-laniakea.github.io/Laniakea/#gh=0123456789abcdef0123456789abcdef.gho_"+new string('a',36);
                        tray.OpenPairing();
                        Assert(Has("Android")&&Has("iPhone")&&Has("复制快捷链接")&&Has("完成")&&Has("暂停并清空快照")&&
                            !Has(".workers.dev")&&!Has("局域网共享"),"GitHub sync pairing view mismatch");
                        panel.Hide();show.Set();tray.Tick();
                        Assert(!panel.Configuring&&!Has("复制快捷链接"),"Tray activation must not reopen secrets");
                        tray.OpenPairing();Click("停止同步并清空云端快照");
                        Assert(Has("确认停止并清空"),"Cloud cleanup needs confirmation");
                        Click("取消");Assert(Has("显示与提醒"),"Cancel from StopSync should return to Settings general tab");
                        Click("手机同步");Click("完成");
                        Assert(!panel.Configuring&&fake.Requests.Count==beforeSharing,"Done should return to dashboard without extra queries");
                        panel.CloudReady=ready;panel.CloudEnabled=running;panel.CloudLink=link;panel.CloudUser=user;

                        await tray.SaveSources(Sources.Google|Sources.Grants|Sources.Codex,false,360);
                        tray.Tick();
                        panel.ShowSettings();
                        Assert(Has("资源 3/5"),"Resources tab badge should reflect enabled count");
                        Click("刷新间隔 30 分钟");
                        for(int i=0;i<20&&new Preferences(root).IntervalMinutes!=30;i++)await Task.Delay(25);
                        Assert(new Preferences(root).IntervalMinutes==30&&panel.Configuring,"Segmented interval pill did not persist");
                        Click("桌面悬浮条");
                        Assert(new Preferences(root).StripVisible,"Strip toggle did not persist");
                        Click("桌面悬浮条");
                        Assert(!new Preferences(root).StripVisible,"Strip toggle off did not persist");
                        Click("预警与重置通知");
                        Assert(!new Preferences(root).AlertsEnabled,"Alerts toggle did not persist");
                        Click("预警与重置通知");
                        Assert(new Preferences(root).AlertsEnabled,"Alerts toggle on did not persist");

                        Click("切换到资源管理");
                        Assert(Has("本机自动读取")&&Has("网页与账单渠道")&&Has("Google 账号")&&Has("Flow Music")&&Has("OpenAI 账单"),
                            "Resources tab must display grouped providers with inline account chips");
                        Click("Codex 来源");
                        for(int i=0;i<20&&new Preferences(root).Enabled.Any(Sources.Codex);i++)await Task.Delay(25);
                        Assert(!new Preferences(root).Enabled.Any(Sources.Codex)&&panel.Configuring&&Has("资源 2/5"),
                            "Toggling source off must persist, update badge, and stay on Resources tab");

                        int beforeLoginReqs=fake.Requests.Count;
                        Click("登录与换号");
                        Assert(fake.Logins==1&&fake.LoginTargets.Last()==LoginTarget.Google&&!panel.IsVisible,"Google login launch failed");
                        done.SetResult(true);
                        for(int i=0;i<50&&fake.Requests.Count==beforeLoginReqs;i++)await Task.Delay(20);
                        done=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                        panel.ShowSettings();Click("切换到资源管理");beforeLoginReqs=fake.Requests.Count;Click("登录 Flow Music");
                        Assert(fake.Logins==2&&fake.LoginTargets.Last()==LoginTarget.FlowMusic,"Flow Music login stayed separate");
                        done.SetResult(true);
                        for(int i=0;i<50&&fake.Requests.Count==beforeLoginReqs;i++)await Task.Delay(20);
                        done=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                        panel.ShowSettings();Click("切换到资源管理");beforeLoginReqs=fake.Requests.Count;Click("登录 OpenAI");
                        Assert(fake.Logins==3&&fake.LoginTargets.Last()==LoginTarget.OpenAI,"OpenAI billing login route");
                        done.SetResult(true);
                        for(int i=0;i<50&&fake.Requests.Count==beforeLoginReqs;i++)await Task.Delay(20);

                        services.Login=(target,stop)=>Task.FromException(new IOException());
                        tray.OpenSignIn(LoginTarget.Google);await Task.Delay(50);tray.Tick();
                        Assert(Has("请确认已安装 Chrome")||Has("重试"),"Login failure message missing");

                        panel.ShowSettings();
                        Assert(!Has("确认清空"),"Destructive reset must have its own confirmation");
                        Click("清空本地数据");Click("确认清空 3.6 数据");
                        for(int i=0;i<30&&!Has("欢迎使用");i++)await Task.Delay(60);
                        Assert(Has("欢迎使用")&&!new Preferences(root).Configured,"Incomplete reset");
                        Assert(!File.ReadAllText(Path.Combine(root,"tray_usage.json")).Contains("credits"),"Cleared data came back");
                        int beforePostponeChats=fake.Chats;
                        Click("稍后配置");int n=fake.Requests.Count;tray.Tick();
                        Assert(Has("选择数据来源")&&fake.Chats==beforePostponeChats&&fake.Clis==0&&fake.Requests.Count==n,"Postpone must disable all sources");

                        Console.WriteLine("OK  welcome, Codex only, Overview/Claude/Strip/Alerts, fast 7-page web + grants, detail routes, single-layer settings, logins, reset and postpone");
                        await Tray.TestBackground(parent);
                        code=0;
                    }catch(Exception ex){Console.Error.WriteLine(ex);}
                    finally{if(panel!=null)panel.Exit();else app.Shutdown();}
                };
                app.Run();
            }
            return code;
        }
        static async Task Measure(Panel panel,EventWaitHandle show,Tray tray){
            var open=new double[30];var change=new double[30];
            var watch=new Stopwatch();
            for(int i=0;i<30;i++){
                panel.Hide();
                watch.Restart();show.Set();tray.Tick();await Dispatcher.Yield(DispatcherPriority.Render);
                open[i]=watch.Elapsed.TotalMilliseconds;
                watch.Restart();panel.Switch(!panel.IsChat);await Dispatcher.Yield(DispatcherPriority.Render);
                change[i]=watch.Elapsed.TotalMilliseconds;
            }
            panel.Switch(false);
            Array.Sort(open);Array.Sort(change);
            Console.WriteLine("Interactive render timings (ms): open p95="+open[28].ToString("F1")+" switch p95="+change[28].ToString("F1"));
        }
    }
}
