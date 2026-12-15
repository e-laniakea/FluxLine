using System;
using System.Linq;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using D=System.Collections.Generic.Dictionary<string,object>;

namespace Laniakea
{
    // Commands contain a fixed quota page ID and a fresh request ID, never a URL or a script.
    internal sealed class BrowserMeter
    {
        internal sealed class Page {
            public readonly string Id,Title,Url;
            public readonly string[] Keys;
            public Page(string id,string title,string url,params string[] keys) {
                Id=id;Title=title;Url=url;Keys=keys;
            }
        }
        internal static readonly Page[] Pages={
            new Page("gemini","Gemini","https://gemini.google.com/usage","gemini5","geminiWeek","images","videos"),
            new Page("notebook","Gemini Notebook","https://notebook.google.com/","notebook5","notebookWeek"),
            new Page("credits","Google AI 点数","https://one.google.com/ai/activity","credits"),
            new Page("storage","Google One 存储","https://one.google.com/storage","storage"),
            new Page("flow","Flow","https://flow.google.com/","flow"),
            new Page("music","Flow Music","https://www.flowmusic.app/settings","flowMusic"),
            new Page("colab","Colab","https://colab.research.google.com/notebooks/pro.ipynb","colab"),
            new Page("usage","项目请求数","https://aistudio.google.com/usage?timeRange=last-28-days"),
            new Page("limits","模型限额","https://aistudio.google.com/rate-limit?timeRange=last-28-days"),
            new Page("billing","API 赠金","https://aistudio.google.com/billing","cloudGrant"),
            new Page("studio","AI Studio","https://aistudio.google.com/prompts/new_chat","studio"),
            new Page("build","AI Studio Build","https://aistudio.google.com/apps","studioBuild")
        };
        static bool ExtraBalance(Page page)=>page.Id=="flow"||page.Id=="music"||page.Id=="colab";
        internal static readonly Page[] Common=Pages.Where(p=>p.Id=="gemini"||p.Id=="notebook"||
            p.Id=="credits"||p.Id=="storage"||ExtraBalance(p)).ToArray();
        static readonly HashSet<string> CommonKeys=new HashSet<string>(Common.SelectMany(p=>p.Keys));
        internal static bool HomeReading(string key)=>CommonKeys.Contains(key);
        internal static Page[] Select(string group){
            switch(group){
                case "common":return Pages;
                case "project":return Pages.Where(p=>p.Id=="usage"||p.Id=="limits").ToArray();
                case "more":return Pages.Where(p=>p.Id=="billing"||p.Id=="studio"||p.Id=="build").ToArray();
                case "flow":case "music":case "colab":return Pages.Where(p=>p.Id==group).ToArray();
                default:throw new ArgumentException("未知的查询组");
            }
        }
        internal sealed class Report {
            readonly D items=new D();
            internal string Stop {get;private set;}="";
            internal bool Primary=>items.ContainsKey("gemini");
            internal int Attempted=>items.Count(p=>(string)p.Value!="skipped");
            internal int Parsed=>items.Count(p=>(string)p.Value=="ok");
            internal bool HomeReady=>Common.All(p=>J.Str(items,p.Id)=="ok");
            internal bool Complete=>items.Count>0&&Parsed==items.Count&&Stop=="";
            // One service may have no entitlement. Keep the real success count
            // and advance the common schedule only after completing the round.
            internal bool Refreshed=>Stop==""&&Parsed>0&&Attempted==items.Count&&
                (items.Count==Common.Length||items.Count==Pages.Length)&&Common.All(p=>items.ContainsKey(p.Id));
            // A detail tab can stop its own request. Only a verified account
            // conflict may also stop the unrelated scheduled batch.
            internal bool Pause=>Stop=="mismatch"||Primary&&Stop!=""&&Stop!="noBrowser"&&!Identity.Temporary(Stop);
            internal string Summary {
                get {
                    string reason=Stop!=""?Stop:items.Values.Cast<string>().FirstOrDefault(s=>s!="ok");
                    return "已查 "+Attempted+"/"+items.Count+" · 更新 "+Parsed+" 项"+(reason==null?"":" · "+Snapshot.State(reason));
                }
            }
            internal string Details=>string.Join("\n",Pages.Where(p=>items.ContainsKey(p.Id)).Select(p=>p.Title+" · "+
                (J.Str(items,p.Id)=="ok"?"已更新":Snapshot.State(J.Str(items,p.Id)))));
            internal Report(Page[] pages){foreach(var p in pages)items.Add(p.Id,"skipped");}
            internal void Record(Page p,string code,bool stop=false){items[p.Id]=code;if(stop)Stop=code;}
            internal void Stopped(string code){Stop=code;}
            internal D Save()=>new D{["at"]=Snapshot.Clock,["items"]=new D(items),["stop"]=Stop};
            internal static D Restore(D input){
                long at=(long)J.Num(input,"at");
                if(at<=0||at>Snapshot.Clock+60000)return null;
                var items=new D();
                foreach(var page in Pages){
                    string code=J.Str(J.Obj(input,"items"),page.Id);
                    if(States.Contains(code)||code=="skipped"||code=="ok")items[page.Id]=code;
                }
                string stop=J.Str(input,"stop");
                return items.Count==0?null:new D{["at"]=at,["items"]=items,["stop"]=States.Contains(stop)?stop:""};
            }
        }
        readonly UsageStore store;
        readonly Action<string> progress;
        readonly Func<string,CancellationToken,Task<string>> exchange;
        static readonly string[] States={"login","network","timeout","unsupported","closed","noBrowser","changed","noBilling","unavailable","mismatch","redirected","invalid","canceled"};
        public BrowserMeter(UsageStore store,Action<string> progress,Func<string,CancellationToken,Task<string>> exchange) {
            this.store=store;this.progress=progress;this.exchange=exchange;
        }
        internal async Task<Report> Run(CancellationToken token,Page[] scope=null,bool allowNoWindowHistory=false) {
            scope=scope??Common;
            if(scope.Length==0||scope.Any(p=>!Pages.Contains(p)))throw new ArgumentException("无效查询页");
            var report=new Report(scope);
            var queue=new List<Page>(scope);
            token.ThrowIfCancellationRequested();
            bool primary=report.Primary;
            var previous=store.BeginWeb(scope,primary);
            string owner=primary?"":J.Str(previous,"webOwner"),name="";
            Page current=null;
            try{
                for(int i=0;i<queue.Count;i++){
                    token.ThrowIfCancellationRequested();
                    var page=current=queue[i];
                    bool retry=i>=scope.Length;
                    progress(retry?"正在补查 "+page.Title:"查询 "+page.Title+"  ·  "+(i+1)+" / "+scope.Length);
                    string id=Guid.NewGuid().ToString("N");
                    var request=J.Json(new D{["v"]=1,["id"]=id,["page"]=page.Id,["salt"]=store.Salt});
                    string answer=await exchange(request,token).ConfigureAwait(false);
                    token.ThrowIfCancellationRequested();
                    var response=J.Parse(answer);
                    if(J.Int(response,"v")!=1||J.Str(response,"page")!=page.Id||J.Str(response,"id")!=id){
                        report.Record(page,"invalid",true);
                        throw new InvalidDataException("扩展响应不匹配");
                    }
                    string reason=J.Str(response,"state","unavailable");
                    if(!States.Contains(reason)&&reason!="ok")reason="invalid";
                    // Login and redirect screens may belong to a separate app
                    // session. They cannot establish or replace a Google owner.
                    bool needsLogin=reason=="login"||reason=="redirected";
                    // Studio and optional products may not be provisioned. A login
                    // challenge there must not pause the core Google services.
                    bool missingBalance=primary&&(ExtraBalance(page)||!Common.Contains(page))&&needsLogin;
                    string key=needsLogin?"":Identity.Key(J.Str(response,"owner"));
                    if(key!=""&&owner!=""&&owner!=key)reason="mismatch";
                    if(key!=""&&owner=="")owner=key;
                    var lines=J.Arr(response,"lines").OfType<string>().Where(s=>s.Length<=180&&!s.Contains("@")&&
                        !s.Contains("://")).Take(1500).ToArray();
                    var results=reason=="ok"||reason=="unavailable"?WebReadings.Parse(page.Id,lines):new D();
                    if(reason=="ok")reason="unavailable";
                    // Both the usage menu and billing summary may appear late.
                    // Retry only the missing page once, at the end of the batch.
                    bool empty=primary&&(page.Id=="notebook"||page.Id=="billing")&&reason=="unavailable"&&results.Count==0;
                    if(!retry&&(Identity.Temporary(reason)||empty))queue.Add(page);
                    bool stop=reason=="closed"||reason=="changed"||reason=="noBrowser"||
                        reason=="mismatch"||reason=="canceled"||reason=="invalid"||
                        (!missingBalance&&needsLogin);
                    if(!primary&&reason=="mismatch")store.Forget(Sources.Google);
                    if(page.Keys.Length==0)store.SetProject(page.Id,results,reason);
                    else if(primary||!ExtraBalance(page)||results.Count>0){
                        if(results.Count>0&&primary&&(page.Id=="gemini"||(key!=""&&name==""&&
                            (page.Id=="credits"||page.Id=="storage"))))name=AccountLabel.Clean(J.Str(response,"accountName"));
                        store.SetWeb(page.Keys,results,reason,primary?name:null,stop?"":key,previous);
                    }
                    report.Record(page,results.Count>0?"ok":reason,stop);
                    current=null;
                    if(stop)break;
                }
            }catch(OperationCanceledException){
                string reason=token.IsCancellationRequested?"canceled":"timeout";
                if(current!=null)report.Record(current,reason,true);else report.Stopped(reason);
            }catch(InvalidDataException){throw;}
            catch(IOException){if(current!=null)report.Record(current,"network",true);else report.Stopped("network");}
            catch(Exception){if(current!=null)report.Record(current,"invalid",true);else report.Stopped("invalid");throw;}
            finally{
                store.EndWeb(report,primary&&allowNoWindowHistory?previous:null);
            }
            return report;
        }
    }
}
