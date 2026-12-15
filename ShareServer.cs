using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Laniakea {
    // A short-lived, read-only view. Never accept a file name, URL or command from a client.
    internal sealed class ShareServer : IDisposable {
        internal sealed class Local {
            internal IPAddress Ip,Mask;
            internal string Label;
            internal bool Default;
            internal bool Allows(IPAddress remote){
                if(IPAddress.IsLoopback(Ip))return remote.Equals(Ip);
                if(!Private(remote)||!Private(Ip))return false;
                var a=Ip.GetAddressBytes();var b=remote.GetAddressBytes();var m=Mask.GetAddressBytes();
                if(m.Length!=4||m[0]==0)return false;
                for(int i=0;i<4;i++)if(((a[i]^b[i])&m[i])!=0)return false;
                return true;
            }
        }
        internal static bool Private(IPAddress ip){
            if(ip==null||ip.AddressFamily!=AddressFamily.InterNetwork)return false;
            var a=ip.GetAddressBytes();
            return a[0]==10||a[0]==192&&a[1]==168||a[0]==172&&a[1]>=16&&a[1]<=31;
        }
        internal static Local[] Networks(){
            var list=new List<Local>();
            try{
                foreach(var adapter in NetworkInterface.GetAllNetworkInterfaces()){
                    if(adapter.OperationalStatus!=OperationalStatus.Up)continue;
                    var kind=adapter.NetworkInterfaceType;
                    if(kind!=NetworkInterfaceType.Wireless80211&&kind!=NetworkInterfaceType.Ethernet&&
                       kind!=NetworkInterfaceType.GigabitEthernet&&kind!=NetworkInterfaceType.FastEthernetT)continue;
                    try{
                        var props=adapter.GetIPProperties();
                        bool gateway=props.GatewayAddresses.Any(g=>g.Address.AddressFamily==AddressFamily.InterNetwork&&!g.Address.Equals(IPAddress.Any));
                        foreach(var a in props.UnicastAddresses){
                            if(!Private(a.Address)||a.IPv4Mask==null||a.IPv4Mask.Equals(IPAddress.Any))continue;
                            list.Add(new Local {Ip=a.Address,Mask=a.IPv4Mask,Label=adapter.Name,Default=gateway});
                        }
                    }catch(NetworkInformationException){}
                }
            }catch(NetworkInformationException){}
            return list.OrderByDescending(n=>n.Default).ToArray();
        }
        readonly Local local;
        readonly TcpListener listener;
        readonly string host,path;
        readonly Func<string> snapshot;
        readonly HashSet<TcpClient> clients=new HashSet<TcpClient>();
        volatile bool stopped;
        internal string Address=>stopped?"":"http://"+host+path;
        internal static ShareServer Start(Local n,Func<string> render){
            if(n==null||!Private(n.Ip)||!n.Allows(n.Ip)||
               !Networks().Any(x=>x.Ip.Equals(n.Ip)&&x.Mask.Equals(n.Mask)))throw new InvalidOperationException();
            return new ShareServer(n,render);
        }
        internal static ShareServer LocalTest(Func<string> render){
            return new ShareServer(new Local{Ip=IPAddress.Loopback},render);
        }
        ShareServer(Local n,Func<string> render){
            local=n;snapshot=render;
            byte[] bytes=new byte[16];
            using(var rng=RandomNumberGenerator.Create())rng.GetBytes(bytes);
            path="/"+BitConverter.ToString(bytes).Replace("-","").ToLowerInvariant()+"/";
            listener=new TcpListener(n.Ip,0){ExclusiveAddressUse=true};
            listener.Start(8);
            host=listener.LocalEndpoint.ToString();
            _=Task.Run(Listen);
        }
        async Task Listen(){
            try{
                while(!stopped){
                    var client=await listener.AcceptTcpClientAsync().ConfigureAwait(false);
                    lock(clients){
                        if(stopped||clients.Count>=5||!local.Allows(((IPEndPoint)client.Client.RemoteEndPoint).Address)){
                            client.Close();continue;
                        }
                        clients.Add(client);
                    }
                    _=Task.Run(()=>Serve(client));
                }
            }catch(Exception){Dispose();}
        }
        bool Accept(string header,out bool head){
            var lines=header.Split(new[]{"\r\n"},StringSplitOptions.None);
            head=lines[0]=="HEAD "+path+" HTTP/1.1";
            if(!head&&lines[0]!="GET "+path+" HTTP/1.1")return false;
            bool ok=false;
            for(int i=1;i<lines.Length&&lines[i]!="";i++){
                int k=lines[i].IndexOf(':');
                if(k<1||char.IsWhiteSpace(lines[i][0]))return false;
                string name=lines[i].Substring(0,k).Trim();
                if(name.Equals("Host",StringComparison.OrdinalIgnoreCase)){
                    if(ok||lines[i].Substring(k+1).Trim()!=host)return false;
                    ok=true;
                }
                if(name.Equals("Transfer-Encoding",StringComparison.OrdinalIgnoreCase))return false;
            }
            return ok;
        }
        void Serve(TcpClient client){
            try{
                using(client)
                using(var timeout=new Timer(_=>client.Close(),null,5500,Timeout.Infinite))
                using(var stream=client.GetStream()){
                    var bytes=new byte[8192];
                    int count=0;
                    string header;
                    do{
                        int n=stream.Read(bytes,count,bytes.Length-count);
                        if(n==0)return;
                        count+=n;header=Encoding.ASCII.GetString(bytes,0,count);
                    }while(header.IndexOf("\r\n\r\n",StringComparison.Ordinal)<0);
                    bool head;
                    bool valid=Accept(header,out head)&&!stopped;
                    string page=valid?snapshot():null;
                    if(stopped)return;
                    byte[] content=Encoding.UTF8.GetBytes(page??"Not found");
                    byte[] reply=Encoding.ASCII.GetBytes("HTTP/1.1 "+(page==null?"404 Not Found":"200 OK")+
                        "\r\nContent-Type: text/html; charset=utf-8\r\nConnection: close\r\nCache-Control: no-store, private\r\n"+
                        "Content-Security-Policy: default-src 'none'; style-src 'unsafe-inline'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'\r\n"+
                        "Referrer-Policy: no-referrer\r\nX-Content-Type-Options: nosniff\r\nX-Frame-Options: DENY\r\n"+
                        "Content-Length: "+content.Length+"\r\n\r\n");
                    stream.Write(reply,0,reply.Length);
                    if(!head&&!stopped)stream.Write(content,0,content.Length);
                }
            }catch(Exception){/* Closed connection, timeout or UI shutdown. */}
            finally{lock(clients)clients.Remove(client);}
        }
        public void Dispose(){
            lock(clients){
                if(stopped)return;
                stopped=true;listener.Stop();
                foreach(var c in clients)c.Close();
                clients.Clear();
            }
        }
    }
}
