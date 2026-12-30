using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using D=System.Collections.Generic.Dictionary<string,object>;

namespace FluxLine {
    // Only day-precision dates and integer US cents cross the cache boundary.
    internal sealed class GrantUsage {
        static readonly string[] States={"ok","invalid","network","timeout","login","noBilling","noBrowser","closed","unavailable","changed"};
        internal readonly string Status,Expiry;
        internal readonly long At,Left,Total;
        internal readonly D[] Rows;
        internal readonly bool Expired;
        internal bool HasValue=>At>0&&!Expired;
        internal GrantUsage(D d,long now){
            Status=J.Str(d,"status"); At=(long)J.Num(d,"at");
            Rows=J.Arr(d,"rows").OfType<D>().OrderBy(r=>J.Str(r,"expires","")==""?"9999-12-31":J.Str(r,"expires"),StringComparer.Ordinal).ToArray();
            Left=Rows.Sum(r=>(long)J.Num(r,"cents"));
            Total=Rows.Sum(r=>(long)J.Num(r,"total"));
            Expiry=Rows.Where(r=>J.Num(r,"cents")>0).Select(r=>J.Str(r,"expires")).FirstOrDefault(s=>s.Length>0)??"";
            // A calendar date is all the billing table supplies. Avoid guessing an expiry time.
            Expired=Expiry.Length>0&&string.CompareOrdinal(Expiry,Snapshot.Local(now,"yyyy-MM-dd"))<0;
        }
        internal static string Money(long cents)=>"$"+(cents/100m).ToString("#,0.00",CultureInfo.InvariantCulture);
        static long Integer(D d,string key){
            if(d==null||!d.TryGetValue(key,out var v)||(!(v is int)&&!(v is long)))return -1;
            return Convert.ToInt64(v,CultureInfo.InvariantCulture);
        }
        static bool Day(string value)=>DateTime.TryParseExact(value,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var date)&&date.Year>=2000;
        internal static D Restore(D d){
            string state=J.Str(d,"status");
            if(!States.Contains(state))return new D();
            var fail=new D{["status"]=state=="ok"?"invalid":state};
            long at=Integer(d,"at");
            if(at<=0||at>Snapshot.Clock+60000||state!="ok"||
                !d.TryGetValue("rows",out var list)||!(list is IList items)||items.Count>200)return fail;
            var rows=new List<D>();
            foreach(var obj in items){
                var r=obj as D;
                string issued=J.Str(r,"issued"),expires=J.Str(r,"expires",null);
                long cents=Integer(r,"cents"),total=Integer(r,"total");
                if(!Day(issued)||expires==null||(expires!=""&&(!Day(expires)||string.CompareOrdinal(issued,expires)>0))||
                    cents<0||total<=0||cents>total||total>1000000000000L)return fail;
                rows.Add(new D{["issued"]=issued,["expires"]=expires,["cents"]=cents,["total"]=total});
            }
            return new D{["status"]=state,["at"]=at,["rows"]=rows.ToArray()};
        }
        internal static async Task<D> Query(Func<string,CancellationToken,Task<string>> exchange,CancellationToken token){
            string id=Guid.NewGuid().ToString("N");
            var request=new D{["v"]=1,["id"]=id,["page"]="grants"};
            var answer=J.Parse(await exchange(J.Json(request),token).ConfigureAwait(false));
            token.ThrowIfCancellationRequested();
            if(J.Str(answer,"id")!=id||J.Str(answer,"page")!="grants"||J.Int(answer,"v")!=1)
                throw new InvalidDataException("赠金查询响应不匹配");
            string state=J.Str(answer,"state");
            if(state=="redirected")state="login";
            var result=new D{["status"]=States.Contains(state)?state:"unavailable"};
            if(state=="ok"&&answer.TryGetValue("rows",out var rows)){
                result["at"]=Snapshot.Clock;result["rows"]=rows;
            }
            return Restore(result);
        }
    }
}
