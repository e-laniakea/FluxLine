using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

namespace FluxLine {
    internal static class MenuTests {
        internal static void Run(string dest){
            var mixed=DesktopTheme.Resolve(1,0,false,false,20);
            var inverted=DesktopTheme.Resolve(0,1,false,false,24);
            if(mixed.AppDark||!mixed.ShellDark||!inverted.AppDark||inverted.ShellDark||
                !DesktopTheme.Resolve(0,null,false,false,16).ShellDark||DesktopTheme.Resolve(null,null,false,false,16).AppDark)
                throw new Exception("Unexpected Windows menu theme preference");
            using(var menu=new TrayMenu()){
                if(menu.Items.Count!=7||menu.Items[0]!=menu.OpenItem||menu.OpenItem.Text!="打开看板"||
                   menu.Items[1]!=menu.RefreshItem||menu.RefreshItem.Text!="立即刷新"||
                   menu.Items[2]!=menu.StripItem||menu.StripItem.Text!="桌面悬浮条"||
                   menu.Items[3]!=menu.PairItem||menu.PairItem.Text!="手机同步"||menu.Items[4]!=menu.SettingsItem||
                   menu.SettingsItem.Text!="设置"||!(menu.Items[5] is ToolStripSeparator)||menu.Items[6]!=menu.ExitItem||
                   menu.ExitItem.Text!="退出")throw new Exception("Unexpected tray commands");
                if(menu.ShowImageMargin||menu.ShowCheckMargin)throw new Exception("Unexpected menu gutter");
                foreach(bool dark in new[]{true,false}){
                    menu.SetTheme(dark,false);
                    menu.Size=menu.GetPreferredSize(Size.Empty);
                    menu.PerformLayout();
                    menu.Items[1].Select();
                    if((menu.BackColor.GetBrightness()<.5f)!=dark||(menu.ForeColor.GetBrightness()<.5f)==dark)
                        throw new Exception("Unreadable menu colors");
                    using(var bmp=new Bitmap(menu.Width,menu.Height)){
                        menu.DrawToBitmap(bmp,menu.ClientRectangle);
                        bmp.Save(Path.Combine(dest,dark?"menu-dark.png":"menu-light.png"),ImageFormat.Png);
                        int row=menu.Items[1].Bounds.Top+menu.Items[1].Height/2;
                        Color surface=dark?Color.FromArgb(0x1E,0x1E,0x22):Color.FromArgb(0xFA,0xFA,0xFC);
                        Color hover=dark?Color.FromArgb(0x2E,0x2E,0x36):Color.FromArgb(0xEC,0xEC,0xF0);
                        if(bmp.GetPixel(2,2).ToArgb()!=surface.ToArgb()||
                           bmp.GetPixel(5,row).ToArgb()!=hover.ToArgb())
                            throw new Exception("Unexpected menu background");
                    }
                }
                menu.SetTheme(false,true);
                if(menu.BackColor!=SystemColors.Menu||menu.ForeColor!=SystemColors.MenuText)
                    throw new Exception("High contrast settings ignored");
            }
            Console.WriteLine("OK  dark, light and high-contrast tray menu");
        }
    }
}
