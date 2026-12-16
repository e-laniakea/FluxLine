using System;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using D=System.Collections.Generic.Dictionary<string,object>;

namespace Laniakea {
    internal sealed class CloudKeys {
        internal const string FileName="cloud-v1.dpapi";
        readonly string seed;
        internal readonly string Origin,Writer;
        internal string Link=>Origin+"/#"+seed;
        internal static string B64(byte[] b)=>Convert.ToBase64String(b).TrimEnd('=').Replace('+','-').Replace('/','_');
        internal byte[] Key(string label){
            using(var sha=SHA256.Create())return sha.ComputeHash(Encoding.UTF8.GetBytes("laniakea-v1:"+label+":"+seed));
        }
        internal CloudKeys(string origin,string seed,string writer){
            if(!Regex.IsMatch(origin,@"\Ahttps://[a-z0-9][a-z0-9-]{0,62}\.[a-z0-9][a-z0-9-]{0,62}\.workers\.dev\z")||
                !Regex.IsMatch(seed,@"\A[A-Za-z0-9_-]{43}\z")||!Regex.IsMatch(writer,@"\A[A-Za-z0-9_-]{43}\z")||writer==seed)
                throw new FormatException();
            Origin=origin;this.seed=seed;Writer=writer;
        }
        internal static CloudKeys Load(string dir){
            var path=Path.Combine(dir,FileName);
            if(!File.Exists(path))return null;
            if(new FileInfo(path).Length>8192)throw new FormatException();
            var raw=ProtectedData.Unprotect(File.ReadAllBytes(path),null,DataProtectionScope.CurrentUser);
            try{
                var cfg=J.Parse(Encoding.UTF8.GetString(raw));
                return new CloudKeys(J.Str(cfg,"origin"),J.Str(cfg,"seed"),J.Str(cfg,"writer"));
            }finally{Array.Clear(raw,0,raw.Length);}
        }
        // Encrypt-then-MAC with separate keys. The worker only sees the sealed HTML
        // and two hashes of independent reader and writer capabilities.
        internal string Seal(string html){
            var data=Encoding.UTF8.GetBytes(html);
            if(data.Length>690000)throw new InvalidDataException();
            using(var aes=Aes.Create()){
                aes.Key=Key("enc");aes.GenerateIV();aes.Mode=CipherMode.CBC;aes.Padding=PaddingMode.PKCS7;
                using(var transform=aes.CreateEncryptor())
                using(var mac=new HMACSHA256(Key("mac"))){
                    var body=transform.TransformFinalBlock(data,0,data.Length);
                    var message=new byte[1+16+body.Length+32];
                    message[0]=1;
                    Buffer.BlockCopy(aes.IV,0,message,1,16);
                    Buffer.BlockCopy(body,0,message,17,body.Length);
                    Buffer.BlockCopy(mac.ComputeHash(message,0,message.Length-32),0,message,message.Length-32,32);
                    return B64(message);
                }
            }
        }
    }
    internal sealed class CloudConflict : Exception {}
    internal static class CloudTransport {
        internal static Task<D> Post(CloudKeys keys,bool clear,D payload,CancellationToken cancel){
            return Task.Run(async ()=>{
                cancel.ThrowIfCancellationRequested();
                var url=keys.Origin+(clear?"/v1/clear":"/v1/sync");
                var req=(HttpWebRequest)WebRequest.Create(url);
                req.Method="POST";req.ContentType="application/json";req.UserAgent="Laniakea/3.6.11";
                req.Headers[HttpRequestHeader.Authorization]="Bearer "+keys.Writer;
                req.AllowAutoRedirect=false;req.PreAuthenticate=false;req.UseDefaultCredentials=false;
                req.ServicePoint.Expect100Continue=false;
                var bytes=Encoding.UTF8.GetBytes(J.Json(payload));req.ContentLength=bytes.Length;
                using(var timer=CancellationTokenSource.CreateLinkedTokenSource(cancel))
                using(timer.Token.Register(req.Abort)){
                    timer.CancelAfter(14000);
                    try{
                        using(var stream=await req.GetRequestStreamAsync().ConfigureAwait(false))
                            await stream.WriteAsync(bytes,0,bytes.Length,timer.Token).ConfigureAwait(false);
                        using(var response=(HttpWebResponse)await req.GetResponseAsync().ConfigureAwait(false)){
                            if(response.StatusCode!=HttpStatusCode.OK||response.ContentLength>8192||
                               !response.ContentType.StartsWith("application/json",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException();
                            using(var reader=new StreamReader(response.GetResponseStream(),Encoding.UTF8)){
                                var chars=new char[8193];
                                int n=await reader.ReadBlockAsync(chars,0,chars.Length).ConfigureAwait(false);
                                if(n>=chars.Length)throw new InvalidDataException();
                                var json=J.Parse(new string(chars,0,n));
                                if(clear?!J.Bool(json,"ok"):!json.ContainsKey("requested")||!json.ContainsKey("done"))throw new InvalidDataException();
                                return json;
                            }
                        }
                    }catch(WebException ex){
                        using(var error=ex.Response as HttpWebResponse){
                            if(error!=null&&error.StatusCode==HttpStatusCode.Conflict)throw new CloudConflict();
                            throw;
                        }
                    }
                }
            },cancel);
        }
    }
}
