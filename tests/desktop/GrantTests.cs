using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using D=System.Collections.Generic.Dictionary<string,object>;
namespace FluxLine {
    internal static class GrantTests {
        internal static void Run(string root){
            string dir=Directory.CreateDirectory(Path.Combine(root,"test-grants")).FullName;
            var store=new UsageStore(dir);
            long now=Snapshot.Clock;
            string day=Snapshot.Local(now,"yyyy-MM-dd"),later=Snapshot.Local(now+86400000,"yyyy-MM-dd");
            D Row(long left,long total)=>new D{["issued"]=day,["expires"]=later,["cents"]=left,["total"]=total,["private"]="private-text"};
            D Receive(bool valid){
                return GrantUsage.Query((req,token)=>{
                    var d=J.Parse(req);
                    if(d.Count!=3||J.Str(d,"page")!="grants")throw new Exception("Unexpected billing command");
                    if(!valid)d["id"]="different";
                    d["rows"]=new[]{Row(135,209),Row(450,542)};
                    d["state"]="ok";
                    return Task.FromResult(J.Json(d));
                },CancellationToken.None).GetAwaiter().GetResult();
            }
            var sample=Receive(true);
            try{Receive(false);throw new Exception("Unmatched reading");}catch(InvalidDataException){}
            store.SetGrants(sample);
            var read=J.Obj(new UsageStore(dir).Snapshot(),"grants");
            var g=new GrantUsage(read,now);
            if(g.Left!=585||g.Total!=751||GrantUsage.Money(g.Total-g.Left)!="$1.66"||
                J.Json(read).Contains("private")||!g.HasValue||g.Expiry!=later)throw new Exception("Grant totals or privacy");
            if(new GrantUsage(read,now+3*86400000L).HasValue)throw new Exception("Expired grant");
            store.SetGrants(new D{["status"]="timeout"});
            var saved=J.Obj(store.Snapshot(),"grants");
            if(J.Num(saved,"at")!=0||J.Str(saved,"status")!="timeout"||J.Arr(saved,"rows").Length!=0)throw new Exception("Unverified organization fallback");
            foreach(string code in new[]{"closed","noBilling","network","invalid","login"}){
                store.SetGrants(sample);store.SetGrants(new D(sample){["status"]=code});
                if(new GrantUsage(J.Obj(new UsageStore(dir).Snapshot(),"grants"),now).HasValue)throw new Exception("Grant leak: "+code);
            }
            store.SetGrants(new D{["status"]="login"});
            if(J.Obj(store.Snapshot(),"grants").ContainsKey("rows"))throw new Exception("Signed out");
            foreach(var bad in new object[]{null,"",new[]{Row(-1,10)},new[]{Row(11,10)},new[]{Row(0,0)},
                new[]{new D(Row(0,1)){["expires"]="2026-02-30"}},new[]{new D(Row(1,2)){["cents"]="1"}}}){
                var malformed=new D(sample){["rows"]=bad};
                if(J.Str(GrantUsage.Restore(malformed),"status")!="invalid")throw new Exception("Invalid or missing grant");
            }
            store.SetGrants(new D(sample){["rows"]=new D[0]});
            var empty=new GrantUsage(J.Obj(store.Snapshot(),"grants"),now);
            if(!empty.HasValue||empty.Total!=0||empty.Left!=0)throw new Exception("Valid empty table");
            Console.WriteLine("OK  billing correlation, cents, aggregation, dates, privacy, stale cache, sign-out and zero");
        }
    }
}
