using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Automation;
using static Laniakea.PanelTone;

namespace Laniakea {
    internal sealed partial class Panel {
        internal LoginStart Login=new LoginStart();
        string footerNote="";
        LocalRelease available;
        internal string Repository="";
        bool checking;
        internal void ShowNote(string note){
            if(footerNote==note)return;
            footerNote=note;
            if(IsVisible&&!Configuring)Footer();
        }
        Border FooterButton(string icon,string caption,Action action,string hint) {
            var content=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center};
            content.Children.Add(Glyph(icon,Ink,15));
            var text=Txt(caption,12.5);text.Margin=M(6);
            content.Children.Add(text);
            var b=Button(content,hint,action,Tile);
            b.CornerRadius=new CornerRadius(4);
            b.BorderThickness=new Thickness(1);b.BorderBrush=B(Divider);
            return b;
        }
        CheckBox StartupCheck(){
            bool enabled=false,valid=true;
            try{enabled=Login.Enabled;}catch{valid=false;}
            var root=Row(30,21,0);
            var box=Put(root,new Border{Width=14,Height=14,CornerRadius=new CornerRadius(3),
                Background=B(enabled?CheckFill:Tile),BorderBrush=B(enabled?CheckFill:CheckEdge),
                BorderThickness=new Thickness(1),HorizontalAlignment=HorizontalAlignment.Left});
            if(enabled)box.Child=Glyph("tick",Tick,12);
            Put(root,Txt("开机启动",12.5,valid?Ink:Dim),1);
            var check=new CheckBox{Content=root,Cursor=Cursors.Hand,IsEnabled=valid,IsChecked=enabled,
                Template=new ControlTemplate(typeof(CheckBox)){
                    VisualTree=new FrameworkElementFactory(typeof(ContentPresenter))
                },
                ToolTip=valid?"登录 Windows 后自动在托盘运行":"无法读取 Windows 启动项"};
            AutomationProperties.SetName(check,"开机启动");
            check.MouseEnter+=(s,e)=>box.BorderBrush=B(Sky);
            check.MouseLeave+=(s,e)=>box.BorderBrush=B(enabled?CheckFill:CheckEdge);
            check.Click+=(s,e)=>{
                try{Login.Enabled=check.IsChecked==true;footerNote=Login.Enabled?"已开启静默启动":"已关闭开机启动";}
                catch{footerNote="无法更改启动项";}
                Footer();
            };
            return check;
        }
        void Footer(){
            if(Configuring)return;
            footer.Children.Clear();
            var line=Put(footer,Rule());line.VerticalAlignment=VerticalAlignment.Top;
            var option=Put(footer,Row(35,0,-1));
            option.VerticalAlignment=VerticalAlignment.Top;option.Margin=M(0,2);
            Put(option,StartupCheck());
            if(available!=null&&footerNote==""&&!checking){
                var update=Button(Txt("查看新版 v"+available.Number.ToString(3)+"  ↗",12,Sky),available.Folder==null?"打开 GitHub Releases":"打开新版所在文件夹",ShowRelease);
                update.Padding=M(5,5,0,5);
                Put(option,update,1,true);
            }else{
                string version="v"+LocalRelease.Current.ToString(3);
                var msg=Txt(checking?"正在检查版本…":footerNote!=""?footerNote:version,11.5,footerNote!=""?Sky:Sub);
                msg.ToolTip=footerNote!=""?footerNote:"Laniakea "+version;
                Put(option,msg,1,true);
            }
            var actions=Put(footer,Row(31,-1,8,-1));
            actions.VerticalAlignment=VerticalAlignment.Bottom;actions.Margin=M(0,0,0,12);
            Put(actions,FooterButton("updates","检查更新",CheckUpdates,"检查 Laniakea 更新"));
            Put(actions,FooterButton("exit","退出",()=>Exit?.Invoke(),"退出 Laniakea"),2);
        }
        internal async void CheckUpdates(){
            if(checking)return;
            string channel=Repository;
            checking=true;footerNote="";available=null;Footer();
            try{
                if(channel!=""){
                    var latest=await Task.Run(()=>ReleaseChannel.Latest(channel));
                    if(channel!=Repository)return;
                    if(latest>LocalRelease.Current)available=new LocalRelease{Number=latest};
                    else footerNote="已是最新正式版 · v"+LocalRelease.Current.ToString(3);
                }else{
                    available=await Task.Run(()=>LocalRelease.FindNewer(LocalRelease.Location,LocalRelease.Current));
                    if(available==null)footerNote="本地无新版";
                }
            }catch{available=null;footerNote=channel!=""?"检查失败，请核对仓库、网络和正式版":"无法检查本机版本";}
            finally{checking=false;if(IsVisible&&!Configuring)Footer();}
        }
        void ShowRelease(){
            try{
                if(available!=null&&available.Folder==null){Official(ReleaseChannel.Page(Repository));return;}
                if(available==null||!Directory.Exists(available.Folder))throw new DirectoryNotFoundException();
                Process.Start(new ProcessStartInfo(available.Folder){UseShellExecute=true});
            }catch{available=null;footerNote="无法打开新版文件夹";Footer();}
        }
    }
}
