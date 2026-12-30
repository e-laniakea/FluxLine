using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using D=System.Collections.Generic.Dictionary<string,object>;

namespace FluxLine {
    internal static class CloudTests {
        static int FreePort(){
            var l=new TcpListener(IPAddress.Loopback,0);
            l.Start();int p=((IPEndPoint)l.LocalEndpoint).Port;l.Stop();return p;
        }
        internal static void Run(string dest,string root,Snapshot fake){
            string token="gho_"+new string('a',36);
            string gistId="0123456789abcdef0123456789abcdef";
            var cfg=new GitHubSyncConfig(token,"e-laniakea",gistId);
            cfg.Save(root);
            var loaded=GitHubSyncConfig.Load(root);
            if(loaded==null||loaded.Token!=token||loaded.User!="e-laniakea"||loaded.GistId!=gistId||loaded.Link!=cfg.Link)
                throw new Exception("GitHub DPAPI roundtrip failed");
            if(!GitHubSyncConfig.ParseQuickLink(cfg.Link,out var gid,out var tok)||gid!=gistId||tok!=token)
                throw new Exception("Quick link parse failed");
            if(!GitHubSyncConfig.ParseQuickLink("fluxline-gh://"+gistId+"."+token,out gid,out tok)||gid!=gistId||tok!=token)
                throw new Exception("URI quick link parse failed");
            foreach(var bad in new[]{"http://example.com/#gh="+gistId+"."+token,"https://example.com/#gh=short.tok","not-a-link"}){
                if(GitHubSyncConfig.ParseQuickLink(bad,out _,out _))throw new Exception("Accepted invalid quick link");
            }
            GitHubSyncConfig.Delete(root);
            if(GitHubSyncConfig.Load(root)!=null)throw new Exception("DPAPI delete failed");

            GitHubTransport.EnsureTls();
            if((ServicePointManager.SecurityProtocol&SecurityProtocolType.Tls12)==0)
                throw new Exception("TLS 1.2 not enabled by GitHubTransport.EnsureTls()");
            if(!GitHubTransport.DescribeError(new WebException("tls",WebExceptionStatus.SecureChannelFailure)).Contains("TLS"))
                throw new Exception("TLS diagnostic text missing");

            // Raw square luma buffers for the Android scanner tests (OAuth V6 + fine-grained PAT V8).
            var image=ShareQr.Render(cfg.Link);
            byte[] pixels=new byte[image.PixelWidth*image.PixelHeight];
            image.CopyPixels(pixels,image.PixelWidth,0);
            File.WriteAllBytes(Path.Combine(dest,"sample.qr"),pixels);
            File.WriteAllText(Path.Combine(dest,"sample.link"),cfg.Link,new UTF8Encoding(false));
            string patToken="github_pat_"+new string('b',82);
            var patCfg=new GitHubSyncConfig(patToken,"e-laniakea",gistId);
            var patImg=ShareQr.Render(patCfg.Link);
            byte[] patPixels=new byte[patImg.PixelWidth*patImg.PixelHeight];
            patImg.CopyPixels(patPixels,patImg.PixelWidth,0);
            File.WriteAllBytes(Path.Combine(dest,"sample-pat.qr"),patPixels);
            File.WriteAllText(Path.Combine(dest,"sample-pat.link"),patCfg.Link,new UTF8Encoding(false));
            string html=SharePage.Render(fake,Sources.Google);
            File.WriteAllText(Path.Combine(dest,"sample.html"),html,new UTF8Encoding(false));

            // Loopback mock GitHub API & Device Flow end-to-end test.
            int port=FreePort();
            string baseUrl="http://127.0.0.1:"+port;
            string savedApi=GitHubTransport.ApiBase,savedWeb=GitHubTransport.WebBase;
            string gistContent=J.Json(new D{["v"]=2,["online"]=false,["busy"]=false,["updatedAt"]=0,["heartbeatAt"]=0,["requested"]=0,["done"]=0,["result"]="",["html"]=""});
            int version=1,devicePolls=0;
            using(var http=new HttpListener()){
                http.Prefixes.Add(baseUrl+"/");
                http.Start();
                var server=Task.Run(()=>{
                    while(http.IsListening){
                        HttpListenerContext ctx;
                        try{ctx=http.GetContext();}catch{break;}
                        try{
                            string path=ctx.Request.Url.AbsolutePath,method=ctx.Request.HttpMethod;
                            string reqBody="";
                            if(ctx.Request.HasEntityBody)
                                using(var sr=new StreamReader(ctx.Request.InputStream,Encoding.UTF8))reqBody=sr.ReadToEnd();
                            string respJson="{}";int status=200;string etag="\"v"+version+"\"";
                            if(method=="POST"&&path=="/login/device/code"){
                                respJson=J.Json(new D{["device_code"]="dev123",["user_code"]="ABCD-1234",["verification_uri"]="https://github.com/login/device",["interval"]=1,["expires_in"]=120});
                            }else if(method=="POST"&&path=="/login/oauth/access_token"){
                                devicePolls++;
                                if(devicePolls==1){status=502;respJson="{\"message\":\"bad gateway\"}";}
                                else if(devicePolls==2)respJson=J.Json(new D{["error"]="authorization_pending"});
                                else respJson=J.Json(new D{["access_token"]=token});
                            }else if(ctx.Request.Headers["Authorization"]!="Bearer "+token){
                                status=401;respJson="{\"message\":\"Bad credentials\"}";
                            }else if(method=="GET"&&path=="/user"){
                                respJson=J.Json(new D{["login"]="e-laniakea"});
                            }else if(method=="GET"&&path=="/gists"){
                                respJson="["+J.Json(new D{["id"]=gistId,["files"]=new D{[GitHubSyncConfig.GistFileName]=new D{["filename"]=GitHubSyncConfig.GistFileName}}})+"]";
                            }else if(method=="GET"&&path=="/gists/"+gistId){
                                if(ctx.Request.Headers["If-None-Match"]==etag){status=304;respJson="";}
                                else respJson=J.Json(new D{["id"]=gistId,["files"]=new D{[GitHubSyncConfig.GistFileName]=new D{["content"]=gistContent}}});
                            }else if(method=="PATCH"&&path=="/gists/"+gistId){
                                var patch=J.Parse(reqBody);
                                gistContent=J.Str(J.Obj(J.Obj(patch,"files"),GitHubSyncConfig.GistFileName),"content");
                                version++;etag="\"v"+version+"\"";
                                respJson=J.Json(new D{["id"]=gistId,["files"]=new D{[GitHubSyncConfig.GistFileName]=new D{["content"]=gistContent}}});
                            }else{status=404;}
                            ctx.Response.StatusCode=status;
                            ctx.Response.Headers["ETag"]=etag;
                            if(status!=304){
                                var bytes=Encoding.UTF8.GetBytes(respJson);
                                ctx.Response.ContentType="application/json; charset=utf-8";
                                ctx.Response.OutputStream.Write(bytes,0,bytes.Length);
                            }
                            ctx.Response.Close();
                        }catch{try{ctx.Response.Close();}catch{}}
                    }
                });
                try{
                    GitHubTransport.ApiBase=baseUrl;GitHubTransport.WebBase=baseUrl;
                    var dc=GitHubTransport.RequestDeviceCode("Ov23TestClient",CancellationToken.None).GetAwaiter().GetResult();
                    if(dc.UserCode!="ABCD-1234")throw new Exception("Device code mismatch");
                    // Test transient 502 retry + instant checkNow wakeup without waiting 5s each poll.
                    using(var checkNow=new SemaphoreSlim(3,3)){
                        string polled=GitHubTransport.PollDeviceToken("Ov23TestClient",dc,CancellationToken.None,checkNow).GetAwaiter().GetResult();
                        if(polled!=token||devicePolls!=3)throw new Exception("Device poll retry/wakeup mismatch");
                    }
                    var connected=GitHubTransport.Connect(token,CancellationToken.None).GetAwaiter().GetResult();
                    if(connected.User!="e-laniakea"||connected.GistId!=gistId)throw new Exception("GitHub connect mismatch");
                    var r1=GitHubTransport.Sync(connected,false,new D{["html"]=html,["busy"]=false},"",CancellationToken.None).GetAwaiter().GetResult();
                    if(r1.UpdatedAt<=0||!r1.Html.Contains("FluxLine"))throw new Exception("GitHub sync upload failed");
                    var r2=GitHubTransport.Sync(connected,false,new D{["busy"]=false},r1.ETag,CancellationToken.None).GetAwaiter().GetResult();
                    if(!r2.NotModified)throw new Exception("Expected ETag 304 NotModified");
                    // Simulate phone requesting remote refresh while PC is idle.
                    var state=J.Parse(gistContent);state["requested"]=r1.UpdatedAt+1000;gistContent=J.Json(state);version++;
                    var r3=GitHubTransport.Sync(connected,false,new D{["busy"]=false},r1.ETag,CancellationToken.None).GetAwaiter().GetResult();
                    if(r3.NotModified||r3.Requested!=r1.UpdatedAt+1000)throw new Exception("Phone refresh request not detected");
                    var r4=GitHubTransport.Sync(connected,true,new D(),r3.ETag,CancellationToken.None).GetAwaiter().GetResult();
                    if(r4.UpdatedAt!=0||r4.Html!="")throw new Exception("GitHub clear snapshot failed");
                }finally{
                    GitHubTransport.ApiBase=savedApi;GitHubTransport.WebBase=savedWeb;
                    http.Stop();
                }
            }
            Console.WriteLine("OK  GitHub Gist DPAPI, quick-link QR, Device Flow, ETag 304 and remote refresh");
        }
    }
}
