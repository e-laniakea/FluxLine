using System;
using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;

namespace Laniakea {
    internal sealed class TrayMenu : ContextMenuStrip {
        internal ToolStripItem OpenItem {get;}
        internal ToolStripItem RefreshItem {get;}
        internal ToolStripItem StripItem {get;}
        internal ToolStripItem PairItem {get;}
        internal ToolStripItem SettingsItem {get;}
        internal ToolStripItem ExitItem {get;}

        internal TrayMenu(){
            ShowImageMargin=false;
            ShowCheckMargin=false;
            ShowItemToolTips=false;
            Font=SystemFonts.MenuFont;
            OpenItem=Items.Add("打开看板");
            OpenItem.Font=new Font(Font,FontStyle.Bold);
            RefreshItem=Items.Add("立即刷新");
            StripItem=Items.Add("桌面悬浮条");
            PairItem=Items.Add("手机配对");
            SettingsItem=Items.Add("设置");
            Items.Add(new ToolStripSeparator());
            ExitItem=Items.Add("退出");
            ApplyTheme();
        }
        protected override void OnItemAdded(ToolStripItemEventArgs e){
            if(e.Item is ToolStripMenuItem){
                int gap=Math.Max(4,Font.Height/4);
                e.Item.Padding=new Padding(0,gap,0,gap);
            }
            base.OnItemAdded(e);
        }
        protected override void OnOpening(CancelEventArgs e){
            ApplyTheme();
            base.OnOpening(e);
        }
        void ApplyTheme(){
            var theme=DesktopTheme.Read();
            SetTheme(theme.ShellDark,theme.Contrast);
        }
        internal void SetTheme(bool dark,bool highContrast){
            var palette=new MenuRenderer(dark,highContrast);
            BackColor=palette.Background;
            ForeColor=palette.Ink;
            Renderer=palette;
        }

        sealed class MenuRenderer : ToolStripRenderer {
            internal readonly Color Background,Ink;
            readonly Color line,hover,hoverInk,disabled;
            internal MenuRenderer(bool dark,bool highContrast){
                Background=highContrast?SystemColors.Menu:dark?Color.FromArgb(0x1E,0x1E,0x22):Color.FromArgb(0xFA,0xFA,0xFC);
                Ink=highContrast?SystemColors.MenuText:dark?Color.FromArgb(0xF4,0xF4,0xF5):Color.FromArgb(0x18,0x18,0x1B);
                hover=highContrast?SystemColors.Highlight:dark?Color.FromArgb(0x2E,0x2E,0x36):Color.FromArgb(0xEC,0xEC,0xF0);
                hoverInk=highContrast?SystemColors.HighlightText:Ink;
                line=highContrast?SystemColors.MenuText:dark?Color.FromArgb(0x33,0x33,0x3C):Color.FromArgb(0xDC,0xDC,0xE0);
                disabled=highContrast?SystemColors.GrayText:dark?Color.FromArgb(0x71,0x71,0x7A):Color.FromArgb(0x71,0x71,0x7A);
            }
            protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e){
                using(var brush=new SolidBrush(Background))e.Graphics.FillRectangle(brush,e.ToolStrip.ClientRectangle);
            }
            protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e){
                using(var pen=new Pen(line))e.Graphics.DrawRectangle(pen,0,0,e.ToolStrip.Width-1,e.ToolStrip.Height-1);
            }
            protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e){
                if(e.Item.Enabled&&e.Item.Selected){
                    using(var brush=new SolidBrush(hover))e.Graphics.FillRectangle(brush,2,0,e.Item.Width-4,e.Item.Height);
                }
            }
            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e){
                e.TextColor=!e.Item.Enabled?disabled:e.Item.Selected?hoverInk:Ink;
                var bounds=e.TextRectangle;
                bounds.Y=(e.Item.Height-bounds.Height)/2;
                e.TextRectangle=bounds;
                if(!e.Item.Enabled)TextRenderer.DrawText(e.Graphics,e.Text,e.TextFont,bounds,disabled,e.TextFormat);
                else base.OnRenderItemText(e);
            }
            protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e){
                int y=e.Item.Height/2;
                using(var pen=new Pen(line))e.Graphics.DrawLine(pen,8,y,e.Item.Width-9,y);
            }
        }
    }
}
