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
            var independent=new IndependentTests();
            services.CreateIndependent=independent.Open;
            var done=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            int launches=0;
            bool musicOnly=false;
            services.Login=(music,stop)=>{launches++;musicOnly=music;return done.Task;};
            using(var show=new EventWaitHandle(false,EventResetMode.AutoReset))
            using(var tray=new Tray(root,show,services)){
                app.Startup+=async(s,e)=>{
                    Panel panel=null;
                    try{
                        tray.Start(true,true);
                        panel=app.Windows.OfType<Panel>().Single();
                        string login=null;
                        panel.Login=new LoginStart(@"C:\Test Run\Laniakea-Portable.exe",()=>login,value=>login=value);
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
                        async Task<System.Collections.Generic.Dictionary<string,object>> Plugin(string operation,int mask=0,bool paused=false,
                            object interval=null,object deploy=null){
                            string id=Guid.NewGuid().ToString("N");
                            var packet=new System.Collections.Generic.Dictionary<string,object>{
                                ["v"]=1,["type"]=operation,["id"]=id,["sources"]=mask,["paused"]=paused
                            };
                            if(interval!=null)packet["intervalMinutes"]=interval;
                            if(deploy!=null)packet["deploy"]=deploy;
                            var reply=J.Parse(await fake.Control(J.Json(packet)));
                            Assert(J.Str(reply,"type")=="settings"&&J.Str(reply,"id")==id&&J.Str(reply,"version")==LocalRelease.Current.ToString(3)&&
                                !reply.ContainsKey("repo")&&!reply.ContainsKey("web")&&!reply.ContainsKey("salt"),"Control response privacy");
                            return reply;
                        }
                        tray.Tick();
                        Assert(Has("欢迎使用")&&fake.Starts==1&&fake.Chats==0&&fake.Clis==0&&fake.Requests.Count==0,"Detection must not run queries");
                        var initial=await Plugin("getSettings");
                        Assert(!J.Bool(initial,"configured")&&J.Bool(initial,"codex")&&!J.Bool(initial,"agy")&&
                            J.Int(initial,"intervalMinutes")==360&&J.Num(initial,"nextAt",-1)==0&&J.Num(initial,"lastAt",-1)==0,"Plugin discovery");
                        foreach(var invalid in new object[]{4,1441,"15",12.2,false})
                            Assert(J.Str(await Plugin("saveSettings",2,false,invalid,true),"error")!=""&&!new Preferences(root).Configured,
                                "Invalid timer deployed");
                        Assert(J.Str(await Plugin("saveSettings",1,false,15,true),"error")!=""&&
                            J.Str(await Plugin("saveSettings",2,true,15,true),"error")!=""&&
                            J.Str(await Plugin("saveSettings",2,false,15,"yes"),"error")!=""&&fake.Requests.Count==0,
                            "Deployment must require explicit source and active timer");
                        Assert(J.Str(await Plugin("saveSettings",16),"error")!=""&&!new Preferences(root).Configured,"Invalid plugin request");
                        Click("只看 Codex");
                        var timer=Stopwatch.StartNew();tray.Tick();
                        await Dispatcher.Yield(DispatcherPriority.Render);
                        Assert(Has("70%")&&panel.ChatBusy&&!Has("2 个启用"),"Primary results must be visible before secondary data");
                        Console.WriteLine("Primary quota to WPF layout (mock client, ms): "+timer.ElapsedMilliseconds);
                        Assert(!Has("API 赠金")&&fake.Starts==1&&fake.Requests.Count==0&&fake.Chats==1&&fake.Clis==0,"Unexpected query in Codex-only mode");
                        var rebuilt=panel.RebuiltSections;
                        panel.Hide();fake.Supplement.SetResult(true);
                        await Task.Delay(200);tray.Tick();
                        Assert(panel.RebuiltSections==rebuilt,"Hidden window rebuilt");
                        show.Set();tray.Tick();
                        Assert(Has("2 个启用 · 3 个暂停")&&!panel.ChatBusy,"Supplementary counts not visible after reopening");
                        Assert(J.Int(await Plugin("getSettings"),"sources")==1,"Existing sources were not detected");
                        Assert(J.Str(await Plugin("saveSettings",10),"error")=="","Plugin save");
                        tray.Tick();
                        string[] pages={"gemini","notebook","credits","storage","flow","music","colab","usage","limits","billing","studio","build"};
                        var batch=new[]{"grants"}.Concat(pages).ToArray();
                        Assert(fake.Registrations==1&&fake.Starts==1&&fake.Requests.SequenceEqual(batch),"Wrong automatic page set");
                        Assert(!panel.IsChat&&Has("更新于")&&Has("下次 "),"Show latest and scheduled times on Google");
                        Assert(Has("300")&&Has("150")&&Has("250")&&Has("123")&&!Has("点击查询")&&!Has("Antigravity"),"Auto balances or source isolation");
                        int first=fake.Requests.Count;
                        var deployed=await Plugin("saveSettings",10,false,17,true);tray.Tick();
                        Assert(J.Str(deployed,"error")==""&&fake.Requests.Skip(first).SequenceEqual(batch)&&J.Str(deployed,"result").Contains("已查 12/12")&&
                            J.Num(deployed,"lastAt")>0&&Math.Abs(J.Num(deployed,"nextAt")-J.Num(deployed,"lastAt")-17*60000L)<2000&&
                            new Preferences(root).IntervalMinutes==17,"One-click deployment must refresh now and schedule once");
                        first=fake.Requests.Count;
                        var changed=await Plugin("saveSettings",10,false,5);
                        Assert(J.Int(changed,"intervalMinutes")==5&&fake.Requests.Count==first&&
                            J.Num(changed,"nextAt")-J.Num(changed,"lastAt")==5*60000L,"Timer edit caused duplicate query or bad deadline");
                        await Plugin("refresh");
                        Assert(fake.Requests.Skip(first).SequenceEqual(batch)&&fake.Requests.Count(x=>x=="grants")==3,"Plugin refresh must include enabled billing");
                        await Plugin("saveSettings",10,true);
                        first=fake.Requests.Count;
                        await Plugin("refresh");tray.Tick();
                        Assert(fake.Requests.Count==first&&new Preferences(root).Paused&&new Preferences(root).IntervalMinutes==5&&
                            J.Num(await Plugin("getSettings"),"nextAt",-1)==0,"Plugin refresh must respect pause and preserve interval");
                        await Plugin("saveSettings",10,false);tray.Tick();
                        Assert(fake.Requests.Skip(first).SequenceEqual(batch),"Plugin resume must refresh once");
                        first=fake.Requests.Count;
                        fake.Connected=false;tray.Tick();panel.Refresh();tray.Tick();
                        Assert(!panel.Configuring&&!panel.Running&&Has("浏览器打开后自动刷新")&&!Has("连接")&&!Has("Chrome")&&fake.Requests.Count==first,
                            "Explicit offline refresh must wait quietly, without a spinner");
                        fake.Connected=true;fake.SilentTabs=false;fake.WindowSignal++;tray.Tick();panel.Refresh();
                        Assert(fake.Requests.Count==first&&Has("请更新额度助手")&&J.Str(await Plugin("refresh"),"error")!="","Old addon must not receive queries");
                        fake.SilentTabs=true;fake.WindowAvailable=false;fake.WindowSignal++;
                        tray.Tick();panel.Refresh();tray.Tick();
                        Assert(!panel.Running&&fake.Requests.Count==first&&!new Preferences(root).Paused,"Waiting should neither block nor pause");
                        fake.WindowAvailable=true;fake.WindowSignal++;tray.Tick();tray.Tick();
                        Assert(fake.Requests.Skip(first).SequenceEqual(batch)&&Has("300")&&!panel.Running&&!panel.Configuring,"Lost or duplicated queued refresh");
                        Click("其他额度 · 查看详情");
                        Assert(Has("0.25 美元")&&Has("480 次")&&Has("85%")&&fake.Requests.Count==first+batch.Length,
                            "Studio balances must be ready before opening the details");
                        Click("返回");Click("Gemini API · 查看详情");
                        Assert(Has("Example model")&&Has("5 次请求")&&fake.Requests.Count==first+batch.Length,
                            "Project usage and models should already be available before manual refresh");
                        Click("查询当前项目请求数和模型限额 · 2 页");
                        Assert(fake.Requests.Skip(first+batch.Length).SequenceEqual(new[]{"usage","limits"})&&Has("Example model"),"On-demand Studio");
                        Click("返回");Click("切换到 API 赠金");
                        Assert(fake.Requests.Count(x=>x=="grants")==5&&Has("$0.00")&&!Has("70%"),"Automatic grant must already be displayed");
                        Click("查询当前组织赠金");Assert(fake.Requests.Last()=="grants"&&Has("$0.00"),"Grants-only mode");
                        Click("切换到 Google");fake.Interrupt="noBrowser";panel.Refresh();
                        var retry=await Plugin("getSettings");
                        Assert(!new Preferences(root).Paused&&J.Num(retry,"nextAt")>Snapshot.Clock&&
                            J.Num(retry,"nextAt")<=Snapshot.Clock+60000&&Has("自动重试"),"Temporary missing window paused refresh");
                        fake.Interrupt="closed";panel.Refresh();
                        int n=fake.Requests.Count;
                        for(int i=0;i<5;i++){fake.Connected=false;tray.Tick();fake.Connected=true;tray.Tick();}
                        Assert(new Preferences(root).Paused&&fake.Requests.Count==n,"Takeover auto-reopened a tab");
                        fake.Interrupt="";fake.BlockWeb=true;panel.Refresh();panel.Refresh();
                        await Task.Delay(120);
                        Assert(new Preferences(root).Paused&&!panel.Running,"Explicit cancellation not persisted");
                        fake.BlockWeb=false;panel.Refresh();tray.Tick();
                        Assert(!new Preferences(root).Paused&&Has("更新于")&&Has("下次 "),"Manual resume failed");
                        await Measure(panel,show,tray);
                        var account=J.Json(new System.Collections.Generic.Dictionary<string,object>{
                            ["v"]=1,["type"]="openAccount",["id"]=Guid.NewGuid().ToString("N")});
                        await independent.Verify(root,tray,panel,fake,pages,Has,()=>Plugin("getSettings"));
                        int savedInterval=new Preferences(root).IntervalMinutes;
                        int beforeAccounts=fake.Requests.Count;
                        var openRequest=fake.Control(account);
                        Assert(await Task.WhenAny(openRequest,Task.Delay(1500))==openRequest,"Plugin waited for sign in");
                        var ack=J.Parse(await openRequest);
                        Assert(J.Str(ack,"error")==""&&J.Bool(ack,"signingIn")&&launches==1&&!musicOnly,"Shortcut must open Google directly");
                        tray.OpenIndependent();panel.Accounts();tray.Tick();
                        Assert(J.Str(J.Parse(await fake.Control(account)),"error")!=""&&launches==1&&
                            app.Windows.OfType<Window>().All(w=>w==panel)&&!panel.IsVisible&&fake.Requests.Count==beforeAccounts,
                            "Account panel, duplicate browser or overlapping query");
                        done.SetResult(true);
                        for(int i=0;i<50&&!tray.Independent;i++)await Task.Delay(20);
                        tray.Tick();
                        Assert(tray.Independent&&new Preferences(root).IntervalMinutes==savedInterval&&Has("461")&&
                            !J.Bool(await Plugin("getSettings"),"signingIn"),"Google close did not resume independent mode");
                        panel.ShowSettings();
                        Assert(Has("数据来源")&&Has("自动刷新")&&Has("登录与换号")&&Has("高级设置")&&!Has("登录 Flow Music")&&
                            !Has("清空本地数据")&&!Has("局域网共享"),"Secondary actions should stay under advanced settings");
                        int beforeSharing=fake.Requests.Count;
                        Click("手机配对");
                        Assert(Has("首次使用需部署")&&Has("返回看板")&&!Has("复制配对链接"),"Do not share before setup");
                        var ready=panel.CloudReady;var running=panel.CloudEnabled;var link=panel.CloudLink;
                        panel.CloudReady=panel.CloudEnabled=()=>true;
                        panel.CloudLink=()=>"https://laniakea-0123456789ab.example.workers.dev/#"+new string('a',43);
                        tray.OpenPairing();
                        Assert(Has("扫码配对")&&Has("复制配对链接")&&Has("完成")&&!Has("停止同步并清空云端快照")&&
                            !Has(".workers.dev")&&!Has("局域网共享"),"Direct mobile pairing must hide advanced actions");
                        panel.Hide();show.Set();tray.Tick();
                        Assert(!panel.Configuring&&!Has("扫码配对"),"Tray activation must not reopen secrets");
                        tray.OpenPairing();Click("完成");
                        Assert(!panel.Configuring,"Done should return to dashboard");
                        panel.ShowSettings();Click("高级设置");
                        Assert(Has("登录 Flow Music")&&Has("改用日常浏览器的账号"),"Secondary actions missing");
                        Click("停止同步并清空云端快照");Assert(Has("确认停止并清空"),"Cloud cleanup needs confirmation");
                        Click("取消");panel.CloudReady=ready;panel.CloudEnabled=running;panel.CloudLink=link;
                        Click("局域网共享");
                        Assert((Has("开启局域网共享")||Has("重新检测网络"))&&Has("导出离线网页")&&
                            !Has("停止共享")&&panel.SharedUrl?.Invoke()=="","Sharing must start off and offer offline export");
                        Assert(panel.ExportPage().Contains("离线快照")&&!panel.ExportPage().Contains("http-equiv=\"refresh\""),
                            "Offline export must not contact the computer again");
                        var savedUrl=panel.SharedUrl;
                        panel.SharedUrl=()=>"http://192.168.8.8:45678/00112233445566778899aabbccddeeff/";
                        panel.OpenSharing();
                        Assert(Has("扫码配对")&&Has("停止共享")&&Has("复制查看链接")&&Has("导出离线网页"),"Missing QR and active session actions");
                        panel.SharedUrl=savedUrl;
                        Click("停止共享");
                        Assert(Has("原链接已失效")&&!Has("复制查看链接")&&panel.SharedUrl()=="","Stop returns to the unshared page");
                        Click("返回");
                        Assert(Has("高级设置")&&Has("登录 Flow Music")&&fake.Requests.Count==beforeSharing&&
                            panel.SharedUrl?.Invoke()=="","Viewing sharing options must not open a listener or trigger a refresh");
                        Console.WriteLine("OK  read-only sharing options, offline export action and back without starting a server");
                        done=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                        Click("登录 Flow Music");
                        Assert(launches==2&&musicOnly,"Music must stay separate");
                        done.SetResult(true);
                        for(int i=0;i<50&&J.Bool(await Plugin("getSettings"),"signingIn");i++)await Task.Delay(20);
                        panel.ShowSettings();
                        Click("高级设置");Click("改用日常浏览器的账号");
                        for(int i=0;i<30&&tray.Independent;i++)await Task.Delay(20);
                        Assert(!tray.Independent&&new Preferences(root).IntervalMinutes==savedInterval,"Browser mode switch failed");
                        services.Login=(music,stop)=>Task.FromException(new System.IO.IOException());
                        tray.OpenIndependent();tray.Tick();
                        Assert(!tray.Independent&&!J.Bool(await Plugin("getSettings"),"signingIn"),"Failed launch changed mode or blocked sign in");
                        Console.WriteLine("OK  direct Google login, no intermediate dialog, duplicate clicks, resume, optional music, fallback and start failure");
                        await Plugin("saveSettings",3);tray.Tick();
                        panel.ShowSettings();
                        int beforeInterval=new Preferences(root).IntervalMinutes;
                        Click("Codex 来源");
                        for(int i=0;i<20&&new Preferences(root).Enabled.Any(Sources.Codex);i++)await Task.Delay(25);
                        Assert(!new Preferences(root).Enabled.Any(Sources.Codex)&&panel.Configuring,"Toggling source off must persist and stay on settings");
                        await Task.Delay(100);
                        Click("延长刷新间隔");
                        await Task.Delay(850);
                        Assert(new Preferences(root).IntervalMinutes>beforeInterval,"Interval stepper did not save after debounce");
                        await Plugin("saveSettings",0);tray.Tick();
                        Assert(fake.Connected&&J.Int(await Plugin("getSettings"),"sources",-1)==0,"Can re-enable from popup with all sources off");
                        panel.ShowSettings();
                        Assert(Has("高级设置")&&!Has("清空本地数据")&&!Has("局域网共享"),"Desktop settings should stay compact");
                        Click("高级设置");
                        Assert(!Has("确认清空"),"Destructive reset must have its own confirmation");
                        Click("清空本地数据");Click("确认清空 3.6 数据");
                        for(int i=0;i<30&&!Has("欢迎使用");i++)await Task.Delay(60);
                        Assert(Has("欢迎使用")&&!new Preferences(root).Configured&&fake.Registrations==0&&!fake.Connected,"Incomplete reset");
                        Assert(!File.ReadAllText(Path.Combine(root,"tray_usage.json")).Contains("credits"),"Cleared data came back");
                        int beforePostponeChats=fake.Chats;
                        Click("稍后配置");n=fake.Requests.Count;tray.Tick();
                        Assert(Has("所有查询都已关闭")&&fake.Chats==beforePostponeChats&&fake.Clis==0&&fake.Requests.Count==n,"Postpone must disable all sources");
                        Console.WriteLine("OK  one-click deployment, 12 automatic Google pages and grants, custom intervals, silent wait, legacy guard, no-window retry, pause, grants isolation, wizard, Codex only, progressive reads, hidden UI, billing, cancel, reconnect, reset and postpone");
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
            for(int i=0;i<30;i++){
                panel.Hide();show.Set();var timer=Stopwatch.StartNew();
                tray.Tick();panel.UpdateLayout();open[i]=timer.Elapsed.TotalMilliseconds;
                timer.Restart();panel.Switch(!panel.IsChat);panel.UpdateLayout();change[i]=timer.Elapsed.TotalMilliseconds;
                await Dispatcher.Yield(DispatcherPriority.Background);
            }
            Array.Sort(open);Array.Sort(change);
            Console.WriteLine("30 mock runs: dispatcher-to-layout P95 reopen={0:F1} ms, switch={1:F1} ms (not screen paint or network)",open[28],change[28]);
        }
    }
}
