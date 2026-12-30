using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using D=System.Collections.Generic.Dictionary<string,object>;

namespace FluxLine {
    internal static class BrowserMeterTests {
        internal static void Run(string root){
            var folder=Directory.CreateDirectory(Path.Combine(root,"chrome")).FullName;
            var store=new UsageStore(folder);
            int requests=0;
            var meter=new BrowserMeter(store, s=>{},(text,token)=>{
                var query=J.Parse(text);var page=J.Str(query,"page");
                if(query.Count!=4||J.Str(query,"salt")!=store.Salt||text.Contains("://")||!BrowserMeter.Pages.Any(p=>p.Id==page))throw new Exception("Unexpected extension request");
                query["owner"]=new string('a',64);
                requests++;
                if(page=="gemini")query["lines"]=new[]{"当前用量","已使用 20.5％","每週上限","剩餘 85%"};
                if(page=="credits"){
                    query["accountName"]="Lin Chen";query["lines"]=new[]{"AI credits 300","test@example.invalid"};
                }
                if(page=="limits")query["lines"]=new[]{"Gemini 4 Neon","Text-out models","0 / 30","0 / 100K","0 / 300"};
                if(page=="billing")query["state"]="noBilling";
                return Task.FromResult(J.Json(query));
            });
            var seen=meter.Run(CancellationToken.None,BrowserMeter.Pages).GetAwaiter().GetResult();
            var snap=new Snapshot(store.Snapshot(),Snapshot.Clock);
            if(requests!=13||seen.Parsed!=3||seen.Complete||snap.Last<=0||snap.DisplayName!="Lin Chen"||snap.Rows.Length!=1||snap.Web("gemini5").Text!="79.5%"||
                J.Json(snap.Raw).Contains("@"))throw new Exception("Lost quota or exposed address");
            int attempts=0,logins=0;
            var cold=new BrowserMeter(store,s=>{},(text,token)=>{
                var request=J.Parse(text);
                if(J.Str(request,"page")=="gemini"){
                    if(++attempts==1)request["state"]="timeout";
                    else request["lines"]=new[]{"当前用量","已使用 21％","每週上限","剩餘 85%"};
                }
                if(J.Str(request,"page")=="flow"){logins++;request["state"]="login";}
                return Task.FromResult(J.Json(request));
            });
            var partial=cold.Run(CancellationToken.None).GetAwaiter().GetResult();
            if(logins!=1||partial.Pause||partial.Attempted!=7||!partial.Refreshed||partial.Complete||
                !partial.Summary.Contains("已查 7/7")||J.Num(store.Snapshot(),"lastRun")<=0)
                throw new Exception("Flow login prevented a partial seven-page update");
            var flow=cold.Run(CancellationToken.None,BrowserMeter.Select("flow")).GetAwaiter().GetResult();
            if(flow.Pause||!new Snapshot(store.Snapshot(),Snapshot.Clock).Web("gemini5").Valid)
                throw new Exception("A Flow login must not clear the home readings");
            cold.Run(CancellationToken.None).GetAwaiter().GetResult();
            if(attempts!=3||logins!=3||new Snapshot(store.Snapshot(),Snapshot.Clock).Web("gemini5").Text!="79%")
                throw new Exception("Failed to retry a slow tab or retried a login");
            var invalid=new BrowserMeter(store,s=>{},(text,token)=>Task.FromResult("{}"));
            try{invalid.Run(CancellationToken.None).GetAwaiter().GetResult();throw new Exception("Accepted foreign response");}
            catch(InvalidDataException){}
            CommonBalances(folder);
            ScheduledDetails(folder);
            ManualScopes(folder);
            SwitchAccounts(folder);
            Console.WriteLine("OK  12 background requests, quota parsing, response correlation and privacy");
        }
        static void CommonBalances(string folder){
            var browser=new TrialServices();
            var store=new UsageStore(folder);
            string owner=new string('d',64),other=new string('e',64);
            Snapshot Read()=>new Snapshot(store.Snapshot(),Snapshot.Clock);
            BrowserMeter.Report Run(string flow="",string music="",string first="",bool history=false,string notebook=""){
                browser.Requests.Clear();
                var meter=new BrowserMeter(store,s=>{},async (text,token)=>{
                    var d=J.Parse(await browser.Exchange(text,token));
                    var page=J.Str(d,"page");
                    d["owner"]=owner;
                    if(page=="gemini"){
                        d["accountName"]="Example";
                        if(first!="")d["state"]=first;
                    }
                    if(page=="flow"&&flow!="")d["state"]=flow;
                    if(page=="notebook"&&notebook!=""&&(notebook!="once"||browser.Requests.Count(p=>p=="notebook")==1)){
                        d.Remove("lines");d["state"]=notebook=="login"?"login":"unavailable";
                    }
                    if(page=="music"&&music!=""){
                        if(music=="different")d["owner"]=other;
                        else if(music=="empty")d.Remove("lines");
                        else d["state"]=music;
                    }
                    return J.Json(d);
                });
                return meter.Run(CancellationToken.None,BrowserMeter.Common,history).GetAwaiter().GetResult();
            }
            if(!Run().Complete||!browser.Requests.SequenceEqual(new[]{"gemini","notebook","credits","storage","flow","music","colab"})||
                Read().Web("flow").Text!="150"||Read().Web("flowMusic").Text!="250"||Read().Web("colab").Text!="123")
                throw new Exception("Wrong automatic balance pages or values");
            if(!Run(notebook:"once").Complete||browser.Requests.Count!=8||browser.Requests.Last()!="notebook"||
                !Read().Web("notebook5").Valid||!Read().Web("notebookWeek").Valid)
                throw new Exception("An empty NotebookLM menu should recover once at the end of the home batch");
            var empty=Run(notebook:"always");
            if(empty.Pause||!empty.Refreshed||empty.Parsed!=6||browser.Requests.Count!=8||Read().Web("notebook5").Valid)
                throw new Exception("No repeated retries or stale readings for a persistent empty menu");
            if(!Run(notebook:"login").Pause||browser.Requests.Count!=2)
                throw new Exception("Never retry a login challenge");
            Run();
            var at=Read().Last;
            var missing=Run(first:"noBrowser",history:true);
            if(missing.Pause||missing.Refreshed||missing.Attempted!=1||!Read().Web("flow").Old||
                !Read().Web("colab").Old||Read().Last!=at||Read().DisplayName!="")
                throw new Exception("Losing a window should retain only verified history");
            Run(first:"noBrowser");
            if(Read().Web("flow").Valid||Read().Last!=0)throw new Exception("Unconfirmed history on cold start");
            Run();
            var partial=Run("login","redirected");
            if(!partial.Refreshed||partial.Pause||partial.Complete||partial.Parsed!=5||!partial.Summary.Contains("更新 5 项")||
                Read().Last<=0||Read().Web("flow").Valid||Read().Web("flowMusic").Valid||!Read().Web("colab").Valid)
                throw new Exception("Optional services must not block or retain invalid readings");
            partial=Run("timeout","empty");
            if(!partial.Refreshed||partial.Pause||partial.Parsed!=5||browser.Requests.Count!=8||browser.Requests.Last()!="flow"||
                Read().Web("flowMusic").Valid||!Read().Web("colab").Valid)
                throw new Exception("Retry only the unavailable network page");
            if(Run(music:"different").Stop!="mismatch"||Read().Web("flowMusic").Valid)
                throw new Exception("Mixed optional balance accounts");
            if(!Run("closed").Pause||browser.Requests.Last()!="flow"||Read().Web("colab").Valid)
                throw new Exception("Optional takeover must stop this round");
            Console.WriteLine("OK  7 home pages, partial balances, no-window history, retry, owner and takeover safety");
        }
        static void ScheduledDetails(string folder){
            var store=new UsageStore(Path.Combine(folder,"scheduled"));
            var browser=new TrialServices();
            string main=new string('c',64),other=new string('d',64);
            Snapshot Read()=>new Snapshot(store.Snapshot(),Snapshot.Clock);
            BrowserMeter.Report Check(string target,string challenge){
                browser.Requests.Clear();
                var meter=new BrowserMeter(store,s=>{},async (text,token)=>{
                    var answer=J.Parse(await browser.Exchange(text,token));
                    bool selected=J.Str(answer,"page")==target;
                    if(selected&&challenge=="slow"){
                        if(browser.Requests.Count(p=>p==target)==1){answer["state"]="unavailable";answer.Remove("lines");}
                        selected=false;
                    }
                    answer["owner"]=selected?other:main;
                    if(selected&&challenge!="")answer["state"]=challenge;
                    return J.Json(answer);
                });
                return meter.Run(CancellationToken.None,BrowserMeter.Select("all")).GetAwaiter().GetResult();
            }
            if(!Check("","").Complete||!Read().Web("cloudGrant").Valid)throw new Exception("Missing initial billing data");
            if(!Check("billing","slow").Complete||browser.Requests.Count!=13||browser.Requests.Last()!="billing"||!Read().Web("cloudGrant").Valid)
                throw new Exception("Delayed billing summary must retry only once without reopening other pages");
            foreach(string page in new[]{"usage","limits","billing","studio","build"}){
                string key=BrowserMeter.Pages.Single(p=>p.Id==page).Keys.SingleOrDefault();
                foreach(string reason in new[]{"login","redirected"}){
                    var result=Check(page,reason);
                    var snap=Read();
                    if(result.Pause||!result.Refreshed||!result.HomeReady||result.Parsed!=11||result.Attempted!=12||
                        browser.Requests.Count!=12||J.Str(snap.Raw,"webOwner")!=main||snap.Web("credits").Text!="300"||
                        J.Str(J.Obj(result.Save(),"items"),page)!=reason||
                        (key!=null?snap.Web(key).Valid:J.Str(snap.Project(page),"state")!=reason))
                        throw new Exception("Optional Studio challenge changed owner, retained prior value or stopped scheduling: "+page);
                }
                var conflict=Check(page,"");
                var after=Read();
                if(!conflict.Pause||conflict.Stop!="mismatch"||browser.Requests.Last()!=page||after.Last!=0||
                    J.Str(after.Raw,"webOwner")!=main||(key!=null?after.Web(key).Valid:J.Str(after.Project(page),"state")!="mismatch"))
                    throw new Exception("A confirmed different account must not contribute any readings: "+page);
            }
            Console.WriteLine("OK  12 scheduled pages, optional Studio login, verified account conflict and stale data isolation");
        }
        static void ManualScopes(string folder){
            var store=new UsageStore(folder);
            var browser=new TrialServices();
            string owner=new string('a',64),other=new string('b',64);
            BrowserMeter.Report Run(string group,string reason="",bool different=false){
                var meter=new BrowserMeter(store,s=>{},async (text,token)=>{
                    var d=J.Parse(await browser.Exchange(text,token));
                    d["owner"]=different?other:owner;
                    d["accountName"]="Example";
                    if(reason!="")d["state"]=reason;
                    return J.Json(d);
                });
                return meter.Run(CancellationToken.None,BrowserMeter.Select(group)).GetAwaiter().GetResult();
            }
            var all=Run("all");
            var auto=new Snapshot(store.Snapshot(),Snapshot.Clock);
            if(!all.Complete||!all.HomeReady||!all.Refreshed||all.Attempted!=12||
                !browser.Requests.SequenceEqual(new[]{"gemini","notebook","credits","storage","flow","music","colab","usage","limits","billing","studio","build"})||
                auto.Rows.Length!=1||J.Int(auto.Project("usage"),"total")!=5||auto.Web("cloudGrant").Text!="0.25"||
                auto.Web("studio").Text!="480"||auto.Web("studioBuild").Text!="85%")
                throw new Exception("Missing full 12-page readings: "+all.Summary);
            browser.Requests.Clear();
            var fast=Run("common");
            if(!fast.Complete||!fast.HomeReady||!fast.Refreshed||fast.Attempted!=7||
                !browser.Requests.SequenceEqual(new[]{"gemini","notebook","credits","storage","flow","music","colab"}))
                throw new Exception("Fast common batch must query only the 7 home pages: "+fast.Summary);
            if(!Run("project").Complete)throw new Exception("Missing project details");
            var before=store.Snapshot();
            if(new Snapshot(before,Snapshot.Clock).Rows.Length!=1)throw new Exception("Missing initial project row");
            foreach(string group in new[]{"project","more","flow","music","colab"}){
                foreach(string reason in new[]{"redirected","login","changed","closed","canceled","invalid","noBrowser"}){
                    var report=Run(group,reason,reason=="login"||reason=="redirected");
                    var after=store.Snapshot();
                    var snap=new Snapshot(after,Snapshot.Clock);
                    if(report.Stop!=reason||report.Pause||report.Refreshed||report.Attempted!=1||
                        snap.Last!=J.Num(before,"lastRun")||snap.DisplayName!="Example"||J.Str(after,"webOwner")!=owner||
                        J.Json(J.Obj(before,"webReport"))!=J.Json(J.Obj(after,"webReport"))||snap.Rows.Length!=0||
                        snap.Web("gemini5").Text!="75%"||snap.Web("credits").Text!="300"||
                        snap.Web("flow").Text!="150"||snap.Web("flowMusic").Text!="250"||snap.Web("colab").Text!="123")
                        throw new Exception("Manual query disrupted the home batch: "+group+" / "+reason);
                }
            }
            var stored=new UsageStore(folder).Snapshot();
            if(J.Num(stored,"lastRun")!=J.Num(before,"lastRun")||
                J.Str(J.Obj(J.Obj(stored,"webReport"),"items"),"gemini")!="ok")
                throw new Exception("Manual status replaced the saved home report");
            var conflict=Run("project","",true);
            var cleared=new Snapshot(store.Snapshot(),Snapshot.Clock);
            if(!conflict.Pause||conflict.Stop!="mismatch"||cleared.Last!=0||cleared.Web("credits").Valid||cleared.Rows.Length!=0)
                throw new Exception("A verified account mismatch must clear the dashboard");
            Run("common");
            var expired=Run("common","login");
            if(!expired.Pause||expired.Attempted!=1||new Snapshot(store.Snapshot(),Snapshot.Clock).Web("credits").Valid)
                throw new Exception("Core sign-out must clear prior readings");
            Console.WriteLine("OK  manual page isolation, saved home status, core sign-out and owner mismatch");
        }
        static void SwitchAccounts(string folder){
            const string alice="Alice";
            string a=new string('a',64),b=new string('b',64);
            Snapshot Read()=>new Snapshot(new UsageStore(folder).Snapshot(),Snapshot.Clock);
            BrowserMeter.Report Run(string name,string owner,string interrupted="",string creditState="",string other=null){
                var store=new UsageStore(folder);
                var meter=new BrowserMeter(store,s=>{},(text,token)=>{
                    var d=J.Parse(text);string page=J.Str(d,"page");
                    d["owner"]=page=="credits"&&other!=null?other:owner;
                    if(page=="gemini"){
                        if(new Snapshot(store.Snapshot(),Snapshot.Clock).Web("credits").Valid)throw new Exception("Old credits visible in flight");
                        d["accountName"]=name;d["lines"]=new[]{"Current usage",owner==a?"20% used":"60% used","Weekly limit","10% used"};
                    }else if(page=="notebook"){
                        if(interrupted!="")d["state"]=interrupted;
                        else d["lines"]=new[]{"Current usage","15% used"};
                    }else if(page=="credits"){
                        if(creditState!="")d["state"]=creditState;
                        else d["lines"]=new[]{"AI credits","1234"};
                    }else if(page=="storage")d["lines"]=new[]{"2 GB of 15 GB used"};
                    else if(page=="flow")d["lines"]=new[]{"Google Flow credits 150"};
                    else if(page=="music")d["lines"]=new[]{"250 credits"};
                    else if(page=="colab")d["lines"]=new[]{"Available: 123 compute units"};
                    return Task.FromResult(J.Json(d));
                });
                return meter.Run(CancellationToken.None,interrupted!=""?BrowserMeter.Pages:BrowserMeter.Common).GetAwaiter().GetResult();
            }
            foreach(var who in new[]{"Bob",alice})foreach(var key in new[]{b,""}){
                if(!Run(alice,a).Complete||Read().Web("credits").Text!="1,234"||Read().Last==0)throw new Exception("Initial credits");
                var result=Run(who,key,"redirected");
                var snap=Read();
                if(result.Attempted!=2||result.Complete||!result.Pause||snap.Web("credits").Valid||snap.Rows.Length!=0||
                    snap.Last!=0||snap.DisplayName!=who||snap.Web("gemini5").Text!="40%"||
                    J.Str(J.Obj(J.Obj(snap.Raw,"webReport"),"items"),"credits")!="skipped")throw new Exception("Cross-account contamination");
            }
            Run(alice,a);
            long stamp=(long)J.Num(J.Obj(J.Obj(Read().Raw,"web"),"credits"),"at");
            Run(alice,a,"","timeout");
            if(!Read().Web("credits").Old||!Read().Web("credits").Valid||!Read().Web("credits").Hint.Contains(Snapshot.Local(stamp,"MM/dd HH:mm")))throw new Exception("Verified stale credit");
            Run(alice,b,"","network");
            if(Read().Web("credits").Valid)throw new Exception("Different owner network fallback");
            Run(alice,a);Run(alice,a,"","timeout","");
            if(Read().Web("credits").Valid)throw new Exception("Unknown owner network fallback");
            if(Run(alice,b,"","",a).Stop!="mismatch"||Read().Web("credits").Valid)throw new Exception("Different profiles in one run");
            var closed=Run("Bob",b,"closed");
            if(closed.Attempted!=2||closed.Stop!="closed"||!closed.Pause)throw new Exception("Reopened taken tab");
            Console.WriteLine("OK  Alice 1,234 -> Bob 40%, 2/12, no credits; same name, unknown identity, verified offline fallback, takeover");
        }
    }
}
