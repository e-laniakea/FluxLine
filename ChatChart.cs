using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using static Laniakea.PanelTone;
using D=System.Collections.Generic.Dictionary<string,object>;

namespace Laniakea {
    internal sealed partial class Panel {
        static long? ActivityNumber(D source,string key){
            if(source==null||!source.TryGetValue(key,out var value)||value==null)return null;
            if(!long.TryParse(Convert.ToString(value,CultureInfo.InvariantCulture),NumberStyles.None,
                CultureInfo.InvariantCulture,out var n)||n<0)return null;
            return n;
        }
        static string ActivityTokens(long count){
            if(count<10000)return count.ToString("N0",CultureInfo.InvariantCulture);
            string[] units={"","K","M","B","T","P","E"};
            decimal n=count;
            int unit=0;
            while(n>=999.995m && unit<units.Length-1){n/=1000;unit++;}
            return n.ToString("0.##",CultureInfo.InvariantCulture)+units[unit];
        }
        static SortedDictionary<DateTime,long> ActivityDays(D usage){
            var days=new SortedDictionary<DateTime,long>();
            foreach(var item in J.Arr(usage,"days").OfType<D>()){
                var tokens=ActivityNumber(item,"tokens");
                if(tokens.HasValue&&DateTime.TryParseExact(J.Str(item,"date"),"yyyy-MM-dd",
                    CultureInfo.InvariantCulture,DateTimeStyles.None,out var day))days[day]=tokens.Value;
            }
            return days;
        }
        void Statistics(D usage){
            var days=ActivityDays(usage);
            var area=new StackPanel();
            var head=Row(34,-1,0,16);
            Put(head,Txt("使用统计",12.4,Sub,true));
            Put(head,Txt(days.Count>0?"近 14 天趋势":"查看统计",11.5,Dim),1,true);
            Put(head,Glyph("next",Dim,12),2,true);
            area.Children.Add(head);
            var stats=Row(58,109,96,-1);
            bool stale=IsStale(usage);
            void Item(int col,string label,string field,bool streak=false){
                long? count=ActivityNumber(usage,field);
                string value=count.HasValue?(streak?Snapshot.Num(count.Value):ActivityTokens(count.Value)):"—";
                var pane=Put(stats,new StackPanel{VerticalAlignment=VerticalAlignment.Center},col);
                var name=Txt(label,11.5,Sub);name.Height=20;pane.Children.Add(name);
                var line=Row(29,0,-1);
                Put(line,Txt(value,17.5,count.HasValue?stale?Amber:Ink:Dim,true));
                if(streak&&count.HasValue)Put(line,Txt("天",11.5,Sub),1).Margin=M(5,3);
                if(count.HasValue)pane.ToolTip=Snapshot.Num(count.Value)+(streak?" 天":" Token");
                pane.Children.Add(line);
            }
            Item(0,"累计 Token","lifetimeTokens");Item(1,"连续使用","currentStreakDays",true);
            if(days.Count==0)Put(stats,Txt(ChatBusy?"更新中…":"暂无每日数据",12,Dim),2,true);
            else{
                var end=days.Keys.Last();
                var first=end<DateTime.MinValue.AddDays(13)?DateTime.MinValue:end.AddDays(-13);
                long peak=days.Where(p=>p.Key>=first).Max(p=>p.Value);
                var plot=Put(stats,Row(39,Enumerable.Repeat(-1d,14).ToArray()),2,true);
                plot.Width=133;
                for(int i=0;i<14;i++){
                    var day=first.AddDays(i);
                    if(!days.TryGetValue(day,out var amount))continue;
                    Put(plot,new Border{
                        Margin=M(1.1,0,1.1,0),VerticalAlignment=VerticalAlignment.Bottom,
                        Height=amount==0?1:Math.Max(2,39.0*amount/peak),
                        ToolTip=day.ToString("MM/dd",CultureInfo.InvariantCulture)+"   "+Snapshot.Num(amount)+" Token",
                        Background=B(amount==0?Dim:stale?Amber:amount==peak?Sky:Mint),CornerRadius=new CornerRadius(1.8,1.8,0,0)
                    },i);
                }
            }
            area.Children.Add(stats);
            body.Children.Add(Button(area,"查看使用统计",()=>Navigate(11)));
        }
        void ActivityChart(D usage){
            var days=ActivityDays(usage);
            var summary=new List<FrameworkElement>();
            void AddStat(string field,string name,bool streak=false){
                var count=ActivityNumber(usage,field);
                if(!count.HasValue)return;
                string exact=count.Value.ToString("N0",CultureInfo.InvariantCulture)+(streak?" 天":" Token");
                var column=new StackPanel{ToolTip=name+"  "+exact};
                column.Children.Add(Txt(name,11.5,Sub));
                column.Children.Add(Txt(streak?exact:ActivityTokens(count.Value),14,Ink,true));
                summary.Add(column);
            }
            AddStat("lifetimeTokens","累计 Token");
            AddStat("peakDailyTokens","单日峰值");
            AddStat("currentStreakDays","连续使用",true);
            long? longest=ActivityNumber(usage,"longestStreakDays");
            long? turn=ActivityNumber(usage,"longestRunningTurnSec");
            if(days.Count==0&&summary.Count==0&&!longest.HasValue&&!turn.HasValue){
                body.Children.Add(Txt("本次未返回 Token 统计",12,Dim));
                return;
            }
            var title=Row(24,-1,0);
            Put(title,Txt(days.Count>0?"近 14 天 Token 用量":"使用统计",12,Sub,true));
            body.Children.Add(title);
            if(days.Count>0){
                // The server supplies calendar dates. Do not shift them by a local
                // time zone, or turn an unreported day into zero usage.
                var end=days.Keys.Last();
                if(end<DateTime.MinValue.AddDays(13))end=DateTime.MinValue.AddDays(13);
                var start=end.AddDays(-13);
                string Label(DateTime d)=>d.ToString("MM/dd",CultureInfo.InvariantCulture);
                var range=Label(start)+" – "+Label(end);
                var hover=Put(title,Txt(range,11.5,Dim),1,true);
                var plot=Row(102,Enumerable.Repeat(-1d,14).ToArray());
                var axis=Row(24,Enumerable.Repeat(-1d,14).ToArray());
                long peak=days.Where(p=>p.Key>=start).Max(p=>p.Value);
                for(int k=0;k<14;k++){
                    var day=start.AddDays(k);
                    if(k==0||k==4||k==9||k==13){
                        var tick=Put(axis,Txt(Label(day),10.5,Dim),Math.Max(0,k-1));
                        Grid.SetColumnSpan(tick,k==0||k==13?2:3);
                        tick.HorizontalAlignment=k==0?HorizontalAlignment.Left:k==13?HorizontalAlignment.Right:HorizontalAlignment.Center;
                    }
                    if(!days.TryGetValue(day,out var count))continue;
                    var hint=day.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture)+"   "+
                        count.ToString("N0",CultureInfo.InvariantCulture)+" Token";
                    var slot=Put(plot,new Grid{Background=Brushes.Transparent,ToolTip=hint},k);
                    AutomationProperties.SetName(slot,hint);
                    ToolTipService.SetInitialShowDelay(slot,80);
                    var tone=count==0?Dim:count==peak?Sky:Mint;
                    var bar=new Border{Background=B(tone),CornerRadius=new CornerRadius(3,3,0,0),
                        Margin=M(4,0,4,0),VerticalAlignment=VerticalAlignment.Bottom,
                        Height=count==0?1:Math.Max(2,96.0*count/peak)};
                    if(count==0)bar.Width=5;
                    slot.Children.Add(bar);
                    slot.MouseEnter+=(s,e)=>{bar.Background=B(Amber);hover.Text=Label(day)+"  ·  "+ActivityTokens(count);};
                    slot.MouseLeave+=(s,e)=>{bar.Background=B(tone);hover.Text=range;};
                }
                body.Children.Add(plot);
                body.Children.Add(Rule(0));
                body.Children.Add(axis);
                body.Children.Add(Rule(3,8));
                foreach(int length in new[]{7,30}){
                    var covered=days.Where(p=>p.Key>=end.AddDays(1-length)).ToArray();
                    var entry=Row(24,-1,0);
                    string label="近 "+length+" 天"+(covered.Length==length?"":" · 已报 "+covered.Length+" 天");
                    Put(entry,Txt(label,11.5,Sub));
                    long sum=covered.Sum(p=>p.Value);
                    var value=Put(entry,Txt(ActivityTokens(sum)+" Token",12,Ink,true),1,true);
                    value.ToolTip=sum.ToString("N0",CultureInfo.InvariantCulture)+" Token";
                    body.Children.Add(entry);
                }
                body.Children.Add(Rule(6,8));
            }
            if(summary.Count>0){
                var stats=Row(37,Enumerable.Repeat(-1d,summary.Count).ToArray());
                for(int i=0;i<summary.Count;i++)Put(stats,summary[i],i);
                body.Children.Add(stats);
            }
            var more=new List<string>();
            if(longest.HasValue)more.Add("最长连续 "+longest.Value+" 天");
            if(turn.HasValue){
                long t=turn.Value;
                string span=t<60?t+" 秒":t<3600?t/60+" 分 "+t%60+" 秒":t/3600+" 小时 "+t%3600/60+" 分";
                more.Add("最长单次任务 "+span);
            }
            if(more.Count>0){
                var note=Txt(string.Join("   ·   ",more),11,Dim);
                note.ToolTip=note.Text;
                note.Height=19;
                body.Children.Add(note);
            }
        }
    }
}
