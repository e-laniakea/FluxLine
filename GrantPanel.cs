using System;
using System.Windows;
using System.Windows.Controls;
using static Laniakea.PanelTone;

namespace Laniakea {
    internal sealed partial class Panel {
        internal bool GrantBusy;
        internal long GrantDue;
        internal string GrantHint="";
        GrantUsage Grants=>new GrantUsage(J.Obj(data.Raw,"grants"),data.Now);
        string GrantState(GrantUsage g){
            if(GrantBusy)return "正在查询";
            if(GrantHint!="")return GrantHint;
            if(g.Expired)return "已过到期日，等待更新";
            if(g.Status=="invalid")return "账单格式待核对";
            if(g.Status=="login")return "需登录 OpenAI Platform";
            if(g.Status=="noBilling")return "无账单访问权限";
            if(g.Status=="")return "等待自动刷新";
            if(g.Status=="ok"&&data.WebOld(g.At))return "等待更新";
            return Snapshot.State(g.Status);
        }
        static string GrantDay(string iso)=>iso.Length==10?iso.Substring(5).Replace('-','/'):"";
        FrameworkElement GrantRow(){
            var g=Grants;
            var state=GrantState(g);
            bool old=state.Length>0;
            string tip="OpenAI Platform · 当前组织赠金";
            if(g.At>0)tip+="\n上次刷新  "+Snapshot.Local(g.At,"MM/dd HH:mm");
            if(g.HasValue){
                tip+="\n已用 "+GrantUsage.Money(g.Total-g.Left)+"  发放 "+GrantUsage.Money(g.Total);
                if(g.Expiry!="")tip+="\n最近到期  "+g.Expiry;
            }
            if(old)tip+="\n"+state;
            string expire=g.HasValue&&g.Expiry!=""&&!old?GrantDay(g.Expiry)+" 到期":"";
            string balance=g.HasValue?(old?(GrantBusy?"更新中 ":"上次 "):"剩余 ")+GrantUsage.Money(g.Left):state;
            if(g.HasValue&&g.Total>0&&!old&&g.Total<1000000)balance+=" / "+GrantUsage.Money(g.Total);
            var line=Row(38,-1,0,0,14);line.Margin=M(14,0,12,0);
            Put(line,Txt("API 赠金",12.5,Ink,true));
            if(expire!="")Put(line,Txt(expire,11,Sub),1,true).Margin=M(0,0,10,0);
            Put(line,Txt(balance,12,g.HasValue?old?Amber:Good:Sub,g.HasValue),2,true).Margin=M(0,0,4,0);
            Put(line,Glyph("next",Dim,12),3,true);
            var b=Button(line,"查看API 赠金",()=>Navigate(7),null,new CornerRadius(0));b.ToolTip=tip;
            return b;
        }
        void GrantDetails(){
            var g=Grants;
            string state=GrantState(g);
            var head=Row(26,-1,0);head.Margin=M(2,0,2,6);
            Put(head,Txt("OpenAI Platform · 组织账单",12,Sub,true));
            Put(head,Txt(g.At>0?Snapshot.Local(g.At,"MM/dd HH:mm"):"未更新",11.5,Dim),1,true);
            body.Children.Add(head);
            InlineAction(GrantBusy?"停止查询":"查询当前组织赠金",()=>QueryGrants?.Invoke());
            if(g.Status=="login"||g.Status=="noBilling")
                InlineAction("登录 OpenAI Platform",()=>OpenAILogin?.Invoke());
            if(!GrantBusy&&GrantHint==""&&GrantDue>data.Now&&GrantDue<long.MaxValue)
                ChatText("下次自动刷新 "+Snapshot.Local(GrantDue,"MM/dd HH:mm"),Dim,4);
            if(state.Length>0)ChatText(state+(g.HasValue?"，下方为上次读数。":""),GrantBusy?Accent:Amber,4);
            if(g.HasValue){
                var tone=state.Length>0?Amber:Good;
                var hero=new StackPanel{Margin=M(14,12,14,12)};
                var top=Row(34,0,-1,0);
                Put(top,Txt(GrantUsage.Money(g.Left),24,tone,true));
                Put(top,Txt("剩余",12,Sub),1).Margin=M(8,6);
                double pct=g.Total==0?0:g.Left*100.0/g.Total;
                if(g.Total>0)Put(top,Txt(Snapshot.Num(Math.Round(pct,2))+"%",13.5,tone,true),2,true);
                hero.Children.Add(top);
                var track=BarTrack(pct,tone,6);track.Margin=M(0,6,0,6);
                hero.Children.Add(track);
                var totals=Row(20,-1,0);
                Put(totals,Txt("已用 "+GrantUsage.Money(g.Total-g.Left),11.5,Sub));
                Put(totals,Txt("发放 "+GrantUsage.Money(g.Total),11.5,Sub),1,true);
                hero.Children.Add(totals);
                var card=CardGroup(hero);card.Margin=M(0,8,0,0);body.Children.Add(card);

                GroupTitle("赠金明细",12);
                if(g.Rows.Length==0){
                    body.Children.Add(CardGroup(new StackPanel{Margin=M(14,10,14,10),Children={Txt("当前组织没有可用赠金。",12,Sub)}}));
                }else{
                    var items=new UIElement[g.Rows.Length];
                    for(int i=0;i<g.Rows.Length;i++){
                        var r=g.Rows[i];
                        var item=new StackPanel{Margin=M(14,8,14,8)};
                        var line=Row(20,-1,0);
                        Put(line,Txt(J.Str(r,"issued")+" 发放",12,Ink,true));
                        string amount=GrantUsage.Money((long)J.Num(r,"cents"))+" / "+GrantUsage.Money((long)J.Num(r,"total"));
                        Put(line,Txt(amount,12,Ink,true),1,true);
                        item.Children.Add(line);
                        var expiry=J.Str(r,"expires");
                        item.Children.Add(Txt(expiry==""?"未列到期日":expiry+" 到期",11,Dim));
                        items[i]=item;
                    }
                    body.Children.Add(CardGroup(items));
                }
            }
            ChatText("美元赠金按所选组织单独计算，与 Codex 账号分开。",Dim,8);
            Jump("官方赠金明细",GrantUrl);
        }
    }
}
