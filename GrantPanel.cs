using System;
using System.Windows;
using System.Windows.Controls;
using static Laniakea.PanelTone;
using D=System.Collections.Generic.Dictionary<string,object>;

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
        FrameworkElement GrantRow(D d){
            var g=Grants;
            var state=GrantState(g);
            bool old=state.Length>0;
            string tip="OpenAI Platform · 查询时所选组织的赠金";
            if(g.At>0)tip+="\n上次更新  "+Snapshot.Local(g.At,"MM/dd HH:mm");
            if(g.HasValue){
                tip+="\n已用 "+GrantUsage.Money(g.Total-g.Left)+"    发放 "+GrantUsage.Money(g.Total);
                if(g.Expiry!="")tip+="\n最近到期  "+g.Expiry;
            }
            if(old)tip+="\n"+state;
            string expire=g.HasValue&&g.Expiry!=""&&!old?GrantDay(g.Expiry)+" 到期":"";
            string balance=g.HasValue?(old?(GrantBusy?"更新中  ":"上次 "):"剩余 ")+GrantUsage.Money(g.Left):state;
            if(g.HasValue&&g.Total>0&&!old&&g.Total<1000000)balance+=" / "+GrantUsage.Money(g.Total);
            var line=Row(35,24,-1,0,0,17);
            Put(line,Glyph("api",Mint,16));Put(line,Txt("API 赠金",13,Ink,true),1);
            if(expire!="")Put(line,Txt(expire,11.5,Sub),2,true).Margin=M(0,0,12,0);
            Put(line,Txt(balance,12.4,g.HasValue?old?Amber:Mint:Sub,g.HasValue),3,true);
            Put(line,Glyph("next",Dim,13),4,true);
            var b=Button(line,"查看API 赠金",()=>Navigate(7));b.ToolTip=tip;
            return b;
        }
        void GrantDetails(D d){
            var g=Grants;
            string state=GrantState(g);
            var head=Row(32,-1,0);
            Put(head,Txt("OpenAI Platform · 组织账单",12,Sub,true));
            Put(head,Txt(g.At>0?Snapshot.Local(g.At,"MM/dd HH:mm"):"未更新",11.5,Dim),1,true);
            body.Children.Add(head);
            body.Children.Add(Rule(0,6));
            InlineAction(GrantBusy?"停止查询":"查询当前组织赠金",()=>QueryGrants?.Invoke());
            if(!GrantBusy&&GrantHint==""&&GrantDue>data.Now&&GrantDue<long.MaxValue)
                ChatText("下次自动刷新  "+Snapshot.Local(GrantDue,"MM/dd HH:mm"),Dim,3);
            if(state.Length>0)ChatText(state+(g.HasValue?"，下方为上次读数。":""),GrantBusy?Sky:Amber,2);
            if(g.HasValue){
                var tone=state.Length>0?Amber:Mint;
                var top=Row(42,0,-1,0);
                Put(top,Txt(GrantUsage.Money(g.Left),25,tone,true));
                Put(top,Txt("剩余",12,Sub),1).Margin=M(8,6);
                double pct=g.Total==0?0:g.Left*100.0/g.Total;
                if(g.Total>0)Put(top,Txt(Snapshot.Num(Math.Round(pct,2))+"%",14,tone,true),2,true);
                body.Children.Add(top);
                body.Children.Add(ChatMeter(pct,tone,7));
                var totals=Row(39,-1,0);
                Put(totals,Txt("已用 "+GrantUsage.Money(g.Total-g.Left),12,Sub));
                Put(totals,Txt("发放 "+GrantUsage.Money(g.Total),12,Sub),1,true);
                body.Children.Add(totals);
                body.Children.Add(Rule(0,6));
                var labels=Row(28,-1,0);
                Put(labels,Txt("赠金明细",12,Sub,true));
                Put(labels,Txt("剩余 / 发放",11.5,Dim),1,true);
                body.Children.Add(labels);
                if(g.Rows.Length==0)ChatText("当前组织没有可用赠金。");
                foreach(var r in g.Rows){
                    var line=Row(26,-1,0);
                    Put(line,Txt(J.Str(r,"issued")+" 发放",12,Ink));
                    string amount=GrantUsage.Money((long)J.Num(r,"cents"))+" / "+GrantUsage.Money((long)J.Num(r,"total"));
                    Put(line,Txt(amount,12,Ink,true),1,true);
                    body.Children.Add(line);
                    var expiry=J.Str(r,"expires");
                    var ends=Txt(expiry==""?"未列到期日":expiry+" 到期",11.5,Dim);
                    ends.Height=22;body.Children.Add(ends);
                }
                body.Children.Add(Rule(10,0));
            }
            ChatText("美元赠金按所选组织单独计算，与 Codex 账号分开。日常浏览器打开后，赠金按设定间隔自动刷新。无权限时请联系组织管理员。");
            Jump("官方赠金明细",GrantUrl);
        }
    }
}
