using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using D=System.Collections.Generic.Dictionary<string,object>;

namespace FluxLine {
    // Only in-memory protocol frames and synthetic measurements. Never start the CLI.
    internal static class CodexClientTests {
        const long At=1700000000000L;
        const string TestId="c3108ac2-6517-455e-ba19-0a4ed4cd5d40";
        const string Private="private@example.invalid";
        static void Check(bool ok,string test){
            if(!ok)throw new Exception("Codex regression: "+test);
        }
        static void Reject(string code,Action action){
            try{action();}
            catch(CodexException e){
                Check(e.Code==code&&!e.ToString().Contains(Private),"sanitized "+code);
                return;
            }
            throw new Exception("Expected Codex error "+code);
        }
        static string Result(int id,D data)=>J.Json(new D{["id"]=id,["result"]=data});
        static string Error(int id,string message)=>J.Json(new D{
            ["id"]=id,["error"]=new D{["code"]=-32000,["message"]=message+" "+Private}});
        static D Exchange(params string[] replies){
            var data=Result(1,new D())+"\r\n"+string.Join("\r\n",replies)+"\r\n";
            using(var input=new MemoryStream())
            using(var output=new StringReader(data)){
                D first=null;
                var result=CodexClient.Exchange(input,output,limits=>{if(first==null)first=limits;});
                Check(first!=null&&!first.ContainsKey("activity"),"independent primary result");
                var calls=Encoding.UTF8.GetString(input.ToArray())
                    .Split(new[]{'\n'},StringSplitOptions.RemoveEmptyEntries).Select(J.Parse).ToArray();
                var expected=new[]{"initialize","initialized","account/rateLimits/read","account/usage/read",
                    "thread/start","mcpServer/tool/call"};
                Check(calls.Length>=4&&calls.Select(c=>J.Str(c,"method")).SequenceEqual(expected.Take(calls.Length)),"read-only protocol");
                if(calls.Length>=5){
                    var start=J.Obj(calls[4],"params");
                    Check(J.Bool(start,"ephemeral")&&J.Str(start,"sandbox")=="read-only"&&start.Count==2,"temporary context");
                }
                if(calls.Length>=6){
                    var p=J.Obj(calls[5],"params");
                    Check(J.Str(p,"server")=="codex_apps"&&J.Str(p,"tool")=="automations.peek"&&
                        J.Obj(p,"arguments").Count==0&&J.Str(p,"threadId")==TestId,"only read the task list");
                }
                Check(J.Int(calls[0],"id")==1&&!calls[1].ContainsKey("id")&&
                    J.Int(calls[2],"id")==2&&J.Int(calls[3],"id")==3,"request correlation");
                return result;
            }
        }
        static D Window(object used,int minutes,long reset)=>new D{
            ["usedPercent"]=used,["windowDurationMins"]=minutes,["resetsAt"]=reset,
            ["opaqueId"]=Private};

        internal static void Run(){
            var main=new D{
                ["planType"]="pro_200",["primary"]=Window(25,300,1700000300L),
                ["secondary"]=Window(51.5,10080,1700100000L),
                ["credits"]=new D{["balance"]="12.5",["unlimited"]=false,["email"]=Private}};
            var buckets=new D{
                ["codex"]=main,
                ["code_review"]=new D{["primary"]=Window(0,1440,1700000900L)},
                ["duplicate"]=new D{["limitId"]="codex",["primary"]=Window(25,300,1700000300L)},
                [Private]=new D{["primary"]=Window(95,60,1700000600L)}
            };
            var limits=Result(2,new D{
                ["rateLimits"]=main,["rateLimitsByLimitId"]=buckets,["account"]=Private,
                ["rateLimitResetCredits"]=new D{["availableCount"]=2,["creditId"]=Private}});
            var activity=Result(3,new D{
                ["threadUsage"]=new D{["title"]=Private},["account"]=Private,
                ["summary"]=new D{["lifetimeTokens"]=4321,["peakDailyTokens"]=null,["currentStreakDays"]=-1},
                ["dailyUsageBuckets"]=new object[]{
                    new D{["startDate"]="2023-01-02",["tokens"]=23},
                    new D{["startDate"]="2023-02-31",["tokens"]=26},
                    new D{["startDate"]="2023-01-01",["tokens"]=0},
                    new D{["startDate"]="2023-01-05",["tokens"]=1.5}}});
            var context=Result(4,new D{["thread"]=new D{["id"]=TestId,["ephemeral"]=true}});
            var account=new D{["type"]="chatgpt",["email"]=Private,["planType"]="plus"};
            string salt=Guid.NewGuid().ToString("N"),owner=null;
            var accountReply=Result(6,new D{["account"]=account});
            var init=Result(1,new D())+"\n";
            using(var input=new MemoryStream()){
                int count=0;
                var replies=init+accountReply+"\n"+limits+"\n"+activity+"\n";
                var raw=CodexClient.Exchange(input,new StringReader(replies),d=>{
                    var first=ChatUsage.Parse(d,At);
                    Check(++count==1?!first.ContainsKey("lifetimeTokens"):first.ContainsKey("lifetimeTokens"),"progressive validated publication");
                    Check(owner==J.Str(first,"owner")&&owner.Length==64&&!J.Json(first).Contains(Private),"salted owner");
                },salt,id=>owner=id);
                Check(count==2&&J.Str(raw,"owner")==Identity.Codex(account,salt)&&Encoding.UTF8.GetString(input.ToArray()).Contains("\"refreshToken\":false"),"account read");
            }
            Check(Identity.Codex(new D(account){["planType"]="business"},salt)==""&&Identity.Codex(new D(),salt)=="","unknown workspace");
            Reject("login",()=>CodexClient.Exchange(new MemoryStream(),new StringReader(init+Result(6,new D())+"\n"),null,salt));
            Reject("login",()=>CodexClient.Exchange(new MemoryStream(),new StringReader(init+accountReply+"\n"+limits+"\n{\"method\":\"account/updated\"}\n"),null,salt));
            var tasks=Result(5,new D{["isError"]=false,["structuredContent"]=new D{
                ["automations"]=new[]{new D{["id"]=Private,["prompt"]=Private,["is_enabled"]=true,["schedule_status"]="active"}}
            }});
            Check(Exchange(limits,Error(3,"unavailable"),context,tasks).ContainsKey("tasks"),"task counts independent of activity");
            var data=Exchange(limits,activity,context,tasks);
            var cleanTasks=ChatUsage.Restore(J.Parse(J.Json(ChatUsage.Parse(data,At))));
            Check(!J.Json(cleanTasks).Contains(Private)&&!J.Json(cleanTasks).Contains(TestId)&&
                J.Int(J.Obj(cleanTasks,"tasks"),"active")==1&&J.Int(J.Obj(cleanTasks,"tasks"),"paused",-1)==0,"task cache projection");
            foreach(var part in new[]{Exchange(limits,activity,context,Error(5,"unavailable")),
                Exchange(limits,activity,Error(4,"not supported")),Exchange(limits,activity,Result(4,new D{["thread"]=new D{["id"]=TestId,["ephemeral"]=false}}),tasks)}){
                Check(!part.ContainsKey("tasks")&&part.ContainsKey("activity"),"missing task tool preserves account statistics");
            }
            foreach(bool reversed in new[]{true,false}){
                var response=Exchange(@"{""id"":2,""method"":""account/updated""}",Result(90,new D()),
                    reversed?activity:limits,reversed?limits:activity);
                Check(!J.Json(J.Obj(response,"activity")).Contains(Private),"discard thread data");
                var clean=ChatUsage.Parse(response,At);
                Check(!J.Json(clean).Contains(Private),"discard account and opaque IDs");
                var saved=ChatUsage.Restore(J.Parse(J.Json(clean)));
                var rows=ChatUsage.Windows(saved);
                Check(rows.Length==3&&J.Num(rows[0],"used")==25&&J.Num(rows[1],"used")==51.5&&
                    J.Str(rows[2],"id")=="code_review"&&J.Num(rows[2],"used",-1)==0,"multiple windows");
                Check(J.Num(rows[0],"resetAt")==At+300000&&!ChatUsage.Expired(rows[0],At)&&
                    ChatUsage.Expired(rows[0],At+300000),"Unix seconds to milliseconds exactly once");
                Check(ChatUsage.Next(saved,At)==At+305000&&ChatUsage.Badge(saved)=="Pro 200","reset and plan");
                Check(J.Num(saved,"balance")==12.5&&J.Int(saved,"resets")==2,"credits vs resets");
                Check(J.Int(saved,"lifetimeTokens")==4321&&!saved.ContainsKey("peakDailyTokens")&&
                    !saved.ContainsKey("currentStreakDays"),"nullable statistics");
                var days=J.Arr(saved,"days").OfType<D>().ToArray();
                Check(days.Length==2&&J.Str(days[0],"date")=="2023-01-01"&&J.Int(days[0],"tokens",-1)==0,
                    "daily ordering and validation");
            }
            foreach(var response in new[]{Exchange(limits),Exchange(limits,Error(3,"unsupported")),
                Exchange(Error(3,"unsupported"),limits),Exchange(limits,"[invalid")}){
                Check(!response.ContainsKey("activity")&&ChatUsage.Windows(ChatUsage.Parse(response,At)).Length==3,
                    "optional endpoint unavailable");
            }
            Reject("login",()=>Exchange(Error(2,"unauthorized")));
            Reject("login",()=>Exchange(Error(3,"unauthorized"),limits));
            Reject("login",()=>Exchange(limits,Error(3,"unauthorized")));
            Check(Exchange(Error(3,"network error"),limits).ContainsKey("rateLimits"),"optional usage failure before main response");
            Reject("network",()=>Exchange(Error(2,"network error")));
            Reject("timeout",()=>Exchange(Error(2,"timed out")));
            Reject("invalid",()=>Exchange(new string('x',256*1024+1)));
            Reject("invalid",()=>Exchange(@"{""id"":2,""result"":null}"));
            Reject("unavailable",()=>Exchange(activity));
            Reject("unavailable",()=>ChatUsage.Parse(new D(),At));
            foreach(object bad in new object[]{null,-1,101,"NaN","Infinity","unknown",false}){
                var broken=new D{["rateLimits"]=new D{["primary"]=Window(bad,60,0)}};
                Reject("invalid",()=>ChatUsage.Parse(broken,At));
            }
            var partial=ChatUsage.Parse(new D{
                ["rateLimits"]=new D{["secondary"]=Window(30,10080,1700100000L),["credits"]=new D{["balance"]=12}},
                ["rateLimitsByLimitId"]=new D{["codex"]=new D{["primary"]=Window(15,300,1700000300L),["credits"]=new D{["unlimited"]=false}}}
            },At);
            Check(ChatUsage.Windows(partial).Length==2&&J.Num(partial,"balance")==12,"partial windows and credits");
            var legacy=ChatUsage.Parse(new D{["rateLimits"]=new D{
                ["secondary"]=Window(100,10080,0),["credits"]=new D{["unlimited"]=true,["balance"]="999"}}},At);
            Check(ChatUsage.Windows(legacy).Length==1&&J.Bool(legacy,"unlimited")&&!legacy.ContainsKey("balance")&&
                ChatUsage.Next(legacy,At)==At+Snapshot.Interval,"single window, unlimited balance");
            var cache=new D{["at"]=At,["status"]="ok",["plan"]=Private,["balance"]=-1,["email"]=Private,
                ["windows"]=new object[]{new D{["id"]=Private,["used"]=5},new D{["id"]="codex",["used"]=200}},
                ["days"]=Enumerable.Range(0,40).Select(i=>new D{["tokens"]=i,
                    ["date"]=new DateTime(2023,1,1).AddDays(i).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture)}).ToArray()};
            var restored=ChatUsage.Restore(cache);
            Check(!J.Json(restored).Contains(Private)&&ChatUsage.Windows(restored).Length==0&&
                !restored.ContainsKey("balance")&&J.Arr(restored,"days").Length==30,"cache filtering");
            cache["status"]="login";cache["balance"]=25;
            Check(!ChatUsage.Restore(cache).ContainsKey("balance"),"signed-out account cache");
            cache["status"]="ok";cache["at"]=Snapshot.Clock+3600000;
            Check(!ChatUsage.Restore(cache).ContainsKey("at"),"future timestamp");
            Console.WriteLine("OK  Codex stdio, out-of-order replies, missing activity, usage windows, credits and private fields");
        }
    }
}
