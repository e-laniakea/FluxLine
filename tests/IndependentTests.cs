using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using D=System.Collections.Generic.Dictionary<string,object>;

namespace Laniakea {
    // The desktop and extension intentionally return different balances. No
    // test in this fixture uses a real profile, browser process or network.
    internal sealed class IndependentTests {
        readonly TrialServices data=new TrialServices{Credits="461"};
        int opened,closed;
        sealed class Batch:IQuotaSession {
            readonly IndependentTests owner;
            bool disposed;
            internal Batch(IndependentTests owner){this.owner=owner;}
            public Task<string> Exchange(string request,CancellationToken token){
                if(disposed)throw new ObjectDisposedException("mock session");
                return owner.data.Exchange(request,token);
            }
            public void Dispose(){
                if(disposed)return;
                disposed=true;
                owner.closed++;
            }
        }
        internal IQuotaSession Open(){
            opened++;
            return new Batch(this);
        }
        static void Assert(bool ok,string error){if(!ok)throw new Exception("Independent refresh: "+error);}
        internal static void Boundaries(string root){
            var google=QuotaProfile.LoginStartInfo(@"C:\Test\chrome.exe",false);
            Assert(!google.UseShellExecute&&google.Arguments.Contains("--disable-extensions")&&
                google.Arguments.Contains("--new-window https://accounts.google.com/AccountChooser?continue=https%3A%2F%2Fgemini.google.com%2Fusage")&&
                !google.Arguments.Contains("flowmusic")&&!google.Arguments.Contains("remote-debugging"),"wrong interactive login route");
            Assert(QuotaProfile.LoginStartInfo(@"C:\Test\chrome.exe",true).Arguments.EndsWith("https://www.flowmusic.app/settings"),
                "wrong optional music route");
            string profile=Path.Combine(root,"LaniakeaQuotaProfile");
            QuotaProfile.CheckFolder(profile,true);
            QuotaProfile.CheckFolder(profile,false);
            foreach(string other in new[]{root,Path.Combine(profile,"Default"),"LaniakeaQuotaProfile"}){
                try{
                    QuotaProfile.CheckFolder(other,false);
                    throw new Exception("Accepted an unrelated profile");
                }catch(IOException){}
            }
            foreach(var page in BrowserMeter.Pages){
                var u=new Uri(page.Url);
                Assert(IndependentSession.Allowed(page,page.Url),"rejected fixed route "+page.Id);
                Assert(IndependentSession.Allowed(page,"https://"+u.Host+"/u/2"+u.PathAndQuery),"rejected numbered Google account");
                foreach(var changed in new[]{
                    "http://"+u.Host+u.PathAndQuery,"https://"+u.Host+".invalid"+u.PathAndQuery,
                    "https://"+u.Host+":8181"+u.PathAndQuery,"https://visitor@"+u.Host+u.PathAndQuery,
                    "https://"+u.Host+"/signin","https://accounts.google.com/","about:blank"
                })Assert(!IndependentSession.Allowed(page,changed),"accepted a different page for "+page.Id);
                if(u.Query.Length!=0){
                    Assert(!IndependentSession.Allowed(page,page.Url+"&timeRange=today"),"ambiguous time range");
                    Assert(!IndependentSession.Allowed(page,page.Url+"&time%52ange=last-28-days"),"duplicate encoded range");
                    Assert(!IndependentSession.Allowed(page,u.GetLeftPart(UriPartial.Path)+"?project=sample"),"missing range");
                    Assert(IndependentSession.Allowed(page,page.Url+"&project=sample"),"selected project rejected");
                    Assert(IndependentSession.Allowed(page,u.GetLeftPart(UriPartial.Path)+"?project=sample&timeRange=last-28-days"),"reordered range");
                }
            }
            Console.WriteLine("OK  independent profile path and fixed quota route validation");
        }
        internal async Task Verify(string root,Tray tray,Panel panel,TrialServices extension,string[] pages,
            Func<string,bool> has,Func<Task<D>> settings){
            var requests=data.Requests;
            int baseline=extension.Requests.Count;
            Assert(!tray.Independent&&opened==0&&!J.Bool(await settings(),"independent"),"must default to extension mode");
            extension.Connected=extension.WindowAvailable=false;
            extension.WindowSignal++;tray.Tick();
            await tray.SetIndependent(true,23);tray.Tick();
            var saved=new Preferences(root);
            Assert(saved.Independent&&!saved.Paused&&saved.IntervalMinutes==23&&saved.Enabled==(Sources.Google|Sources.Grants),
                "enabling must preserve selected sources and set the interval");
            Assert(requests.SequenceEqual(pages)&&opened==1&&closed==1&&extension.Requests.Count==baseline,
                "one short-lived session must serve all twelve scheduled pages without Chrome");
            Assert(!panel.Running&&has("461")&&!has("300")&&has("250")&&has("更新于")&&has("下次 ")&&!has("浏览器已关闭"),
                "fresh isolated data must remain visible without an extension pipe or owner label");
            panel.QueryGrants();
            Assert(opened==1&&extension.Requests.Count==baseline,"an offline billing click cannot launch a browser");

            extension.Connected=extension.WindowAvailable=true;
            extension.WindowSignal++;tray.Tick();
            var interval=await settings();
            Assert(J.Bool(interval,"independent")&&J.Num(interval,"lastAt")>0&&
                Math.Abs(J.Num(interval,"nextAt")-J.Num(interval,"lastAt")-23*60000)<2000,
                "reconnection must keep the desktop deadline");
            panel.QueryWeb("project");
            Assert(requests.Skip(pages.Length).SequenceEqual(new[]{"usage","limits"})&&closed==2&&opened==2,
                "detail pages must use the selected account");
            Assert(extension.Requests.Skip(baseline).SequenceEqual(new[]{"grants"})&&!requests.Contains("grants"),
                "only automatic billing should use the normal browser");
            baseline=extension.Requests.Count;
            extension.Connected=false;tray.Tick();
            extension.Connected=true;extension.WindowSignal++;tray.Tick();
            Assert(extension.Requests.Skip(baseline).SequenceEqual(new[]{"grants"}),"Revalidate billing on reconnect");
            baseline=extension.Requests.Count;
            await Task.Delay(750);tray.Tick();
            Assert(opened==2&&extension.Requests.Count==baseline&&has("461")&&
                J.Num(await settings(),"nextAt")==J.Num(interval,"nextAt"),"reconnect ran a duplicate batch or hid fresh data");

            async Task CheckHome(D initial,string balance){
                tray.Tick();
                var current=await settings();
                Assert(opened==closed&&!panel.Running&&!panel.GrantBusy&&!new Preferences(root).Paused&&has(balance)&&
                    J.Num(current,"nextAt")==J.Num(initial,"nextAt")&&J.Num(current,"lastAt")==J.Num(initial,"lastAt")&&
                    J.Str(current,"result")==J.Str(initial,"result"),"a detail query changed the scheduled refresh or home readings");
            }
            data.Interrupt="redirected";panel.QueryWeb("project");
            Assert(requests.Last()=="usage"&&panel.DetailNotice.Contains("1/2"),"project redirect should stop only the detail request");
            await CheckHome(interval,"461");
            data.Interrupt="";data.BlockWeb=true;
            panel.QueryWeb("more");Assert(panel.Running,"detail did not start");panel.QueryWeb("more");
            for(int i=0;i<40&&panel.Running;i++)await Task.Delay(25);
            data.BlockWeb=false;
            await CheckHome(interval,"461");

            data.Interrupt="login";
            int first=requests.Count;panel.Refresh();tray.Tick();
            Assert(requests.Skip(first).SequenceEqual(new[]{"gemini"})&&extension.Requests.Count==baseline&&
                opened==closed&&new Preferences(root).Paused&&
                has("登录")&&!has("461")&&J.Num(await settings(),"nextAt",-1)==0,
                "expired login must stop, release the process and pause without using the extension account");
            data.Interrupt="";first=requests.Count;
            await tray.SetIndependent(true,23);tray.Tick();
            Assert(requests.Skip(first).SequenceEqual(pages)&&!new Preferences(root).Paused&&has("461"),
                "explicit reactivation must resume with one batch");
            Assert(extension.Requests.Skip(baseline).SequenceEqual(new[]{"grants"})&&!requests.Contains("grants"),
                "resume must revalidate billing once, exclusively in the extension account");
            baseline=extension.Requests.Count;

            extension.Connected=extension.WindowAvailable=false;
            extension.WindowSignal++;tray.Tick();
            data.BlockWeb=true;first=requests.Count;
            panel.Refresh();tray.Tick();
            Assert(opened==closed+1&&panel.Running,"manual offline refresh did not start");
            panel.Refresh();
            for(int i=0;i<40&&panel.Running;i++)await Task.Delay(25);
            tray.Tick();
            Assert(opened==closed&&!panel.Running&&new Preferences(root).Paused&&requests.Skip(first).SequenceEqual(new[]{"gemini"}),
                "cancel leaked a session or launched another page");
            data.BlockWeb=false;first=requests.Count;panel.Refresh();tray.Tick();
            Assert(requests.Skip(first).SequenceEqual(pages)&&has("461")&&!has("300")&&
                opened==closed&&extension.Requests.Count==baseline,"offline refresh did not recover");
            int total=opened;
            await tray.SetIndependent(false,23);tray.Tick();
            Assert(!new Preferences(root).Independent&&!has("461")&&opened==total&&extension.Requests.Count==baseline,
                "isolated readings or refresh jobs leaked into extension mode");
            extension.Connected=extension.WindowAvailable=true;
            extension.WindowSignal++;tray.Tick();
            Assert(extension.Requests.Skip(baseline).SequenceEqual(new[]{"grants"}.Concat(pages))&&
                has("300")&&!has("461")&&opened==total,"reconnection must revalidate grants and the queued Google batch");
            baseline=extension.Requests.Count;panel.Refresh();
            Assert(extension.Requests.Skip(baseline).SequenceEqual(pages)&&has("300")&&!has("461")&&opened==total,
                "switching back must read the extension account only");
            var active=await settings();
            extension.Interrupt="login";panel.QueryWeb("project");
            Assert(extension.Requests.Last()=="usage","expected an extension project request");
            await CheckHome(active,"300");
            extension.Interrupt="closed";panel.QueryWeb("more");
            Assert(extension.Requests.Last()=="billing","expected the extension billing detail");
            await CheckHome(active,"300");
            extension.Interrupt="";extension.BlockWeb=true;
            panel.QueryWeb("project");Assert(panel.Running,"project did not start");panel.Refresh();
            for(int i=0;i<40&&panel.Running;i++)await Task.Delay(25);
            await CheckHome(active,"300");
            panel.QueryGrants();Assert(panel.GrantBusy,"organization billing did not start");panel.QueryGrants();
            for(int i=0;i<40&&panel.GrantBusy;i++)await Task.Delay(25);
            extension.BlockWeb=false;
            await CheckHome(active,"300");
            Console.WriteLine("OK  independent session lifetime, offline refresh, reconnect, detail and billing isolation, sign-in expiry, cancellation and account switch");
        }
    }
}
