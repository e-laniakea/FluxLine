using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static Laniakea.PanelTone;

namespace Laniakea {
    internal sealed partial class Panel {
        internal Func<bool> CloudReady,CloudEnabled,CloudBusy;
        internal Func<string> CloudStatus,CloudLink,CloudUser,CloudDeviceCode,CloudDeviceUri;
        internal Action CloudSwitch,CloudLoginDevice,CloudCheckDevice,CloudCancelDevice,CloudSignOut;
        internal Action<string> CloudLoginToken;
        TextBlock cloudLine;
        PasswordBox tokenInput;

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
            bool busy=CloudBusy?.Invoke()==true;
            string user=CloudUser?.Invoke()??"";
            string deviceCode=CloudDeviceCode?.Invoke()??"";
            tokenInput=null;
            apply="返回看板";submit=ReturnToBoard;back="返回";secondary=SetupBack;

            if(!configured){
                bool hasOAuth=!string.IsNullOrEmpty(GitHubTransport.ActiveClientId);
                var intro=new StackPanel{Margin=M(16,14,16,14)};
                intro.Children.Add(Txt("使用 GitHub 账号同步手机",14.5,Ink,true));
                intro.Children.Add(new TextBlock{
                    Text="零服务器部署 · 通过你的 GitHub 私有 Gist 同步脱敏额度，Android 与 iPhone 随时查看并可远程触发刷新。",
                    Foreground=B(Sub),FontSize=12,TextWrapping=TextWrapping.Wrap,Margin=M(0,6,0,0),LineHeight=19
                });

                if(!string.IsNullOrEmpty(deviceCode)){
                    var codeStack=new StackPanel{HorizontalAlignment=HorizontalAlignment.Center,Margin=M(12,10,12,10)};
                    var codeTxt=Txt(deviceCode,22,Ink,true);
                    codeTxt.HorizontalAlignment=HorizontalAlignment.Center;
                    codeStack.Children.Add(codeTxt);
                    var sub=Txt("点击可再次复制授权码，在浏览器完成确认",11.5,Accent);
                    sub.HorizontalAlignment=HorizontalAlignment.Center;sub.Margin=M(0,4,0,0);
                    codeStack.Children.Add(sub);
                    var codeBox=Button(codeStack,"复制授权码 "+deviceCode,()=>{
                        try{Clipboard.SetText(deviceCode);CloudNote("已复制授权码 "+deviceCode+"，请在浏览器粘贴确认");}
                        catch{}
                    },ControlBg,new CornerRadius(10));
                    codeBox.BorderBrush=B(CardBorder);codeBox.BorderThickness=new Thickness(1);
                    codeBox.Margin=M(0,12,0,0);
                    intro.Children.Add(codeBox);
                    var openBtn=ChoiceButton("再次打开 GitHub 授权页",()=>{
                        string uri=CloudDeviceUri?.Invoke()??"https://github.com/login/device";
                        try{Clipboard.SetText(deviceCode);}catch{}
                        try{Process.Start(new ProcessStartInfo(uri){UseShellExecute=true});}catch{}
                    },false);
                    openBtn.Margin=M(0,10,0,0);openBtn.Height=32;
                    intro.Children.Add(openBtn);
                    body.Children.Add(CardGroup(intro));
                    cloudLine=Txt(CloudStatus?.Invoke()??"等待浏览器确认授权…",11.5,Sub);
                    cloudLine.TextWrapping=TextWrapping.Wrap;cloudLine.TextAlignment=TextAlignment.Center;
                    cloudLine.HorizontalAlignment=HorizontalAlignment.Center;cloudLine.Margin=M(4,10,4,0);
                    body.Children.Add(cloudLine);
                    apply="我已完成授权，立即检查";
                    submit=()=>CloudCheckDevice?.Invoke();
                    back="取消登录";secondary=()=>CloudCancelDevice?.Invoke();
                    return;
                }

                if(hasOAuth){
                    var oauthBtn=ChoiceButton(busy?"正在连接 GitHub…":"使用 GitHub 一键登录",()=>{if(!busy)CloudLoginDevice?.Invoke();},true);
                    oauthBtn.Margin=M(0,12,0,0);oauthBtn.Height=36;
                    intro.Children.Add(oauthBtn);
                    var altHint=Txt("或直接粘贴最小权限 Token（仅勾选 gist）",11.5,Dim);
                    altHint.Margin=M(0,12,0,0);
                    intro.Children.Add(altHint);
                }else{
                    var genBtn=ChoiceButton("打开 GitHub 生成同步口令（仅 Gist 权限）",()=>{
                        try{Process.Start(new ProcessStartInfo(GitHubTransport.TokenCreateUrl){UseShellExecute=true});}
                        catch{SetupMessage("无法打开浏览器，请手动访问 GitHub 设置生成 gist 令牌。",true);}
                    },false);
                    genBtn.Margin=M(0,12,0,0);genBtn.Height=34;
                    intro.Children.Add(genBtn);
                    var pasteHint=Txt("生成后将口令粘贴到下方（仅保存于本机 DPAPI 加密区）：",11.5,Sub);
                    pasteHint.Margin=M(0,10,0,0);
                    intro.Children.Add(pasteHint);
                }

                var inputBorder=new Border{
                    Background=B(ControlBg),BorderBrush=B(CardBorder),BorderThickness=new Thickness(1),
                    CornerRadius=new CornerRadius(8),Padding=M(8,4,8,4),Margin=M(0,6,0,0)
                };
                tokenInput=new PasswordBox{
                    Background=Brushes.Transparent,BorderThickness=new Thickness(0),
                    Foreground=B(Ink),CaretBrush=B(Ink),FontSize=12.5,Height=24,
                    VerticalContentAlignment=VerticalAlignment.Center,IsEnabled=!busy
                };
                System.Windows.Automation.AutomationProperties.SetName(tokenInput,"GitHub 同步口令");
                inputBorder.Child=tokenInput;
                intro.Children.Add(inputBorder);
                var privHint=Txt("绝不读取代码仓库、邮箱或个人资料，仅读写名为 laniakea-sync.json 的私有 Gist。",11,Dim);
                privHint.TextWrapping=TextWrapping.Wrap;privHint.Margin=M(0,8,0,0);
                intro.Children.Add(privHint);
                body.Children.Add(CardGroup(intro));

                cloudLine=Txt(CloudStatus?.Invoke()??"",11.5,Sub);
                cloudLine.TextWrapping=TextWrapping.Wrap;cloudLine.TextAlignment=TextAlignment.Center;
                cloudLine.HorizontalAlignment=HorizontalAlignment.Center;cloudLine.Margin=M(4,10,4,0);
                body.Children.Add(cloudLine);

                apply=busy?"正在验证…":"登录并开启同步";
                submit=()=>{
                    if(busy)return;
                    string tok=tokenInput?.Password??"";
                    CloudLoginToken?.Invoke(tok);
                };
                back="返回";secondary=SetupBack;
                return;
            }

            if(!enabled){
                var card=CardGroup(new StackPanel{Margin=M(16,14,16,14),Children={
                    Txt("手机同步已暂停"+(user==""?"":"（@"+user+"）"),14.5,Ink,true),
                    new TextBlock{Text="恢复后，Android 与 iPhone 端即可继续查看实时额度并远程请求刷新。",
                        Foreground=B(Sub),FontSize=12.5,TextWrapping=TextWrapping.Wrap,Margin=M(0,8,0,0),LineHeight=20}
                }});
                card.Margin=M(0,8,0,0);body.Children.Add(card);
                var signOutTxt=Txt("退出 GitHub 账号",12,Danger,true);
                signOutTxt.HorizontalAlignment=HorizontalAlignment.Center;
                var signOutBtn=Button(signOutTxt,"退出 GitHub 账号",()=>CloudSignOut?.Invoke());
                signOutBtn.Margin=M(0,12,0,0);signOutBtn.Padding=M(10,6,10,6);
                body.Children.Add(signOutBtn);
                apply="恢复同步";submit=()=>CloudSwitch?.Invoke();return;
            }

            string address=CloudLink();
            bool hasImage=!string.IsNullOrEmpty(address)&&address.Length<=ShareQr.MaxLength;
            if(hasImage){
                var bmp=ShareQr.Render(address);
                // Render at exact 1:1 native integer pixel size so zero aliasing/blur occurs on monitor screens.
                double side=Math.Min(305,bmp.PixelWidth);
                var qrImg=new Image{Source=bmp,Width=side,Height=side,Stretch=Stretch.Uniform,SnapsToDevicePixels=true};
                RenderOptions.SetBitmapScalingMode(qrImg,BitmapScalingMode.NearestNeighbor);
                var frame=new Border{Background=Brushes.White,CornerRadius=new CornerRadius(12),Padding=new Thickness(10),
                    HorizontalAlignment=HorizontalAlignment.Center,Margin=M(0,4,0,6),SnapsToDevicePixels=true,Child=qrImg};
                body.Children.Add(frame);
                PairText("Android 登录同一 GitHub 账号，或手机直接扫码秒连",13,Ink,4,true);
                PairText("iPhone 扫码在 Safari 打开 →「添加到主屏幕」即成全屏 App",11.5,Sub,4);
            }else{
                PairText("Android / iPhone 登录同一 GitHub 账号即可同步",13.5,Ink,10,true);
                PairText("也可点击下方「复制快捷链接」直接导入手机端",11.5,Sub,4);
            }
            PairText("快捷链接含同步凭据（仅本地解析，不经过第三方），请勿转发他人",11,Dim,8);
            cloudLine=Txt(CloudStatus?.Invoke()??"",12,Sub);
            cloudLine.Margin=M(1,10,1,0);
            cloudLine.HorizontalAlignment=HorizontalAlignment.Center;
            body.Children.Add(cloudLine);

            var actionRow=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center,Margin=M(0,8,0,0)};
            var stopBtn=Button(Txt("暂停并清空快照",11.5,Amber,true),"停止同步并清空云端快照",()=>SetupView(SetupPage.StopSync));
            stopBtn.Padding=M(10,5,10,5);
            var outBtn=Button(Txt("退出账号",11.5,Danger,true),"退出 GitHub 账号",()=>CloudSignOut?.Invoke());
            outBtn.Padding=M(10,5,10,5);outBtn.Margin=M(8,0,0,0);
            actionRow.Children.Add(stopBtn);actionRow.Children.Add(outBtn);
            body.Children.Add(actionRow);

            apply="完成";submit=ReturnToBoard;
            back="复制快捷链接";
            secondary=()=>{
                if(string.IsNullOrEmpty(address)||CloudLink()!=address)return;
                try{Clipboard.SetText(address);SetupMessage("已复制快捷链接，请仅传给自己的手机。");}
                catch{SetupMessage("复制失败，请扫码或手动登录。",true);}
            };
        }
    }
}
