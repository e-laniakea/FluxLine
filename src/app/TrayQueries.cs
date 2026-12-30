using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using D=System.Collections.Generic.Dictionary<string,object>;

namespace FluxLine {
    internal sealed partial class Tray {
        long chatDue,cliDue,webDue,lastWebAt,grantDue,lastGrantAt,claudeDue;
        readonly SemaphoreSlim browserLock=new SemaphoreSlim(1,1);
        bool CanReadPages=>!SigningIn&&!QuotaProfile.Pending;
        long RetryPeriod=>Math.Min(900000L,settings.WebInterval);
        long NextGrantAt=>CanReadPages&&Enabled.Any(Sources.Grants)&&!settings.Paused&&grantDue!=long.MaxValue?grantDue:0;
        long NextWebAt=>CanReadPages&&Enabled.Any(Sources.Google)&&!settings.Paused&&webDue!=long.MaxValue?webDue:0;
        bool retriedStats;
        int webFailures;
        CancellationTokenSource chatCancel,cliCancel,webCancel,grantCancel,claudeCancel;
        Task chatTask,cliTask,webTask,grantTask,claudeTask;
        string progress="",notice="",chatNotice="",grantNotice="",details="",cliNotice="",claudeNotice="";
        const string LoginRequired="登录已过期 · 请到设置里重新登录";
        bool BillingBusy=>grantCancel!=null;
        bool GoogleBusy=>cliCancel!=null||webCancel!=null;
        bool ClaudeBusy=>claudeCancel!=null;
        bool Busy=>chatCancel!=null||GoogleBusy||BillingBusy||ClaudeBusy;

        Task StopJobs(Sources targets){
            var jobs=new List<Task>();
            if(targets.Any(Sources.Claude)&&claudeCancel!=null){claudeCancel.Cancel();jobs.Add(claudeTask);}
            if(targets.Any(Sources.Codex)&&chatCancel!=null){chatCancel.Cancel();jobs.Add(chatTask);}
            if(targets.Any(Sources.Agy)&&cliCancel!=null){cliCancel.Cancel();jobs.Add(cliTask);}
            if(targets.Any(Sources.Grants)&&grantCancel!=null){grantCancel.Cancel();jobs.Add(grantTask);}
            if(targets.Any(Sources.Google)&&webCancel!=null){webCancel.Cancel();jobs.Add(webTask);}
            return Task.WhenAll(jobs);
        }
        void PauseWeb(){
            progress="";
            webDue=long.MaxValue;
            try{settings.Pause();}catch{window.ShowNote("暂停仅本次有效，设置无法保存");}
        }
        void RefreshAll(){
            if(changing||quitting||SigningIn)return;
            if(Busy){
                claudeCancel?.Cancel();chatCancel?.Cancel();grantCancel?.Cancel();cliCancel?.Cancel();
                if(webCancel!=null){
                    if(window.ActiveGroup=="common")PauseWeb();
                    webCancel.Cancel();
                }
                return;
            }
            if(Enabled.Any(Sources.Claude))RefreshClaude();
            if(Enabled.Any(Sources.ChatTab))RefreshChat();
            if(Enabled.Any(Sources.GoogleTab))RefreshGoogle();
        }
        void RefreshClaude(){
            if(changing||quitting||!Enabled.Any(Sources.Claude))return;
            if(claudeCancel!=null){claudeCancel.Cancel();return;}
            StartClaude();
        }
        void StartClaude(){
            if(claudeCancel!=null||!Enabled.Any(Sources.Claude))return;
            claudeCancel=new CancellationTokenSource();claudeTask=QueryClaude(claudeCancel);
        }
        async Task QueryClaude(CancellationTokenSource job){
            var token=job.Token;
            claudeNotice="";Update();
            try{
                var result=await services.Claude(token);
                token.ThrowIfCancellationRequested();
                store.SetClaude(result);visible|=Sources.Claude;
                CloudFinished(Sources.Claude,true);
                claudeDue=Math.Min(ClaudeClient.Next(result,Snapshot.Clock,settings.WebInterval),
                    (long)J.Num(result,"at")+settings.WebInterval);
            }catch(OperationCanceledException){
                claudeNotice="canceled";claudeDue=Snapshot.Clock+settings.WebInterval;
            }catch(ClaudeException ex){
                claudeNotice=ex.Code;
                store.ClaudeFailed(claudeNotice);visible|=Sources.Claude;
                long wait=ex.Code=="rateLimit"?Math.Max(60000L,ex.RetryAfterSec*1000L):
                    Identity.Temporary(claudeNotice)?RetryPeriod:settings.WebInterval;
                claudeDue=Snapshot.Clock+wait;
            }catch{
                claudeNotice="network";
                store.ClaudeFailed(claudeNotice);visible|=Sources.Claude;
                claudeDue=Snapshot.Clock+RetryPeriod;
            }finally{job.Dispose();claudeCancel=null;Update();}
        }
        void RefreshChat(){
            if(changing||quitting||!Enabled.Any(Sources.ChatTab))return;
            if(chatCancel!=null||BillingBusy){
                chatCancel?.Cancel();grantCancel?.Cancel();return;
            }
            if(Enabled.Any(Sources.Codex)){retriedStats=false;StartChat();}
            if(Enabled.Any(Sources.Grants))StartGrants(true);
        }
        void StartChat(){
            if(chatCancel!=null||!Enabled.Any(Sources.Codex))return;
            chatCancel=new CancellationTokenSource();chatTask=QueryChat(chatCancel);
        }
        async Task QueryChat(CancellationTokenSource job){
            var token=job.Token;
            string owner="";long at=0;
            chatNotice="";visible&=~Sources.Codex;Update();
            void Publish(D raw){
                if(token.IsCancellationRequested)return;
                var result=ChatUsage.Parse(raw,Snapshot.Clock);
                dispatcher.BeginInvoke(new Action(()=>{
                    if(quitting||token.IsCancellationRequested||chatCancel!=job)return;
                    if(at==0)at=(long)J.Num(result,"at");
                    result["at"]=at;store.SetChat(result);visible|=Sources.Codex;Update();
                }));
            }
            try{
                var raw=await services.Chat(token,Publish,store.Salt,id=>Volatile.Write(ref owner,id));
                token.ThrowIfCancellationRequested();
                var result=ChatUsage.Parse(raw,at==0?Snapshot.Clock:at);
                store.SetChat(result);visible|=Sources.Codex;
                CloudFinished(Sources.Codex,J.Str(result,"status")=="ok");
                chatDue=Math.Min(ChatUsage.Next(result,Snapshot.Clock),(long)J.Num(result,"at")+settings.WebInterval);
                bool missing=!result.ContainsKey("tasks")||!result.ContainsKey("lifetimeTokens");
                if(missing&&!retriedStats)chatDue=Math.Min(chatDue,Snapshot.Clock+RetryPeriod);
                retriedStats=missing&&!retriedStats;
            }catch(OperationCanceledException){
                chatNotice="canceled";chatDue=Snapshot.Clock+settings.WebInterval;
            }catch(Exception ex){
                chatNotice=ex is CodexException issue?issue.Code:"storage";
                store.ChatFailed(chatNotice,Volatile.Read(ref owner));visible|=Sources.Codex;
                chatDue=Snapshot.Clock+(Identity.Temporary(chatNotice)?RetryPeriod:settings.WebInterval);
            }finally{job.Dispose();chatCancel=null;Update();}
        }
        void StartCli(){
            if(cliCancel!=null||!Enabled.Any(Sources.Agy))return;
            cliCancel=new CancellationTokenSource();cliTask=QueryCli(cliCancel);
        }
        async Task QueryCli(CancellationTokenSource job){
            var token=job.Token;
            cliNotice="";visible&=~Sources.Agy;Update();
            try{
                var result=await services.Cli(token);token.ThrowIfCancellationRequested();
                store.SetAgy(result);visible|=Sources.Agy;CloudFinished(Sources.Agy,true);cliDue=Snapshot.Clock+settings.WebInterval;
            }catch(OperationCanceledException){cliDue=Snapshot.Clock+settings.WebInterval;cliNotice="Antigravity 已停止";}
            catch(Exception ex){
                store.AgyFailed();
                bool retry=ex is AgyUsage.QueryError error&&error.Retry;
                cliDue=Snapshot.Clock+(retry?RetryPeriod:settings.WebInterval);
                cliNotice=ex is AgyUsage.QueryError?ex.Message:"请检查 Antigravity 安装和登录";
            }finally{job.Dispose();cliCancel=null;Update();}
        }
        void RefreshGoogle(){
            if(changing||quitting||!Enabled.Any(Sources.GoogleTab))return;
            if(GoogleBusy){
                if(webCancel!=null){
                    if(window.ActiveGroup=="common")PauseWeb();
                    webCancel.Cancel();
                }
                cliCancel?.Cancel();return;
            }
            if(Enabled.Any(Sources.Agy))StartCli();
            if(Enabled.Any(Sources.Google))StartWeb("common",true);
        }
        void OnDemand(string group){
            if(changing||quitting||!Enabled.Any(Sources.Google))return;
            if(webCancel!=null&&group==window.ActiveGroup){
                if(group=="common")PauseWeb();
                webCancel.Cancel();return;
            }
            StartWeb(group,true);
        }
        void RefreshGrants(){
            if(changing||quitting||!Enabled.Any(Sources.Grants))return;
            if(BillingBusy){grantCancel.Cancel();return;}
            StartGrants(true);
        }
        void StartGrants(bool manual){
            if(changing||quitting||BillingBusy||!Enabled.Any(Sources.Grants)||(!manual&&settings.Paused))return;
            if(SigningIn){if(manual)window.ShowNote("请先完成登录");return;}
            if(QuotaProfile.Pending){
                if(!settings.Paused)PauseWeb();
                grantNotice="登录未完成 · 请到设置里重新登录";Update();return;
            }
            if(manual&&settings.Paused){
                try{settings.Save(Enabled,false);if(Enabled.Any(Sources.Google)&&webCancel==null)webDue=Snapshot.Clock;}
                catch{window.ShowNote("无法恢复自动刷新");return;}
            }
            grantDue=long.MaxValue;
            grantCancel=new CancellationTokenSource();
            grantTask=QueryGrants(grantCancel);
        }
        void StartWeb(string group,bool manual){
            if(!Enabled.Any(Sources.Google))return;
            if(!manual&&settings.Paused)return;
            if(webCancel!=null){if(manual)window.ShowNote("请先停止当前网页查询");return;}
            if(SigningIn){if(manual)window.ShowNote("请先完成登录");return;}
            if(QuotaProfile.Pending){
                if(!settings.Paused)PauseWeb();
                notice=LoginRequired;Update();return;
            }
            if(manual&&settings.Paused&&group=="common"){
                webFailures=0;
                try{settings.Save(Enabled,false);if(Enabled.Any(Sources.Grants)&&!BillingBusy)grantDue=Snapshot.Clock;}
                catch{window.ShowNote("无法恢复自动刷新");return;}
            }else if(manual&&group=="common")webFailures=0;
            webCancel=new CancellationTokenSource();window.ActiveGroup=group;
            webTask=QueryPages(webCancel,group);
        }
        async Task<BrowserMeter.Report> CollectPages(CancellationTokenSource job,string group,bool keepHistory){
            var token=job.Token;
            await browserLock.WaitAsync(token);
            try{
                using(var session=services.CreateSession()){
                    var meter=new BrowserMeter(store,text=>dispatcher.BeginInvoke(new Action(()=>{
                        if(quitting||webCancel!=job||token.IsCancellationRequested)return;
                        progress=text;Update();
                    })),session.Exchange);
                    var pending=meter.Run(token,BrowserMeter.Select(group),keepHistory);
                    visible|=Sources.Google;Update();
                    return await pending;
                }
            }finally{browserLock.Release();}
        }
        async Task QueryPages(CancellationTokenSource job,string group){
            var token=job.Token;
            bool common=group=="common";
            window.DetailNotice="";window.DetailGroup=group;progress="正在读取网页额度";
            bool keepHistory=visible.Any(Sources.Google);
            if(common){window.WebSuccessful=false;notice=details="";visible&=~Sources.Google;webDue=long.MaxValue;}
            else if(!visible.Any(Sources.Google))store.Forget(Sources.Google);
            try{
                var report=await CollectPages(job,group,keepHistory);
                if(quitting||token.IsCancellationRequested)return;
                CloudFinished(Sources.Google,report.Stop==""&&report.Parsed>0);
                if(!common&&report.Stop!="mismatch"){
                    window.DetailNotice=report.Summary;
                    return;
                }
                notice=report.Summary;details=report.Details;
                window.WebSuccessful=report.HomeReady;
                if(report.Stop=="login"||report.Stop=="redirected")notice=LoginRequired;
                else if(report.Stop=="mismatch")notice="账号不一致 · 请到设置里重新登录";
                else if(report.Stop=="noBrowser"||report.Stop=="timeout"||report.Stop=="network")
                    notice=ProcessElevation.IsElevated()?"请以普通用户权限重启看板":"网页查询暂时失败，稍后自动重试";
                else if(report.Pause)notice="自动刷新已暂停";
                else if(report.Stop==""&&!report.Complete){
                    var items=J.Obj(report.Save(),"items");
                    foreach(var page in BrowserMeter.Common){
                        string code=J.Str(items,page.Id);
                        if(code=="login"||code=="redirected"){
                            window.WebSuccessful=page.Id=="music"&&Array.TrueForAll(BrowserMeter.Common,p=>p.Id=="music"||J.Str(items,p.Id)=="ok");
                            notice=window.WebSuccessful
                                ?"更新 "+report.Parsed+" 项 · Flow Music 可单独登录"
                                :"更新 "+report.Parsed+" 项 · "+page.Title+" 需登录";
                            break;
                        }
                    }
                }
                if(report.Stop=="mismatch"){lastWebAt=0;window.DetailNotice=notice;}
                if(report.Pause)PauseWeb();
                else if(common&&!settings.Paused){
                    long now=Snapshot.Clock;
                    if(report.Refreshed)lastWebAt=(long)J.Num(store.Dashboard(Sources.Google),"lastRun");
                    if(report.Stop==""){webFailures=0;webDue=now+settings.WebInterval;}
                    else{
                        webFailures++;
                        long backoff=report.Stop=="noBrowser"?60000L:webFailures==1?60000L:webFailures==2?300000L:900000L;
                        webDue=now+Math.Min(backoff,settings.WebInterval);
                    }
                }
            }catch(Exception){
                if(quitting||token.IsCancellationRequested)return;
                if(!common){window.DetailNotice="网页查询失败，请稍后重试";return;}
                notice=ProcessElevation.IsElevated()?"请以普通用户权限重启看板":"网页查询暂时失败，稍后自动重试";
                webFailures++;
                if(!settings.Paused){
                    long backoff=webFailures==1?60000L:webFailures==2?300000L:900000L;
                    webDue=Snapshot.Clock+Math.Min(backoff,settings.WebInterval);
                }
            }finally{
                job.Dispose();webCancel=null;progress="";window.ActiveGroup="";Update();
            }
        }
        async Task QueryGrants(CancellationTokenSource job){
            var token=job.Token;
            grantNotice="";visible&=~Sources.Grants;store.Forget(Sources.Grants);Update();
            long delay=settings.WebInterval;
            try{
                await browserLock.WaitAsync(token);
                D result;
                try{
                    using(var session=services.CreateSession())
                        result=await GrantUsage.Query(session.Exchange,token);
                }finally{browserLock.Release();}
                token.ThrowIfCancellationRequested();
                var code=J.Str(result,"status");
                if(Identity.Temporary(code)||code=="noBrowser")delay=RetryPeriod;
                else if(code=="closed"||code=="changed"){
                    grantNotice="页面发生变化 · 稍后重试";delay=RetryPeriod;
                }
                store.SetGrants(result);
                CloudFinished(Sources.Grants,code=="ok");
                lastGrantAt=(long)J.Num(result,"at");
                visible|=Sources.Grants;
            }catch(OperationCanceledException){
                grantNotice=token.IsCancellationRequested?"查询已停止":"查询超时，稍后自动重试";
                if(!token.IsCancellationRequested)delay=RetryPeriod;
            }catch(Exception){
                grantNotice="账单查询失败，稍后自动重试";delay=RetryPeriod;
            }finally{
                job.Dispose();grantCancel=null;
                grantDue=delay<0?long.MaxValue:Snapshot.Clock+delay;
                Update();
            }
        }
    }
}
