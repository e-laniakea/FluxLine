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
            string layout=activeTab+":"+page+":"+EnabledSources;
            bool changed=layoutKey!=layout||resetScroll;
            var focused=changed?null:Keyboard.FocusedElement as UIElement;
            string focus=focused!=null&&focused.IsDescendantOf(this)?AutomationProperties.GetName(focused):"";
            string miniKey=
                Math.Round(data.GoogleRemaining(EnabledSources,out _),0)+","+
                Math.Round(data.ChatRemaining(EnabledSources,out _),0)+","+
                Math.Round(data.ClaudeRemaining(EnabledSources,out _),0);
            string key=layout+":"+miniKey+":"+(
                activeTab=="overview"?AnyBusy.ToString():
                activeTab=="claude"?ClaudeBusy+":"+ClaudeDue+":"+ClaudeNotice:
                activeTab=="chatgpt"?ChatUsage.Badge(ChatData)+ChatHint+ChatBusy+GrantBusy:
                data.DisplayName+progress+notice+WebDetails+WebPaused+Running+data.Last+":"+next);
            if(changed||key!=headerKey){Header();headerKey=key;}
            if(changed){
                layoutKey=layout;
                surfaceBody.Children.Clear();body=surfaceBody;
                Footer();scroll.ScrollToTop();
            }
            sectionIndex=0;
            if(EnabledSources==Sources.None)Section("empty",()=>{
                var card=CardGroup(new StackPanel{Margin=M(16,14,16,14),Children={
                    Txt("选择数据来源",15,Ink,true),
                    new TextBlock{Text="当前未启用任何额度来源。点击右上角设置图标开启所需服务。",Foreground=B(Sub),
                        FontSize=12.5,TextWrapping=TextWrapping.Wrap,Margin=M(0,6,0,0),LineHeight=19}
                }});
                card.Margin=M(0,8,0,6);body.Children.Add(card);
                InlineAction("登录 Google 账号",()=>Accounts?.Invoke());
            });
            else if(page==1)Section(J.Json(J.Obj(data.Raw,"apiProject"))+onlyAvailable+ActiveGroup+progress+notice+WebPaused+data.Now/60000,Project);
            else if(page==2)Section(J.Json(J.Obj(data.Raw,"web"))+J.Json(J.Obj(data.Raw,"webState"))+ActiveGroup+progress+notice+WebPaused+data.Now/60000,More);
            else if(page>=7)Section(page==7?GrantKey():ChatKey(),ChatDetails);
            else if(activeTab=="overview")Overview();
            else if(activeTab=="claude")ClaudeView();
            else if(activeTab=="chatgpt")Chat();
            else{
                GoogleStatus();
                Home();
            }
            if(focus!=""&&!focused.IsDescendantOf(this))FocusTarget(this,focus)?.Focus();
            FitHeight();
        }
        string GrantKey()=>J.Json(J.Obj(data.Raw,"grants"))+GrantHint+GrantBusy+GrantDue+data.Now/60000;
        string ChatKey()=>J.Json(ChatData)+ChatNotice+ChatBusy+ChatDue+data.Now/60000;
        void InlineAction(string title,Action run,PanelTone tone=Accent){
            var row=Row(38,-1,16);row.Margin=M(14,0,12,0);
            Put(row,Txt(title,12.5,tone,true));Put(row,Glyph("next",tone,13),1,true);
            var b=Button(row,title,run,Card,new CornerRadius(10));
            b.BorderBrush=B(CardBorder);b.BorderThickness=new Thickness(1);
            b.Margin=M(0,6,0,0);body.Children.Add(b);
        }
        void DetailQuery(string group,string label){
            if(ActiveGroup=="common")ChatText(progress!=""?progress:"正在自动刷新…",Accent,2);
            else if(ActiveGroup==group)InlineAction((progress!=""?progress:"正在查询")+" · 停止",()=>QueryWeb?.Invoke(group));
            else InlineAction(label,()=>QueryWeb?.Invoke(group));
            if(notice!=""&&ActiveGroup=="")ChatText(notice,WebPaused?Amber:Dim,2);
            if(WebPaused)ChatText("自动刷新已暂停，点顶部刷新可恢复。",Amber,2);
        }
    }
}
