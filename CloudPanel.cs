using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static Laniakea.PanelTone;
namespace Laniakea {
    internal sealed partial class Panel {
        internal Func<bool> CloudReady,CloudEnabled;
        internal Func<string> CloudStatus,CloudLink;
        internal Action CloudSwitch;
        TextBlock cloudLine;
        internal void CloudNote(string message){
            if(setup==SetupPage.Cloud&&cloudLine!=null)cloudLine.Text=message;
        }
        internal void OpenCloud(){SetupView(SetupPage.Cloud);}
        void PairText(string text,double size,PanelTone color,double top,bool bold=false){
            var line=Txt(text,size,color,bold);
            line.HorizontalAlignment=HorizontalAlignment.Center;
            line.TextWrapping=TextWrapping.Wrap;
            line.TextAlignment=TextAlignment.Center;
            line.Margin=M(3,top,3,0);
            body.Children.Add(line);
        }
        void CloudView(out string apply,out Action submit,out string back,out Action secondary){
            bool configured=CloudReady?.Invoke()==true,enabled=CloudEnabled?.Invoke()==true;
            apply="返回看板";submit=ReturnToBoard;back="返回";secondary=SetupBack;
            if(!configured){
                ChatText("首次使用需部署手机同步服务",Ink,16);
                ChatText("解压云端部署包，双击「开始部署.cmd」并完成 Cloudflare 授权。配置成功后这里会显示配对码。",Sub,5);
                ChatText("只在家里使用，可在高级设置开启局域网共享。",Sub);
                return;
            }
            if(!enabled){
                ChatText("手机同步已停止",Ink,16);
                ChatText("恢复后，已配对的设备可以再次查看额度并请求刷新。",Sub);
                apply="恢复云端同步";submit=()=>CloudSwitch?.Invoke();return;
            }
            string address=CloudLink();
            bool hasImage=!string.IsNullOrEmpty(address)&&address.Length<=154;
            if(hasImage){
                var bmp=ShareQr.Render(address);
                double side=bmp.PixelWidth*5.0/6;
                var img=new Image{Source=bmp,Width=side,Height=side,HorizontalAlignment=HorizontalAlignment.Center,
                    Margin=M(0,18,0,8)};
                RenderOptions.SetBitmapScalingMode(img,BitmapScalingMode.NearestNeighbor);
                body.Children.Add(img);
                PairText("打开手机端，点「扫码配对」",15,Ink,12,true);
                PairText("配对一次，以后打开手机就能查看额度。",12.5,Sub,7);
            }else PairText("请用配对链接连接手机",14,Ink,16,true);
            PairText("请勿分享"+(hasImage?"二维码或":"")+"配对链接",11.5,Dim,14);
            cloudLine=Txt(CloudStatus?.Invoke()??"",12,Sub);
            cloudLine.Margin=M(1,20,1,0);
            cloudLine.HorizontalAlignment=HorizontalAlignment.Center;
            body.Children.Add(cloudLine);
            apply="完成";submit=ReturnToBoard;
            back="复制配对链接";
            secondary=()=>{
                if(string.IsNullOrEmpty(address)||CloudLink()!=address)return;
                try{Clipboard.SetText(address);SetupMessage("已复制，请仅传给自己的设备。");}
                catch{SetupMessage("复制失败，请扫码。",true);}
            };
        }
    }
}
