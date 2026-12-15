using System;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace Laniakea {
    internal interface IQuotaLink:IDisposable {
        bool Connected {get;}
        bool HasGrants {get;}
        bool SilentTabs {get;}
        bool WindowAvailable {get;}
        long WindowSignal {get;}
        Func<string,Task<string>> Control {get;set;}
        void Start();
        Task<string> Exchange(string json,CancellationToken token);
    }
    internal sealed class BrowserLink : IQuotaLink {
        const int MaxBytes=740*1024;
        const string Hello="{\"bridge\":\"Laniakea.v36\"}";
        static readonly UTF8Encoding Utf8=new UTF8Encoding(false,true);
        static readonly SecurityIdentifier User=CurrentUser();
        // Check.exe and its child host must never attach to a live tray session.
        static readonly string Name="Laniakea.Browser.v36."+User.Value+
            (typeof(BrowserLink).Assembly.GetName().Name=="Check"?".Check":"");
        readonly object gate=new object();
        readonly SemaphoreSlim serial=new SemaphoreSlim(1,1);
        // Hold the writer for one frame only. A browser command may require
        // a quota round trip before its own reply can be produced.
        readonly SemaphoreSlim writer=new SemaphoreSlim(1,1);
        NamedPipeServerStream current;
        TaskCompletionSource<string> pending;
        bool started,ready,stopped,grants;
        public bool HasGrants {get{lock(gate)return ready&&!stopped&&grants;}}
        bool silent,available;
        long signal;
        public bool SilentTabs {get{lock(gate)return ready&&!stopped&&silent;}}
        public bool WindowAvailable {get{lock(gate)return ready&&!stopped&&silent&&available;}}
        public long WindowSignal {get{lock(gate)return signal;}}
        public Func<string,Task<string>> Control {get;set;}

        static SecurityIdentifier CurrentUser(){
            using(var identity=WindowsIdentity.GetCurrent())return identity.User;
        }
        static NamedPipeServerStream NewServer(){
            var acl=new PipeSecurity();
            acl.SetAccessRuleProtection(true,false);
            acl.SetOwner(User);
            acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid,null),
                PipeAccessRights.FullControl,AccessControlType.Deny));
            acl.AddAccessRule(new PipeAccessRule(User,PipeAccessRights.FullControl,AccessControlType.Allow));
            return new NamedPipeServerStream(Name,PipeDirection.InOut,1,PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous,8192,8192,acl);
        }

        // Windows native messaging uses an unsigned little-endian byte count.
        static byte[] Frame(string json){
            if(string.IsNullOrEmpty(json)||json.Length>MaxBytes)throw new InvalidDataException();
            int size=Utf8.GetByteCount(json);
            if(size>MaxBytes)throw new InvalidDataException();
            var frame=new byte[4+size];
            BitConverter.GetBytes(size).CopyTo(frame,0);
            Utf8.GetBytes(json,0,json.Length,frame,4);
            return frame;
        }
        static async Task Fill(Stream stream,byte[] bytes){
            for(int offset=0;offset<bytes.Length;){
                int n=await stream.ReadAsync(bytes,offset,bytes.Length-offset).ConfigureAwait(false);
                if(n==0)throw new EndOfStreamException();
                offset+=n;
            }
        }
        static async Task<string> Receive(Stream stream){
            var header=new byte[4];
            await Fill(stream,header).ConfigureAwait(false);
            int size=BitConverter.ToInt32(header,0);
            if(size<=0||size>MaxBytes)throw new InvalidDataException();
            var bytes=new byte[size];
            await Fill(stream,bytes).ConfigureAwait(false);
            return Utf8.GetString(bytes);
        }
        static async Task Relay(Stream input,Stream output){
            while(true){
                var frame=Frame(await Receive(input).ConfigureAwait(false));
                await output.WriteAsync(frame,0,frame.Length).ConfigureAwait(false);
                await output.FlushAsync().ConfigureAwait(false);
            }
        }

        // Run only after Main has checked the fixed extension origin. The handshake
        // stays on the local pipe. Chrome sees only native messaging JSON frames.
        internal static void Host(){
            try {
                using(var client=new NamedPipeClientStream(".",Name,PipeDirection.InOut,
                        PipeOptions.Asynchronous,TokenImpersonationLevel.Identification)){
                    client.Connect(4000);
                    if(!User.Equals(client.GetAccessControl().GetOwner(typeof(SecurityIdentifier))))return;
                    byte[] hello=Frame(Hello);
                    client.Write(hello,0,hello.Length);
                    // Either EOF ends the host. Never wait for a second blocked stdin read.
                    var inbound=Task.Run(()=>Relay(Console.OpenStandardInput(),client));
                    var outbound=Task.Run(()=>Relay(client,Console.OpenStandardOutput()));
                    var done=Task.WhenAny(inbound,outbound).GetAwaiter().GetResult();
                    done.GetAwaiter().GetResult();
                }
            }catch(Exception){ /* Never put diagnostics on Chrome's stdout channel. */ }
        }

        public bool Connected {get{lock(gate)return ready&&!stopped;}}
        public void Start(){
            lock(gate){
                if(stopped)throw new ObjectDisposedException(nameof(BrowserLink));
                if(started)return;
                started=true;
                Task.Run(Listen);
            }
        }
        async Task Listen(){
            while(true){
                NamedPipeServerStream pipe=null;
                try{
                    lock(gate){
                        if(stopped)return;
                        current=pipe=NewServer();
                    }
                    await pipe.WaitForConnectionAsync().ConfigureAwait(false);
                    // Impersonation identifies the writer of the last packet read.
                    using(var timeout=new CancellationTokenSource(5000))
                    using(timeout.Token.Register(()=>Drop(pipe))){
                        if(await Receive(pipe).ConfigureAwait(false)!=Hello)continue;
                        bool same=false;
                        pipe.RunAsClient(()=>{
                            using(var peer=WindowsIdentity.GetCurrent(true))
                                same=peer!=null&&User.Equals(peer.User);
                        });
                        if(!same)continue;
                    }
                    lock(gate){
                        if(stopped||current!=pipe)continue;
                        ready=true;
                    }
                    // Keep reading quota results even while a settings change
                    // waits for the dispatcher. Bound the work per connection.
                    int controls=0;
                    while(true){
                        string response=await Receive(pipe).ConfigureAwait(false);
                        var message=J.Parse(response);
                        if(message.ContainsKey("type")){
                            string type=J.Str(message,"type"),id=J.Str(message,"id");
                            if(response.Length>2048||!message.TryGetValue("v",out var version)||!Equals(version,1)||
                                (type!="getSettings"&&type!="saveSettings"&&type!="refresh"&&type!="openAccount")||
                                (type=="openAccount"&&(message.Count!=3||!SilentTabs))||
                                !Guid.TryParseExact(id,"N",out var key)||id!=key.ToString("N"))continue;
                            var handler=Control;
                            if(handler==null)continue;
                            if(Interlocked.Increment(ref controls)>8)break;
                            _=Respond(pipe,response,handler,()=>Interlocked.Decrement(ref controls));
                            continue;
                        }
                        lock(gate){
                            if(current!=pipe)break;
                            if(response.Length<128&&message.ContainsKey("capability")&&!message.ContainsKey("id")&&
                                message.TryGetValue("v",out var v)&&Equals(v,1)){
                                // Status notifications may interleave with an outstanding
                                // quota response. They never consume the response slot.
                                string cap=J.Str(message,"capability");
                                if(cap=="grants")grants=true;
                                else if(cap=="silentTabs"&&message.TryGetValue("windowAvailable",out var value)&&value is bool exists){
                                    silent=true;available=exists;signal++;
                                }else if(silent&&(cap=="windowReady"||cap=="windowClosed")){
                                    available=cap=="windowReady";signal++;
                                }
                                continue;
                            }
                            if(pending==null)break;
                            pending.TrySetResult(response);
                            pending=null;
                        }
                    }
                }catch(Exception){ /* An invalid frame or a closed port ends this session. */ }
                finally{if(pipe!=null)Drop(pipe);}
                await Task.Delay(150).ConfigureAwait(false);
            }
        }

        async Task Respond(NamedPipeServerStream pipe,string request,Func<string,Task<string>> handler,Action complete){
            try{
                lock(gate)if(stopped||current!=pipe||!ready)return;
                var response=await handler(request).ConfigureAwait(false);
                using(var timeout=new CancellationTokenSource(8000))
                using(timeout.Token.Register(()=>Drop(pipe))){
                    await WriteFrame(pipe,Frame(response),timeout.Token).ConfigureAwait(false);
                }
            }catch(Exception){Drop(pipe);}
            finally{complete();}
        }
        async Task WriteFrame(NamedPipeServerStream pipe,byte[] frame,CancellationToken token){
            await writer.WaitAsync(token).ConfigureAwait(false);
            try{
                // A late response must never be delivered to the new profile
                // or browser process after an extension reload.
                lock(gate)if(stopped||current!=pipe||!ready)throw new IOException();
                await pipe.WriteAsync(frame,0,frame.Length,token).ConfigureAwait(false);
            }finally{writer.Release();}
        }

        public async Task<string> Exchange(string json,CancellationToken token){
            var frame=Frame(json);
            await serial.WaitAsync(token).ConfigureAwait(false);
            try{
                // Start the page timeout after acquiring the slot. A cold billing
                // page must never consume another page's navigation deadline.
                using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(token)){
                    timeout.CancelAfter(J.Str(J.Parse(json),"page")=="grants"?81000:39000);
                    return await Transact(frame,timeout.Token).ConfigureAwait(false);
                }
            }finally{serial.Release();}
        }
        async Task<string> Transact(byte[] frame,CancellationToken token){
                NamedPipeServerStream pipe;
                var reply=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                lock(gate){
                    if(stopped||!ready||!silent||!available)throw new IOException("暂无后台查询窗口。");
                    pipe=current;
                    pending=reply;
                }
                using(token.Register(()=>Drop(pipe))){
                    try{
                        await WriteFrame(pipe,frame,token).ConfigureAwait(false);
                        string result=await reply.Task.ConfigureAwait(false);
                        token.ThrowIfCancellationRequested();
                        if(result==null)throw new IOException("浏览器连接已关闭。");
                        return result;
                    }catch{
                        Drop(pipe);
                        token.ThrowIfCancellationRequested();
                        throw;
                    }
                }
        }

        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool CancelIoEx(SafePipeHandle handle,IntPtr request);
        void Drop(NamedPipeServerStream pipe){
            lock(gate){
                if(current!=pipe)return;
                current=null; ready=false; grants=false;silent=false;available=false;signal++;
                pending?.TrySetResult(null);
                pending=null;
            }
            // Cancel outstanding overlapped reads, including WaitForConnection.
            try{CancelIoEx(pipe.SafePipeHandle,IntPtr.Zero);}catch(InvalidOperationException){}
            pipe.Dispose();
        }
        public void Dispose(){
            NamedPipeServerStream pipe;
            lock(gate){stopped=true;pipe=current;}
            if(pipe!=null)Drop(pipe);
        }
    }
}
