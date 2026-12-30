using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using D=System.Collections.Generic.Dictionary<string,object>;

namespace FluxLine {
    internal static class ClaudeAndAlertTests {
        static void Assert(bool ok,string msg){if(!ok)throw new Exception("Claude/Alerts: "+msg);}

        internal static void Run(string root){
            TestClaudeClient(root);
            TestPaceAndAlerts(root);
            TestAlertIcons();
            Console.WriteLine("OK  Claude OAuth parsing/credentials, Pace math, QuotaAlerts dedup/reset, and dynamic alert icons");
        }

        static void TestClaudeClient(string root){
            long now=Snapshot.Clock;
            string iso5=DateTimeOffset.FromUnixTimeMilliseconds(now+2*3600000L).ToString("O");
            string iso7=DateTimeOffset.FromUnixTimeMilliseconds(now+4*86400000L).ToString("O");
            var raw=new D{
                ["five_hour"]=new D{["utilization"]=64.0,["resets_at"]=iso5},
                ["seven_day"]=new D{["utilization"]=22.5,["resets_at"]=iso7},
                ["seven_day_sonnet"]=new D{["utilization"]=14.0,["resets_at"]=iso7},
                ["extra_usage"]=new D{["is_enabled"]=true,["used_credits"]=1250,["monthly_limit"]=5000,["currency"]="USD"},
                ["accessToken"]="sk-ant-secret-must-not-leak"
            };
            var parsed=ClaudeClient.Parse(raw,"max_20x",now);
            Assert(J.Str(parsed,"status")=="ok"&&ClaudeClient.Badge(parsed)=="Max 20x","plan badge");
            Assert(ClaudeClient.Windows(parsed).Length==3,"3 windows parsed");
            Assert(!J.Json(parsed).Contains("sk-ant-secret"),"secret leaked into parsed projection");
            var extra=J.Obj(parsed,"extra");
            Assert(J.Bool(extra,"enabled")&&ClaudeClient.FormatMoney(J.Num(extra,"used"),"USD")=="$12.50"&&
                ClaudeClient.FormatMoney(J.Num(extra,"limit"),"USD")=="$50","extra usage formatting");

            Assert(ClaudeClient.NormalizePlan("max","default_claude_max_20x")=="max_20x","normalize 20x");
            Assert(ClaudeClient.NormalizePlan("max","default_claude_max_5x")=="max_5x","normalize 5x");
            Assert(ClaudeClient.NormalizePlan("pro","")=="pro","normalize pro");
            Assert(ClaudeClient.ParseRetryAfter("120")==120,"retry-after numeric");
            Assert(ClaudeClient.ParseRetryAfter("5")==60,"retry-after min clamp");
            Assert(ClaudeClient.ParseRetryAfter("999999")==86400,"retry-after max clamp");

            // Credentials file detection (never touches refreshToken)
            string credsDir=Directory.CreateDirectory(Path.Combine(root,"claude-creds")).FullName;
            string credsPath=Path.Combine(credsDir,".credentials.json");
            Assert(!ClaudeClient.Installed(credsPath),"missing creds must return false");
            J.Write(credsPath,new D{
                ["claudeAiOauth"]=new D{
                    ["accessToken"]="sk-ant-oat01-mock-token-value",
                    ["refreshToken"]="sk-ant-ort01-must-never-be-used",
                    ["expiresAt"]=now+3600000L,
                    ["subscriptionType"]="max",
                    ["rateLimitTier"]="default_claude_max_20x"
                }
            });
            Assert(ClaudeClient.Installed(credsPath),"valid creds must be detected");

            // Store persistence & temporary failure retention
            var store=new UsageStore(credsDir);
            store.SetClaude(parsed);
            store.ClaudeFailed("rateLimit");
            var restored=new UsageStore(credsDir).Snapshot();
            var cObj=J.Obj(restored,"claude");
            Assert(J.Str(cObj,"status")=="rateLimit"&&ClaudeClient.Windows(cObj).Length==3,"rateLimit preserves last readings");
            store.ClaudeFailed("login");
            var loggedOut=J.Obj(new UsageStore(credsDir).Snapshot(),"claude");
            Assert(J.Str(loggedOut,"status")=="login"&&ClaudeClient.Windows(loggedOut).Length==0,"login failure clears old readings");
        }

        static void TestPaceAndAlerts(string root){
            long now=Snapshot.Clock;
            // 5h window (300m), 3h remaining => 60% time left
            double mark=QuotaAlerts.PaceMark(now+180*60000L,300,now);
            Assert(Math.Abs(mark-60.0)<0.5,"pace mark 60%");
            // 36% quota left with 60% time left => burning much faster than time!
            string fast=QuotaAlerts.PaceHint(36,now+180*60000L,300,now);
            Assert(fast.Contains("偏快")&&fast.Contains("耗尽"),"fast pace hint: "+fast);
            // 85% quota left with 60% time left => plenty
            string calm=QuotaAlerts.PaceHint(85,now+180*60000L,300,now);
            Assert(calm=="充裕","calm pace hint: "+calm);

            var alertDir=Directory.CreateDirectory(Path.Combine(root,"alerts")).FullName;
            var store=new UsageStore(alertDir);
            long reset1=now+120*60000L; // 2h left in 5h window

            Snapshot MakeSnap(double claudeUsed,long resetMs,double geminiUsed=20){
                var d=new D{
                    ["lastRun"]=now,
                    ["claude"]=new D{
                        ["at"]=now,["status"]="ok",["plan"]="max",
                        ["windows"]=new[]{new D{["id"]="5h",["used"]=claudeUsed,["minutes"]=300,["resetAt"]=resetMs}}
                    },
                    ["web"]=new D{["gemini5"]=new D{["at"]=now,["used"]=geminiUsed,["limit"]=100,["unit"]="%"}},
                    ["webState"]=new D{["gemini5"]="ok"}
                };
                return new Snapshot(d,now);
            }

            var state=store.AlertsState();
            List<QuotaAlert> fired;
            // 50% remaining -> no alert
            Assert(QuotaAlerts.Evaluate(MakeSnap(50,reset1),Sources.Claude|Sources.Google,state,out fired)&&fired.Count==0,"50% must not alert");
            // 18% remaining -> warn once (level 1)
            Assert(QuotaAlerts.Evaluate(MakeSnap(82,reset1),Sources.Claude|Sources.Google,state,out fired)&&fired.Count==1&&!fired[0].Critical&&fired[0].TargetTab=="claude","18% warn");
            store.SetAlertsState(state);

            // Simulate restart: reload state from UsageStore -> repeating 16% must NOT re-alert
            state=new UsageStore(alertDir).AlertsState();
            QuotaAlerts.Evaluate(MakeSnap(84,reset1),Sources.Claude|Sources.Google,state,out fired);
            Assert(fired.Count==0,"dedup across restart at level 1");

            // Drop to 8% -> critical alert (level 2)
            Assert(QuotaAlerts.Evaluate(MakeSnap(92,reset1),Sources.Claude|Sources.Google,state,out fired)&&fired.Count==1&&fired[0].Critical,"8% critical");
            // Repeat 6% -> no duplicate
            QuotaAlerts.Evaluate(MakeSnap(94,reset1),Sources.Claude|Sources.Google,state,out fired);
            Assert(fired.Count==0,"dedup at level 2");

            // New reset window (+5h) at 99% remaining -> full reset notification!
            long reset2=reset1+300*60000L;
            Assert(QuotaAlerts.Evaluate(MakeSnap(1,reset2),Sources.Claude|Sources.Google,state,out fired)&&fired.Count==1&&fired[0].IsReset&&fired[0].Title.Contains("已重置"),"full reset alert");
            // Repeat 99% -> no duplicate reset alert
            QuotaAlerts.Evaluate(MakeSnap(1,reset2),Sources.Claude|Sources.Google,state,out fired);
            Assert(fired.Count==0,"dedup reset alert");

            // Google web (no resetAt): drop to 50% then jump to 100% -> reset alert!
            QuotaAlerts.Evaluate(MakeSnap(1,reset2,50),Sources.Google,state,out fired);
            Assert(fired.Count==0,"google 50% no alert");
            QuotaAlerts.Evaluate(MakeSnap(1,reset2,0),Sources.Google,state,out fired);
            Assert(fired.Count==1&&fired[0].IsReset&&fired[0].TargetTab=="google","google web jump reset alert");
        }

        static void TestAlertIcons(){
            using(var normal=ThemeIcon.Render(24,true,false,0))
            using(var amber=ThemeIcon.Render(24,true,false,1))
            using(var red=ThemeIcon.Render(24,true,false,2)){
                Assert(amber.GetPixel(0,0).A==0&&red.GetPixel(0,0).A==0,"transparent corner with alert dot");
                var pAmber=amber.GetPixel(19,19);
                var pRed=red.GetPixel(19,19);
                Assert(pAmber.A>200&&pAmber.R>200&&pAmber.G>150,"amber dot color");
                Assert(pRed.A>200&&pRed.R>200&&pRed.G<150,"red dot color");
                Assert(normal.GetPixel(19,19).ToArgb()!=red.GetPixel(19,19).ToArgb(),"alert dot visibly differs from normal icon");
            }
        }
    }
}
