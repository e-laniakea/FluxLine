using System;
using System.Globalization;
using System.Text.RegularExpressions;
using D=System.Collections.Generic.Dictionary<string,object>;

namespace FluxLine {
    internal static class SharePageTests {
        static void Check(bool valid,string name){
            if(!valid)throw new Exception("Read-only dashboard: "+name);
        }
        internal static void Run(){
            const string hidden="NeverIncludePrivateData";
            const string injection="<img src=//example.invalid onerror='alert(1)'>";
            long now=Snapshot.Clock;
            string Date(int offset)=>DateTimeOffset.FromUnixTimeMilliseconds(now).AddDays(offset)
                .ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
            D Web(double left,string unit)=>new D{["at"]=now,["remaining"]=left,["unit"]=unit,["owner"]=hidden};
            var web=new D{
                ["gemini5"]=new D{["at"]=now,["used"]=36.75,["limit"]=100,["unit"]="%"},
                ["flow"]=Web(1234,"点"),["flowMusic"]=Web(32,"点"),["colab"]=Web(123.5,"单元"),
                ["credits"]=Web(0,"点"),["storage"]=Web(256,"GB"),["studio"]=Web(23,"次"),
                ["studioBuild"]=Web(7,injection),["cloudGrant"]=Web(9,"美元")
            };
            var statuses=new D();foreach(var key in web.Keys)statuses[key]="ok";
            statuses["notebook5"]="login";
            string expired=Date(-2);
            var grant=new D{["issued"]=Date(-7),["expires"]=Date(2),["cents"]=3846,["total"]=5100,["id"]=hidden};
            var raw=new D{
                ["displayName"]=hidden,["email"]=hidden,["salt"]=hidden,["webOwner"]=hidden,["account"]=injection,
                ["web"]=web,["webState"]=statuses,
                ["apiProject"]=new D{
                    ["usage"]=new D{["at"]=now,["state"]="ok",["total"]=9876},
                    ["limits"]=new D{["at"]=now,["state"]="ok",["rows"]=new[]{
                        new D{["model"]="Gemini 2.5 Flash",["category"]=hidden,["rpm"]="37 / 250",["rpd"]="0 / Unlimited"},
                        new D{["model"]="Gemini "+hidden,["category"]=injection,["rpm"]=injection,["rpd"]=hidden},
                        new D{["model"]=injection,["tpm"]="0 / 1M"}
                    }}
                },
                ["agy"]=new D{["at"]=now,["rows"]=new[]{
                    new D{["group"]="Claude and GPT models",["period"]="week",["remaining"]=73,["unit"]="%"},
                    new D{["group"]=injection,["period"]="day",["remaining"]=123,["unit"]="count"}
                }},
                ["chatgpt"]=new D{
                    ["status"]="ok",["at"]=now,["owner"]=hidden,["plan"]="pro",["balance"]=0,["resets"]=1,
                    ["windows"]=new[]{
                        new D{["id"]="codex",["used"]=19,["minutes"]=10080,["resetAt"]=now+3600000},
                        new D{["id"]="privatelabel",["used"]=33,["minutes"]=300,["resetAt"]=now-1}
                    },
                    ["tasks"]=new D{["active"]=2,["paused"]=3,["payload"]=hidden},
                    ["days"]=new[]{new D{["date"]=Date(-1),["tokens"]=125},new D{["date"]=Date(0),["tokens"]=321}},
                    ["lifetimeTokens"]=56789,["token"]=hidden
                },
                ["grants"]=new D{["at"]=now,["status"]="ok",["rows"]=new[]{grant}},
                ["claude"]=new D{
                    ["at"]=now,["status"]="ok",["plan"]="max_20x",
                    ["windows"]=new[]{
                        new D{["id"]="5h",["used"]=64,["minutes"]=300,["resetAt"]=now+7200000},
                        new D{["id"]="week",["used"]=22,["minutes"]=10080,["resetAt"]=now+86400000}
                    },
                    ["extra"]=new D{["enabled"]=true,["used"]=1250,["limit"]=5000,["currency"]="USD"}
                }
            };
            string Render(Sources choices,long elapsed=0)=>
                SharePage.Render(new Snapshot(raw,now+elapsed),choices);
            string all=Render(Sources.All);
            Check(all.Contains("<meta name=\"application-name\" content=\"FluxLine\">")&&
                all.Contains("云端快照"),"Android marker and cloud snapshot mode");
            Check(!all.Contains(hidden)&&!all.Contains("privatelabel")&&!all.Contains("example.invalid")&&
                !Regex.IsMatch(all,@"<(script|form|link|img|iframe|object|embed|input)\b|\b(href|src)\s*=|url\(",RegexOptions.IgnoreCase),
                "private or executable content");
            foreach(string expected in new[]{"63.25%","1,234 点","32 点","123.5 单元","256 GB","9,876 次","Gemini 2.5 Flash",
                "37/250","需登录","73%","81%","等待更新","启用 2 个","446 Token","56,789 Token","$38.46","$51.00","Max 20x","36%","78%","$12.50"})
                Check(all.Contains(expected),"missing "+expected);
            string google=Render(Sources.Google);
            Check(google.Contains("NotebookLM")&&!google.Contains("Codex")&&!google.Contains("Antigravity")&&
                !google.Contains("$38.46")&&!google.Contains("Max 20x")&&!google.Contains("http-equiv=\"refresh\""),"isolated offline Google");
            string claudeOnly=Render(Sources.Claude);
            Check(claudeOnly.Contains("Max 20x")&&claudeOnly.Contains("36%")&&!claudeOnly.Contains("Gemini")&&!claudeOnly.Contains("Codex"),"isolated Claude");
            string cli=Render(Sources.Agy);
            Check(cli.Contains("Antigravity")&&!cli.Contains("Flow Music")&&!cli.Contains("$38.46"),"isolated CLI");
            string billing=Render(Sources.Grants);
            Check(billing.Contains("$38.46")&&!billing.Contains("Gemini")&&!billing.Contains("ChatGPT"),"isolated grants");
            string empty=Render(Sources.None);
            Check(!empty.Contains("63.25%")&&!empty.Contains("56,789")&&!empty.Contains("$38.46"),"disabled sources");
            Check(Render(Sources.Google,Snapshot.Interval+120000).Contains("上次"),"old values labelled");
            var quick=new Snapshot(raw,now+300000,false,60000);
            Check(SharePage.Render(quick,Sources.Grants).Contains("上次")&&
                SharePage.Render(quick,Sources.Codex).Contains("上次")&&
                SharePage.Render(quick,Sources.Agy).Contains("上次"),"all enabled sources follow the configured interval");
            var taskInfo=J.Obj(J.Obj(raw,"chatgpt"),"tasks");
            taskInfo["stale"]=true;
            taskInfo["at"]=now-600000;
            Check(Render(Sources.Codex).Contains("上次 "+Snapshot.Local(now-600000,"MM/dd HH:mm")),"stale tasks");
            grant["expires"]=expired;
            Check(!Render(Sources.Grants).Contains("$38.46"),"expired grants hidden");
            J.Obj(raw,"chatgpt")["status"]="login";
            Check(!Render(Sources.Codex).Contains("56,789"),"signed-out account hidden");
            Check(SharePage.Render(new Snapshot(new D{["web"]=new D{["storage"]=Web(20480,"GB")},["webState"]=new D{["storage"]="ok"}},now),Sources.Google).Contains("20 TB"),"TB unit formatting");
            Console.WriteLine("OK  responsive share page, source isolation, private fields, fixed numeric data, stale values and expiry");
        }
    }
}
