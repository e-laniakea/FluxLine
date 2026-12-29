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
        void ActivityChart(D usage){
            var days=ActivityDays(usage);
            long? lifetime=ActivityNumber(usage,"lifetimeTokens");
            long? peakDaily=ActivityNumber(usage,"peakDailyTokens");
            long? streak=ActivityNumber(usage,"currentStreakDays");
            long? longest=ActivityNumber(usage,"longestStreakDays");
            long? turn=ActivityNumber(usage,"longestRunningTurnSec");
            if(days.Count==0&&!lifetime.HasValue&&!peakDaily.HasValue&&!streak.HasValue&&!longest.HasValue&&!turn.HasValue){
                ChatText("本次未返回 Token 统计",Dim,10);
                return;
            }
            GroupTitle("Token 用量",12);
            var cardContent=new StackPanel{Margin=M(14,10,14,10)};
            if(days.Count>0){
                var title=Row(22,-1,0);
                Put(title,Txt("近 14 天趋势",12,Sub,true));
                var end=days.Keys.Last();
                if(end<DateTime.MinValue.AddDays(13))end=DateTime.MinValue.AddDays(13);
                var start=end.AddDays(-13);
                string Label(DateTime d)=>d.ToString("MM/dd",CultureInfo.InvariantCulture);
                var range=Label(start)+" – "+Label(end);
                var hover=Put(title,Txt(range,11,Dim),1,true);
                cardContent.Children.Add(title);

                var plot=Row(86,Enumerable.Repeat(-1d,14).ToArray());plot.Margin=M(0,8,0,0);
                var axis=Row(20,Enumerable.Repeat(-1d,14).ToArray());
                long peak=days.Where(p=>p.Key>=start).Max(p=>p.Value);
                for(int k=0;k<14;k++){
                    var day=start.AddDays(k);
                    if(k==0||k==4||k==9||k==13){
                        var tick=Put(axis,Txt(Label(day),10,Dim),Math.Max(0,k-1));
                        Grid.SetColumnSpan(tick,k==0||k==13?2:3);
                        tick.HorizontalAlignment=k==0?HorizontalAlignment.Left:k==13?HorizontalAlignment.Right:HorizontalAlignment.Center;
                    }
                    if(!days.TryGetValue(day,out var count))continue;
                    var hint=day.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture)+"   "+
                        count.ToString("N0",CultureInfo.InvariantCulture)+" Token";
                    var slot=Put(plot,new Grid{Background=Brushes.Transparent,ToolTip=hint},k);
                    AutomationProperties.SetName(slot,hint);
                    ToolTipService.SetInitialShowDelay(slot,80);
                    var tone=count==0?Dim:count==peak?Mid:Good;
                    var bar=new Border{Background=B(tone),CornerRadius=new CornerRadius(2.5,2.5,0,0),
                        Margin=M(3,0,3,0),VerticalAlignment=VerticalAlignment.Bottom,
                        Height=count==0?1:Math.Max(2,82.0*count/peak)};
                    if(count==0)bar.Width=4;
                    slot.Children.Add(bar);
                    slot.MouseEnter+=(s,e)=>{bar.Background=B(Amber);hover.Text=Label(day)+" · "+ActivityTokens(count);};
                    slot.MouseLeave+=(s,e)=>{bar.Background=B(tone);hover.Text=range;};
                }
                cardContent.Children.Add(plot);
                cardContent.Children.Add(Rule(0,2));
                cardContent.Children.Add(axis);

                foreach(int length in new[]{7,30}){
                    var covered=days.Where(p=>p.Key>=end.AddDays(1-length)).ToArray();
                    var entry=Row(22,-1,0);
                    string label="近 "+length+" 天"+(covered.Length==length?"":" · 已报 "+covered.Length+" 天");
                    Put(entry,Txt(label,11.5,Sub));
                    long sum=covered.Sum(p=>p.Value);
                    var value=Put(entry,Txt(ActivityTokens(sum)+" Token",12,Ink,true),1,true);
                    value.ToolTip=sum.ToString("N0",CultureInfo.InvariantCulture)+" Token";
                    cardContent.Children.Add(entry);
                }
            }
            var summaryRows=new List<UIElement>();
            if(cardContent.Children.Count>0)summaryRows.Add(cardContent);
            if(lifetime.HasValue||peakDaily.HasValue||streak.HasValue){
                var row=Row(44,-1,-1,-1);row.Margin=M(14,4,14,4);
                int col=0;
                void Stat(string name,long? val,string unit=""){
                    if(!val.HasValue)return;
                    var sp=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
                    sp.Children.Add(Txt(name,11,Sub));
                    sp.Children.Add(Txt(unit==""?ActivityTokens(val.Value):val.Value.ToString("N0",CultureInfo.InvariantCulture)+unit,13.5,Ink,true));
                    Put(row,sp,col++);
                }
                Stat("累计 Token",lifetime);
                Stat("单日峰值",peakDaily);
                Stat("连续使用",streak," 天");
                summaryRows.Add(row);
            }
            body.Children.Add(CardGroup(summaryRows.ToArray()));
            var more=new List<string>();
            if(longest.HasValue)more.Add("最长连续 "+longest.Value+" 天");
            if(turn.HasValue){
                long t=turn.Value;
                string span=t<60?t+" 秒":t<3600?t/60+" 分 "+t%60+" 秒":t/3600+" 小时 "+t%3600/60+" 分";
                more.Add("最长单次任务 "+span);
            }
            if(more.Count>0)ChatText(string.Join(" · ",more),Dim,6);
        }
    }
}
