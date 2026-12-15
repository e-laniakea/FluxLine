using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using D=System.Collections.Generic.Dictionary<string,object>;

namespace Laniakea {
    internal sealed partial class Tray {
        CloudKeys cloud;
        string cloudFolder,cloudHint="尚未配置云同步";
        bool cloudPaused,cloudClearing,cloudSending,wasBusy,refill;
        long cloudNext,cloudLast,cloudRemote,cloudChanged;
        Sources cloudFresh;
        int cloudVersion;
        readonly CancellationTokenSource cloudStop=new CancellationTokenSource();
        internal Func<CloudKeys,bool,D,CancellationToken,Task<D>> SendCloud=CloudTransport.Post;
        string PauseFile=>Path.Combine(cloudFolder,"cloud.paused");
        string ClearFile=>Path.Combine(cloudFolder,"cloud.clear");
        void InstallCloud(string folder){
            cloudFolder=folder;
            try{
                cloud=CloudKeys.Load(folder);
                cloudPaused=File.Exists(PauseFile);
                cloudClearing=File.Exists(ClearFile);
                if(cloud!=null)cloudHint=cloudPaused?"已停止同步":"正在连接云端";
            }catch{cloudHint="配置不可用，请重新部署";}
            window.CloudLink=()=>cloud==null||cloudPaused?"":cloud.Link;
            window.CloudReady=()=>cloud!=null;
            window.CloudEnabled=()=>cloud!=null&&!cloudPaused;
            window.CloudStatus=()=>cloudHint;
            window.CloudSwitch=ToggleCloud;
        }
        void CloudNote(string text){
            cloudHint=text;
            window.CloudNote(text);
        }
        void ToggleCloud(){
            if(cloud==null||changing||quitting||SigningIn)return;
            try{
                if(!cloudPaused){
                    ClearCloud(true);
                }else{
                    File.Delete(PauseFile);
                    cloudPaused=false;cloudNext=0;
                    CloudNote("正在连接云端");
                    refill=true;
                }
                if(cloudPaused)window.OpenAdvanced();else window.OpenCloud();
            }catch{window.SetupMessage("无法保存云同步设置。",true);}
        }
        void ClearCloud(bool pause){
            if(cloud==null)return;
            pause=pause||cloudPaused;
            cloudVersion++;cloudRemote=0;cloudFresh=Sources.None;cloudLast=0;
            cloudNext=0;cloudClearing=true;refill=false;
            if(pause)cloudPaused=true;
            CloudNote("正在清除云端快照");
            try{
                if(pause)File.WriteAllText(PauseFile,"1");
                File.WriteAllText(ClearFile,"1");
            }catch{CloudNote("清理标记未保存，请保持联网");}
        }
        void CloudFinished(Sources source,bool ok){
            if(cloud==null||cloudPaused||quitting)return;
            if(ok)cloudFresh|=source;
            cloudChanged=Snapshot.Clock;
        }
        void StartRemoteQueries(Sources requested=Sources.All){
            // A remote request can only read the already enabled, unpaused sources.
            // In particular it cannot act like the desktop's toggle-to-cancel button.
            if(changing||quitting||SigningIn||!settings.Configured)return;
            var selected=Enabled&requested;
            if(selected.Any(Sources.Codex)&&chatCancel==null){retriedStats=false;StartChat();}
            if(selected.Any(Sources.Agy)&&cliCancel==null)StartCli();
            if(!settings.Paused){
                if(selected.Any(Sources.Grants)&&!BillingBusy&&GrantReady)StartGrants(false);
                if(selected.Any(Sources.Google)&&webCancel==null&&CanReadPages)StartWeb("common",false);
            }
        }
        internal void CloudTick(){
            if(cloud==null||cloudSending||quitting||changing||SigningIn)return;
            long now=Snapshot.Clock;
            if(!cloudClearing&&(cloudPaused||!settings.Configured||Enabled==Sources.None))return;
            // After a source/account change the old encrypted board has to be erased.
            // Rebuild only missing enabled readings, without waiting a full interval.
            if(refill&&!cloudClearing&&!cloudPaused){
                refill=false;
                StartRemoteQueries(Enabled&~cloudFresh);
            }
            if(Busy!=wasBusy){
                wasBusy=Busy;
                if(Busy)cloudNext=0;
                else {cloudChanged=now;cloudNext=Math.Min(cloudNext,now+1750);}
            }
            if(now<cloudNext)return;
            cloudSending=true;
            _=CloudStep(now);
        }
        async Task CloudStep(long now){
            int version=cloudVersion;
            bool clear=cloudClearing;
            bool busy=Busy||now-cloudChanged<1500;
            long finish=busy||clear?0:cloudRemote;
            var fresh=busy||clear?Sources.None:cloudFresh&Enabled;
            if(!busy&&!clear)cloudFresh=Sources.None;
            long changed=cloudChanged;
            cloudNext=now+15000;
            try{
                var msg=new D();
                if(!clear){
                    msg["busy"]=busy;
                    if(fresh!=Sources.None){
                        // Use the same allowlist as the local share, never the raw cache.
                        var snapshot=new Snapshot(store.Dashboard(visible&Enabled,!Connected&&!Independent),now,cliNotice!="",settings.WebInterval);
                        var html=SharePage.Render(snapshot,Enabled,false).Replace("离线快照","云端快照")
                            .Replace("导出于 ","采集于 ").Replace("仅包含导出时的读数","云端保存的最近读数");
                        msg["blob"]=cloud.Seal(html);
                    }
                    if(finish>0){
                        msg["done"]=finish;
                        msg["result"]=fresh==Sources.None?"failed":fresh==Enabled?"ok":"partial";
                    }
                }
                D reply=await SendCloud(cloud,clear,msg,cloudStop.Token);
                if(quitting||version!=cloudVersion)return;
                if(clear){
                    File.Delete(ClearFile);cloudClearing=false;refill=!cloudPaused;
                    CloudNote(cloudPaused?"同步已停止 · 云端已清空":"等待本次查询完成");
                    cloudNext=0;return;
                }
                if(finish!=0)cloudRemote=0;
                cloudLast=(long)J.Num(reply,"updatedAt");
                long requested=(long)J.Num(reply,"requested"),done=(long)J.Num(reply,"done");
                if(requested>done&&cloudRemote==0&&requested>0){
                    cloudRemote=requested;
                    cloudFresh=Sources.None;cloudChanged=Snapshot.Clock;
                    StartRemoteQueries();
                    cloudNext=0;
                }else if(cloudRemote!=0&&done>=cloudRemote)cloudRemote=0;
                if(!busy&&changed==cloudChanged)cloudChanged=0;
                CloudNote(cloudRemote>0?"已收到手机请求 · 正在查询":
                    cloudLast>0?"已连接 · 最近同步 "+Snapshot.Local(cloudLast,"MM/dd HH:mm"):"云端已连接 · 等待首轮读数");
            }catch(CloudConflict){
                if(version==cloudVersion){
                    cloudRemote=0;cloudFresh|=fresh;cloudNext=Snapshot.Clock+2500;
                    CloudNote("请求已过期，正在同步最新读数");
                }
            }catch{
                if(!quitting&&version==cloudVersion){
                    cloudFresh|=fresh;
                    cloudNext=Snapshot.Clock+15000;
                    CloudNote(clear?"待联网清除 · 15 秒后重试":"云端暂不可用 · 15 秒后重试");
                }
            }finally{cloudSending=false;}
        }
        internal async Task CloudOffline(){
            cloudStop.Cancel();
            if(cloud==null||cloudPaused&&!cloudClearing)return;
            try{
                using(var exit=new CancellationTokenSource(1900))
                    await SendCloud(cloud,cloudClearing,cloudClearing?new D():new D{["busy"]=false,["offline"]=true},exit.Token);
            }catch{/* The heartbeat expires even on abrupt termination. */}
        }
    }
}
