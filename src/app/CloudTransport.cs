using System;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using D=System.Collections.Generic.Dictionary<string,object>;

namespace FluxLine {
    internal sealed class GitHubSyncConfig {
        internal const string FileName="github-sync-v1.dpapi";
        internal const string GistFileName="fluxline-sync.json";
        internal const string GistDescription="FluxLine Quota Sync";
        internal const string DefaultPwaOrigin="https://e-laniakea.github.io/Laniakea";
        internal readonly string Token,User,GistId,PwaOrigin;
        internal string Link=>PwaOrigin.TrimEnd('/')+"/#gh="+GistId+"."+Token;

        internal static bool ValidToken(string token)=>
            !string.IsNullOrEmpty(token)&&token.Length>=20&&token.Length<=255&&
            Regex.IsMatch(token,@"\A[A-Za-z0-9_]+\z");
        internal static bool ValidGistId(string id)=>
            !string.IsNullOrEmpty(id)&&Regex.IsMatch(id,@"\A[A-Za-z0-9]{16,64}\z");
        internal static bool ValidUser(string user)=>
            !string.IsNullOrEmpty(user)&&Regex.IsMatch(user,@"\A[A-Za-z0-9](?:[A-Za-z0-9-]{0,37}[A-Za-z0-9])?\z");
        internal static bool ValidOrigin(string origin)=>
            !string.IsNullOrEmpty(origin)&&origin.Length<=120&&
            Regex.IsMatch(origin,@"\Ahttps://[a-zA-Z0-9.-]+(?:/[A-Za-z0-9._~/-]*)?\z");

        internal static bool ParseQuickLink(string input,out string gistId,out string token){
            gistId=token="";
            if(string.IsNullOrWhiteSpace(input)||input.Length>420)return false;
            string s=input.Trim();
            var m=Regex.Match(s,@"(?:\Ahttps://[^#\s]+#gh=|\A(?:fluxline|laniakea)-gh://)([A-Za-z0-9]{16,64})\.([A-Za-z0-9_]{20,255})\z");
            if(!m.Success)return false;
            gistId=m.Groups[1].Value;token=m.Groups[2].Value;
            return ValidGistId(gistId)&&ValidToken(token);
        }

        internal GitHubSyncConfig(string token,string user,string gistId,string pwaOrigin=null){
            string origin=string.IsNullOrWhiteSpace(pwaOrigin)?DefaultPwaOrigin:pwaOrigin.Trim().TrimEnd('/');
            if(!ValidToken(token)||!ValidUser(user)||!ValidGistId(gistId)||!ValidOrigin(origin))
                throw new FormatException("Invalid GitHub sync configuration");
            Token=token;User=user;GistId=gistId;PwaOrigin=origin;
        }
        internal static GitHubSyncConfig Load(string dir){
            var path=Path.Combine(dir,FileName);
            if(!File.Exists(path))return null;
            if(new FileInfo(path).Length>16384)throw new FormatException();
            var raw=ProtectedData.Unprotect(File.ReadAllBytes(path),null,DataProtectionScope.CurrentUser);
            try{
                var cfg=J.Parse(Encoding.UTF8.GetString(raw));
                return new GitHubSyncConfig(J.Str(cfg,"token"),J.Str(cfg,"user"),J.Str(cfg,"gistId"),J.Str(cfg,"pwaOrigin"));
            }finally{Array.Clear(raw,0,raw.Length);}
        }
        internal void Save(string dir){
            Directory.CreateDirectory(dir);
            var path=Path.Combine(dir,FileName);
            var data=Encoding.UTF8.GetBytes(J.Json(new D{
                ["token"]=Token,["user"]=User,["gistId"]=GistId,["pwaOrigin"]=PwaOrigin
            }));
            try{
                var sealedBytes=ProtectedData.Protect(data,null,DataProtectionScope.CurrentUser);
                var tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
                File.WriteAllBytes(tmp,sealedBytes);
                if(File.Exists(path))File.Replace(tmp,path,null);
                else File.Move(tmp,path);
            }finally{Array.Clear(data,0,data.Length);}
        }
        internal static void Delete(string dir){
            var path=Path.Combine(dir,FileName);
            if(File.Exists(path))File.Delete(path);
        }
    }

    internal sealed class GitHubDeviceCode {
        internal readonly string DeviceCode,UserCode,VerificationUri;
        internal readonly int IntervalSec,ExpiresInSec;
        internal GitHubDeviceCode(string deviceCode,string userCode,string verificationUri,int intervalSec,int expiresInSec){
            DeviceCode=deviceCode;UserCode=userCode;VerificationUri=verificationUri;
            IntervalSec=Math.Max(5,intervalSec);ExpiresInSec=Math.Max(60,expiresInSec);
        }
    }

    internal sealed class GitHubSyncReply {
        internal bool NotModified;
        internal string ETag="";
        internal long UpdatedAt,Requested,Done;
        internal string Html="";
    }

    internal sealed class GitHubAuthException : Exception {
        internal GitHubAuthException(string msg):base(msg){}
    }
    internal sealed class GitHubGistMissingException : Exception {}

    internal static class GitHubTransport {
        // Public GitHub OAuth App Client ID (Device Flow enabled, no client secret).
        // Can be overridden via FLUXLINE_GITHUB_CLIENT_ID environment variable.
        internal const string OAuthClientId="Ov23liGxDYJhtHkHdnl7";
        internal const string TokenCreateUrl="https://github.com/settings/tokens/new?scopes=gist&description=FluxLine-Sync";
        internal static string ApiBase="https://api.github.com";
        internal static string WebBase="https://github.com";
        internal static string ActiveClientId{
            get{
                string env=Environment.GetEnvironmentVariable("FLUXLINE_GITHUB_CLIENT_ID")
                    ??Environment.GetEnvironmentVariable("LANIAKEA_GITHUB_CLIENT_ID");
                if(!string.IsNullOrWhiteSpace(env))return env.Trim();
                return OAuthClientId;
            }
        }

        static GitHubTransport(){EnsureTls();}

        // Standalone .NET Framework 4.8 executables compiled without an .exe.config default to TLS 1.0,
        // which GitHub immediately rejects with SecureChannelFailure. Enforce TLS 1.2 + TLS 1.3 globally.
        internal static void EnsureTls(){
            try{ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12|(SecurityProtocolType)12288;}
            catch{try{ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;}catch{}}
        }

        internal static string DescribeError(Exception ex){
            if(ex is GitHubAuthException)return ex.Message;
            if(ex is OperationCanceledException)return "连接超时，请检查网络或代理后重试";
            if(ex is WebException wex){
                switch(wex.Status){
                    case WebExceptionStatus.SecureChannelFailure:
                    case WebExceptionStatus.TrustFailure:
                        return "GitHub 安全连接（TLS）失败，请检查系统时间或代理证书";
                    case WebExceptionStatus.NameResolutionFailure:
                    case WebExceptionStatus.ProxyNameResolutionFailure:
                        return "无法解析 GitHub 域名，请检查网络或代理设置";
                    case WebExceptionStatus.ConnectFailure:
                    case WebExceptionStatus.ConnectionClosed:
                        return "无法连接 GitHub 服务器，请检查网络或系统代理";
                    case WebExceptionStatus.Timeout:
                    case WebExceptionStatus.RequestCanceled:
                        return "连接 GitHub 超时，请检查网络后重试";
                    default:
                        return "连接 GitHub 失败（"+wex.Status+"），请检查网络或代理";
                }
            }
            if(ex is IOException)return ex.Message;
            return "GitHub 登录失败，请检查网络或代理后重试";
        }

        static bool AllowedEndpoint(string url){
            if(!Uri.TryCreate(url,UriKind.Absolute,out var u))return false;
            if(u.Scheme=="https")return true;
            return u.Scheme=="http"&&(u.Host=="127.0.0.1"||u.Host=="localhost");
        }

        static async Task<Tuple<HttpStatusCode,string,string>> SendRaw(
            string method,string url,string token,string contentType,string body,string ifNoneMatch,CancellationToken cancel){
            EnsureTls();
            if(!AllowedEndpoint(url))throw new InvalidOperationException("Unsupported endpoint");
            cancel.ThrowIfCancellationRequested();
            bool webOAuth=url.StartsWith(WebBase.TrimEnd('/')+"/login/",StringComparison.OrdinalIgnoreCase);
            var req=(HttpWebRequest)WebRequest.Create(url);
            req.Method=method;
            req.UserAgent="FluxLine/1.0.0";
            req.Accept=webOAuth?"application/json":"application/vnd.github+json";
            if(!webOAuth)req.Headers["X-GitHub-Api-Version"]="2022-11-28";
            if(!string.IsNullOrEmpty(token))req.Headers[HttpRequestHeader.Authorization]="Bearer "+token;
            if(!string.IsNullOrEmpty(ifNoneMatch))req.Headers[HttpRequestHeader.IfNoneMatch]=ifNoneMatch;
            req.AllowAutoRedirect=false;req.PreAuthenticate=false;req.UseDefaultCredentials=false;
            req.ServicePoint.Expect100Continue=false;
            byte[] payload=body==null?null:Encoding.UTF8.GetBytes(body);
            if(payload!=null){
                req.ContentType=contentType;
                req.ContentLength=payload.Length;
            }
            using(var timer=CancellationTokenSource.CreateLinkedTokenSource(cancel))
            using(timer.Token.Register(req.Abort)){
                timer.CancelAfter(15000);
                if(payload!=null){
                    using(var s=await req.GetRequestStreamAsync().ConfigureAwait(false))
                        await s.WriteAsync(payload,0,payload.Length,timer.Token).ConfigureAwait(false);
                }
                HttpWebResponse resp;
                try{resp=(HttpWebResponse)await req.GetResponseAsync().ConfigureAwait(false);}
                catch(WebException ex)when(ex.Response is HttpWebResponse errResp){resp=errResp;}
                using(resp){
                    string etag=resp.Headers["ETag"]??"";
                    if(resp.StatusCode==HttpStatusCode.NotModified)
                        return Tuple.Create(resp.StatusCode,"",etag);
                    using(var reader=new StreamReader(resp.GetResponseStream(),Encoding.UTF8)){
                        var sb=new StringBuilder();
                        var buf=new char[8192];
                        int n;
                        while((n=await reader.ReadAsync(buf,0,buf.Length).ConfigureAwait(false))>0){
                            sb.Append(buf,0,n);
                            if(sb.Length>2*1024*1024)throw new InvalidDataException("Response too large");
                        }
                        return Tuple.Create(resp.StatusCode,sb.ToString(),etag);
                    }
                }
            }
        }

        internal static Task<GitHubDeviceCode> RequestDeviceCode(string clientId,CancellationToken cancel){
            return Task.Run(async ()=>{
                if(string.IsNullOrWhiteSpace(clientId))throw new InvalidOperationException("Missing OAuth Client ID");
                string form="client_id="+Uri.EscapeDataString(clientId.Trim())+"&scope=gist";
                var r=await SendRaw("POST",WebBase.TrimEnd('/')+"/login/device/code",null,
                    "application/x-www-form-urlencoded",form,null,cancel).ConfigureAwait(false);
                if(r.Item1!=HttpStatusCode.OK)throw new GitHubAuthException("无法获取 GitHub 授权码");
                var json=J.Parse(r.Item2);
                string dc=J.Str(json,"device_code"),uc=J.Str(json,"user_code"),uri=J.Str(json,"verification_uri");
                if(string.IsNullOrEmpty(dc)||string.IsNullOrEmpty(uc)||string.IsNullOrEmpty(uri))
                    throw new GitHubAuthException("GitHub 返回授权信息无效");
                return new GitHubDeviceCode(dc,uc,uri,J.Int(json,"interval",5),J.Int(json,"expires_in",900));
            },cancel);
        }

        internal static Task<string> PollDeviceToken(string clientId,GitHubDeviceCode code,CancellationToken cancel,SemaphoreSlim checkNow=null){
            return Task.Run(async ()=>{
                int delay=code.IntervalSec,netErrors=0;
                long deadline=Snapshot.Clock+code.ExpiresInSec*1000L;
                string form="client_id="+Uri.EscapeDataString(clientId.Trim())
                    +"&device_code="+Uri.EscapeDataString(code.DeviceCode)
                    +"&grant_type="+Uri.EscapeDataString("urn:ietf:params:oauth:grant-type:device_code");
                while(Snapshot.Clock<deadline){
                    if(checkNow!=null)await checkNow.WaitAsync(delay*1000,cancel).ConfigureAwait(false);
                    else await Task.Delay(delay*1000,cancel).ConfigureAwait(false);
                    Tuple<HttpStatusCode,string,string> r;
                    try{
                        r=await SendRaw("POST",WebBase.TrimEnd('/')+"/login/oauth/access_token",null,
                            "application/x-www-form-urlencoded",form,null,cancel).ConfigureAwait(false);
                    }catch(Exception ex) when(!(ex is OperationCanceledException)&&++netErrors<=4){
                        continue;
                    }
                    if(r.Item1!=HttpStatusCode.OK){
                        if((int)r.Item1>=500&&++netErrors<=4)continue;
                        throw new GitHubAuthException("GitHub 授权请求失败 ("+(int)r.Item1+")");
                    }
                    netErrors=0;
                    var json=J.Parse(r.Item2);
                    string tok=J.Str(json,"access_token");
                    if(GitHubSyncConfig.ValidToken(tok))return tok;
                    string err=J.Str(json,"error");
                    if(err=="authorization_pending")continue;
                    if(err=="slow_down"){delay+=5;continue;}
                    if(err=="access_denied")throw new GitHubAuthException("已取消 GitHub 授权");
                    if(err=="expired_token")throw new GitHubAuthException("授权码已过期，请重试");
                    throw new GitHubAuthException("GitHub 登录失败："+(err==""?"未知错误":err));
                }
                throw new GitHubAuthException("授权超时，请重试");
            },cancel);
        }

        internal static Task<GitHubSyncConfig> Connect(string token,CancellationToken cancel,string preferredGistId=null){
            return Task.Run(async ()=>{
                for(int attempt=0;;attempt++){
                    try{
                        return await ConnectOnce(token,cancel,preferredGistId).ConfigureAwait(false);
                    }catch(Exception ex) when(attempt==0&&!(ex is GitHubAuthException)&&!(ex is OperationCanceledException)){
                        await Task.Delay(1200,cancel).ConfigureAwait(false);
                    }
                }
            },cancel);
        }

        static async Task<GitHubSyncConfig> ConnectOnce(string token,CancellationToken cancel,string preferredGistId){
            token=(token??"").Trim();
            if(!GitHubSyncConfig.ValidToken(token))throw new GitHubAuthException("Token 格式无效，请粘贴完整的 GitHub Token");
            var u=await SendRaw("GET",ApiBase.TrimEnd('/')+"/user",token,null,null,null,cancel).ConfigureAwait(false);
            if(u.Item1==HttpStatusCode.Unauthorized||u.Item1==HttpStatusCode.Forbidden)
                throw new GitHubAuthException("GitHub Token 无效或缺少 gist 权限");
            if(u.Item1!=HttpStatusCode.OK)throw new IOException("无法连接 GitHub ("+(int)u.Item1+")");
            string user=J.Str(J.Parse(u.Item2),"login");
            if(!GitHubSyncConfig.ValidUser(user))throw new GitHubAuthException("无法识别 GitHub 用户名");

            string gistId="";
            if(GitHubSyncConfig.ValidGistId(preferredGistId)){
                var check=await SendRaw("GET",ApiBase.TrimEnd('/')+"/gists/"+preferredGistId,token,null,null,null,cancel).ConfigureAwait(false);
                if(check.Item1==HttpStatusCode.OK&&J.Obj(J.Parse(check.Item2),"files").ContainsKey(GitHubSyncConfig.GistFileName))
                    gistId=preferredGistId;
            }
            if(gistId==""){
                var list=await SendRaw("GET",ApiBase.TrimEnd('/')+"/gists?per_page=100",token,null,null,null,cancel).ConfigureAwait(false);
                if(list.Item1==HttpStatusCode.Unauthorized||list.Item1==HttpStatusCode.Forbidden)
                    throw new GitHubAuthException("Token 缺少 gist 权限，请勾选 gist 后重新生成");
                if(list.Item1!=HttpStatusCode.OK)throw new IOException("无法读取 GitHub Gist 列表 ("+(int)list.Item1+")");
                foreach(var item in J.Arr(J.Parse("{\"items\":"+list.Item2+"}"),"items")){
                    var g=item as D;if(g==null)continue;
                    if(J.Obj(g,"files").ContainsKey(GitHubSyncConfig.GistFileName)){
                        string id=J.Str(g,"id");
                        if(GitHubSyncConfig.ValidGistId(id)){gistId=id;break;}
                    }
                }
            }
            if(gistId==""){
                string initContent=J.Json(new D{
                    ["v"]=2,["online"]=true,["busy"]=false,["updatedAt"]=0,
                    ["heartbeatAt"]=Snapshot.Clock,["requested"]=0,["done"]=0,["result"]="",["html"]=""
                });
                string createBody=J.Json(new D{
                    ["description"]=GitHubSyncConfig.GistDescription,
                    ["public"]=false,
                    ["files"]=new D{[GitHubSyncConfig.GistFileName]=new D{["content"]=initContent}}
                });
                var created=await SendRaw("POST",ApiBase.TrimEnd('/')+"/gists",token,"application/json",createBody,null,cancel).ConfigureAwait(false);
                if(created.Item1==HttpStatusCode.Unauthorized||created.Item1==HttpStatusCode.Forbidden)
                    throw new GitHubAuthException("Token 缺少创建 Gist 权限，请勾选 gist 权限");
                if(created.Item1!=HttpStatusCode.Created&&created.Item1!=HttpStatusCode.OK)
                    throw new IOException("创建同步 Gist 失败 ("+(int)created.Item1+")");
                gistId=J.Str(J.Parse(created.Item2),"id");
            }
            return new GitHubSyncConfig(token,user,gistId);
        }

        static GitHubSyncReply ParseGistResponse(string body,string etag){
            var root=J.Parse(body);
            var file=J.Obj(J.Obj(root,"files"),GitHubSyncConfig.GistFileName);
            string content=J.Str(file,"content");
            var state=string.IsNullOrWhiteSpace(content)?new D():J.Parse(content);
            return new GitHubSyncReply{
                ETag=etag??"",
                UpdatedAt=(long)J.Num(state,"updatedAt"),
                Requested=(long)J.Num(state,"requested"),
                Done=(long)J.Num(state,"done"),
                Html=J.Str(state,"html")
            };
        }

        internal static Task<GitHubSyncReply> Sync(GitHubSyncConfig cfg,bool clear,D payload,string etag,CancellationToken cancel){
            return Task.Run(async ()=>{
                string url=ApiBase.TrimEnd('/')+"/gists/"+cfg.GistId;
                bool write=clear||payload.ContainsKey("html")||payload.ContainsKey("done")||
                    payload.ContainsKey("offline")||payload.ContainsKey("heartbeat")||J.Bool(payload,"forceWrite");
                if(!write){
                    var get=await SendRaw("GET",url,cfg.Token,null,null,etag,cancel).ConfigureAwait(false);
                    if(get.Item1==HttpStatusCode.NotModified)return new GitHubSyncReply{NotModified=true,ETag=etag??""};
                    if(get.Item1==HttpStatusCode.Unauthorized||get.Item1==HttpStatusCode.Forbidden)throw new GitHubAuthException("GitHub 登录已失效");
                    if(get.Item1==HttpStatusCode.NotFound)throw new GitHubGistMissingException();
                    if(get.Item1!=HttpStatusCode.OK)throw new IOException("GitHub 读取失败 ("+(int)get.Item1+")");
                    return ParseGistResponse(get.Item2,get.Item3);
                }

                // Read latest remote state first when writing (unless clearing) so we never drop a phone's refresh request.
                long remoteRequested=0,remoteDone=0,remoteUpdated=0;
                string existingHtml="";
                if(!clear){
                    var pre=await SendRaw("GET",url,cfg.Token,null,null,null,cancel).ConfigureAwait(false);
                    if(pre.Item1==HttpStatusCode.Unauthorized||pre.Item1==HttpStatusCode.Forbidden)throw new GitHubAuthException("GitHub 登录已失效");
                    if(pre.Item1==HttpStatusCode.NotFound)throw new GitHubGistMissingException();
                    if(pre.Item1==HttpStatusCode.OK){
                        var cur=ParseGistResponse(pre.Item2,pre.Item3);
                        remoteRequested=cur.Requested;remoteDone=cur.Done;remoteUpdated=cur.UpdatedAt;existingHtml=cur.Html;
                    }
                }
                long now=Snapshot.Clock;
                D next;
                if(clear){
                    next=new D{
                        ["v"]=2,["online"]=false,["busy"]=false,["updatedAt"]=0,
                        ["heartbeatAt"]=now,["requested"]=0,["done"]=0,["result"]="",["html"]=""
                    };
                }else{
                    bool hasHtml=payload.ContainsKey("html");
                    string html=hasHtml?J.Str(payload,"html"):existingHtml;
                    long updatedAt=hasHtml?now:remoteUpdated;
                    long done=payload.ContainsKey("done")?Math.Max(remoteDone,(long)J.Num(payload,"done")):remoteDone;
                    string result=payload.ContainsKey("result")?J.Str(payload,"result"):(hasHtml?"ok":"");
                    bool online=!J.Bool(payload,"offline");
                    next=new D{
                        ["v"]=2,["online"]=online,["busy"]=J.Bool(payload,"busy"),
                        ["updatedAt"]=updatedAt,["heartbeatAt"]=now,
                        ["requested"]=remoteRequested,["done"]=done,["result"]=result,["html"]=html
                    };
                }
                string patchBody=J.Json(new D{
                    ["files"]=new D{[GitHubSyncConfig.GistFileName]=new D{["content"]=J.Json(next)}}
                });
                var patch=await SendRaw("PATCH",url,cfg.Token,"application/json",patchBody,null,cancel).ConfigureAwait(false);
                if(patch.Item1==HttpStatusCode.Unauthorized||patch.Item1==HttpStatusCode.Forbidden)throw new GitHubAuthException("GitHub 登录已失效");
                if(patch.Item1==HttpStatusCode.NotFound)throw new GitHubGistMissingException();
                if(patch.Item1!=HttpStatusCode.OK)throw new IOException("GitHub 同步写入失败 ("+(int)patch.Item1+")");
                return ParseGistResponse(patch.Item2,patch.Item3);
            },cancel);
        }
    }
}
