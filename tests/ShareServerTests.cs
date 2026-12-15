using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
namespace Laniakea {
    internal static class ShareServerTests {
        static string Request(Uri address,string path,string method="GET",string host=null){
            using(var client=new TcpClient()){
                client.ReceiveTimeout=5000;
                client.Connect(IPAddress.Loopback,address.Port);
                var stream=client.GetStream();
                var req=Encoding.ASCII.GetBytes(method+" "+path+" HTTP/1.1\r\nHost: "+(host??address.Authority)+"\r\nConnection: close\r\n\r\n");
                stream.Write(req,0,req.Length);
                using(var sr=new StreamReader(stream,Encoding.UTF8))return sr.ReadToEnd();
            }
        }
        static void Require(bool ok){if(!ok)throw new Exception("Private dashboard boundary");}
        internal static void Run(){
            var nic=new ShareServer.Local{Ip=IPAddress.Parse("192.168.7.8"),Mask=IPAddress.Parse("255.255.255.0")};
            Require(nic.Allows(IPAddress.Parse("192.168.7.36"))&&!nic.Allows(IPAddress.Parse("192.168.8.4"))&&
                !nic.Allows(IPAddress.Parse("8.8.8.8"))&&!nic.Allows(IPAddress.IPv6Loopback)&&!ShareServer.Private(IPAddress.Loopback));
            Require(!ShareServer.Private(IPAddress.Parse("172.32.0.1"))&&ShareServer.Private(IPAddress.Parse("172.31.1.1")));
            int reads=0;
            Uri url;
            using(var server=ShareServer.LocalTest(()=>"同步 "+(++reads))){
                url=new Uri(server.Address);
                string path=url.AbsolutePath;
                Require(path.Length==34&&path.EndsWith("/")&&url.IsLoopback);
                Require(Request(url,"/").Contains("404")&&Request(url,path,"POST").Contains("404")&&
                    Request(url,path,"GET","other.example").Contains("404")&&Request(url,path+"extra").Contains("404")&&reads==0);
                string ok=Request(url,path);
                Require(ok.Contains("200 OK")&&ok.Contains("no-store")&&ok.Contains("no-referrer")&&ok.EndsWith("同步 1"));
                Require(Request(url,path).EndsWith("同步 2")&&!Request(url,path,"HEAD").Contains("同步"));
            }
            bool closed=false;
            try{Request(url,url.AbsolutePath);}catch(SocketException){closed=true;}
            Require(closed);
            using(var next=ShareServer.LocalTest(()=>"ok"))Require(new Uri(next.Address).AbsolutePath!=url.AbsolutePath);
            Console.WriteLine("OK  private dashboard loopback, network mask, read-only link, no-store, shutdown and rotation");
        }
    }
}
