using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using D=System.Collections.Generic.Dictionary<string,object>;

namespace Laniakea {
    internal sealed class CodexException:Exception {
        internal readonly string Code;
        internal CodexException(string code):base(code){Code=code;}
    }

    // Private stdio session with the signed Codex installation. The CLI owns
    // authentication. No account files, browser data or tokens are consulted.
    internal static class CodexClient {
        const string Publisher="OpenAI OpCo, LLC";
        const int MaxLine=256*1024;
        static readonly SemaphoreSlim Gate=new SemaphoreSlim(1,1);

        internal static async Task<D> ReadAsync(CancellationToken ct,Action<D> ready=null,string salt=null,Action<string> identified=null){
            ct.ThrowIfCancellationRequested();
            if(!Gate.Wait(0))throw new CodexException("unavailable");
            try{return await Task.Run(()=>Query(ct,ready,salt,identified),ct).ConfigureAwait(false);}
            catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
            catch(CodexException){throw;}
            catch{throw new CodexException("unavailable");}
            finally{Gate.Release();}
        }

        static FileInfo[] Candidates(){
            var local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if(string.IsNullOrEmpty(local)||!Path.IsPathRooted(local))throw new CodexException("missing");
            var root=new DirectoryInfo(Path.Combine(local,"OpenAI","Codex","bin"));
            if(!root.Exists)throw new CodexException("missing");
            // Desktop installs use a new version subdirectory on updates.
            // Never use cmd.exe, npm wrappers, PATH or the current directory.
            return root.EnumerateDirectories()
                .Where(d=>(d.Attributes&FileAttributes.ReparsePoint)==0)
                .Concat(new[]{root}).Select(d=>new FileInfo(Path.Combine(d.FullName,"codex.exe")))
                .Where(f=>f.Exists&&(f.Attributes&FileAttributes.ReparsePoint)==0)
                .OrderByDescending(f=>f.LastWriteTimeUtc).Take(8).ToArray();
        }
        internal static bool Installed(){
            try{return Candidates().Length>0;}catch{return false;}
        }
        static D Query(CancellationToken ct,Action<D> ready,string salt,Action<string> identified){
            var choices=Candidates();
            foreach(var candidate in choices){
                ct.ThrowIfCancellationRequested();
                using(var locked=candidate.Open(FileMode.Open,FileAccess.Read,FileShare.Read)){
                    if(!TrustedCli.SignedBy(candidate.FullName,Publisher))continue;
                    ct.ThrowIfCancellationRequested();
                    return Run(candidate.FullName,ct,ready,salt,identified);
                }
            }
            throw new CodexException(choices.Length==0?"missing":"untrusted");
        }

        static D Run(string exe,CancellationToken ct,Action<D> ready,string salt,Action<string> identified){
            var start=new ProcessStartInfo(exe,"app-server --listen stdio://"){
                UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Environment.SystemDirectory,
                RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
                StandardOutputEncoding=new UTF8Encoding(false,true),StandardErrorEncoding=Encoding.UTF8
            };
            using(var child=Process.Start(start)){
                var writer=child.StandardInput;
                var stdout=child.StandardOutput;
                var stderr=child.StandardError;
                // Drain diagnostics concurrently without collecting their text.
                var drain=Task.Run(()=>{try{stderr.BaseStream.CopyTo(Stream.Null,8192);}catch(IOException){}catch(ObjectDisposedException){}});
                D partial=null;
                var response=Task.Run(()=>Exchange(writer.BaseStream,stdout,d=>{
                    ct.ThrowIfCancellationRequested();
                    Volatile.Write(ref partial,d);
                    ready?.Invoke(d);
                },salt,identified));
                try{
                    var timer=Stopwatch.StartNew();
                    long deadline=28000;
                    while(!response.IsCompleted){
                        ct.ThrowIfCancellationRequested();
                        long elapsed=timer.ElapsedMilliseconds;
                        var best=Volatile.Read(ref partial);
                        if(best!=null)deadline=Math.Min(deadline,elapsed+15000);
                        if(elapsed>=deadline){
                            if(best!=null)return best;
                            throw new CodexException("timeout");
                        }
                        if(ct.WaitHandle.WaitOne(40))ct.ThrowIfCancellationRequested();
                    }
                    ct.ThrowIfCancellationRequested();
                    return response.GetAwaiter().GetResult();
                }finally{
                    // EOF permits a clean server shutdown. Only this specific
                    // child may be killed if it fails to exit within the grace period.
                    try{writer.Close();}catch{}
                    try{if(!child.WaitForExit(550)){child.Kill();child.WaitForExit(500);}}catch{}
                    try{stdout.Dispose();}catch{}
                    try{stderr.Dispose();}catch{}
                    try{Task.WaitAll(new Task[]{response,drain},250);}catch(AggregateException){}
                }
            }
        }

        // https://learn.chatgpt.com/docs/app-server — one request per UTF-8 line.
        // Requests 3-5 are optional. Each published fallback is immutable.
        // A read-only, ephemeral context is required by the official apps tool.
        // No turn is started, no conversation is resumed and no action is approved.
        internal static D Exchange(Stream input,TextReader output,Action<D> primaryReady=null,string salt=null,Action<string> identified=null){
            void Send(string line){
                byte[] bytes=Encoding.UTF8.GetBytes(line+"\n");
                input.Write(bytes,0,bytes.Length);
                input.Flush();
            }
            int budget=2*1024*1024;
            D activity=null;
            D Project(D raw){
                var selected=new D();
                if(raw!=null)foreach(string name in new[]{"summary","dailyUsageBuckets"})
                    if(raw.TryGetValue(name,out var value))selected[name]=value;
                return selected;
            }
            D Receive(int id){
                for(int messages=0;messages<256;messages++){
                    var line=new StringBuilder();
                    for(;;){
                        if(--budget<0||line.Length>MaxLine)throw new CodexException("invalid");
                        int ch=output.Read();
                        if(ch<0)throw new CodexException("unavailable");
                        if(ch=='\n')break;
                        line.Append((char)ch);
                    }
                    if(line.Length==0)continue;
                    D reply;
                    try{reply=J.Parse(line.ToString());}
                    catch{throw new CodexException("invalid");}
                    if(!reply.TryGetValue("id",out object key)){
                        if(J.Str(reply,"method")=="account/updated"&&id!=1&&id!=6){
                            identified?.Invoke("");
                            throw new CodexException("login");
                        }
                        continue;
                    }
                    if(reply.ContainsKey("method")){
                        if(id>=4)throw new CodexException("unavailable");
                        continue;
                    }
                    if(id==2&&Equals(key,3)){
                        // A sign-out invalidates the session regardless of reply order.
                        if(reply.ContainsKey("error")&&Classify(J.Obj(reply,"error"))=="login")
                            throw new CodexException("login");
                        activity=reply.ContainsKey("error")?new D():Project(J.Obj(reply,"result"));
                        continue;
                    }
                    if(!Equals(key,id))continue;
                    if(reply.ContainsKey("error"))throw new CodexException(Classify(J.Obj(reply,"error")));
                    if(!reply.TryGetValue("result",out object result)||!(result is D data))
                        throw new CodexException("invalid");
                    return data;
                }
                throw new CodexException("invalid");
            }
            Send(@"{""id"":1,""method"":""initialize"",""params"":{""clientInfo"":{""name"":""laniakea"",""title"":""Laniakea"",""version"":""3.6.12""}}}");
            Receive(1);
            Send(@"{""method"":""initialized"",""params"":{}}");
            string owner="";
            if(!string.IsNullOrEmpty(salt)){
                Send(@"{""id"":6,""method"":""account/read"",""params"":{""refreshToken"":false}}");
                var account=J.Obj(Receive(6),"account");
                if(J.Str(account,"type")!="chatgpt")throw new CodexException("login");
                owner=Identity.Codex(account,salt);
                identified?.Invoke(owner);
            }
            Send(@"{""id"":2,""method"":""account/rateLimits/read""}");
            try{Send(@"{""id"":3,""method"":""account/usage/read""}");}
            catch(IOException){activity=new D();}
            var limits=Receive(2);
            limits.Remove("owner");
            if(owner!="")limits["owner"]=owner;
            limits.Remove("activity");
            limits.Remove("tasks");
            primaryReady?.Invoke(limits);
            if(activity==null){
                try{activity=Project(Receive(3));}
                catch(CodexException e) when(e.Code=="login"){throw;}
                catch(Exception ex) when(ex is CodexException||ex is IOException||ex is FormatException){activity=new D();}
            }
            var usage=activity.Count==0?limits:new D(limits){["activity"]=activity};
            if(usage!=limits)primaryReady?.Invoke(usage);
            try{
                Send(@"{""id"":4,""method"":""thread/start"",""params"":{""ephemeral"":true,""sandbox"":""read-only""}}");
                var thread=J.Obj(Receive(4),"thread");
                string threadId=J.Str(thread,"id");
                if(!J.Bool(thread,"ephemeral")||!Guid.TryParseExact(threadId,"D",out var _))return usage;
                Send(J.Json(new D{["id"]=5,["method"]="mcpServer/tool/call",["params"]=new D{
                    ["threadId"]=threadId,["server"]="codex_apps",["tool"]="automations.peek",["arguments"]=new D()
                }}));
                var counts=TaskCounts.Project(Receive(5));
                if(counts!=null)return new D(usage){["tasks"]=counts};
            }catch(CodexException e) when(e.Code=="login"){throw;}
            catch(Exception ex) when(ex is CodexException||ex is IOException||
                ex is InvalidOperationException||ex is ArgumentException||ex is FormatException){ }
            return usage;
        }

        static string Classify(D error){
            string text=J.Str(error,"message").ToLowerInvariant();
            if(J.Int(error,"code")==401||new[]{"401","unauthorized","not authenticated","authentication required",
                "not logged in","requires chatgpt","login required","sign in","api key","api-key"}.Any(text.Contains))return "login";
            if(text.Contains("timeout")||text.Contains("timed out"))return "timeout";
            if(new[]{"network","connection","connect error","dns","sending request","error sending","unreachable"}.Any(text.Contains))return "network";
            return "unavailable";
        }
    }
}
