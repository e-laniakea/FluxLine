using System;
using System.Linq;
using D=System.Collections.Generic.Dictionary<string,object>;

namespace FluxLine {
    internal static class TaskCountsTests {
        static D Row(string status,object enabled)=>new D{
            ["schedule_status"]=status,["is_enabled"]=enabled,
            ["id"]="private-id",["prompt"]="private-text"
        };
        static D Wrap(D data)=>new D{["isError"]=false,["structuredContent"]=data};
        static D List(params object[] rows)=>new D{["automations"]=rows};
        static void Check(D result,int active,int paused){
            var output=TaskCounts.Project(J.Parse(J.Json(result)));
            if(output==null||output.Count!=2||!object.Equals(output["active"],active)||
                !object.Equals(output["paused"],paused)||J.Json(output).Contains("private"))
                throw new Exception("Wrong task counts or private fields in projection");
        }
        static void Reject(D result){
            if(TaskCounts.Project(result)!=null)throw new Exception("Incomplete task list accepted");
        }
        internal static void Run(){
            var enabled=Row("active",true);
            enabled["uses_active_dot_slot"]=false;
            var disabled=Row("paused",false);
            disabled["uses_active_dot_slot"]=true;
            var items=List(enabled,disabled,Row("active",true),Row("finished",false));
            items["cursor"]=null;
            Check(Wrap(items),2,1);
            items["cursor"]="";
            Check(Wrap(Wrap(items)),2,1);
            Check(Wrap(List()),0,0);
            var paused=Enumerable.Range(0,10).Select(i=>(object)Row("paused",false));
            Check(Wrap(List(paused.Concat(new object[]{Row("finished",false)}).ToArray())),0,10);
            Reject(null);
            Reject(new D());
            Reject(Wrap(new D()));
            Reject(Wrap(new D{["automations"]="[]"}));
            Reject(Wrap(new D{["automations"]=null}));
            Reject(Wrap(List(enabled,null)));
            Reject(Wrap(List(disabled,new D{["schedule_status"]="active"})));
            Reject(Wrap(List(Row("active","true"))));
            Reject(Wrap(List(Row("active",false))));
            Reject(Wrap(List(Row("paused",true))));
            Reject(Wrap(List(Row("unknown",false))));
            var failure=Wrap(items);
            failure["isError"]=true;
            Reject(failure);
            Reject(Wrap(failure));
            foreach(string name in new[]{"cursor","next_cursor","nextCursor","has_more","hasMore"}){
                var incomplete=List(enabled);
                incomplete[name]=name.StartsWith("has")?(object)true:"more";
                Reject(Wrap(incomplete));
                Reject(Wrap(Wrap(incomplete)));
                var outer=Wrap(items);
                outer[name]=incomplete[name];
                Reject(outer);
                Reject(Wrap(outer));
            }
            Console.WriteLine("OK  task counts, nested MCP payloads, privacy, status and pagination checks");
        }
    }
}
