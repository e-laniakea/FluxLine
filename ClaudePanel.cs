using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using static Laniakea.PanelTone;
using D=System.Collections.Generic.Dictionary<string,object>;

namespace Laniakea {
    internal sealed partial class Panel {
        internal Action ClaudeRefresh;
        internal bool ClaudeBusy;
        internal long ClaudeDue;
        internal string ClaudeNotice="";
        D ClaudeData=>J.Obj(data.Raw,"claude");

        string ClaudeStateCode(D d)=>ClaudeNotice.Length>0?ClaudeNotice:J.Str(d,"status");
        bool IsClaudeStale(D d)=>ClaudeStateCode(d)!="ok"||data.Old(J.Num(d,"at"));
        string ClaudeUpdated(D d){
            double at=J.Num(d,"at");
            if(ClaudeBusy)return "正在刷新…";
            string prefix=ClaudeClient.Explain(ClaudeStateCode(d));
            if(at<=0)return prefix;
            if(!IsClaudeStale(d))return "更新于 "+Snapshot.Local(at,"MM/dd HH:mm");
            return (ClaudeStateCode(d)=="ok"?"":prefix+" · ")+"上次 "+Snapshot.Local(at,"MM/dd HH:mm");
        }

        FrameworkElement ClaudeWindowRow(D row,bool stale){
            string id=J.Str(row,"id");
            string title=ClaudeClient.WindowTitle(id);
            bool expired=ClaudeClient.Expired(row,data.Now);
            double used=expired?0:J.Num(row,"used");
            double left=expired?-1:Math.Max(0,100-used);
            double reset=J.Num(row,"resetAt");
            int mins=J.Int(row,"minutes");
            double pace=!expired&&!stale?QuotaAlerts.PaceMark(reset,mins,data.Now):-1;
            string pHint=!expired&&!stale?QuotaAlerts.PaceHint(left,reset,mins,data.Now):"";
            PanelTone color=HealthTone(left,stale,BarCalm,IsFastPace(pHint));

            var stack=new StackPanel{Margin=M(14,10,14,10)};
            var top=Row(22,-1,0);
            Put(top,Txt(title,13,Ink,true));
            string rightText=!expired?(stale?"~":"")+Snapshot.Num(Math.Round(left,2))+"%":"已到期";
            Put(top,Txt(rightText,15,!expired?(color==BarCalm?Ink:color):Amber,true),1,true);
            stack.Children.Add(top);

            var track=BarTrack(!expired?left:-1,color,5.5,pace);
            track.Margin=M(0,pace>0?4:6,0,pace>0?3:5);
            stack.Children.Add(track);

            string subLeft=!expired?"已用 "+Snapshot.Num(Math.Round(used,2))+"%"+(pHint!=""?" · "+pHint:""):"已过重置时间，等待更新";
            string subRight=!expired&&reset>0?RelativeReset(reset,data.Now):"";
            var sub=Row(18,-1,0);
            Put(sub,Txt(subLeft,11.5,IsFastPace(pHint)?Amber:Dim));
            if(subRight!="")Put(sub,Txt(subRight,11.5,Dim),1,true);
            if(reset>0)stack.ToolTip="重置时间  "+Snapshot.Local(reset,"MM/dd HH:mm")+(pHint!=""?"\n节奏  "+pHint:"");
            stack.Children.Add(sub);
            return stack;
        }

        void ClaudeView(){
            var d=ClaudeData;
            long due=ClaudeDue>0?ClaudeDue:J.Num(d,"at")>0?ClaudeClient.Next(d,data.Now):0;
            Section("cl:"+J.Json(d)+ClaudeBusy+ClaudeNotice+due+data.Now/60000,()=>{
                var info=Row(22,12,-1,0);
                bool stale=IsClaudeStale(d)&&!ClaudeBusy;
                var dotColor=ClaudeBusy?Accent:stale?Amber:J.Num(d,"at")>0?Good:Dim;
                Put(info,Dot(dotColor));
                string badge=J.Num(d,"at")>0?ClaudeClient.Badge(d)+" · OAuth · ":"Claude · ";
                Put(info,Txt(badge+ClaudeUpdated(d),11.5,stale?Amber:Sub),1);
                if(!ClaudeBusy&&due>data.Now)Put(info,Txt("下次 "+Snapshot.Local(due,"HH:mm"),11.5,Dim),2,true);
                body.Children.Add(info);

                GroupTitle("Claude Code 额度",6);
                var windows=ClaudeClient.Windows(d);
                string code=ClaudeStateCode(d);
                if(windows.Length==0&&!ClaudeBusy&&(code=="missing"||code=="login"||code=="rateLimit"||code=="network"||code=="timeout")){
                    string msg=code=="missing"?"未在本机找到 Claude Code 登录凭证。安装 Claude Code 并在终端完成登录后即可自动显示额度。":
                        code=="login"?"Claude Code 登录令牌已过期，请在终端运行 claude 刷新登录后点击重试。":
                        code=="rateLimit"?"Anthropic 接口暂时限流，稍后自动重试。":
                        "暂时无法读取 Claude 额度，请检查网络后重试。";
                    body.Children.Add(CardGroup(new StackPanel{Margin=M(14,12,14,12),Children={
                        new TextBlock{Text=msg,Foreground=B(Sub),FontSize=12.5,TextWrapping=TextWrapping.Wrap,LineHeight=19}
                    }}));
                    InlineAction("立即重试读取 Claude 额度",()=>ClaudeRefresh?.Invoke(),ClaudeTone);
                    return;
                }
                if(windows.Length==0){
                    body.Children.Add(CardGroup(new StackPanel{Margin=M(14,12,14,12),Children={
                        Txt(ClaudeBusy?"正在读取 Claude Code 额度…":"暂无可显示的额度周期",12.5,Sub)
                    }}));
                }else{
                    var rows=windows.Select(w=>ClaudeWindowRow(w,stale)).ToArray();
                    body.Children.Add(CardGroup(rows));
                }

                var extra=J.Obj(d,"extra");
                if(J.Bool(extra,"enabled")){
                    GroupTitle("额外按量计费",10);
                    double used=J.Num(extra,"used"),limit=J.Num(extra,"limit");
                    string cur=J.Str(extra,"currency","USD");
                    double pct=limit>0?Math.Max(0,100.0*(limit-used)/limit):-1;
                    var ex=new StackPanel{Margin=M(14,10,14,10)};
                    var top=Row(22,-1,0);
                    Put(top,Txt("本月剩余额度",12.5,Ink,true));
                    string val=limit>0?ClaudeClient.FormatMoney(Math.Max(0,limit-used),cur):ClaudeClient.FormatMoney(used,cur);
                    Put(top,Txt(val,14,HealthTone(pct,stale,Good),true),1,true);
                    ex.Children.Add(top);
                    if(limit>0){
                        var track=BarTrack(pct,HealthTone(pct,stale,Good),4);
                        track.Margin=M(0,6,0,4);
                        ex.Children.Add(track);
                        var sub=Row(16,-1,0);
                        Put(sub,Txt("已用 "+ClaudeClient.FormatMoney(used,cur),11,Dim));
                        Put(sub,Txt("月上限 "+ClaudeClient.FormatMoney(limit,cur),11,Dim),1,true);
                        ex.Children.Add(sub);
                    }
                    body.Children.Add(CardGroup(ex));
                }

                var foot=Txt("直连官方 OAuth 用量接口 · 只读不消耗刷新令牌",11,Dim);
                foot.Margin=M(2,10,2,2);
                body.Children.Add(foot);
            });
        }
    }
}
