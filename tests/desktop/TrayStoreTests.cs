using System;
using System.IO;
using System.Linq;
using D = System.Collections.Generic.Dictionary<string,object>;

namespace Laniakea
{
    internal static class TrayStoreTests
    {
        static void Check(bool ok,string why) {
            if(!ok) throw new Exception("Tray store: "+why);
        }
        static void Reject(Action action) {
            try { action(); }
            catch(ArgumentException) { return; }
            throw new Exception("Tray store accepted invalid data");
        }
        static D Percent(double used,long at) {
            return new D {["used"]=used,["limit"]=100,["unit"]="%",["at"]=at,["raw"]="private-test-value"};
        }
        internal static void Run(string tempDir) {
            string dir=Directory.CreateDirectory(Path.Combine(tempDir,"tray-"+Guid.NewGuid().ToString("N"))).FullName;
            string old=Path.Combine(dir,"laniakea_usage.json"),path=Path.Combine(dir,"tray_usage.json");
            long now=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var client=new UsageStore(Directory.CreateDirectory(Path.Combine(dir,"codex")).FullName);
            string alice=new string('a',64);
            client.SetChat(new D{["status"]="ok",["owner"]=alice,["plan"]="pro",["at"]=now,["balance"]=0,
                ["windows"]=new[]{new D{["id"]="codex",["minutes"]=10080,["used"]=83,["resetAt"]=now+86400000}}});
            client.SelectChat(true);
            client.ChatFailed("network",alice);
            var back=new UsageStore(Path.Combine(dir,"codex")).Snapshot();
            var cached=J.Obj(back,"chatgpt");
            Check(J.Bool(back,"showChat")&&J.Str(cached,"status")=="network"&&J.Int(cached,"balance",-1)==0&&
                ChatUsage.Windows(cached).Length==1&&ChatUsage.Next(cached,now)==now,"retry with cached quota after disconnect");
            client.ChatFailed("timeout",new string('b',64));
            Check(!J.Obj(client.Snapshot(),"chatgpt").ContainsKey("balance"),"do not cache across Codex accounts");
            client.SetChat(cached=new D(cached){["status"]="ok"});
            client.ChatFailed("network");
            Check(!J.Obj(client.Snapshot(),"chatgpt").ContainsKey("balance"),"unknown Codex owner");
            client.SetChat(cached);
            client.ChatFailed("login");
            var signedOut=J.Obj(new UsageStore(Path.Combine(dir,"codex")).Snapshot(),"chatgpt");
            Check(J.Str(signedOut,"status")=="login"&&!signedOut.ContainsKey("balance")&&ChatUsage.Windows(signedOut).Length==0,
                "no previous account measurements after logout");
            var fresh=new UsageStore(dir).Snapshot();
            Check(J.Str(fresh,"browser")=="chrome" && J.Num(fresh,"lastRun",-1)==0 &&
                !File.Exists(old) && !File.Exists(path),"missing files");
            File.WriteAllText(old,"{broken");
            Check(J.Obj(new UsageStore(dir).Snapshot(),"web").Count==0 && File.ReadAllText(old)=="{broken",
                "broken legacy file");
            var agyRow=new D {["group"]="Gemini Models",["period"]="week",["unit"]="%",["remaining"]=94,
                ["resetAt"]=now+900000,["debug"]="private-test-value"};
            var legacy=new D {
                ["browser"]="edge",["lastRun"]=now-1000,["refreshMinutes"]=0,["scheduleVersion"]=1,
                ["resources"]=new D {["gemini5"]=Percent(99,now)},["history"]=new D(),["secret"]="private-test-value",
                ["agy"]=new D {["rows"]=new[]{agyRow},["at"]=now-1000},
                ["web"]=new D {["gemini5"]=Percent(22,now-1000),["custom1"]=Percent(20,now),
                    ["geminiWeek"]=Percent(101,now),["storage"]=new D {["remaining"]=0,["unit"]="GB",["at"]=now}},
                ["webState"]=new D {["gemini5"]="ok",["geminiWeek"]="ok",["storage"]="private-test-value",
                    ["opencode"]="unsupported",["custom1"]="ok"},
                ["apiProject"]=new D {["usage"]=new D {["at"]=now-1000,["total"]=4,["state"]="ok",
                    ["details"]="private-test-value"}}
            };
            J.Write(old,legacy);
            string original=File.ReadAllText(old);
            Check(J.Obj(new UsageStore(dir).Snapshot(),"web").Count==0&&!File.Exists(path),"no legacy import");
            J.Write(path,legacy);
            var store=new UsageStore(dir);
            var imported=store.Snapshot();
            Check(imported.Count==6 && !imported.ContainsKey("refreshMinutes") &&
                J.Str(imported,"browser")=="edge" && J.Num(imported,"lastRun")==now-1000 &&
                J.Num(J.Obj(imported,"agy"),"at")==now-1000 && File.Exists(path),"validated restore");
            var web=J.Obj(imported,"web");
            var status=J.Obj(imported,"webState");
            store.SelectChat(true);
            Check(web.Count==1 && J.Num(J.Obj(web,"gemini5"),"used")==22 &&
                !web.ContainsKey("storage") && !status.ContainsKey("storage") &&
                J.Str(status,"opencode")=="unsupported" && !status.ContainsKey("geminiWeek") &&
                !status.ContainsKey("custom1") && !File.ReadAllText(path).Contains("private-test-value"),
                "import validation and privacy");
            web.Clear();
            Check(J.Obj(store.Snapshot(),"web").Count==1,"independent snapshot");
            string before=J.Json(store.Snapshot());
            Reject(()=>store.SetWeb(new[]{"custom1"},null,"login"));
            Reject(()=>store.SetWeb(new[]{"gemini5"},null,"private-test-value"));
            Reject(()=>store.SetWeb(new[]{"gemini5","geminiWeek"},new D {["gemini5"]=Percent(3,now),
                ["geminiWeek"]=Percent(double.NaN,now)},null));
            Reject(()=>store.SetAgy(new D {["rows"]=new[]{new D(agyRow){["group"]="private-test-value"}},["at"]=now}));
            Reject(()=>store.SetProject("other",null,null));
            Reject(()=>store.FinishRun(-1));
            Check(before==J.Json(store.Snapshot()),"rejected batches do not change readings");
            store.SetAgy(new D {["at"]=now,["rows"]=new[]{agyRow}});
            store.SetAgy(new D {["at"]=now-100,["rows"]=new[]{new D(agyRow){["remaining"]=1}}});
            store.SetWeb(new[]{"gemini5","geminiWeek"},new D {["geminiWeek"]=Percent(0,now)},"login");
            store.SetWeb(new[]{"cloudGrant"},null,"noBilling");
            var model=new D {["model"]="Gemini Transcribe 1",["category"]="Live API",["rpm"]="0 / 30",
                ["tpm"]="0 / 100K",["rpd"]="0 / 300",["details"]="private-test-value"};
            store.SetProject("limits",new D {["rows"]=new[]{
                model,new D(model){["model"]="bad@domain"},new D(model){["rpm"]="private-test-value"},
                new D(model){["rpm"]="4 / 0",["tpm"]="0 / 2.5K",["rpd"]="0 / Unlimited"}}},null);
            var limits=J.Obj(J.Obj(store.Snapshot(),"apiProject"),"limits");
            Check(J.Str(limits,"state")=="ok" && J.Arr(limits,"rows").Length==2,"filtered project rows");
            store.SetProject("limits",new D(),"timeout");
            store.SetProject("usage",null,"network");
            store.FinishRun(now);
            Check(File.ReadAllText(old)==original && !File.ReadAllText(path).Contains("private-test-value"),
                "no legacy changes or unrecognized fields");
            store=new UsageStore(dir);
            var restored=store.Snapshot();
            web=J.Obj(restored,"web");
            status=J.Obj(restored,"webState");
            var project=J.Obj(restored,"apiProject");
            Check(J.Num(restored,"lastRun")==now && J.Num(J.Obj(restored,"agy"),"at")==now &&
                !web.ContainsKey("gemini5")&&!web.ContainsKey("geminiWeek")&&
                J.Str(status,"gemini5")=="login" && J.Str(status,"cloudGrant")=="noBilling","logout clears measurements across restart");
            Check(!J.Obj(project,"limits").ContainsKey("at")&&
                J.Str(J.Obj(project,"limits"),"state")=="timeout" && J.Arr(J.Obj(project,"limits"),"rows").Length==0 &&
                J.Str(J.Obj(project,"usage"),"state")=="network" && !J.Obj(project,"usage").ContainsKey("total"),
                "do not reuse data for an unverified project");
            store.SetProject("limits",new D {["rows"]=Enumerable.Repeat(model,185).ToArray()},null);
            Check(J.Arr(J.Obj(J.Obj(store.Snapshot(),"apiProject"),"limits"),"rows").Length==180,"bounded rows");
            var keys=new[]{"gemini5"};
            var values=new D{["gemini5"]=Percent(32,now)};
            store.SetWeb(keys,values,null,"Lin Chen");
            Check(new Snapshot(new UsageStore(dir).Snapshot(),now).DisplayName=="Lin Chen","display name retained across starts");
            store.SetWeb(keys,values,null,"Zhang Rui");
            Check(new Snapshot(store.Snapshot(),now).DisplayName=="Zhang Rui","account changed");
            store.SetWeb(keys,new D(),"login");
            Check(!store.Snapshot().ContainsKey("displayName"),"signed out");
            store.SetWeb(keys,values,null,"bad@example.invalid");
            Check(!File.ReadAllText(path).Contains("@")&&!store.Snapshot().ContainsKey("displayName"),"email excluded");
            Check(!new Snapshot(store.Dashboard(Sources.Google,true),now).Web("gemini5").Valid,"unknown owner not shown offline");
            store.SetWeb(keys,values,null,"Lin Chen",alice);
            store.SetWeb(new[]{"flow"},new D{["flow"]=Percent(8,now)},null,null,alice);
            store.SetWeb(new[]{"flowMusic"},new D{["flowMusic"]=Percent(10,now)},null,null,alice);
            store.SetWeb(new[]{"colab"},new D{["colab"]=Percent(15,now)},null,null,alice);
            store.SetWeb(new[]{"studio"},new D{["studio"]=Percent(16,now)},null,null,alice);
            store.FinishRun(now);
            var offline=new Snapshot(store.Dashboard(Sources.All,true),now);
            Check(offline.Web("gemini5").Old&&offline.Web("gemini5").Text=="68%"&&offline.Last==now&&
                offline.Web("flow").Old&&offline.Web("flowMusic").Old&&offline.Web("colab").Old&&
                !offline.Web("studio").Valid&&!offline.Raw.ContainsKey("grants")&&offline.DisplayName=="",
                "only same-owner common readings may be shown as history");
            Check(!new Snapshot(store.Dashboard(Sources.None,true),now).Web("gemini5").Valid,"cold start cannot reveal history");
            var later=new Snapshot(store.Dashboard(Sources.Google),now+600000,false,300000);
            Check(later.Web("gemini5").Old&&later.Web("flow").Old&&later.Web("flowMusic").Old&&later.Web("colab").Old&&
                later.Web("studio").Old&&later.Due==now+300000,"scheduled Studio information follows the selected timer");
            store.SetWeb(new[]{"credits"},new D{["credits"]=Percent(7,now)},null,null,new string('b',64));
            Check(!new Snapshot(store.Dashboard(Sources.Google,true),now).Web("gemini5").Valid,"offline history owner mismatch");
            File.WriteAllText(path,"{broken");
            store=new UsageStore(dir);
            Check(J.Obj(store.Snapshot(),"web").Count==0 && J.Str(store.Snapshot(),"browser")=="chrome",
                "broken tray cache does not resurrect legacy readings");
            store.FinishRun(now);
            Check(J.Num(new UsageStore(dir).Snapshot(),"lastRun")==now &&
                File.ReadAllText(old)==original,"recovery after corruption");
            var asyncStore=new UsageStore(dir,true);
            string salt=asyncStore.Salt;
            for(int i=0;i<60;i++)asyncStore.SelectChat(i%2==1);
            asyncStore.FlushAsync().GetAwaiter().GetResult();
            Check(J.Bool(new UsageStore(dir).Snapshot(),"showChat"),"coalesced preferences");
            asyncStore.SelectChat(false);
            asyncStore.FlushAsync().GetAwaiter().GetResult();
            Check(!J.Bool(new UsageStore(dir).Snapshot(),"showChat",true),"remember explicit Google selection after restart");
            asyncStore.SetWeb(keys,values,null,"Example");asyncStore.Clear();
            asyncStore.FlushAsync().GetAwaiter().GetResult();
            Check(!asyncStore.SaveFailed&&new UsageStore(dir).Salt!=salt&&J.Obj(new UsageStore(dir).Snapshot(),"web").Count==0,"clear wins over pending writes");
            Console.WriteLine("OK  tray cache isolation, privacy, validation, restart, recovery, async preferences and reset");
        }
    }
}
