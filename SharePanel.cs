using System;
using System.IO;
using System.Net.NetworkInformation;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static Laniakea.PanelTone;

namespace Laniakea {
    internal sealed partial class Tray {
        ShareServer server;
        void InstallShare(){
            window.SharedUrl=()=>server?.Address??"";
            window.ShareStart=network=>{
                if(quitting||changing||SigningIn||Enabled==Sources.None)throw new InvalidOperationException();
                StopSharing();
                try{
                    server=ShareServer.Start(network,()=>dispatcher.Invoke(new Func<string>(()=>
                        quitting||changing||SigningIn||server==null?null:RenderShared(true))));
                    NetworkChange.NetworkAddressChanged+=AddressChanged;
                }catch{StopSharing();throw;}
                Update();
            };
            window.ShareStop=()=>{StopSharing();Update();};
            window.ExportPage=()=>RenderShared(false);
        }
        string RenderShared(bool live){
            var data=new Snapshot(store.Dashboard(visible&Enabled,!Connected&&!Independent),Snapshot.Clock,cliNotice!="",settings.WebInterval);
            return SharePage.Render(data,Enabled,live);
        }
        void AddressChanged(object sender,EventArgs e){
            var active=server;
            if(active==null||dispatcher.HasShutdownStarted)return;
            dispatcher.BeginInvoke(new Action(()=>{
                if(active!=server||quitting)return;
                StopSharing();window.EndSharing("网络已变化，共享已停止。");Update();
            }));
        }
        void StopSharing(){
            if(server==null)return;
            NetworkChange.NetworkAddressChanged-=AddressChanged;
            server.Dispose();server=null;
        }
    }
    internal sealed partial class Panel {
        internal Func<string> SharedUrl,ExportPage;
        internal Action<ShareServer.Local> ShareStart;
        internal Action ShareStop;
        ShareServer.Local[] adapters;
        int currentNetwork;
        internal void OpenSharing(){
            adapters=ShareServer.Networks();currentNetwork=0;
            SetupView(SetupPage.Share);
        }
        internal void EndSharing(string message){
            if(setup!=SetupPage.Share)return;
            OpenSharing();SetupMessage(message);
        }
        void ShareContent(out string apply,out Action submit){
            string address=SharedUrl?.Invoke()??"";
            bool on=address!="";
            ChatText(on?"正在共享 · 只读":"在手机或其他电脑查看",on?Mint:Ink,8);
            if(on){
                var qr=new Image{Source=ShareQr.Render(address),Width=205,Height=205,
                    HorizontalAlignment=HorizontalAlignment.Center,Margin=M(0,5,0,6)};
                RenderOptions.SetBitmapScalingMode(qr,BitmapScalingMode.NearestNeighbor);
                body.Children.Add(qr);
                ChatText("同一网络下，打开安卓版点「扫码配对」。前台每分钟同步一次。",Sub,3);
                ChatText(address,Ink,3);
                InlineAction("复制查看链接",()=>{
                    if(SharedUrl?.Invoke()!=address){EndSharing("共享已结束");return;}
                    try{Clipboard.SetText(address);SetupMessage("已复制，只发给自己的设备。");}
                    catch{SetupMessage("复制失败，请扫码查看。",true);}
                });
                ChatText("HTTP 明文传输。停止共享或退出后，旧链接失效。",Warning,6);
            }else{
                ChatText("这台电脑负责自动刷新。其他设备在同一局域网内扫码查看，无需再登录。请保持电脑和托盘运行。",Sub,4);
                ChatText("仅限可信私人网络。HTTP 明文传输，持有链接的同网段设备可以查看已启用的额度。",Warning,8);
                if(EnabledSources==Sources.None)ChatText("请先在看板中启用额度来源。",Sub,10);
                else if(adapters.Length==0)ChatText("未找到可用的私人网络，请连接 Wi-Fi 或网线。",Sub,10);
                else{
                    var n=adapters[currentNetwork];
                    ChatText(n.Label+"  ·  "+n.Ip,Ink,14);
                    if(adapters.Length>1)InlineAction("切换网络",()=>{
                        currentNetwork=(currentNetwork+1)%adapters.Length;SetupView(SetupPage.Share);
                    });
                }
            }
            body.Children.Add(Rule(10,5));
            InlineAction("导出离线网页",ExportSnapshot);
            if(!on)ChatText("离线网页只保留导出时的额度，可直接在浏览器打开。",Sub,3);
            apply=on?"停止共享":EnabledSources==Sources.None?"返回设置":adapters.Length==0?"重新检测网络":"开启局域网共享";
            submit=()=>{
                if(on){ShareStop?.Invoke();EndSharing("已停止共享，原链接已失效。");return;}
                if(EnabledSources==Sources.None){SetupBack();return;}
                if(adapters.Length==0){OpenSharing();return;}
                try{
                    ShareStart(adapters[currentNetwork]);SetupView(SetupPage.Share);
                }catch{
                    ShareStop?.Invoke();OpenSharing();
                    SetupMessage("无法开启共享，请检查网络连接。",true);
                }
            };
        }
        void ExportSnapshot(){
            try{
                var dialog=new Microsoft.Win32.SaveFileDialog{Title="导出离线网页",DefaultExt=".html",
                    FileName="Laniakea-"+DateTime.Now.ToString("yyyyMMdd-HHmm")+".html",Filter="网页 (*.html)|*.html"};
                if(dialog.ShowDialog(this)!=true)return;
                File.WriteAllText(dialog.FileName,ExportPage(),new UTF8Encoding(false));
                SetupMessage("已导出快照，请妥善保管文件。");
            }catch{SetupMessage("无法保存文件，请检查写入权限。",true);}
        }
    }
}
