using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using D=System.Collections.Generic.Dictionary<string,object>;

namespace Laniakea {
    internal interface IQuotaSession:IDisposable {
        Task<string> Exchange(string request,CancellationToken token);
    }

    // The interactive login is separate from every background run. No extension,
    // inherited profile, debugging channel or injected code in the login window.
    internal static class QuotaProfile {
        internal static string Folder=>Path.Combine(ChromeSetup.DataDir,"LaniakeaQuotaProfile");
        static string Marker=>Path.Combine(ChromeSetup.DataDir,"independent-login.pending");
        internal static bool Pending=>File.Exists(Marker);
        internal static void CheckFolder(string folder,bool create){
            if(!Path.IsPathRooted(folder)||Path.GetFileName(folder)!="LaniakeaQuotaProfile")throw new IOException();
            if(create)Directory.CreateDirectory(folder);
            var info=new DirectoryInfo(folder);
            for(var dir=info;dir!=null;dir=dir.Parent)
                if(!dir.Exists||(dir.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException();
            string child=Path.Combine(folder,"Default");
            if(Directory.Exists(child)&&(File.GetAttributes(child)&FileAttributes.ReparsePoint)!=0)throw new IOException();
        }
        internal static T WithChrome<T>(Func<string,T> start){
            var path=ChromeSetup.ChromePath();
            if(path==null)throw new FileNotFoundException();
            using(var file=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
                if(!TrustedCli.SignedBy(path,"Google LLC"))throw new IOException("无法验证 Chrome");
                return start(path);
            }
        }
        internal static ProcessStartInfo LoginStartInfo(string path,bool musicOnly){
            const string google="https://accounts.google.com/AccountChooser?continue=https%3A%2F%2Fgemini.google.com%2Fusage";
            const string music="https://www.flowmusic.app/settings";
            return new ProcessStartInfo{
                FileName=path,UseShellExecute=false,WorkingDirectory=ChromeSetup.DataDir,
                Arguments="--user-data-dir=\""+Folder+"\" --no-first-run --no-default-browser-check "+
                    "--disable-extensions --disable-background-mode --new-window "+(musicOnly?music:google)
            };
        }
        static Process Login(bool musicOnly){
            CheckFolder(Folder,true);
            return WithChrome(path=>{
                bool created=!Pending;
                if(created)using(File.Open(Marker,FileMode.CreateNew,FileAccess.Write,FileShare.None)){}
                try{return Process.Start(LoginStartInfo(path,musicOnly))??throw new IOException();}
                catch{
                    if(created)EndLogin();
                    throw;
                }
            });
        }
        internal static async Task SignInAsync(bool musicOnly,Func<bool> quitting){
            using(var login=Login(musicOnly)){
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
        readonly string folder;
        ChromePipe pipe;
        bool disposed;
        internal IndependentSession():this(QuotaProfile.Folder){}
        internal IndependentSession(string directory){folder=directory;}
        static readonly Lazy<string> Reader=new Lazy<string>(()=>{
            using(var stream=typeof(IndependentSession).Assembly.GetManifestResourceStream("browser.read-page.js"))
            using(var text=new StreamReader(stream,Encoding.UTF8))return text.ReadToEnd();
        });

        internal static bool Allowed(BrowserMeter.Page page,string url){
            if(!Uri.TryCreate(url,UriKind.Absolute,out var u)||u.Scheme!="https"||!u.IsDefaultPort||u.UserInfo.Length>0)return false;
            var target=new Uri(page.Url);
            if(u.IdnHost!=target.IdnHost||Regex.Replace(u.AbsolutePath,@"^/u/[0-9]+/","/").TrimEnd('/')!=target.AbsolutePath.TrimEnd('/'))return false;
            if(target.Query=="")return true;
            // AI Studio adds the selected project to the URL. Match the extension's
            // fixed page and exactly one 28-day range even after a client redirect.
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
        static D Failed(string state)=>new D{["state"]=state,["lines"]=new string[0]};
        public async Task<string> Exchange(string request,CancellationToken token){
            token.ThrowIfCancellationRequested();
            var q=J.Parse(request);
            string key=J.Str(q,"page"),salt=J.Str(q,"salt"),id=J.Str(q,"id");
            var page=BrowserMeter.Pages.SingleOrDefault(p=>p.Id==key);
            if(page==null||J.Int(q,"v")!=1||!Guid.TryParseExact(id,"N",out _)||!Regex.IsMatch(salt,@"\A[a-f0-9]{32}\z"))
                throw new InvalidDataException("无效查询");
            D response;
            try{
                response=await Task.Run(async ()=>{
                    if(disposed||QuotaProfile.Pending&&folder==QuotaProfile.Folder)throw new IOException("请先关闭登录窗口");
                    if(pipe==null){
                        QuotaProfile.CheckFolder(folder,false);
                        pipe=QuotaProfile.WithChrome(path=>new ChromePipe(path,folder));
                        // Wait until the foreground blank target exists. Only new
                        // non-active targets are ever passed to the quota reader.
                        await pipe.Call("Browser.getVersion",null,null,token).ConfigureAwait(false);
                    }
                    try{return await Read(page,salt,token).ConfigureAwait(false);}
                    catch(ChromePipe.PageError){
                        // BrowserMeter retries just this page once after the rest.
                        return Failed("network");
                    }
                },token).ConfigureAwait(false);
            }catch(TimeoutException){throw new OperationCanceledException("独立刷新超时");}
            catch(OperationCanceledException){throw;}
            catch(Exception ex)when(ex is IOException||ex is UnauthorizedAccessException||ex is System.ComponentModel.Win32Exception){
                throw new IOException("独立刷新未启动");
            }
            token.ThrowIfCancellationRequested();
            response["id"]=id;response["v"]=1;response["page"]=key;
            return J.Json(response);
        }
        static string Required(D d,string name){
            string value=J.Str(d,name);if(value.Length==0)throw new IOException();return value;
        }
        async Task<D> Read(BrowserMeter.Page page,string salt,CancellationToken token){
            var target=await pipe.Call("Target.createTarget",new D{["url"]="about:blank",["background"]=true},null,token).ConfigureAwait(false);
            string tab=Required(target,"targetId");
            try{
                var attached=await pipe.Call("Target.attachToTarget",new D{["targetId"]=tab,["flatten"]=true},null,token).ConfigureAwait(false);
                string s=Required(attached,"sessionId");
                var nav=await pipe.Call("Page.navigate",new D{["url"]=page.Url},s,token).ConfigureAwait(false);
                if(J.Str(nav,"errorText")!=""||J.Bool(nav,"isDownload"))return Failed("network");
                Task<D> Frames()=>pipe.Call("Page.getFrameTree",null,s,token);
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
                    // Google One can replace its first document during startup.
                    // Wait for the committed top-level document to settle first.
                    if(Allowed(page,url)){
                        if(timer.ElapsedMilliseconds-stableSince>=1800)break;
                    }else if(timer.ElapsedMilliseconds>=6000)return Failed(Status(url));
                    if(timer.ElapsedMilliseconds>=12500)return Failed("timeout");
                }
                string fid=Required(frame,"id"),loader=Required(frame,"loaderId");
                var isolated=await pipe.Call("Page.createIsolatedWorld",new D{["frameId"]=fid,["worldName"]="Laniakea quota"},s,token).ConfigureAwait(false);
                int context=J.Int(isolated,"executionContextId");
                if(context<=0)return Failed("network");
                var expression="(async()=>{\n"+Reader.Value+"\nreturn readQuotaPage("+J.Json(page.Id)+","+J.Json(salt)+");})()";
                var output=await pipe.Call("Runtime.evaluate",new D{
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
                        try{await pipe.Call("Target.closeTarget",new D{["targetId"]=tab},null,timeout.Token).ConfigureAwait(false);}
                        catch(ChromePipe.PageError){ /* target already gone */ }
                    }
                }
            }
        }
        public void Dispose(){disposed=true;pipe?.Dispose();}
    }
}
