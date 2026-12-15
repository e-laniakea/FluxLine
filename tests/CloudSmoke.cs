using System;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using D=System.Collections.Generic.Dictionary<string,object>;
namespace Laniakea {
    // Explicit live test against a freshly staged worker only. This never reads the
    // active user's board or account. Refuse second use on a non-empty deployment.
    internal static class CloudSmoke {
        static void Check(bool ok,string name){if(!ok)throw new Exception(name);}
        static async Task<D> Request(CloudKeys cfg,string suffix,string bearer,int expected=200){
            var req=(HttpWebRequest)WebRequest.Create(cfg.Origin+suffix);
            req.AllowAutoRedirect=false;req.Timeout=15000;
            if(bearer!=null)req.Headers[HttpRequestHeader.Authorization]="Bearer "+bearer;
            if(suffix!="/v1/state"){
                req.Method="POST";req.ContentType="application/json";req.ContentLength=2;
                using(var s=await req.GetRequestStreamAsync()){s.WriteByte(123);s.WriteByte(125);}
            }
            HttpWebResponse reply;
            try{reply=(HttpWebResponse)await req.GetResponseAsync();}
            catch(WebException error)when(error.Response!=null){reply=(HttpWebResponse)error.Response;}
            using(reply){
                Check((int)reply.StatusCode==expected,"Cloud response "+(int)reply.StatusCode+" expected "+expected);
                using(var reader=new StreamReader(reply.GetResponseStream(),Encoding.UTF8))return J.Parse(await reader.ReadToEndAsync());
            }
        }
        internal static int Run(string root){
            string path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Laniakea","3.6");
            if(File.Exists(Path.Combine(path,CloudKeys.FileName)))throw new Exception("Already active, no live test permitted");
            File.Copy(Path.Combine(path,"cloud-pending.dpapi"),Path.Combine(root,CloudKeys.FileName));
            var cfg=CloudKeys.Load(root);
            var auth=CloudKeys.B64(cfg.Key("read"));
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            var fake=new TrialServices();
            new Preferences(root).Save(Sources.All,false);
            int code=1;
            using(var show=new EventWaitHandle(false,EventResetMode.AutoReset))
            using(var tray=new Tray(root,show,fake.Create(Snapshot.Clock))){
                app.Startup+=async(s,e)=>{
                    bool owned=false;
                    try{
                        await Request(cfg,"/v1/state",null,401);
                        await Request(cfg,"/v1/clear",auth,401);
                        await Request(cfg,"/v1/state",cfg.Writer,401);
                        var initial=await Request(cfg,"/v1/state",auth);
                        Check(!J.Bool(initial,"online")&&J.Num(initial,"updatedAt")==0&&J.Str(initial,"blob")=="","Only fresh test boards allowed");
                        owned=true;
                        Console.WriteLine("OK  HTTPS production role separation, no anonymous access");
                        tray.Start(false,true);
                        async Task<D> Until(Func<D,bool> done){
                            for(int i=0;i<30;i++){
                                await Task.Delay(1700);
                                var info=await Request(cfg,"/v1/state",auth);
                                if(done(info))return info;
                            }
                            throw new Exception("Cloud test timeout");
                        }
                        var first=await Until(x=>J.Str(x,"blob").Length>100&&!J.Bool(x,"busy"));
                        Check(fake.Chats==1&&fake.Clis==1&&fake.Requests.Count==13,"Initial readings");
                        fake.Credits="558";
                        var refresh=await Request(cfg,"/v1/refresh",auth);
                        long id=(long)J.Num(refresh,"requested");
                        Check(id>0,"No job");
                        var second=await Until(x=>J.Num(x,"done")==id);
                        Check(J.Str(second,"result")=="ok"&&J.Num(second,"updatedAt")>J.Num(first,"updatedAt")&&
                            J.Str(first,"blob")!=J.Str(second,"blob")&&fake.Chats==2&&fake.Clis==2&&fake.Requests.Count==26,"New complete reading");
                        Console.WriteLine("OK  phone refresh triggered all 4 enabled sources, 13 page reads, encrypted result and new timestamp");
                        await tray.CloudOffline();
                        var offline=await Request(cfg,"/v1/state",auth);
                        Check(!J.Bool(offline,"online")&&J.Str(offline,"blob")==J.Str(second,"blob")&&
                            J.Num(offline,"updatedAt")==J.Num(second,"updatedAt"),"Offline result");
                        await Request(cfg,"/v1/refresh",auth,409);
                        Console.WriteLine("OK  offline retains last encrypted snapshot and timestamp; refresh is rejected");
                        code=0;
                    }catch(Exception ex){Console.WriteLine("FAIL "+ex.GetType().Name+" "+(ex.GetType()==typeof(Exception)?ex.Message:"transport error"));}
                    finally{
                        if(owned)try{
                            await tray.CloudOffline();
                            await CloudTransport.Post(cfg,true,new D(),CancellationToken.None);
                            Check(J.Str(await Request(cfg,"/v1/state",auth),"blob")=="","Cleanup");
                            Console.WriteLine("OK  test snapshot cleared");
                        }catch{code=1;Console.WriteLine("FAIL cleanup");}
                        app.Shutdown();
                    }
                };
                app.Run();
            }
            return code;
        }
    }
}
