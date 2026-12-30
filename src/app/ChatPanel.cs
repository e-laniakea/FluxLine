using System;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static FluxLine.PanelTone;
using D=System.Collections.Generic.Dictionary<string,object>;

namespace FluxLine {
    internal sealed partial class Panel {
        internal Action ChatRefresh;
        internal bool ChatBusy;
        internal long ChatDue;
        internal string ChatHint="",ChatNotice="";
        D ChatData=>J.Obj(data.Raw,"chatgpt");
        const string UsageUrl="https://chatgpt.com/settings/usage";
        const string CodexUrl="https://chatgpt.com/codex/settings/usage";
        const string GrantUrl="https://platform.openai.com/settings/organization/billing/credit-grants";
        const string PlanUrl="https://chatgpt.com/scheduled";

        string StateCode(D d)=>ChatNotice.Length>0?ChatNotice:J.Str(d,"status");
        bool IsStale(D d)=>StateCode(d)!="ok"||data.Old(J.Num(d,"at"));
        string Updated(D d){
            double at=J.Num(d,"at");
            if(ChatBusy)return at>0?"主额度已更新 · 补充统计中":"正在刷新…";
            string prefix=ChatUsage.Explain(StateCode(d));
            if(at<=0)return prefix;
            if(!IsStale(d))return "更新于 "+Snapshot.Local(at,"MM/dd HH:mm");
            return (StateCode(d)=="ok"?"":prefix+" · ")+"上次 "+Snapshot.Local(at,"MM/dd HH:mm");
        }
        static string Money(D d){
            if(J.Bool(d,"unlimited"))return "不限";
            return d.ContainsKey("balance")?Snapshot.Num(J.Num(d,"balance")):"—";
        }
        static string LimitName(D row){
            string id=J.Str(row,"id");
            return ChatUsage.Resource(id)+" · "+ChatUsage.Period(J.Int(row,"minutes"))+"额度";
        }
        string Remaining(D row,bool stale){
            if(row==null||ChatUsage.Expired(row,data.Now))return "—";
            return (stale?"~":"")+Snapshot.Num(100-J.Num(row,"used"))+"%";
        }
        long NextChatDue(D d)=>ChatDue>0?ChatDue:J.Num(d,"at")>0?ChatUsage.Next(d,data.Now):0;

        FrameworkElement CodexWindowCardRow(string label,D row,bool stale,PanelTone normal=BarCalm){
            bool expired=row!=null&&ChatUsage.Expired(row,data.Now);
            bool valid=row!=null&&!expired;
            double used=valid?J.Num(row,"used"):0;
            double left=valid?Math.Max(0,100-used):-1;
            double reset=row!=null?J.Num(row,"resetAt"):0;
            int mins=row!=null?J.Int(row,"minutes"):0;
            double pace=valid&&!stale?QuotaAlerts.PaceMark(reset,mins,data.Now):-1;
            string pHint=valid&&!stale?QuotaAlerts.PaceHint(left,reset,mins,data.Now):"";
            var color=HealthTone(left,stale,normal,IsFastPace(pHint));
            var stack=new StackPanel{Margin=M(14,10,14,10)};
            var top=Row(22,-1,0);
            Put(top,Txt(label,13,Ink,true));
            string rightText=valid?(stale?"~":"")+Snapshot.Num(Math.Round(left,2))+"%":expired?"已到期":ChatBusy?"查询中":"—";
            Put(top,Txt(rightText,15,valid?(color==BarCalm?Ink:color):expired?Amber:Dim,true),1,true);
            stack.Children.Add(top);
            var track=BarTrack(valid?left:-1,color,5.5,pace);track.Margin=M(0,pace>0?4:6,0,pace>0?3:5);
            stack.Children.Add(track);
            string subLeft=valid?"已用 "+Snapshot.Num(Math.Round(used,2))+"%"+(pHint!=""?" · "+pHint:""):expired?"已过重置时间，等待更新":ChatBusy?"正在读取额度":"暂无读数";
            string subRight=valid&&reset>0?RelativeReset(reset,data.Now):"";
            var sub=Row(18,-1,0);
            Put(sub,Txt(subLeft,11.5,IsFastPace(pHint)?Amber:Dim));
            if(subRight!="")Put(sub,Txt(subRight,11.5,Dim),1,true);
            if(reset>0)stack.ToolTip="重置时间  "+Snapshot.Local(reset,"MM/dd HH:mm")+(pHint!=""?"\n节奏  "+pHint:"");
            stack.Children.Add(sub);
            return stack;
        }
        void Chat(){
            var d=ChatData;
            if(!EnabledSources.Any(Sources.Codex)){
                Section(GrantKey(),()=>GrantDetails());return;
            }
            long due=NextChatDue(d);
            Section(Updated(d)+ChatBusy+StateCode(d)+due+data.Now/60000,()=>{
                var info=Row(22,12,-1,0);
                bool stale=IsStale(d)&&!ChatBusy;
                var dotColor=ChatBusy?Accent:stale?Amber:J.Num(d,"at")>0?Good:Dim;
                Put(info,Dot(dotColor));
                string badge=J.Num(d,"at")>0?ChatUsage.Badge(d)+" · ":"";
                Put(info,Txt(badge+Updated(d),11.5,stale?Amber:Sub),1);
                if(!ChatBusy&&due>data.Now)Put(info,Txt("下次 "+Snapshot.Local(due,"HH:mm"),11.5,Dim),2,true);
                body.Children.Add(info);
            });
            var windows=ChatUsage.Windows(d);
            var shortWin=windows.Where(w=>J.Int(w,"minutes")<10080).OrderBy(w=>ChatUsage.Expired(w,data.Now))
                .ThenByDescending(w=>J.Str(w,"id")=="codex").ThenBy(w=>J.Int(w,"minutes")<=0?int.MaxValue:J.Int(w,"minutes")).FirstOrDefault();
            var weekWin=windows.Where(w=>J.Int(w,"minutes")==10080).OrderBy(w=>ChatUsage.Expired(w,data.Now))
                .ThenByDescending(w=>J.Str(w,"id")=="codex").FirstOrDefault();
            string shortLabel=shortWin==null||J.Int(shortWin,"minutes")==300?"5 小时剩余":ChatUsage.Period(J.Int(shortWin,"minutes"))+"剩余";
            string quotaKey=J.Json(shortWin)+J.Json(weekWin)+StateCode(d)+IsStale(d)+ChatBusy+data.Now/60000;
            Section(quotaKey,()=>{
                GroupTitle("Codex 额度",6);
                string code=StateCode(d);
                if(windows.Length==0&&!ChatBusy&&(code=="login"||code=="missing"||code=="untrusted")){
                    string msg=code=="missing"?"未找到官方 Codex 桌面端，请安装并使用 ChatGPT 账号登录。":
                        code=="untrusted"?"Codex 的数字签名未通过验证，已停止查询。":
                        "请在 Codex 桌面端登录 ChatGPT 后重试。";
                    var emptyCard=CardGroup(new StackPanel{Margin=M(14,12,14,12),Children={
                        Txt(msg,12.5,Sub,false)
                    }});
                    body.Children.Add(emptyCard);
                    if(code=="login")InlineAction("在 Codex 登录后，点击这里重试",()=>ChatRefresh?.Invoke());
                    return;
                }
                var card=CardGroup(
                    CodexWindowCardRow(shortLabel,shortWin,IsStale(d),BarCalm),
                    CodexWindowCardRow("每周剩余",weekWin,IsStale(d),BarCalm));
                var content=card.Child;card.Child=null;
                var btn=Button(content,"查看额度详情",()=>Navigate(11),Card,new CornerRadius(14));
                btn.BorderBrush=B(CardBorder);btn.BorderThickness=new Thickness(1);
                btn.ToolTip="查看全部额度周期与 Token 用量统计";
                body.Children.Add(btn);
            });
            Section(Money(d)+"/"+J.Int(d,"resets",-1)+"/"+J.Json(J.Obj(d,"tasks"))+GrantKey()+ChatBusy+IsStale(d),()=>{
                GroupTitle("资产与任务",10);
                var grid=Row(48,-1,1,-1);
                grid.Children.Add(ChatStatCell("额外点数",Money(d),J.Bool(d,"unlimited")?"":"点",IsStale(d)));
                var vLine=new Border{Width=1,Background=B(Divider)};Grid.SetColumn(vLine,1);grid.Children.Add(vLine);
                string resetVal=d.ContainsKey("resets")?Snapshot.Num(J.Num(d,"resets")):"—";
                var right=ChatStatCell("可用重置券",resetVal,"张",IsStale(d));
                Grid.SetColumn(right,2);grid.Children.Add(right);

                var counts=J.Obj(d,"tasks");
                int enabled=J.Int(counts,"active",-1),paused=J.Int(counts,"paused",-1);
                bool valid=enabled>=0&&paused>=0;
                double taskAt=J.Num(counts,"at",J.Num(d,"at"));
                bool taskStale=valid&&(IsStale(d)||J.Bool(counts,"stale")||data.Old(taskAt));
                var tRow=Row(38,-1,0,14);tRow.Margin=M(14,0,12,0);
                Put(tRow,Txt("计划任务",12.5,Ink,true));
                string tText=valid?(taskStale?"上次 "+Snapshot.Local(taskAt,"MM/dd HH:mm"):enabled+" 个启用 · "+paused+" 个暂停"):(ChatBusy?"查询中":"—");
                Put(tRow,Txt(tText,12,valid?(taskStale?Amber:Sub):Dim),1,true).Margin=M(0,0,5,0);
                Put(tRow,Txt("↗",13,Dim),2,true);
                var taskBtn=Button(tRow,"查看计划任务",()=>Official(PlanUrl),null,new CornerRadius(0));
                taskBtn.ToolTip="在官网管理计划任务";

                FrameworkElement grantItem=EnabledSources.Any(Sources.Grants)?GrantRow():null;
                body.Children.Add(CardGroup(grid,taskBtn,grantItem));
            });
            Section(J.Str(d,"lifetimeTokens")+J.Str(d,"currentStreakDays")+ChatBusy,()=>TokenSummaryLink(d));
        }
        FrameworkElement ChatStatCell(string title,string value,string unit,bool stale){
            var stack=new StackPanel{Margin=M(12,6,12,6)};
            stack.Children.Add(Txt(title,11,Sub));
            var row=Row(22,0,-1);row.Margin=M(0,2,0,0);
            Put(row,Txt(value,15.5,value=="—"?Dim:stale?Amber:Ink,true));
            if(value!="—"&&unit.Length>0)Put(row,Txt(unit,11,Sub),1).Margin=M(4,2);
            stack.Children.Add(row);
            return stack;
        }
        void TokenSummaryLink(D d){
            long? total=ActivityNumber(d,"lifetimeTokens");
            long? streak=ActivityNumber(d,"currentStreakDays");
            string summary=total.HasValue?"累计 "+ActivityTokens(total.Value)+(streak.HasValue?" · 连续 "+streak.Value+" 天":""):"近 14 天";
            var row=Row(38,-1,0,14);row.Margin=M(14,0,12,0);
            Put(row,Txt("Token 用量统计",12.5,Ink,true));
            Put(row,Txt(summary,11.5,Sub),1,true).Margin=M(0,0,4,0);
            Put(row,Glyph("next",Dim,12),2,true);
            var card=Button(row,"查看Token 用量",()=>Navigate(11),Card,new CornerRadius(10));
            card.BorderBrush=B(CardBorder);card.BorderThickness=new Thickness(1);
            card.Margin=M(0,10,0,4);
            body.Children.Add(card);
        }

        void Official(string url){
            try{Process.Start(new ProcessStartInfo(url){UseShellExecute=true});}
            catch{ShowNote("无法打开默认浏览器");}
        }
        void ChatText(string s,PanelTone color=Sub,double top=6){
            var text=Txt(s,12,color);
            text.TextWrapping=TextWrapping.Wrap;text.TextTrimming=TextTrimming.None;
            text.LineHeight=19;text.Margin=M(2,top,2,4);body.Children.Add(text);
        }
        void Jump(string caption,string url){
            var r=Row(38,-1,0);r.Margin=M(14,0,12,0);
            Put(r,Txt(caption,12.5,Ink,true));
            Put(r,Txt("↗",14,Sub),1,true);
            var b=Button(r,"打开"+caption,()=>Official(url),Card,new CornerRadius(10));
            b.BorderBrush=B(CardBorder);b.BorderThickness=new Thickness(1);
            b.ToolTip=url;b.Margin=M(0,6,0,0);body.Children.Add(b);
        }
        void ChatDetails(){
            var d=ChatData;
            if(page==7){GrantDetails();return;}
            bool stale=IsStale(d);
            var status=Row(26,-1,0);status.Margin=M(2,0,2,6);
            Put(status,Txt(J.Num(d,"at")>0?ChatUsage.Badge(d)+" · Codex":"Codex",12,Sub,true));
            Put(status,Txt(Updated(d),11.5,stale?Amber:Sub),1,true);
            body.Children.Add(status);

            var windows=ChatUsage.Windows(d);
            if(windows.Length==0){
                var reason=StateCode(d);
                ChatText(ChatBusy?"正在读取官方用量…":reason=="missing"?"请安装官方 Codex 桌面端并使用 ChatGPT 账号登录。":
                    reason=="login"?"请先在 Codex 桌面端登录 ChatGPT 后重试。":
                    reason=="untrusted"?"Codex 的数字签名未通过验证，已停止查询。":
                    "未读到可显示的额度周期。");
            }else{
                var items=windows.Select(row=>{
                    bool expired=ChatUsage.Expired(row,data.Now);
                    double left=expired?0:100-J.Num(row,"used");
                    var color=HealthTone(expired?-1:left,stale,Good);
                    var item=new StackPanel{Margin=M(14,10,14,10)};
                    var info=Row(22,-1,0);
                    Put(info,Txt(LimitName(row),12.5,Ink,true));
                    Put(info,Txt("剩余 "+Remaining(row,stale),12.5,expired?Dim:color,true),1,true);
                    item.Children.Add(info);
                    var reset=J.Num(row,"resetAt");
                    int mins=J.Int(row,"minutes");
                    double pace=!expired&&!stale?QuotaAlerts.PaceMark(reset,mins,data.Now):-1;
                    string pHint=!expired&&!stale?QuotaAlerts.PaceHint(left,reset,mins,data.Now):"";
                    var bar=BarTrack(expired?0:left,color,5,pace);bar.Margin=M(0,pace>0?3:5,0,pace>0?2:4);
                    item.Children.Add(bar);
                    item.Children.Add(Txt(expired?"已过重置时间，等待更新":
                        "已用 "+Snapshot.Num(J.Num(row,"used"))+"%"+(pHint!=""?" · "+pHint:"")+(reset>0?" · "+Snapshot.Local(reset,"MM/dd HH:mm")+" 重置":""),11,Dim));
                    return (UIElement)item;
                }).ToArray();
                body.Children.Add(CardGroup(items));
            }
            ActivityChart(d);
            Jump("ChatGPT 用量",UsageUrl);Jump("Codex 用量",CodexUrl);
        }
    }
}
