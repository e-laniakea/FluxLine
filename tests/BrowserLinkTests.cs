using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Laniakea {
    internal static class BrowserLinkTests {
        static void WaitFor(Task task){
            if(Task.WhenAny(task,Task.Delay(6000)).GetAwaiter().GetResult()!=task)
                throw new TimeoutException("Browser link loopback timed out");
        }
        static void ReadExact(Stream input,byte[] buffer){
            int offset=0;
            while(offset<buffer.Length){
                int n=input.Read(buffer,offset,buffer.Length-offset);
                if(n==0)throw new EndOfStreamException("Unexpected host EOF");
                offset+=n;
            }
        }
        static void ExpectFrame(Stream input,string expected){
            var read=Task.Run(()=>{
                var header=new byte[4];
                ReadExact(input,header);
                int count=BitConverter.ToInt32(header,0);
                if(count!=Encoding.UTF8.GetByteCount(expected))throw new Exception("Native message byte count");
                var data=new byte[count];
                ReadExact(input,data);
                if(Encoding.UTF8.GetString(data)!=expected)throw new Exception("Native request mismatch");
            });
            WaitFor(read);
            read.GetAwaiter().GetResult();
        }
        static void Reply(Stream output,string json){
            var data=Encoding.UTF8.GetBytes(json);
            var header=BitConverter.GetBytes(data.Length);
            // Exercise fragmented headers and payloads without a browser.
            output.Write(header,0,2);
            output.Flush();
            output.Write(header,2,2);
            output.Write(data,0,1);
            output.Flush();
            output.Write(data,1,data.Length-1);
            output.Flush();
        }
        internal static void Run(){
            string app=typeof(BrowserLinkTests).Assembly.Location;
            if(!string.Equals(Path.GetFileName(app),"Check.exe",StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Expected the isolated Check.exe test runner");
            string hostPath=Path.Combine(Path.GetDirectoryName(app),"host-check","Check.exe");
            if(System.Reflection.AssemblyName.GetAssemblyName(hostPath).Name!="Check")
                throw new InvalidOperationException("Host must use the isolated test pipe");
            ProcessStartInfo ChromeLaunch(string origin)=>new ProcessStartInfo(hostPath,origin+" --parent-window=0"){
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,
                WorkingDirectory=Path.GetDirectoryName(hostPath)
            };
            var start=ChromeLaunch(ChromeSetup.Origin);
            using(var link=new BrowserLink()){
                const string read="{\"v\":1,\"type\":\"getSettings\",\"id\":\"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\"}";
                const string save="{\"v\":1,\"type\":\"saveSettings\",\"id\":\"bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb\",\"sources\":3,\"paused\":false,\"intervalMinutes\":25,\"deploy\":true}";
                const string refresh="{\"v\":1,\"type\":\"refresh\",\"id\":\"cccccccccccccccccccccccccccccccc\"}";
                const string account="{\"v\":1,\"type\":\"openAccount\",\"id\":\"dddddddddddddddddddddddddddddddd\"}";
                string Settings(string command)=>"{\"v\":1,\"type\":\"settings\",\"id\":\""+J.Str(J.Parse(command),"id")+
                    "\",\"version\":\""+LocalRelease.Current.ToString(3)+"\",\"independent\":true,\"configured\":true,\"sources\":3,\"paused\":false,\"codex\":true,\"agy\":false,\"busy\":false,\"error\":\"\",\"intervalMinutes\":25,\"lastAt\":0,\"nextAt\":0,\"result\":\"\"}";
                var saving=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                var late=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                int calls=0;
                link.Control=command=>{
                    Interlocked.Increment(ref calls);
                    if(command==save)return saving.Task;
                    if(command==refresh)return late.Task;
                    if(command!=read&&command!=account)throw new Exception("Unexpected control message");
                    return Task.FromResult(Settings(command));
                };
                link.Start();
                using(var wrong=Process.Start(ChromeLaunch("chrome-extension://aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa/"))){
                    try{
                        if(!wrong.WaitForExit(4000)||link.Connected||wrong.StandardOutput.BaseStream.ReadByte()!=-1)
                            throw new Exception("Unrecognized extension origin accepted");
                    }finally{
                        if(!wrong.HasExited)wrong.Kill();
                    }
                }
                using(var host=Process.Start(start)){
                    try{
                        if(!SpinWait.SpinUntil(()=>link.Connected||host.HasExited,6000)||!link.Connected)
                            throw new Exception("Native test host could not connect");
                        Stream fromHost=host.StandardOutput.BaseStream,toHost=host.StandardInput.BaseStream;
                        if(link.HasGrants)throw new Exception("Legacy extension unexpectedly enabled");
                        Reply(toHost,"{\"v\":1,\"capability\":\"grants\"}");
                        if(!SpinWait.SpinUntil(()=>link.HasGrants,2000))throw new Exception("Extension capabilities");
                        Reply(toHost,account); // Rejected before the silent-tabs handshake.
                        Reply(toHost,read);
                        ExpectFrame(fromHost,Settings(read));
                        if(Volatile.Read(ref calls)!=1)throw new Exception("A legacy peer requested the account panel");
                        try{
                            link.Exchange("{}",CancellationToken.None).GetAwaiter().GetResult();
                            throw new Exception("Legacy extension could open a window");
                        }catch(IOException){}
                        Reply(toHost,"{\"v\":1,\"capability\":\"silentTabs\",\"windowAvailable\":false}");
                        if(!SpinWait.SpinUntil(()=>link.SilentTabs,2000)||link.WindowAvailable)
                            throw new Exception("Windowless handshake ignored");
                        Reply(toHost,account.Replace("}",",\"url\":\"https://example.invalid/\"}"));
                        Reply(toHost,account.Replace("}",",\"sources\":0}"));
                        Reply(toHost,account);
                        ExpectFrame(fromHost,Settings(account));
                        if(Volatile.Read(ref calls)!=2||link.WindowAvailable)
                            throw new Exception("Account panel must use an argument-free control without opening a window");
                        Reply(toHost,"{\"v\":1,\"capability\":\"windowReady\"}");
                        if(!SpinWait.SpinUntil(()=>link.WindowAvailable,2000))throw new Exception("Window did not become ready");
                        for(int i=1;i<=2;i++){
                            string request="{\"id\":"+i+",\"query\":\"额度\"}";
                            string response="{\"id\":"+i+",\"result\":\"第 "+i+" 次读取\"}";
                            using(var timeout=new CancellationTokenSource(6000)){
                                var reply=link.Exchange(request,timeout.Token);
                                ExpectFrame(fromHost,request);
                                if(i==1){
                                    long lastSignal=link.WindowSignal;
                                    Reply(toHost,"{\"v\":1,\"capability\":\"windowClosed\"}");
                                    Reply(toHost,"{\"v\":1,\"capability\":\"windowReady\"}");
                                    if(!SpinWait.SpinUntil(()=>link.WindowSignal>=lastSignal+2&&link.WindowAvailable,2000)||reply.IsCompleted)
                                        throw new Exception("Status notice consumed a quota reply");
                                    Reply(toHost,read.Replace("getSettings","unknown"));
                                    Reply(toHost,read.Replace("\"v\":1","\"v\":2"));
                                    Reply(toHost,read.Replace("aaaaaaaa","AAAAAAAA"));
                                    Reply(toHost,read);
                                    ExpectFrame(fromHost,Settings(read));
                                    if(reply.IsCompleted||Volatile.Read(ref calls)!=3)throw new Exception("Control consumed quota response");
                                }else{
                                    Reply(toHost,save);
                                    if(!SpinWait.SpinUntil(()=>Volatile.Read(ref calls)==4,2000))throw new Exception("Save not received");
                                }
                                Reply(toHost,response);
                                WaitFor(reply);
                                if(reply.GetAwaiter().GetResult()!=response)throw new Exception("Native response mismatch");
                                if(i==2){
                                    // The read loop must process the quota reply before save completes.
                                    saving.SetResult(Settings(save));
                                    ExpectFrame(fromHost,Settings(save));
                                }
                            }
                        }
                        using(var cancel=new CancellationTokenSource()){
                            const string request="{\"id\":3}";
                            var reply=link.Exchange(request,cancel.Token);
                            ExpectFrame(fromHost,request);
                            Reply(toHost,refresh);
                            if(!SpinWait.SpinUntil(()=>Volatile.Read(ref calls)==5,2000))throw new Exception("Refresh not received");
                            cancel.Cancel();
                            WaitFor(reply);
                            try{
                                reply.GetAwaiter().GetResult();
                                throw new Exception("Browser link did not cancel");
                            }catch(OperationCanceledException){}
                            if(link.Connected||!host.WaitForExit(4000)||host.ExitCode!=0)
                                throw new Exception("Native test host still connected after cancellation");
                        }
                    }finally{
                        // This child is exclusively the test runner's own loopback host.
                        if(!host.HasExited){
                            link.Dispose();
                            try{host.StandardInput.Close();}catch(IOException){}
                            if(!host.WaitForExit(4500)&&!host.HasExited)host.Kill();
                        }
                    }
                }
                using(var next=Process.Start(start)){
                    try{
                        if(!SpinWait.SpinUntil(()=>link.Connected||next.HasExited,6000)||!link.Connected)
                            throw new Exception("Native host reconnect failed");
                        if(link.HasGrants||link.SilentTabs||link.WindowAvailable)throw new Exception("Previous permissions carried into a new session");
                        late.SetResult(Settings(refresh));
                        Reply(next.StandardInput.BaseStream,read);
                        ExpectFrame(next.StandardOutput.BaseStream,Settings(read));
                        next.StandardInput.Close();
                        if(!next.WaitForExit(4000)||next.ExitCode!=0)throw new Exception("Host did not exit on browser EOF");
                    }finally{
                        if(!next.HasExited){link.Dispose();if(!next.WaitForExit(4500)&&!next.HasExited)next.Kill();}
                    }
                }
            }
            Console.WriteLine("OK  WinExe host, origin guard, parameterless account panel, UTF-8 quota/settings interleaving, cancellation, reconnect and stale reply isolation");
        }
    }
}
