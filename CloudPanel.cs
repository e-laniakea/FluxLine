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
                var card=CardGroup(new StackPanel{Margin=M(16,14,16,14),Children={
                    Txt("首次使用需部署手机同步服务",14.5,Ink,true),
                    new TextBlock{Text="解压云端部署包，双击「开始部署.cmd」并完成 Cloudflare 授权。配置成功后这里会显示配对码。",
                        Foreground=B(Sub),FontSize=12.5,TextWrapping=TextWrapping.Wrap,Margin=M(0,8,0,0),LineHeight=20}
                }});
                card.Margin=M(0,8,0,0);body.Children.Add(card);
                return;
            }
            if(!enabled){
                var card=CardGroup(new StackPanel{Margin=M(16,14,16,14),Children={
                    Txt("手机同步已停止",14.5,Ink,true),
                    new TextBlock{Text="恢复后，已配对的设备可以再次查看额度并请求刷新。",
                        Foreground=B(Sub),FontSize=12.5,TextWrapping=TextWrapping.Wrap,Margin=M(0,8,0,0),LineHeight=20}
                }});
                card.Margin=M(0,8,0,0);body.Children.Add(card);
                apply="恢复云端同步";submit=()=>CloudSwitch?.Invoke();return;
            }
            string address=CloudLink();
            bool hasImage=!string.IsNullOrEmpty(address)&&address.Length<=154;
            if(hasImage){
                var bmp=ShareQr.Render(address);
                double side=bmp.PixelWidth*5.0/6;
                var frame=new Border{Background=Brushes.White,CornerRadius=new CornerRadius(10),Padding=new Thickness(10),
                    HorizontalAlignment=HorizontalAlignment.Center,Margin=M(0,12,0,8),
                    Child=new Image{Source=bmp,Width=side,Height=side}};
                RenderOptions.SetBitmapScalingMode(frame.Child,BitmapScalingMode.NearestNeighbor);
                body.Children.Add(frame);
                PairText("打开手机端，点「扫码配对」",14.5,Ink,8,true);
                PairText("配对一次，以后打开手机就能查看额度。",12,Sub,5);
            }else PairText("请用配对链接连接手机",14,Ink,14,true);
            PairText("请勿分享"+(hasImage?"二维码或":"")+"配对链接",11.5,Dim,10);
            cloudLine=Txt(CloudStatus?.Invoke()??"",12,Sub);
            cloudLine.Margin=M(1,14,1,0);
            cloudLine.HorizontalAlignment=HorizontalAlignment.Center;
            body.Children.Add(cloudLine);
            var stopTxt=Txt("停止同步并清空云端快照",12,Danger,true);
            stopTxt.HorizontalAlignment=HorizontalAlignment.Center;
            var stopBtn=Button(stopTxt,"停止同步并清空云端快照",()=>SetupView(SetupPage.StopSync));
            stopBtn.Margin=M(0,10,0,0);stopBtn.Padding=M(10,6,10,6);
            body.Children.Add(stopBtn);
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
