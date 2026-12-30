using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace FluxLine {
    internal static class IndependentTests {
        static void Assert(bool ok,string error){if(!ok)throw new Exception("Headless refresh: "+error);}
        internal static void Boundaries(string root){
            var google=QuotaProfile.LoginStartInfo(@"C:\Test\chrome.exe",LoginTarget.Google);
            Assert(!google.UseShellExecute&&google.Arguments.Contains("--disable-extensions")&&
                google.Arguments.Contains("--new-window https://accounts.google.com/AccountChooser?continue=https%3A%2F%2Fgemini.google.com%2Fusage")&&
                !google.Arguments.Contains("flowmusic")&&!google.Arguments.Contains("remote-debugging"),"wrong interactive login route");
            Assert(QuotaProfile.LoginStartInfo(@"C:\Test\chrome.exe",LoginTarget.FlowMusic).Arguments.EndsWith("https://www.flowmusic.app/settings"),
                "wrong optional music route");
            Assert(QuotaProfile.LoginStartInfo(@"C:\Test\chrome.exe",LoginTarget.OpenAI).Arguments.EndsWith(IndependentSession.GrantUrl),
                "wrong OpenAI billing login route");
            string profile=Path.Combine(root,"FluxLineQuotaProfile");
            QuotaProfile.CheckFolder(profile,true);
            QuotaProfile.CheckFolder(profile,false);
            foreach(string other in new[]{root,Path.Combine(profile,"Default"),"FluxLineQuotaProfile"}){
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
            Assert(IndependentSession.AllowedGrant(IndependentSession.GrantUrl),"rejected exact OpenAI grant URL");
            foreach(var changed in new[]{
                IndependentSession.GrantUrl+"?a=1",IndependentSession.GrantUrl+"#top",IndependentSession.GrantUrl+"/",
                IndependentSession.GrantUrl.Replace("https://","http://"),IndependentSession.GrantUrl.Replace("platform.","api.")
            })Assert(!IndependentSession.AllowedGrant(changed),"accepted modified OpenAI grant URL "+changed);
            Assert(ProcessElevation.BuildArgs(null)=="--no-de-elevate","empty elevation args");
            Assert(ProcessElevation.BuildArgs(new[]{"--startup","--no-de-elevate","--refresh"})=="--startup --refresh --no-de-elevate",
                "deduplicate de-elevate guard");
            Assert(ProcessElevation.BuildArgs(new[]{"C:\\My Folder\\a"})=="\"C:\\My Folder\\a\" --no-de-elevate",
                "quote spaces in de-elevate args");
            Assert(!ProcessElevation.TryRelaunchUnelevated(new[]{"--no-de-elevate"}),"guard must prevent relaunch loop");
            _ = ProcessElevation.IsElevated();
            _ = ProcessElevation.IsSplitElevated();
            Console.WriteLine("OK  headless profile path, fixed quota routes, OpenAI billing and elevation guards");
        }
        internal static async Task Verify(string root,Tray tray,Panel panel,TrialServices fake,string[] pages,Func<string,bool> has){
            fake.Credits="461";
            int baseStarts=fake.Starts,baseCloses=fake.Closes,baseReqs=fake.Requests.Count;
            panel.Refresh();tray.Tick();
            Assert(fake.Starts==baseStarts+1&&fake.Closes==baseCloses+1&&
                fake.Requests.Skip(baseReqs).SequenceEqual(pages)&&has("461")&&!panel.Running,
                "manual refresh must use one short-lived session and display updated credits");
            fake.Interrupt="redirected";
            baseReqs=fake.Requests.Count;
            panel.QueryWeb("project");
            Assert(fake.Requests.Skip(baseReqs).SequenceEqual(new[]{"usage"})&&panel.DetailNotice.Contains("1/2")&&has("461"),
                "project redirect must stop only the detail request");
            fake.Interrupt="";fake.BlockWeb=true;
            panel.QueryWeb("more");Assert(panel.Running,"detail did not start");panel.QueryWeb("more");
            for(int i=0;i<40&&panel.Running;i++)await Task.Delay(25);
            fake.BlockWeb=false;tray.Tick();
            Assert(fake.Starts==fake.Closes&&!panel.Running&&has("461"),"cancelled detail query leaked a session");

            fake.Interrupt="login";
            baseReqs=fake.Requests.Count;
            panel.Refresh();tray.Tick();
            Assert(fake.Requests.Skip(baseReqs).SequenceEqual(new[]{"gemini"})&&fake.Starts==fake.Closes&&
                new Preferences(root).Paused&&has("登录")&&!has("461"),
                "expired login must stop, close the session and pause");
            fake.Interrupt="";baseReqs=fake.Requests.Count;
            panel.Refresh();tray.Tick();
            Assert(!new Preferences(root).Paused&&has("461")&&fake.Starts==fake.Closes&&
                pages.All(p=>fake.Requests.Skip(baseReqs).Contains(p)),"manual resume after login expiry failed");

            fake.BlockWeb=true;
            baseReqs=fake.Requests.Count;
            panel.Refresh();
            Assert(fake.Starts==fake.Closes+1&&panel.Running,"manual in-flight refresh did not start");
            panel.Refresh();
            for(int i=0;i<40&&panel.Running;i++)await Task.Delay(25);
            tray.Tick();
            Assert(fake.Starts==fake.Closes&&!panel.Running&&new Preferences(root).Paused&&
                fake.Requests.Skip(baseReqs).SequenceEqual(new[]{"gemini"}),"cancel leaked a session or launched another page");
            fake.BlockWeb=false;baseReqs=fake.Requests.Count;
            panel.Refresh();tray.Tick();
            Assert(pages.All(p=>fake.Requests.Skip(baseReqs).Contains(p))&&has("461")&&fake.Starts==fake.Closes,
                "manual refresh after cancellation did not recover");
            baseReqs=fake.Requests.Count;
            panel.QueryGrants();
            Assert(fake.Requests.Skip(baseReqs).SequenceEqual(new[]{"grants"})&&fake.Starts==fake.Closes,
                "grants query must open and dispose a short-lived session");
            Console.WriteLine("OK  short-lived headless sessions, redirect guard, expiry pause, cancel & grant lifecycle");
        }
    }
}
