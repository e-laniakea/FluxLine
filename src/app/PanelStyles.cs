using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using static Laniakea.PanelTone;
using D=System.Collections.Generic.Dictionary<string,object>;

namespace Laniakea {
    internal sealed partial class Panel {
        sealed class WindowMetric {
            internal string Label,Pace,Reset,FullSub,ShortSub;
            internal double Left=-1,PaceMark=-1;
            internal bool Valid,Expired,Stale,Fast;
            internal PanelTone Tone;
        }

        WindowMetric ReadWindow(string label,D row,bool stale,bool isClaude){
            var m=new WindowMetric{Label=label,Stale=stale};
            if(row==null){m.FullSub="暂无读数";m.ShortSub="待读取";m.Tone=Dim;return m;}
            m.Expired=isClaude?ClaudeClient.Expired(row,data.Now):ChatUsage.Expired(row,data.Now);
            m.Valid=!m.Expired;
            if(m.Expired){m.FullSub="已过重置时间";m.ShortSub="已到期";m.Tone=Amber;return m;}
            double used=J.Num(row,"used");
            m.Left=Math.Max(0,100-used);
            double reset=J.Num(row,"resetAt");
            int mins=J.Int(row,"minutes");
            m.PaceMark=!stale?QuotaAlerts.PaceMark(reset,mins,data.Now):-1;
            m.Pace=!stale?QuotaAlerts.PaceHint(m.Left,reset,mins,data.Now):"";
            m.Fast=IsFastPace(m.Pace);
            m.Reset=reset>0?RelativeReset(reset,data.Now):"";
            string shortR=reset>0?ShortReset(reset,data.Now):"";
            m.Tone=HealthTone(m.Left,stale,BarCalm,m.Fast);
            if(m.Pace.Contains("耗尽")){m.FullSub=m.Pace;m.ShortSub=m.Pace;}
            else{
                m.FullSub=m.Pace!=""?(m.Reset!=""?m.Pace+" · "+m.Reset:m.Pace):m.Reset;
                m.ShortSub=m.Pace!=""?(shortR!=""?m.Pace+" · "+shortR:m.Pace):shortR;
            }
            return m;
        }

        void CollectOverviewMetrics(out WindowMetric cl5,out WindowMetric cl7,out WindowMetric co5,out WindowMetric co7,
            out Reading[] gm,out string googleBalanceLine,out long latestAt){
            var cd=ClaudeData;
            var clWins=ClaudeClient.Windows(cd);
            bool clStale=IsClaudeStale(cd)&&!ClaudeBusy;
            cl5=ReadWindow("5h 剩余",clWins.FirstOrDefault(w=>J.Str(w,"id")=="5h"),clStale,true);
            cl7=ReadWindow("每周剩余",clWins.FirstOrDefault(w=>J.Str(w,"id")=="week"),clStale,true);

            var d=ChatData;
            var coWins=ChatUsage.Windows(d);
            bool coStale=IsStale(d)&&!ChatBusy;
            var w5=coWins.Where(w=>J.Int(w,"minutes")<10080).OrderBy(w=>ChatUsage.Expired(w,data.Now))
                .ThenByDescending(w=>J.Str(w,"id")=="codex").FirstOrDefault();
            var w7=coWins.Where(w=>J.Int(w,"minutes")==10080).OrderBy(w=>ChatUsage.Expired(w,data.Now))
                .ThenByDescending(w=>J.Str(w,"id")=="codex").FirstOrDefault();
            co5=ReadWindow("5h 剩余",w5,coStale,false);
            co7=ReadWindow("每周剩余",w7,coStale,false);

            gm=data.Meters();
            var parts=new List<string>();
            if(EnabledSources.Any(Sources.Google)){
                var flow=data.Web("flow");var colab=data.Web("colab");var credits=data.Web("credits");var storage=data.Web("storage");
                if(flow.Valid)parts.Add("Flow "+flow.Text);
                if(credits.Valid)parts.Add("点数 "+credits.Text);
                if(colab.Valid)parts.Add("Colab "+colab.Text);
                if(storage.Valid)parts.Add("Google One "+storage.Label);
            }
            googleBalanceLine=string.Join(" · ",parts);
            latestAt=Math.Max(data.Last,Math.Max((long)J.Num(d,"at"),(long)J.Num(cd,"at")));
        }

        string PctText(WindowMetric m)=>m.Valid?(m.Stale?"~":"")+Snapshot.Num(Math.Round(m.Left,0))+"%":m.Expired?"已到期":"—";

        Border StitchModule(UIElement inner,string navLabel,Action onClick,bool warnHero=false,bool calmHero=false){
            PanelTone bg=warnHero?HeroWarnBg:calmHero?HeroCalmBg:Card;
            PanelTone br=warnHero?HeroWarnBorder:calmHero?HeroCalmBorder:CardBorder;
            var card=Button(inner,navLabel,onClick,bg,new CornerRadius(14));
            card.BorderBrush=B(br);
            card.BorderThickness=new Thickness(1);
            card.Margin=M(0,0,0,10);
            return card;
        }
        Border RecessedTile(UIElement inner){
            return new Border{
                Background=B(SubCard),BorderBrush=B(CardBorder),BorderThickness=new Thickness(1),
                CornerRadius=new CornerRadius(10),Child=inner
            };
        }

        void OverviewStatusHeader(string leftTitle,long latestAt){
            var row=Row(24,-1,0);row.Margin=M(2,0,2,8);
            string left=AnyBusy?(progress!=""?progress:"正在刷新各平台额度…"):leftTitle;
            Put(row,Txt(left,12,AnyBusy?Accent:Sub,false));
            string right=AnyBusy?"刷新中…":latestAt>0?"更新于 "+Snapshot.Local(latestAt,"HH:mm"):"待刷新";
            Put(row,Txt(right,11.5,Dim),1,true);
            body.Children.Add(row);
        }

        void Overview(){
            Section("ov:"+uiStyle+":"+J.Json(data.Raw)+Running+ChatBusy+GrantBusy+ClaudeBusy+progress+notice+ChatNotice+ClaudeNotice+WebPaused+data.Now/60000,()=>{
                CollectOverviewMetrics(out var cl5,out var cl7,out var co5,out var co7,out var gm,out var googleBal,out var latestAt);
                if(uiStyle=="control")OverviewControl(cl5,cl7,co5,co7,gm,googleBal,latestAt);
                else if(uiStyle=="ring")OverviewRing(cl5,cl7,co5,co7,gm,googleBal,latestAt);
                else OverviewBento(cl5,cl7,co5,co7,gm,googleBal,latestAt);
            });
        }

        // ==================== OPTION A · APPLE CONTROL CENTER ====================
        FrameworkElement ControlBarRow(WindowMetric m,double topMargin=8){
            var wrap=new StackPanel{Margin=M(0,topMargin,0,0)};
            var line=Row(20,0,-1,0);
            Put(line,Txt(m.Label,12,Sub));
            if(!string.IsNullOrEmpty(m.FullSub))
                Put(line,Txt(m.FullSub,11.5,m.Fast||m.Tone==Amber||m.Tone==Danger?m.Tone:Dim),1,true).Margin=M(8,0,8,0);
            Put(line,Txt(PctText(m),13.5,m.Valid?(m.Tone==BarCalm?Ink:m.Tone):Dim,true),2,true);
            wrap.Children.Add(line);
            var bar=BarTrack(m.Valid?m.Left:-1,m.Tone,5.5,m.PaceMark);
            bar.Margin=M(0,m.PaceMark>0?2:5,0,0);
            wrap.Children.Add(bar);
            return wrap;
        }
        FrameworkElement ControlCardHeader(PanelTone dotTone,string title,string badge,bool chevron=true){
            var head=Row(22,12,0,0,-1,14);
            Put(head,Dot(dotTone,6.5));
            Put(head,Txt(title,13.5,Ink,true),1);
            if(!string.IsNullOrEmpty(badge))Put(head,TagPill(badge),2);
            if(chevron)Put(head,Glyph("next",Dim,12),4,true);
            return head;
        }
        void OverviewControl(WindowMetric cl5,WindowMetric cl7,WindowMetric co5,WindowMetric co7,Reading[] gm,string googleBal,long latestAt){
            OverviewStatusHeader("配额总览",latestAt);

            if(EnabledSources.Any(Sources.Claude)){
                var s=new StackPanel{Margin=M(14,11,14,12)};
                bool warn=cl5.Fast||cl5.Tone==Amber||cl5.Tone==Danger||cl7.Tone==Amber||cl7.Tone==Danger;
                string badge=J.Num(ClaudeData,"at")>0?ClaudeClient.Badge(ClaudeData):"OAuth";
                s.Children.Add(ControlCardHeader(warn?Amber:Dim,"Claude",badge));
                s.Children.Add(ControlBarRow(cl5,9));
                s.Children.Add(ControlBarRow(cl7,9));
                body.Children.Add(StitchModule(s,"查看 Claude 详情",()=>SelectTab("claude")));
            }

            if(EnabledSources.Any(Sources.ChatTab)){
                var s=new StackPanel{Margin=M(14,11,14,12)};
                bool warn=co5.Fast||co5.Tone==Amber||co5.Tone==Danger||co7.Tone==Amber||co7.Tone==Danger;
                string badge=EnabledSources.Any(Sources.Codex)&&J.Num(ChatData,"at")>0?ChatUsage.Badge(ChatData):"API";
                s.Children.Add(ControlCardHeader(warn?Amber:Dim,"ChatGPT",badge));
                if(EnabledSources.Any(Sources.Codex)){
                    s.Children.Add(ControlBarRow(co5,9));
                    s.Children.Add(ControlBarRow(co7,9));
                }
                if(EnabledSources.Any(Sources.Grants)){
                    var g=Grants;
                    if(EnabledSources.Any(Sources.Codex))s.Children.Add(Rule(10,8));
                    var gLine=Row(20,-1,0);
                    Put(gLine,Txt("API 赠金",12,Sub));
                    Put(gLine,Txt(g.HasValue?"剩余 "+GrantUsage.Money(g.Left):GrantState(g),12.5,g.HasValue?Ink:Dim,g.HasValue),1,true);
                    s.Children.Add(gLine);
                }
                body.Children.Add(StitchModule(s,"查看 ChatGPT 详情",()=>SelectTab("chatgpt")));
            }

            if(EnabledSources.Any(Sources.GoogleTab)){
                var s=new StackPanel{Margin=M(14,11,14,12)};
                bool warn=WebPaused||(!WebSuccessful&&notice!="");
                s.Children.Add(ControlCardHeader(warn?Amber:Dim,"Google",data.DisplayName!=""?data.DisplayName:"Gemini"));
                if(EnabledSources.Any(Sources.Google)){
                    var r1=Row(30,-1,14,-1);r1.Margin=M(0,9,0,0);
                    Put(r1,CompactGauge("Gemini 5h",gm[0]),0);
                    Put(r1,CompactGauge("Gemini 每周",gm[1]),2);
                    s.Children.Add(r1);
                }
                if(EnabledSources.Any(Sources.Agy)){
                    var r2=Row(30,-1,14,-1);r2.Margin=M(0,8,0,0);
                    Put(r2,CompactGauge("Antigravity Gemini",gm[4]),0);
                    Put(r2,CompactGauge("Antigravity Claude",gm[6]),2);
                    s.Children.Add(r2);
                }
                if(googleBal!=""){
                    var b=Txt(googleBal,11.5,Dim);b.Margin=M(0,9,0,0);
                    s.Children.Add(b);
                }
                body.Children.Add(StitchModule(s,"查看 Google 详情",()=>SelectTab("google")));
            }
        }

        // ==================== OPTION B · PRECISION RADIAL RINGS ====================
        static string RingShortReset(double resetMs,long now){
            if(resetMs<=0)return "";
            if(resetMs<=now)return "已到期";
            long min=Math.Max(1,(long)((resetMs-now)/60000));
            if(min<60)return min+"m 后";
            long hr=min/60;
            if(hr<24)return hr+"h 后";
            var resetLocal=DateTimeOffset.FromUnixTimeMilliseconds((long)resetMs).ToLocalTime().Date;
            var todayLocal=DateTimeOffset.FromUnixTimeMilliseconds(now).ToLocalTime().Date;
            if(resetLocal==todayLocal.AddDays(1))return "明天重置";
            long days=(long)Math.Max(1,Math.Round((resetMs-now)/86400000.0));
            return days+"天后";
        }
        Border RingWindowTile(WindowMetric m,string fallbackCaption=null,double resetAt=0){
            var g=Row(54,44,-1);g.Margin=M(8,7,8,7);
            Put(g,RadialRing(m.Valid?m.Left:-1,m.PaceMark,m.Tone,42,3.8,true,m.Stale),0);
            var text=new StackPanel{VerticalAlignment=VerticalAlignment.Center,Margin=M(7,0,0,0)};
            text.Children.Add(Txt(m.Label,12,Ink,true));
            string sub;
            if(!string.IsNullOrEmpty(fallbackCaption)&&m.Fast)sub=fallbackCaption;
            else if(m.Valid){
                string sr=resetAt>0?RingShortReset(resetAt,data.Now):"";
                sub=m.Pace!=""?(sr!=""?m.Pace+" · "+sr:m.Pace):sr;
            }else sub=m.ShortSub;
            if(string.IsNullOrEmpty(sub))sub=m.FullSub;
            text.Children.Add(Txt(sub,10.5,m.Tone==Amber||m.Tone==Danger?m.Tone:Dim));
            Put(g,text,1);
            return RecessedTile(g);
        }
        Border MiniGooglePill(string title,Reading r,bool withRing){
            var tone=HealthTone(r.Ratio,r.Old,BarCalm);
            var g=withRing?Row(30,-1,20,0):Row(30,-1,0);
            g.Margin=M(10,2,10,2);
            Put(g,Txt(title,11.5,Sub),0);
            if(withRing){
                Put(g,RadialRing(r.Valid?r.Ratio:-1,-1,tone,18,2.4,false,r.Old),1,true).Margin=M(0,0,4,0);
                Put(g,Txt(r.Valid?(r.Old?"~":"")+r.Text:"—",12,r.Valid?(tone==BarCalm?Ink:tone):Dim,true),2,true);
            }else{
                Put(g,Txt(r.Valid?(r.Old?"~":"")+r.Text:"—",12,r.Valid?(tone==BarCalm?Ink:tone):Dim,true),1,true);
            }
            return RecessedTile(g);
        }
        void OverviewRing(WindowMetric cl5,WindowMetric cl7,WindowMetric co5,WindowMetric co7,Reading[] gm,string googleBal,long latestAt){
            OverviewStatusHeader("实时仪盘",latestAt);

            if(EnabledSources.Any(Sources.Claude)){
                var s=new StackPanel{Margin=M(13,11,13,12)};
                var head=Row(22,0,0,-1);
                Put(head,Txt("Claude",13.5,Ink,true),0);
                string badge=J.Num(ClaudeData,"at")>0?ClaudeClient.Badge(ClaudeData):"OAuth";
                Put(head,TagPill(badge),1);
                string alertText=cl5.Fast?cl5.FullSub:cl7.Fast?cl7.FullSub:"";
                if(alertText!="")Put(head,Txt(alertText,11.5,Amber,true),2,true);
                else Put(head,Glyph("next",Dim,12),2,true);
                s.Children.Add(head);

                var clWins=ClaudeClient.Windows(ClaudeData);
                var cw5=clWins.FirstOrDefault(w=>J.Str(w,"id")=="5h");
                var cw7=clWins.FirstOrDefault(w=>J.Str(w,"id")=="week");
                var pair=Row(68,-1,8,-1);pair.Margin=M(0,9,0,0);
                Put(pair,RingWindowTile(cl5,"标线为时间基准",cw5!=null?J.Num(cw5,"resetAt"):0),0);
                Put(pair,RingWindowTile(cl7,null,cw7!=null?J.Num(cw7,"resetAt"):0),2);
                s.Children.Add(pair);
                body.Children.Add(StitchModule(s,"查看 Claude 详情",()=>SelectTab("claude")));
            }

            if(EnabledSources.Any(Sources.ChatTab)){
                var s=new StackPanel{Margin=M(13,11,13,12)};
                var head=Row(22,0,0,-1);
                Put(head,Txt("ChatGPT",13.5,Ink,true),0);
                string badge=EnabledSources.Any(Sources.Codex)&&J.Num(ChatData,"at")>0?ChatUsage.Badge(ChatData):"API";
                Put(head,TagPill(badge),1);
                if(EnabledSources.Any(Sources.Grants)){
                    var g=Grants;
                    Put(head,Txt("API 赠金 · "+(g.HasValue?"剩余 "+GrantUsage.Money(g.Left):GrantState(g)),11.5,Sub),2,true);
                }else Put(head,Glyph("next",Dim,12),2,true);
                s.Children.Add(head);

                if(EnabledSources.Any(Sources.Codex)){
                    var coWins=ChatUsage.Windows(ChatData);
                    var rw5=coWins.Where(w=>J.Int(w,"minutes")<10080).OrderBy(w=>ChatUsage.Expired(w,data.Now)).ThenByDescending(w=>J.Str(w,"id")=="codex").FirstOrDefault();
                    var rw7=coWins.Where(w=>J.Int(w,"minutes")==10080).OrderBy(w=>ChatUsage.Expired(w,data.Now)).ThenByDescending(w=>J.Str(w,"id")=="codex").FirstOrDefault();
                    var pair=Row(68,-1,8,-1);pair.Margin=M(0,9,0,0);
                    Put(pair,RingWindowTile(co5,null,rw5!=null?J.Num(rw5,"resetAt"):0),0);
                    Put(pair,RingWindowTile(co7,null,rw7!=null?J.Num(rw7,"resetAt"):0),2);
                    s.Children.Add(pair);
                }
                body.Children.Add(StitchModule(s,"查看 ChatGPT 详情",()=>SelectTab("chatgpt")));
            }

            if(EnabledSources.Any(Sources.GoogleTab)){
                var s=new StackPanel{Margin=M(13,11,13,12)};
                var head=Row(22,0,0,-1);
                Put(head,Txt("Google",13.5,Ink,true),0);
                Put(head,TagPill(data.DisplayName!=""?data.DisplayName:"Gemini"),1);
                Put(head,Glyph("next",Dim,12),2,true);
                s.Children.Add(head);

                if(EnabledSources.Any(Sources.Google)){
                    var r1=Row(34,-1,8,-1);r1.Margin=M(0,9,0,0);
                    Put(r1,MiniGooglePill("Gemini 5h",gm[0],true),0);
                    Put(r1,MiniGooglePill("Gemini 每周",gm[1],true),2);
                    s.Children.Add(r1);
                }
                if(EnabledSources.Any(Sources.Agy)){
                    var r2=Row(34,-1,8,-1);r2.Margin=M(0,7,0,0);
                    Put(r2,MiniGooglePill("Antigravity Gemini",gm[4],false),0);
                    Put(r2,MiniGooglePill("Antigravity Claude",gm[6],false),2);
                    s.Children.Add(r2);
                }
                if(googleBal!=""){
                    var b=Txt(googleBal,11.5,Dim);b.Margin=M(0,9,0,0);
                    s.Children.Add(b);
                }
                body.Children.Add(StitchModule(s,"查看 Google 详情",()=>SelectTab("google")));
            }
        }

        // ==================== OPTION C · EDITORIAL BENTO FOCUS ====================
        Border BentoSubMeter(WindowMetric m){
            var s=new StackPanel{Margin=M(11,9,11,9)};
            var top=Row(22,-1,0);
            Put(top,Txt(m.Label,11.5,Sub));
            Put(top,Txt(PctText(m),15,m.Valid?(m.Tone==BarCalm?Ink:m.Tone):Dim,true),1,true);
            s.Children.Add(top);
            var bar=BarTrack(m.Valid?m.Left:-1,m.Tone,4.5,m.PaceMark);
            bar.Margin=M(0,m.PaceMark>0?2:5,0,4);
            s.Children.Add(bar);
            s.Children.Add(Txt(m.ShortSub!=""?m.ShortSub:m.FullSub,11,m.Tone==Amber||m.Tone==Danger?m.Tone:Dim));
            return RecessedTile(s);
        }

        Border BuildBentoHero(string title,string badge,WindowMetric primary,WindowMetric secondary,string navLabel,Action onClick){
            bool urgent=primary.Fast||primary.Tone==Amber||primary.Tone==Danger;
            PanelTone heroTone=primary.Valid?(urgent?primary.Tone:Ink):Dim;
            var s=new StackPanel{Margin=M(15,12,15,12)};
            var top=AutoRow(-1,0);
            var left=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
            var titleRow=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
            titleRow.Children.Add(Txt(title,14.5,Ink,true));
            if(!string.IsNullOrEmpty(badge))titleRow.Children.Add(TagPill(badge));
            left.Children.Add(titleRow);
            string alertLine=primary.FullSub!=""?primary.FullSub:"等待实时读数";
            var sub=Txt(alertLine,12,urgent?primary.Tone:Sub,urgent);
            sub.Margin=M(0,4,0,0);
            left.Children.Add(sub);
            Put(top,left,0);

            var right=new StackPanel{HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Center};
            var big=Txt(PctText(primary),26,heroTone,true);
            big.HorizontalAlignment=HorizontalAlignment.Right;
            big.LineHeight=28;
            right.Children.Add(big);
            var cap=Txt(primary.Label,11.5,Sub);
            cap.HorizontalAlignment=HorizontalAlignment.Right;
            right.Children.Add(cap);
            Put(top,right,1,true);
            s.Children.Add(top);

            var bar=BarTrack(primary.Valid?primary.Left:-1,primary.Tone,7,primary.PaceMark);
            bar.Margin=M(0,primary.PaceMark>0?8:11,0,8);
            s.Children.Add(bar);

            if(secondary!=null){
                var foot=Row(20,-1,0);
                Put(foot,Txt(secondary.Label+"  "+PctText(secondary),12,Sub,false));
                Put(foot,Txt(secondary.FullSub,11.5,secondary.Fast?Amber:Dim),1,true);
                s.Children.Add(foot);
            }
            return StitchModule(s,navLabel,onClick,warnHero:urgent,calmHero:!urgent);
        }

        void OverviewBento(WindowMetric cl5,WindowMetric cl7,WindowMetric co5,WindowMetric co7,Reading[] gm,string googleBal,long latestAt){
            // Pick the tightest/most urgent platform for the Hero spotlight.
            double Score(WindowMetric m)=>!m.Valid?999:(m.Tone==Danger?-200+m.Left:m.Fast||m.Tone==Amber?-100+m.Left:m.Left);
            string heroId="google";
            double bestScore=9999;
            if(EnabledSources.Any(Sources.Claude)){
                double sc=Math.Min(Score(cl5),Score(cl7));
                if(sc<bestScore){bestScore=sc;heroId="claude";}
            }
            if(EnabledSources.Any(Sources.Codex)){
                double sc=Math.Min(Score(co5),Score(co7));
                if(sc<bestScore){bestScore=sc;heroId="chatgpt";}
            }
            if(EnabledSources.Any(Sources.GoogleTab)){
                double gMin=data.GoogleRemaining(EnabledSources,out _);
                double sc=gMin>=0?(gMin<10?-200+gMin:gMin<25?-100+gMin:gMin):998;
                if(sc<bestScore){bestScore=sc;heroId="google";}
            }
            bool anyUrgent=bestScore<0;
            OverviewStatusHeader(anyUrgent?"当前紧迫窗口":"焦点总览",latestAt);

            // 1. Hero spotlight first
            if(heroId=="claude"&&EnabledSources.Any(Sources.Claude)){
                bool pick5=Score(cl5)<=Score(cl7);
                string badge=J.Num(ClaudeData,"at")>0?ClaudeClient.Badge(ClaudeData):"OAuth";
                body.Children.Add(BuildBentoHero("Claude",badge,pick5?cl5:cl7,pick5?cl7:cl5,"查看 Claude 详情",()=>SelectTab("claude")));
            }else if(heroId=="chatgpt"&&EnabledSources.Any(Sources.Codex)){
                bool pick5=Score(co5)<=Score(co7);
                string badge=J.Num(ChatData,"at")>0?ChatUsage.Badge(ChatData):"Codex";
                body.Children.Add(BuildBentoHero("ChatGPT",badge,pick5?co5:co7,pick5?co7:co5,"查看 ChatGPT 详情",()=>SelectTab("chatgpt")));
            }else if(heroId=="google"&&EnabledSources.Any(Sources.GoogleTab)){
                var primaryR=EnabledSources.Any(Sources.Google)?gm[0]:gm[4];
                var secR=EnabledSources.Any(Sources.Google)?gm[1]:gm[5];
                var m1=new WindowMetric{
                    Label=EnabledSources.Any(Sources.Google)?"Gemini 5h":"Antigravity 5h",
                    Valid=primaryR.Valid,Stale=primaryR.Old,Left=primaryR.Ratio,
                    Tone=HealthTone(primaryR.Ratio,primaryR.Old,BarCalm),
                    FullSub=primaryR.Valid?primaryR.Hint.Split('\n')[0]:"等待刷新"
                };
                var m2=new WindowMetric{
                    Label=EnabledSources.Any(Sources.Google)?"Gemini 每周":"Antigravity 每周",
                    Valid=secR.Valid,Stale=secR.Old,Left=secR.Ratio,
                    Tone=HealthTone(secR.Ratio,secR.Old,BarCalm),
                    FullSub=googleBal
                };
                body.Children.Add(BuildBentoHero("Google",data.DisplayName!=""?data.DisplayName:"Gemini",m1,m2,"查看 Google 详情",()=>SelectTab("google")));
            }

            // 2. Remaining compact Bento cards
            if(heroId!="claude"&&EnabledSources.Any(Sources.Claude)){
                var s=new StackPanel{Margin=M(14,11,14,12)};
                var head=Row(22,0,0,-1);
                Put(head,Txt("Claude",13.5,Ink,true),0);
                Put(head,TagPill(J.Num(ClaudeData,"at")>0?ClaudeClient.Badge(ClaudeData):"OAuth"),1);
                Put(head,Glyph("next",Dim,12),2,true);
                s.Children.Add(head);
                var pair=AutoRow(-1,8,-1);pair.Margin=M(0,9,0,0);
                Put(pair,BentoSubMeter(cl5),0);
                Put(pair,BentoSubMeter(cl7),2);
                s.Children.Add(pair);
                body.Children.Add(StitchModule(s,"查看 Claude 详情",()=>SelectTab("claude")));
            }

            if(heroId!="chatgpt"&&EnabledSources.Any(Sources.ChatTab)){
                var s=new StackPanel{Margin=M(14,11,14,12)};
                var head=Row(22,0,0,-1);
                Put(head,Txt("ChatGPT",13.5,Ink,true),0);
                Put(head,TagPill(EnabledSources.Any(Sources.Codex)&&J.Num(ChatData,"at")>0?ChatUsage.Badge(ChatData):"API"),1);
                if(EnabledSources.Any(Sources.Grants)){
                    var g=Grants;
                    Put(head,Txt("API 赠金 · "+(g.HasValue?"剩余 "+GrantUsage.Money(g.Left):GrantState(g)),11.5,Sub),2,true);
                }else Put(head,Glyph("next",Dim,12),2,true);
                s.Children.Add(head);
                if(EnabledSources.Any(Sources.Codex)){
                    var pair=AutoRow(-1,8,-1);pair.Margin=M(0,9,0,0);
                    Put(pair,BentoSubMeter(co5),0);
                    Put(pair,BentoSubMeter(co7),2);
                    s.Children.Add(pair);
                }
                body.Children.Add(StitchModule(s,"查看 ChatGPT 详情",()=>SelectTab("chatgpt")));
            }

            if(heroId!="google"&&EnabledSources.Any(Sources.GoogleTab)){
                var s=new StackPanel{Margin=M(14,11,14,12)};
                var head=Row(22,0,0,-1);
                Put(head,Txt("Google",13.5,Ink,true),0);
                Put(head,TagPill(data.DisplayName!=""?data.DisplayName:"Gemini"),1);
                Put(head,Glyph("next",Dim,12),2,true);
                s.Children.Add(head);

                if(EnabledSources.Any(Sources.Google)){
                    var r1=Row(22,-1,0,14,-1,0);r1.Margin=M(0,8,0,0);
                    Put(r1,Txt("Gemini 5h",12,Sub),0);
                    Put(r1,Txt(gm[0].Valid?gm[0].Text:"—",12.5,gm[0].Valid?(HealthTone(gm[0].Ratio,gm[0].Old)==BarCalm?Ink:HealthTone(gm[0].Ratio,gm[0].Old)):Dim,true),1,true);
                    Put(r1,Txt("Gemini 每周",12,Sub),3);
                    Put(r1,Txt(gm[1].Valid?gm[1].Text:"—",12.5,gm[1].Valid?(HealthTone(gm[1].Ratio,gm[1].Old)==BarCalm?Ink:HealthTone(gm[1].Ratio,gm[1].Old)):Dim,true),4,true);
                    s.Children.Add(r1);
                }
                if(EnabledSources.Any(Sources.Agy)){
                    var r2=Row(22,-1,0,14,-1,0);r2.Margin=M(0,4,0,0);
                    Put(r2,Txt("Antigravity Gemini",12,Sub),0);
                    Put(r2,Txt(gm[4].Valid?gm[4].Text:"—",12.5,gm[4].Valid?(HealthTone(gm[4].Ratio,gm[4].Old)==BarCalm?Ink:HealthTone(gm[4].Ratio,gm[4].Old)):Dim,true),1,true);
                    Put(r2,Txt("Antigravity Claude",12,Sub),3);
                    Put(r2,Txt(gm[6].Valid?gm[6].Text:"—",12.5,gm[6].Valid?(HealthTone(gm[6].Ratio,gm[6].Old)==BarCalm?Ink:HealthTone(gm[6].Ratio,gm[6].Old)):Dim,true),4,true);
                    s.Children.Add(r2);
                }
                if(googleBal!=""){
                    s.Children.Add(Rule(8,7));
                    s.Children.Add(Txt(googleBal,11.5,Dim));
                }
                body.Children.Add(StitchModule(s,"查看 Google 详情",()=>SelectTab("google")));
            }
        }
    }
}
