using System;
using System.Threading.Tasks;
using D=System.Collections.Generic.Dictionary<string,object>;

namespace Laniakea {
    internal sealed partial class Tray {
        // The local settings channel stays available even if no pages are enabled.
        // Only an explicitly selected source is eligible for a quota request.
        long nextPluginCheck;
        internal void MaintainPlugin(long now){
            if(Connected||now<nextPluginCheck||!settings.Configured||settings.PluginOff||
               settings.Paused||SigningIn||changing||quitting)return;
            if(!Enabled.Any(Sources.Grants)&&(!Enabled.Any(Sources.Google)||Independent))return;
            PreparePlugin();
        }
        void PreparePlugin(){
            if(settings.PluginOff||quitting)return;
            nextPluginCheck=Snapshot.Clock+60000;
            try{
                var info=services.Detect();
                if(!info.Extension){
                    services.RestoreFiles();
                    info=services.Detect();
                    if(!info.Extension)return;
                }
                if(info.Registration!="")services.Register(true);
                if(browser!=null)return;
                var link=services.CreateLink();
                browser=link;
                link.Control=json=>dispatcher.InvokeAsync(()=>HandlePlugin(link,json)).Task.Unwrap();
                link.Start();
            }catch{if(browser!=null&&!Connected)StopPlugin();}
        }
        void StopPlugin(){
            waitingForWindow=false;progress="";
            var old=browser;
            browser=null;
            old?.Dispose();
        }
        string ConnectionHint(){
            if(Connected)return browser.SilentTabs?"已识别扩展":"请更新额度助手";
            var info=services.Detect();
            if(!info.Extension)return "未能准备扩展文件，请检查本机目录权限";
            if(!info.Chrome)return "请先安装并打开 Chrome";
            return info.Registration!=""?"请启用本机扩展支持":"请载入本版扩展，旧版无法配对";
        }
        void Register(bool add){
            if(!CanChangeSettings())return;
            if(!add&&Enabled.Any(Sources.Chrome)){
                window.SetupMessage("请先在扩展里关闭网页来源和 API 赠金。",true);
                return;
            }
            try{
                if(add&&!services.Detect().Extension){window.SetupMessage("请检查本机目录权限后重启看板。",true);return;}
                services.Register(add);
                if(settings.Configured)settings.Save(Enabled,settings.Paused,null,!add);
                if(add)PreparePlugin();else StopPlugin();
                window.SetupMessage(add?ConnectionHint():"已停用扩展支持");
            }catch{window.SetupMessage("无法更改本机扩展配置。",true);}
        }
        internal async Task SetIndependent(bool enable,int minutes){
            if(!Preferences.ValidInterval(minutes))throw new ArgumentOutOfRangeException(nameof(minutes));
            if(quitting||changing||SigningIn)throw new InvalidOperationException("请先完成当前操作");
            if(!enable&&!Independent)return;
            var selected=enable?Enabled|Sources.Google:Enabled;
            await SaveSources(selected,!enable&&settings.Paused,settings.Repository,minutes,true,enable);
            if(!quitting)Tick();
        }
        async Task SaveSources(Sources selected,bool paused,string repo,int? intervalMinutes=null,bool deploy=false,bool? independent=null,bool keepSetup=false){
            changing=true;
            try{
                var previous=Enabled;
                if(previous!=selected||independent.HasValue)StopSharing();
                int oldMinutes=settings.IntervalMinutes;
                bool wasPaused=settings.Paused;
                var removed=previous&~selected;
                // Re-signing into the same dedicated profile can change its owner.
                // Drop the old Google account and all its readings on either switch.
                var forget=removed|(independent.HasValue?Sources.Google:Sources.None);
                await StopJobs(forget|(paused?Sources.Chrome:Sources.None));
                if(quitting)return;
                settings.Save(selected,paused,repo,intervalMinutes:intervalMinutes,independent:independent);
                if(forget!=Sources.None)ClearCloud(false);
                visible&=selected&~forget;
                store.Forget(forget);
                if(!selected.Any(Sources.Google)||independent.HasValue)lastWebAt=0;
                if(independent.HasValue||!selected.Any(Sources.Google)||paused||!previous.Any(Sources.Google)||wasPaused){
                    window.DetailNotice="";
                    waitingForWindow=false;notice=details="";
                    if(webCancel==null)progress="";
                }
                if(!selected.Any(Sources.Agy))cliNotice="";
                if(!selected.Any(Sources.Grants)){grantNotice="";lastGrantAt=0;}
                if(!selected.Any(Sources.Codex))chatNotice="";
                window.Repository=ReleaseChannel.Publisher!=""?ReleaseChannel.Publisher:settings.Repository;
                window.EnabledSources=selected;
                long now=Snapshot.Clock;
                if(!previous.Any(Sources.Codex))chatDue=now;
                if(!previous.Any(Sources.Agy))cliDue=now;
                if(oldMinutes!=settings.IntervalMinutes){
                    chatDue=Math.Min(chatDue,now+settings.WebInterval);
                    cliDue=Math.Min(cliDue,now+settings.WebInterval);
                }
                if(paused||!selected.Any(Sources.Grants))grantDue=long.MaxValue;
                else if(!previous.Any(Sources.Grants)||wasPaused||deploy&&!independent.HasValue)grantDue=now;
                else if(oldMinutes!=settings.IntervalMinutes&&!BillingBusy)
                    grantDue=Math.Max(now,lastGrantAt+settings.WebInterval);
                if(paused||!selected.Any(Sources.Google))webDue=long.MaxValue;
                else if(!previous.Any(Sources.Google)||wasPaused||deploy)webDue=now;
                else if(oldMinutes!=settings.IntervalMinutes&&webCancel==null)
                    webDue=Math.Max(now,lastWebAt+settings.WebInterval);
                if(!keepSetup){
                    bool preferChat=selected.Any(Sources.Codex)?window.IsChat||!previous.Any(Sources.Codex):
                        window.IsChat&&!previous.Any(Sources.Codex)&&previous.Any(Sources.Grants);
                    window.EndSetup(selected.UseChat(preferChat));
                    store.SelectChat(window.IsChat);
                }
            }finally{changing=false;Update();}
        }
        async Task<string> HandlePlugin(IQuotaLink link,string json){
            if(quitting||link!=browser||!link.Connected)return null;
            var request=J.Parse(json);
            string id=J.Str(request,"id"),type=J.Str(request,"type"),error="";
            if(J.Int(request,"v")!=1||!Guid.TryParseExact(id,"N",out _))return null;
            try{
                if(type=="getSettings"){ /* Read only. Never start a query on detection. */ }
                else if(!link.SilentTabs)error="请更新额度助手";
                else if(SigningIn)error="请先完成登录并关闭专用窗口";
                else if(changing)error="正在保存设置，请稍后重试";
                else if(type=="openAccount"){
                    if(request.Count!=3)return null;
                    OpenIndependent();
                }else if(type=="saveSettings"){
                    if(!request.TryGetValue("sources",out var mask)||!(mask is int value)||(value&~(int)Sources.All)!=0||
                        !request.TryGetValue("paused",out var pause)||!(pause is bool paused))
                        error="来源设置无效";
                    else if(request.TryGetValue("intervalMinutes",out var minutes)&&!Preferences.ValidInterval(minutes))
                        error="刷新间隔必须为 5 到 1440 分钟的整数";
                    else if(request.TryGetValue("deploy",out var flag)&&(!(flag is bool)||
                        (bool)flag&&(paused||!((Sources)value).Any(Sources.Chrome))))
                        error="请先启用网页来源和自动刷新";
                    else{
                        var selected=(Sources)value;
                        ObserveBrowser();
                        await SaveSources(selected,paused&&selected.Any(Sources.Chrome),settings.Repository,
                            minutes as int?,J.Bool(request,"deploy"));
                        Tick();
                    }
                }else if(type=="refresh"){
                    if(Busy)error="正在刷新，请稍候";
                    else if(!settings.Configured||!Enabled.Any(Sources.Codex|Sources.Agy|(settings.Paused?Sources.None:Sources.Chrome)))
                        error="请先选择可刷新的来源";
                    else{
                        if(Enabled.Any(Sources.Codex)){retriedStats=false;StartChat();}
                        if(Enabled.Any(Sources.Grants)&&!settings.Paused)StartGrants(true);
                        if(Enabled.Any(Sources.Agy))StartCli();
                        if(Enabled.Any(Sources.Google)&&!settings.Paused)StartWeb("common",true);
                    }
                }else return null;
            }catch{error="操作未完成，请重新读取设置";}
            if(quitting||link!=browser)return null;
            var info=services.Detect();
            // Never return local paths, user names, credentials, repositories or readings.
            return J.Json(new D{["v"]=1,["type"]="settings",["id"]=id,["sources"]=(int)Enabled,
                ["paused"]=settings.Paused,["independent"]=Independent,["signingIn"]=SigningIn,["configured"]=settings.Configured,["codex"]=info.Codex,
                ["intervalMinutes"]=settings.IntervalMinutes,["nextAt"]=Enabled.Any(Sources.Google)?NextWebAt:NextGrantAt,["lastAt"]=Enabled.Any(Sources.Google)?lastWebAt:lastGrantAt,
                ["result"]=Enabled.Any(Sources.Google)?progress!=""?progress:waitingForWindow&&!CanReadPages?PendingReason:notice:"",
                ["agy"]=info.Agy,["version"]=LocalRelease.Current.ToString(3),["busy"]=Busy,["error"]=error});
        }
    }
}
