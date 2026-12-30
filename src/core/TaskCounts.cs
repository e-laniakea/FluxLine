using System.Collections;
using D=System.Collections.Generic.Dictionary<string,object>;

namespace FluxLine {
    internal static class TaskCounts {
        // Check both the MCP envelope and the payload. A partial list does not
        // establish the total, even when the first page contains no active tasks.
        static bool Complete(D part){
            if(part==null)return false;
            foreach(string flag in new[]{"isError","has_more","hasMore"})
                if(part.TryGetValue(flag,out var value)&&!object.Equals(value,false))return false;
            foreach(string key in new[]{"cursor","next_cursor","nextCursor"})
                if(part.TryGetValue(key,out var cursor)&&cursor!=null&&!object.Equals(cursor,""))return false;
            return true;
        }

        // Project only aggregate counters. Task IDs, prompts, and Dot slots are
        // deliberately not used or copied into the returned object.
        internal static D Project(D result){
            if(!Complete(result))return null;
            var payload=J.Obj(result,"structuredContent");
            if(!Complete(payload))return null;
            if(!payload.ContainsKey("automations")){
                payload=J.Obj(payload,"structuredContent");
                if(!Complete(payload))return null;
            }
            if(!payload.TryGetValue("automations",out var raw)||!(raw is IList rows))return null;
            int active=0,paused=0;
            foreach(var item in rows){
                if(!(item is D row)||!row.TryGetValue("is_enabled",out var flag)||!(flag is bool enabled))return null;
                switch(J.Str(row,"schedule_status")){
                    case "active":
                        if(!enabled)return null;
                        active++;
                        break;
                    case "paused":
                        if(enabled)return null;
                        paused++;
                        break;
                    case "finished":break;
                    default:return null;
                }
            }
            return new D{["active"]=active,["paused"]=paused};
        }
    }
}
