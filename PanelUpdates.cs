using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using static Laniakea.PanelTone;

namespace Laniakea {
    internal sealed partial class Panel {
        int sectionIndex;
        string layoutKey="",headerKey="";
        internal int RebuiltSections {get;private set;}
        // Each group owns a stable container. Most status/progress ticks change
        // only one section or the title bar, not the chart, table or footer.
        void Section(string key,Action build){
            StackPanel piece;
            if(sectionIndex==surfaceBody.Children.Count){
                piece=new StackPanel();surfaceBody.Children.Add(piece);
            }else piece=(StackPanel)surfaceBody.Children[sectionIndex];
            sectionIndex++;
            if(Equals(piece.Tag,key))return;
            piece.Children.Clear();body=piece;
            try{build();piece.Tag=key;RebuiltSections++;}
            finally{body=surfaceBody;}
        }
        static UIElement FocusTarget(DependencyObject parent,string label){
            if(parent is UIElement node&&node.Focusable&&AutomationProperties.GetName(node)==label)return node;
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++){
                var found=FocusTarget(VisualTreeHelper.GetChild(parent,i),label);
                if(found!=null)return found;
            }
            return null;
        }
        void Draw(bool resetScroll=false){
            if(data==null||Configuring)return;
            string layout=chat+":"+page+":"+EnabledSources;
            bool changed=layoutKey!=layout||resetScroll;
            var focused=changed?null:Keyboard.FocusedElement as UIElement;
            string focus=focused!=null&&focused.IsDescendantOf(this)?AutomationProperties.GetName(focused):"";
            string key=layout+(chat?ChatUsage.Badge(ChatData)+ChatHint+ChatBusy+GrantBusy:
                data.DisplayName+progress+notice+WebDetails+WebPaused+Running+data.Last+":"+next);
            if(changed||key!=headerKey){Header();headerKey=key;}
            if(changed){
                layoutKey=layout;
                surfaceBody.Children.Clear();body=surfaceBody;
                Footer();scroll.ScrollToTop();
            }
            sectionIndex=0;
            if(EnabledSources==Sources.None)Section("empty",()=>{
                var title=Txt("选择一个来源，查看你的额度",17,Ink,true);
                title.Margin=M(0,36,0,4);body.Children.Add(title);
                ChatText("所有查询都已关闭。点击浏览器里的星标插件可开启自动采集。",Sub);
                InlineAction("登录 Google",()=>Accounts?.Invoke());
            });
            else if(page==1)Section(J.Json(J.Obj(data.Raw,"apiProject"))+onlyAvailable+ActiveGroup+progress+notice+WebPaused+data.Now/60000,Project);
            else if(page==2)Section(J.Json(J.Obj(data.Raw,"web"))+J.Json(J.Obj(data.Raw,"webState"))+ActiveGroup+progress+notice+WebPaused+data.Now/60000,More);
            else if(page>=4)Section(page==7?GrantKey():ChatKey(),ChatDetails);
            else if(chat)Chat();
            else{
                // Keep refresh results visible even in a short high-DPI work area.
                GoogleStatus();
                Home();
            }
            if(focus!=""&&!focused.IsDescendantOf(this))FocusTarget(this,focus)?.Focus();
        }
        string GrantKey()=>J.Json(J.Obj(data.Raw,"grants"))+GrantHint+GrantBusy+GrantDue+BrowserReady+data.Now/60000;
        string ChatKey()=>J.Json(ChatData)+ChatNotice+ChatBusy+ChatDue+data.Now/60000;
        void InlineAction(string title,Action run){
            var row=Row(35,-1,20);row.Margin=M(12,0,8,0);
            Put(row,Txt(title,12.5,Sky,true));Put(row,Glyph("next",Sky,13),1,true);
            var b=Button(row,title,run,Tile);b.Margin=M(0,6,0,4);body.Children.Add(b);
        }
        void DetailQuery(string group,string label){
            if(ActiveGroup=="common")ChatText(progress!=""?progress:"正在自动查询…",Sky,2);
            else if(ActiveGroup==group)InlineAction((progress!=""?progress:"正在查询")+" · 停止",()=>QueryWeb?.Invoke(group));
            else InlineAction(label,()=>QueryWeb?.Invoke(group));
            if(notice!=""&&ActiveGroup=="")ChatText(notice,WebPaused?Amber:Dim,2);
            if(WebPaused)ChatText("自动查询已暂停。点首页刷新可恢复。",Amber,2);
        }
    }
}
