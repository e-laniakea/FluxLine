using System;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static Laniakea.PanelTone;
using D=System.Collections.Generic.Dictionary<string,object>;

namespace Laniakea {
    internal sealed partial class Panel {
        internal Action ChatRefresh;
        internal bool ChatBusy;
        internal long ChatDue;
        internal string ChatHint="",ChatNotice="";
        D ChatData=>J.Obj(data.Raw,"chatgpt");
        const string UsageUrl="https://chatgpt.com/settings/usage";
        const string CodexUrl="https://chatgpt.com/codex/settings/usage";
        const string ResearchUrl="https://chatgpt.com/deep-research";
        const string LibraryUrl="https://chatgpt.com/library";
        const string GrantUrl="https://platform.openai.com/settings/organization/billing/credit-grants";
        const string PlanUrl="https://chatgpt.com/scheduled";
        static string ChatTitle(int id){
            switch(id){
                case 4:return "深度研究";
                case 5:return "点数与重置券";
                case 6:return "文件库";
                case 7:return "API 赠金";
                case 8:return "更多资源";
                case 9:return "计划任务";
                case 10:return "语音";
                case 11:return "Token 用量";
                case 13:return "Pro 模型";
                case 14:return "图片生成";
                default:return "额度详情";
            }
        }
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
        FrameworkElement ChatMeter(double remaining,PanelTone tone,double thickness=6){
            var rail=new Border{Height=thickness,CornerRadius=new CornerRadius(thickness/2),Background=B(GaugeRail)};
            if(remaining>0){
                var fill=Row(thickness,-remaining,-(100-remaining));
                Put(fill,new Border{Background=B(tone),CornerRadius=new CornerRadius(thickness/2)});
                rail.Child=fill;
            }
            return rail;
        }
        long NextChatDue(D d)=>ChatDue>0?ChatDue:J.Num(d,"at")>0?ChatUsage.Next(d,data.Now):0;
        Reading WindowReading(D w,bool stale,string fallback){
            if(w==null)return new Reading{Valid=false,Ratio=-1,Text=fallback,Hint="查看所有额度周期和重置时间"};
            if(ChatUsage.Expired(w,data.Now))return new Reading{Valid=false,Ratio=-1,Text="已到期",Hint=LimitName(w)+"\n已过重置时间"};
            double used=J.Num(w,"used");
            double left=Math.Max(0,100-used);
            double reset=J.Num(w,"resetAt");
            return new Reading{Valid=true,Old=stale,Ratio=left,Text=Snapshot.Num(Math.Round(left,2))+"%",
                Hint=LimitName(w)+"\n已用 "+Snapshot.Num(Math.Round(used,2))+"%"+(reset>0?"\n"+Snapshot.Local(reset,"MM/dd HH:mm")+" 重置":"")};
        }
        void LimitsHead(D d,D shortWin,D weekWin){
            bool stale=IsStale(d);
            string fallback=ChatBusy?"查询中":"—";
            var shortR=WindowReading(shortWin,stale,fallback);
            var weekR=WindowReading(weekWin,stale,fallback);
            var line=Row(QuotaRowHeight,24,-1,105,105);
            Put(line,Glyph("terminal",Mint,16));
            Put(line,Txt("Codex 额度",13,Ink,true),1);
            Put(line,Gauge(shortR,Sky),2);
            Put(line,Gauge(weekR,Mint),3);
            var b=Button(line,"查看额度详情",()=>Navigate(12));
            b.ToolTip="查看所有额度周期和重置时间";
            body.Children.Add(b);
        }
        void ResetRow(string label,D w,bool stale){
            var row=Row(QuotaRowHeight,24,-1,0);
            Put(row,Glyph("clock",Sub,15));
            Put(row,Txt(label,13,Ink,true),1);
            string text="—";PanelTone tone=Dim;
            if(w!=null){
                if(ChatUsage.Expired(w,data.Now)){text="已到期";tone=Amber;}
                else{
                    double reset=J.Num(w,"resetAt");
                    if(reset>0){text=Snapshot.Local(reset,"MM/dd HH:mm")+" 重置";tone=stale?Amber:Sub;}
                }
            }
            Put(row,Txt(text,12,tone),2,true);
            body.Children.Add(row);
        }
        Border ValueCard(string name,string icon,PanelTone tone,string value,string unit,int to,string hint,
            bool time=false,bool allowStale=true){
            var stack=new StackPanel();
            var head=Row(20,23,-1);
            Put(head,Glyph(icon,tone,16));Put(head,Txt(name,12,Sub),1);
            stack.Children.Add(head);
            var number=Row(30,0,-1);
            bool stale=allowStale&&IsStale(ChatData);
            var text=Put(number,Txt(value,value.Length>10?13:time?18:19,value=="—"?Dim:stale?Amber:Ink,true));
            text.ToolTip=value;
            Put(number,Txt(value=="—"?(ChatBusy?"查询中":"未提供"):unit,time?12:11.5,Sub),1).Margin=M(5,4);
            stack.Children.Add(number);
            var box=to>0?Button(stack,"查看"+name,()=>Navigate(to),Tile):new Border{Child=stack,Background=B(Tile)};
            box.ToolTip=hint;box.Padding=M(12,5,12,4);box.CornerRadius=new CornerRadius(5);
            return box;
        }
        void BalanceTiles(D d){
            BalanceSection();
            BalanceRow(ValueCard("额外点数","coins",Amber,Money(d),J.Bool(d,"unlimited")?"":"点",5,"查看额外点数与重置券"),
                ValueCard("可用重置券","refresh",Lilac,d.ContainsKey("resets")?Snapshot.Num(J.Num(d,"resets")):"—","张",5,"查看可用重置券，查询不会消耗重置券"));
        }
        void ChatRow(string name,string icon,PanelTone tone,string detail,Action action,bool external=false,double height=32){
            var line=Row(height,24,-1,0,19);
            Put(line,Glyph(icon,tone,16));Put(line,Txt(name,13,Ink,true),1);
            Put(line,Txt(detail,12,Sub),2);
            if(external)Put(line,Txt("↗",14,Dim),3,true);
            else Put(line,Glyph("next",Dim,13),3,true);
            body.Children.Add(Button(line,(external?"打开":"查看")+name,action));
        }
        void Scheduled(D d,bool detail=false){
            var counts=J.Obj(d,"tasks");
            int enabled=J.Int(counts,"active",-1),paused=J.Int(counts,"paused",-1);
            bool valid=enabled>=0&&paused>=0;
            double at=J.Num(counts,"at",J.Num(d,"at"));
            bool stale=valid&&(IsStale(d)||J.Bool(counts,"stale")||data.Old(at));
            string when=Snapshot.Local(at,"MM/dd HH:mm");
            string hint=valid?(stale?"上次读数 "+when+"\n":"")+"已启用 "+enabled+" 个，已暂停 "+paused+" 个":"未取得完整任务列表";
            if(!detail){
                var row=Row(QuotaRowHeight,24,-1,0,19);
                Put(row,Glyph("calendar",Sky,16));
                Put(row,Txt("计划任务",13,Ink,true),1);
                string text=valid?(stale?"上次 "+when:enabled+" 个启用 · "+paused+" 个暂停"):(ChatBusy?"查询中":"—");
                Put(row,Txt(text,12,valid?(stale?Amber:Sub):Dim),2,true);
                Put(row,Glyph("next",Dim,13),3,true);
                var b=Button(row,"查看计划任务",()=>Navigate(9));b.ToolTip=hint;
                body.Children.Add(b);
                return;
            }
            var tone=!valid?Dim:stale?Amber:Sky;
            string shown=!valid?(ChatBusy?"正在查询…":"暂无读数"):
                (stale?"上次 ":"")+"已启用 "+enabled+" 个";
            var line=Row(30,23,-1,0);
            Put(line,Glyph("calendar",Sky,16));Put(line,Txt("计划任务",13,Ink,true),1);
            Put(line,Txt(shown,13,tone,true),2,true);body.Children.Add(line);
            var amounts=Row(27,-1,0);
            string status=valid?"未返回个人上限":
                ChatBusy?"正在读取任务状态":StateCode(d)=="login"?"请在 Codex 登录后刷新":"未取得完整任务列表";
            Put(amounts,Txt(status,11.5,Sub));
            if(valid)Put(amounts,Txt("已暂停 "+paused+" 个",11.5,Sub),1,true);
            body.Children.Add(amounts);
            if(stale)ChatText("上次成功查询任务的时间为 "+when+"。",Amber);
        }
        void Chat(){
            var d=ChatData;
            if(!EnabledSources.Any(Sources.Codex)){
                Section(GrantKey(),()=>GrantDetails(d));return;
            }
            long due=NextChatDue(d);
            if(EnabledSources.Any(Sources.Google))Section(Updated(d)+ChatBusy+StateCode(d)+due+data.Now/60000,()=>{
                var info=Row(26,19,-1,0);
                Put(info,Glyph(ChatBusy?"refresh":"clock",Dim,13));
                string badge=J.Num(d,"at")>0?ChatUsage.Badge(d)+" · ":"";
                Put(info,Txt(badge+Updated(d),11.5,IsStale(d)&&!ChatBusy?Amber:Sub),1);
                if(!ChatBusy&&due>data.Now)Put(info,Txt("下次 "+Snapshot.Local(due,"MM/dd HH:mm"),11.5,Dim),2,true);
                body.Children.Add(info);
            });
            var windows=ChatUsage.Windows(d);
            var shortWin=windows.Where(w=>J.Int(w,"minutes")<10080).OrderBy(w=>ChatUsage.Expired(w,data.Now))
                .ThenByDescending(w=>J.Str(w,"id")=="codex").ThenBy(w=>J.Int(w,"minutes")<=0?int.MaxValue:J.Int(w,"minutes")).FirstOrDefault();
            var weekWin=windows.Where(w=>J.Int(w,"minutes")==10080).OrderBy(w=>ChatUsage.Expired(w,data.Now))
                .ThenByDescending(w=>J.Str(w,"id")=="codex").FirstOrDefault();
            string shortCol=shortWin==null||J.Int(shortWin,"minutes")==300?"5 小时剩余":ChatUsage.Period(J.Int(shortWin,"minutes"))+"剩余";
            string shortName=shortWin==null||J.Int(shortWin,"minutes")==300?"5 小时额度":ChatUsage.Period(J.Int(shortWin,"minutes"))+"额度";
            string quota=J.Json(shortWin)+J.Json(weekWin)+StateCode(d)+IsStale(d)+ChatBusy+data.Now/60000;
            Section(quota,()=>{Heading("Codex",shortCol,"每周剩余");LimitsHead(d,shortWin,weekWin);});
            Section(J.Json(J.Obj(d,"tasks"))+ChatBusy+IsStale(d)+J.Num(d,"at"),()=>Scheduled(d));
            Section("reset:"+quota,()=>{
                BetweenGroups();
                Heading("重置时间","","");
                ResetRow(shortName,shortWin,IsStale(d));
                ResetRow("每周额度",weekWin,IsStale(d));
            });
            Section(Money(d)+"/"+J.Str(d,"plan")+"/"+J.Int(d,"resets",-1)+"/"+ChatBusy+"/"+IsStale(d),
                ()=>BalanceTiles(d));
            if(EnabledSources.Any(Sources.Grants))Section(GrantKey(),()=>body.Children.Add(GrantRow(d)));
            Section(Updated(d)+ChatBusy+StateCode(d)+due+data.Now/60000,()=>ChatStatus(d,due));
            Section("more",()=>Link("更多资源","other","使用统计、模型与工具",8));
        }
        void ChatStatus(D d,long due){
            body.Children.Add(Rule(4,3));
            if(!EnabledSources.Any(Sources.Google)){
                var stamp=Row(31,24,-1,0);
                bool stale=IsStale(d)&&!ChatBusy;
                Put(stamp,Glyph(ChatBusy?"refresh":stale?"clock":"tick",stale?Amber:Mint));
                Put(stamp,Txt("最近更新",13,Ink,true),1);
                string updated=(stale||ChatBusy?Updated(d):Snapshot.Local(J.Num(d,"at"),"MM/dd HH:mm"))+
                    (!ChatBusy&&due>data.Now?" · 下次 "+Snapshot.Local(due,"MM/dd HH:mm"):"");
                Put(stamp,Txt(updated,12,stale?Amber:Sub),2,true);
                body.Children.Add(stamp);
            }
            if(!ChatBusy){
                if(StateCode(d)=="missing")InlineAction("查看 Codex 安装与登录说明",()=>Navigate(12));
                if(StateCode(d)=="login")InlineAction("在 Codex 登录后，点击这里重试",()=>ChatRefresh?.Invoke());
            }
        }
        void Official(string url){
            // Only fixed in-app HTTPS destinations are passed to the default browser.
            try{Process.Start(new ProcessStartInfo(url){UseShellExecute=true});}
            catch{footerNote="无法打开默认浏览器";Footer();}
        }
        void ChatText(string s,PanelTone color=Sub,double top=8){
            var text=Txt(s,12.2,color);
            text.TextWrapping=TextWrapping.Wrap;text.TextTrimming=TextTrimming.None;
            text.LineHeight=20;text.Margin=M(1,top,1,5);body.Children.Add(text);
        }
        void Jump(string caption,string url){
            var r=Row(35,-1,0);r.Margin=M(10,0,10,0);
            Put(r,Txt(caption,12.5,Ink,true));
            Put(r,Txt("↗",15,Sub),1,true);
            var b=Button(r,"打开"+caption,()=>Official(url),Tile);
            b.ToolTip=url;b.Margin=M(0,5,0,0);body.Children.Add(b);
        }
        void ChatDetails(){
            var d=ChatData;
            if(page==7){GrantDetails(d);return;}
            if(page==8){
                Statistics(d);
                body.Children.Add(Rule(12,4));
                var section=Row(38,-1);
                Put(section,Txt("功能与规则",12.3,Sub,true));body.Children.Add(section);
                ChatRow("Pro 模型","layers",Mint,"模型可用性与消息限制",()=>Navigate(13),false,44);
                ChatRow("语音","wave",Sky,"语音使用规则",()=>Navigate(10),false,44);
                ChatRow("图片生成","image",Lilac,"图片使用规则",()=>Navigate(14),false,44);
                ChatRow("深度研究","lens",Lilac,"使用规则与官网入口",()=>Navigate(4),false,44);
                ChatRow("文件库","cloud",Sky,"容量规则与官网入口",()=>Navigate(6),false,44);
                return;
            }
            bool stale=IsStale(d);
            var status=Row(34,-1,0);
            Put(status,Txt(J.Num(d,"at")>0?ChatUsage.Badge(d)+"  ·  Codex":"Codex",12,Sub,true));
            Put(status,Txt(Updated(d),11.5,stale?Amber:Sub),1,true);
            body.Children.Add(status);
            body.Children.Add(Rule(0,6));
            if(page==12){
                var windows=ChatUsage.Windows(d);
                if(windows.Length==0){
                    var reason=StateCode(d);
                    ChatText(ChatBusy?"正在读取官方用量…":reason=="missing"?"请安装或更新官方 Codex 桌面端，再使用 ChatGPT 账号登录。":
                        reason=="login"?"请先在 Codex 桌面端登录 ChatGPT，再点击右上角刷新。":
                        reason=="untrusted"?"Codex 的数字签名未通过验证，已停止查询。":
                        "未读到可显示的额度周期。可以刷新重试，或查看官方用量页。",Sub);
                }
                foreach(var row in windows){
                    bool expired=ChatUsage.Expired(row,data.Now);
                    double left=expired?0:100-J.Num(row,"used");
                    var color=expired?Dim:stale?Amber:left<10?Warning:left<25?Amber:Mint;
                    var info=Row(30,-1,0);
                    var name=Put(info,Txt(LimitName(row),13,Ink,true));
                    name.ToolTip=name.Text;
                    Put(info,Txt("剩余 "+Remaining(row,stale),13,color,true),1,true);
                    body.Children.Add(info);
                    body.Children.Add(ChatMeter(left,color));
                    var reset=J.Num(row,"resetAt");
                    ChatText(expired?"已过重置时间，等待更新":"已用 "+Snapshot.Num(J.Num(row,"used"))+"%"+(reset>0?"   ·   "+Snapshot.Local(reset,"MM/dd HH:mm")+" 重置":""),Dim);
                }
                ChatText("ChatGPT 是否共享这些额度，以官方用量页为准。");
                ChatRow("Token 用量","layers",Sky,"近 14 天",()=>Navigate(11),false,36);
                Jump("ChatGPT 用量",UsageUrl);Jump("Codex 用量",CodexUrl);
            }else if(page==5){
                ChatText("额外点数    "+(Money(d)=="—"?"未提供":Money(d)+(J.Bool(d,"unlimited")?"":" 点")),Ink);
                ChatText("套餐额度用完后自动抵扣额外点数，0 点不影响套餐内剩余额度。");
                body.Children.Add(Rule(8,4));
                ChatText("可用重置券    "+(d.ContainsKey("resets")?Snapshot.Num(J.Num(d,"resets"))+" 张":"未提供"),Ink);
                ChatText("重置券可用于符合条件的额度周期，看板只读不消耗。");
                Jump("查看官方用量与账单",CodexUrl);
            }else if(page==11){
                ActivityChart(d);
                ChatText("悬停柱形可查看当日 Token 数。");
                Jump("查看 Codex 用量",CodexUrl);
            }else if(page==4){
                ChatText("参考说明 · 当前接口未返回个人剩余次数。请在深度研究页面核对可用次数和重置时间。");
                Jump("查看深度研究",ResearchUrl);
            }else if(page==6){
                ChatText("参考说明 · 当前接口未返回个人文件容量。存储空间、上传频率与项目文件限制请分别在官网确认。");
                Jump("打开文件库",LibraryUrl);Jump("官方上传限制","https://help.openai.com/en/articles/8555545-uploading-files-audio-and-videos-to-chatgpt");
            }else if(page==9){
                Scheduled(d,true);
                ChatText("仅统计任务数量，官方未提供名额上限。");
                Jump("管理计划任务",PlanUrl);
            }else if(page==13){
                ChatText("Pro 模型可能另有消息限制。模型可用状态和重置时间以 ChatGPT 账户显示为准。");
                Jump("模型与账户用量",UsageUrl);
            }else if(page==10){
                ChatText("聊天语音按订阅档位和滚动周期计算。桌面端语音有独立的使用规则。");
                Jump("查看语音使用规则","https://help.openai.com/en/articles/20001274-chatgpt-voice");
            }else if(page==14){
                ChatText("Chat 中的 Pro 图片生成受防滥用规则约束。Codex 中生成图片会消耗通用额度。");
                Jump("打开 ChatGPT 图片","https://chatgpt.com/images/");
            }
        }
    }
}
