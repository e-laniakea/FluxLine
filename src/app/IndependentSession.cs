using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using D=System.Collections.Generic.Dictionary<string,object>;

namespace FluxLine {
    internal interface IQuotaSession:IDisposable {
        Task<string> Exchange(string request,CancellationToken token);
    }

    internal enum LoginTarget { Google, FlowMusic, OpenAI }

    // The interactive login is separate from every background run. No extension,
    // inherited profile, debugging channel or injected code in the login window.
    internal static class QuotaProfile {
        internal static string DataDir=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"FluxLine","1.0");
        internal static string Folder=>Path.Combine(DataDir,"FluxLineQuotaProfile");
        static string Marker=>Path.Combine(DataDir,"independent-login.pending");
        internal static bool Pending=>File.Exists(Marker);
        internal static bool HasProfile=>Directory.Exists(Path.Combine(Folder,"Default"));
        internal static string ChromePath(){
            foreach(var id in new[]{Environment.SpecialFolder.ProgramFiles,Environment.SpecialFolder.ProgramFilesX86,Environment.SpecialFolder.LocalApplicationData}){
                string root=Environment.GetFolderPath(id);
                if(string.IsNullOrEmpty(root)||!Path.IsPathRooted(root))continue;
                var path=Path.Combine(root,"Google","Chrome","Application","chrome.exe");
                if(File.Exists(path))return path;
            }
            return null;
        }
        internal static bool BrowserInstalled()=>ChromePath()!=null;
        internal static void CheckFolder(string folder,bool create){
            if(!Path.IsPathRooted(folder)||Path.GetFileName(folder)!="FluxLineQuotaProfile")throw new IOException();
            if(create)Directory.CreateDirectory(folder);
            var info=new DirectoryInfo(folder);
            for(var dir=info;dir!=null;dir=dir.Parent)
                if(!dir.Exists||(dir.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException();
            string child=Path.Combine(folder,"Default");
            if(Directory.Exists(child)&&(File.GetAttributes(child)&FileAttributes.ReparsePoint)!=0)throw new IOException();
        }
        internal static T WithChrome<T>(Func<string,T> start){
            var path=ChromePath();
            if(path==null)throw new FileNotFoundException();
            using(var file=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
                if(!TrustedCli.SignedBy(path,"Google LLC"))throw new IOException("无法验证 Chrome");
                return start(path);
            }
        }
        internal static ProcessStartInfo LoginStartInfo(string path,LoginTarget target){
            string url;
            switch(target){
                case LoginTarget.FlowMusic:url="https://www.flowmusic.app/settings";break;
                case LoginTarget.OpenAI:url=IndependentSession.GrantUrl;break;
                default:url="https://accounts.google.com/AccountChooser?continue=https%3A%2F%2Fgemini.google.com%2Fusage";break;
            }
            string deElevate=ProcessElevation.IsElevated()?" --do-not-de-elevate":"";
            return new ProcessStartInfo{
                FileName=path,UseShellExecute=false,WorkingDirectory=DataDir,
                Arguments="--user-data-dir=\""+Folder+"\" --no-first-run --no-default-browser-check "+
                    "--disable-extensions --disable-background-mode"+deElevate+" --new-window "+url
            };
        }
        static Process Login(LoginTarget target){
            CheckFolder(Folder,true);
            return WithChrome(path=>{
                bool created=!Pending;
                if(created)using(File.Open(Marker,FileMode.CreateNew,FileAccess.Write,FileShare.None)){}
                try{return Process.Start(LoginStartInfo(path,target))??throw new IOException();}
                catch{
                    if(created)EndLogin();
                    throw;
                }
            });
        }
        internal static async Task SignInAsync(LoginTarget target,Func<bool> quitting){
            using(var login=Login(target)){
                var elapsed=Stopwatch.StartNew();
                while(!login.HasExited){
                    await Task.Delay(450);
                    if(quitting())return;
                }
                // A quick exit may be a handoff to another Chrome window.
                // Keep the marker to prevent a background session from racing it.
                if(login.ExitCode!=0||elapsed.ElapsedMilliseconds<1600)throw new IOException();
            }
            await Task.Delay(800);
            if(!quitting())EndLogin();
        }
        internal static void EndLogin(){
            if(Pending)File.Delete(Marker);
        }
    }

    // Only internally enumerated product routes can be requested. The pipe is
    // private to this run, not a server and never attached to a user's browser.
    internal sealed class IndependentSession:IQuotaSession {
        internal const string GrantUrl="https://platform.openai.com/settings/organization/billing/credit-grants";
        readonly string folder;
        readonly object gate=new object();
        readonly SemaphoreSlim initGate=new SemaphoreSlim(1,1);
        ChromePipe pipe;
        bool disposed;
        internal IndependentSession():this(QuotaProfile.Folder){}
        internal IndependentSession(string directory){folder=directory;}
        static string LoadResource(string name){
            using(var stream=typeof(IndependentSession).Assembly.GetManifestResourceStream(name))
            using(var text=new StreamReader(stream,Encoding.UTF8))return text.ReadToEnd();
        }
        static readonly Lazy<string> Reader=new Lazy<string>(()=>LoadResource("readers.read-page.js"));
        static readonly Lazy<string> GrantReader=new Lazy<string>(()=>LoadResource("readers.grant-page.js"));

        internal static bool AllowedGrant(string url)=>url==GrantUrl;
        internal static bool Allowed(BrowserMeter.Page page,string url){
            if(!Uri.TryCreate(url,UriKind.Absolute,out var u)||u.Scheme!="https"||!u.IsDefaultPort||u.UserInfo.Length>0)return false;
            var target=new Uri(page.Url);
            if(u.IdnHost!=target.IdnHost||Regex.Replace(u.AbsolutePath,@"^/u/[0-9]+/","/").TrimEnd('/')!=target.AbsolutePath.TrimEnd('/'))return false;
            if(target.Query=="")return true;
            if(page.Id!="usage"&&page.Id!="limits")return false;
            var ranges=u.Query.TrimStart('?').Split('&').Select(x=>x.Split(new[]{'='},2))
                .Where(x=>Uri.UnescapeDataString(x[0])=="timeRange").ToArray();
            return ranges.Length==1&&ranges[0].Length==2&&Uri.UnescapeDataString(ranges[0][1])=="last-28-days";
        }
        static string Status(string url){
            if(url.StartsWith("chrome-error:",StringComparison.Ordinal)||url=="about:blank"||url=="")return "network";
            if(Uri.TryCreate(url,UriKind.Absolute,out var uri)&&uri.Scheme=="https"&&uri.IdnHost=="accounts.google.com")return "login";
            return "redirected";
        }
        static string GrantStatus(string url){
            if(url.StartsWith("chrome-error:",StringComparison.Ordinal)||url=="about:blank"||url=="")return "network";
            if(Uri.TryCreate(url,UriKind.Absolute,out var uri)&&uri.Scheme=="https"&&
               (uri.IdnHost=="auth.openai.com"||
                ((uri.IdnHost=="chatgpt.com"||uri.IdnHost.EndsWith(".openai.com",StringComparison.OrdinalIgnoreCase))&&
                 (uri.AbsolutePath.StartsWith("/login",StringComparison.OrdinalIgnoreCase)||
                  uri.AbsolutePath.StartsWith("/auth",StringComparison.OrdinalIgnoreCase)))||
                uri.AbsolutePath.StartsWith("/login",StringComparison.OrdinalIgnoreCase)||
                uri.AbsolutePath.StartsWith("/auth/",StringComparison.OrdinalIgnoreCase)))return "login";
            return "redirected";
        }
        static D Failed(string state)=>new D{["state"]=state,["lines"]=new string[0]};
        public async Task<string> Exchange(string request,CancellationToken token){
            token.ThrowIfCancellationRequested();
            var q=J.Parse(request);
            string key=J.Str(q,"page"),salt=J.Str(q,"salt"),id=J.Str(q,"id");
            bool grants=key=="grants";
            var page=grants?null:BrowserMeter.Pages.SingleOrDefault(p=>p.Id==key);
            if((!grants&&page==null)||J.Int(q,"v")!=1||!Guid.TryParseExact(id,"N",out _)||(!grants&&!Regex.IsMatch(salt,@"\A[a-f0-9]{32}\z")))
                throw new InvalidDataException("无效查询");
            D response;
            try{
                response=await Task.Run(async ()=>{
                    if(QuotaProfile.Pending&&folder==QuotaProfile.Folder)throw new IOException("请先关闭登录窗口");
                    ChromePipe active;
                    lock(gate){
                        if(disposed)throw new OperationCanceledException();
                        active=pipe;
                    }
                    if(active==null){
                        await initGate.WaitAsync(token).ConfigureAwait(false);
                        try{
                            lock(gate){
                                if(disposed)throw new OperationCanceledException();
                                active=pipe;
                            }
                            if(active==null){
                                QuotaProfile.CheckFolder(folder,false);
                                var launched=QuotaProfile.WithChrome(path=>new ChromePipe(path,folder));
                                lock(gate){
                                    if(disposed){launched.Dispose();throw new OperationCanceledException();}
                                    pipe=active=launched;
                                }
                                await active.Call("Browser.getVersion",null,null,token).ConfigureAwait(false);
                            }
                        }finally{initGate.Release();}
                    }
                    try{
                        return grants
                            ?await ReadGrants(active,token).ConfigureAwait(false)
                            :await Read(active,page,salt,token).ConfigureAwait(false);
                    }catch(ChromePipe.PageError){
                        return grants?new D{["state"]="network"}:Failed("network");
                    }catch(ObjectDisposedException){
                        throw new OperationCanceledException();
                    }
                },token).ConfigureAwait(false);
            }catch(TimeoutException){throw new OperationCanceledException("后台刷新超时");}
            catch(OperationCanceledException){throw;}
            catch(Exception ex)when(ex is IOException||ex is UnauthorizedAccessException||ex is System.ComponentModel.Win32Exception){
                throw new IOException("后台刷新未启动");
            }
            token.ThrowIfCancellationRequested();
            response["id"]=id;response["v"]=1;response["page"]=key;
            return J.Json(response);
        }
        static string Required(D d,string name){
            string value=J.Str(d,name);if(value.Length==0)throw new IOException();return value;
        }
        async Task<D> Read(ChromePipe active,BrowserMeter.Page page,string salt,CancellationToken token){
            var target=await active.Call("Target.createTarget",new D{["url"]="about:blank",["background"]=true},null,token).ConfigureAwait(false);
            string tab=Required(target,"targetId");
            try{
                var attached=await active.Call("Target.attachToTarget",new D{["targetId"]=tab,["flatten"]=true},null,token).ConfigureAwait(false);
                string s=Required(attached,"sessionId");
                var nav=await active.Call("Page.navigate",new D{["url"]=page.Url},s,token).ConfigureAwait(false);
                if(J.Str(nav,"errorText")!=""||J.Bool(nav,"isDownload"))return Failed("network");
                Task<D> Frames()=>active.Call("Page.getFrameTree",null,s,token);
                D Main(D tree)=>J.Obj(J.Obj(tree,"frameTree"),"frame");
                var timer=Stopwatch.StartNew();
                D frame;
                string observed="";
                long stableSince=0;
                while(true){
                    await Task.Delay(300,token).ConfigureAwait(false);
                    frame=Main(await Frames().ConfigureAwait(false));
                    string url=J.Str(frame,"url");
                    if(observed!=J.Str(frame,"loaderId")){
                        observed=J.Str(frame,"loaderId");stableSince=timer.ElapsedMilliseconds;
                    }
                    if(Allowed(page,url)){
                        if(timer.ElapsedMilliseconds-stableSince>=800)break;
                    }else if(url!=""&&url!="about:blank"){
                        if(timer.ElapsedMilliseconds>=6000)return Failed(Status(url));
                    }else if(timer.ElapsedMilliseconds>=15000)return Failed("network");
                    if(timer.ElapsedMilliseconds>=20000)return Failed("timeout");
                }
                string fid=Required(frame,"id"),loader=Required(frame,"loaderId");
                var isolated=await active.Call("Page.createIsolatedWorld",new D{["frameId"]=fid,["worldName"]="FluxLine quota"},s,token).ConfigureAwait(false);
                int context=J.Int(isolated,"executionContextId");
                if(context<=0)return Failed("network");
                var expression="(async()=>{\n"+Reader.Value+"\nreturn readQuotaPage("+J.Json(page.Id)+","+J.Json(salt)+");})()";
                var output=await active.Call("Runtime.evaluate",new D{
                    ["expression"]=expression,["contextId"]=context,["awaitPromise"]=true,["returnByValue"]=true,
                    ["silent"]=true,["userGesture"]=false
                },s,token).ConfigureAwait(false);
                var after=Main(await Frames().ConfigureAwait(false));
                if(!Allowed(page,J.Str(after,"url")))return Failed(Status(J.Str(after,"url")));
                if(J.Str(after,"loaderId")!=loader||J.Str(after,"id")!=fid||output.ContainsKey("exceptionDetails"))return Failed("network");
                var data=J.Obj(J.Obj(output,"result"),"value");
                if(data.Count==0)return Failed("network");
                var lines=J.Arr(data,"lines").OfType<string>().Where(l=>l.Length<=180&&!l.Contains("@")&&!l.Contains("://")).Take(1500).ToArray();
                return new D{["state"]=J.Str(data,"state",lines.Length==0?"unavailable":"ok"),["lines"]=lines,
                    ["owner"]=Identity.Key(J.Str(data,"owner")),["accountName"]=AccountLabel.Clean(J.Str(data,"accountName"))};
            }finally{
                if(!token.IsCancellationRequested){
                    using(var timeout=new CancellationTokenSource(3000)){
                        try{await active.Call("Target.closeTarget",new D{["targetId"]=tab},null,timeout.Token).ConfigureAwait(false);}
                        catch(ChromePipe.PageError){ /* target already gone */ }
                        catch(ObjectDisposedException){}
                    }
                }
            }
        }
        async Task<D> ReadGrants(ChromePipe active,CancellationToken token){
            var target=await active.Call("Target.createTarget",new D{["url"]="about:blank",["background"]=true},null,token).ConfigureAwait(false);
            string tab=Required(target,"targetId");
            try{
                var attached=await active.Call("Target.attachToTarget",new D{["targetId"]=tab,["flatten"]=true},null,token).ConfigureAwait(false);
                string s=Required(attached,"sessionId");
                var nav=await active.Call("Page.navigate",new D{["url"]=GrantUrl},s,token).ConfigureAwait(false);
                if(J.Str(nav,"errorText")!=""||J.Bool(nav,"isDownload"))return new D{["state"]="network"};
                Task<D> Frames()=>active.Call("Page.getFrameTree",null,s,token);
                D Main(D tree)=>J.Obj(J.Obj(tree,"frameTree"),"frame");
                var timer=Stopwatch.StartNew();
                D frame;
                string observed="";
                long stableSince=0;
                while(true){
                    await Task.Delay(300,token).ConfigureAwait(false);
                    frame=Main(await Frames().ConfigureAwait(false));
                    string url=J.Str(frame,"url");
                    if(observed!=J.Str(frame,"loaderId")){
                        observed=J.Str(frame,"loaderId");stableSince=timer.ElapsedMilliseconds;
                    }
                    if(AllowedGrant(url)){
                        if(timer.ElapsedMilliseconds-stableSince>=1500)break;
                    }else if(url!=""&&url!="about:blank"){
                        if(timer.ElapsedMilliseconds>=6000)return new D{["state"]=GrantStatus(url)};
                    }else if(timer.ElapsedMilliseconds>=15000)return new D{["state"]="network"};
                    if(timer.ElapsedMilliseconds>=20000)return new D{["state"]="timeout"};
                }
                string fid=Required(frame,"id"),loader=Required(frame,"loaderId");
                var isolated=await active.Call("Page.createIsolatedWorld",new D{["frameId"]=fid,["worldName"]="FluxLine grants"},s,token).ConfigureAwait(false);
                int context=J.Int(isolated,"executionContextId");
                if(context<=0)return new D{["state"]="network"};
                var expression="(()=>{\n"+GrantReader.Value+"\nreturn readGrantPage();})()";
                var readTimer=Stopwatch.StartNew();
                bool seen=false;
                while(readTimer.ElapsedMilliseconds<20000){
                    var output=await active.Call("Runtime.evaluate",new D{
                        ["expression"]=expression,["contextId"]=context,["awaitPromise"]=false,["returnByValue"]=true,
                        ["silent"]=true,["userGesture"]=false
                    },s,token).ConfigureAwait(false);
                    var after=Main(await Frames().ConfigureAwait(false));
                    if(!AllowedGrant(J.Str(after,"url")))return new D{["state"]=GrantStatus(J.Str(after,"url"))};
                    if(J.Str(after,"loaderId")!=loader||J.Str(after,"id")!=fid||output.ContainsKey("exceptionDetails"))
                        return new D{["state"]="network"};
                    var data=J.Obj(J.Obj(output,"result"),"value");
                    if(data.Count>0){
                        seen=true;
                        string state=J.Str(data,"state");
                        if(state=="ok"){
                            var rows=J.Arr(data,"rows").OfType<D>().Take(200).Select(r=>new D{
                                ["issued"]=J.Str(r,"issued"),["expires"]=J.Str(r,"expires"),
                                ["cents"]=J.Int(r,"cents",-1),["total"]=J.Int(r,"total",-1)
                            }).ToArray();
                            return new D{["state"]="ok",["rows"]=rows};
                        }
                        if(state=="login"||state=="invalid"||state=="unavailable"||state=="noBilling")
                            return new D{["state"]=state};
                    }
                    await Task.Delay(600,token).ConfigureAwait(false);
                }
                return new D{["state"]=seen?"timeout":"unavailable"};
            }finally{
                if(!token.IsCancellationRequested){
                    using(var timeout=new CancellationTokenSource(3000)){
                        try{await active.Call("Target.closeTarget",new D{["targetId"]=tab},null,timeout.Token).ConfigureAwait(false);}
                        catch(ChromePipe.PageError){ /* target already gone */ }
                        catch(ObjectDisposedException){}
                    }
                }
            }
        }
        public void Dispose(){
            ChromePipe p;
            lock(gate){disposed=true;p=pipe;pipe=null;}
            p?.Dispose();
        }
    }
}
