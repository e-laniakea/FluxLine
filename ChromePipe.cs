using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;
using D=System.Collections.Generic.Dictionary<string,object>;

namespace Laniakea {
    // One application-owned, headless Chrome per batch, multiplexed across up to
    // several background tabs over one anonymous CDP pipe. Never connect to a
    // listening endpoint, find a running browser or operate on a numeric PID.
    internal sealed class ChromePipe : IDisposable {
        internal sealed class PageError:IOException {
            internal readonly string Method;
            internal readonly int Code;
            internal PageError(string method,int code):base("页面加载期间发生变化"){Method=method;Code=code;}
        }
        sealed class PendingCall {
            internal readonly string Method,Session;
            internal readonly TaskCompletionSource<D> Done=new TaskCompletionSource<D>(TaskCreationOptions.RunContinuationsAsynchronously);
            internal PendingCall(string method,string session){Method=method;Session=session;}
        }
        readonly AnonymousPipeServerStream commands,replies;
        readonly SafeProcessHandle child;
        SafeWaitHandle job;
        readonly SemaphoreSlim writeGate=new SemaphoreSlim(1,1);
        readonly ConcurrentDictionary<int,PendingCall> pending=new ConcurrentDictionary<int,PendingCall>();
        readonly Thread reader;
        static readonly Encoding Utf8=new UTF8Encoding(false,true);
        static readonly byte[] CloseCommand=Utf8.GetBytes("{\"id\":999999,\"method\":\"Browser.close\",\"params\":{}}\0");
        const int MaxFrame=1024*1024;
        int sequence,disposed;

        internal ChromePipe(string executable,string profileDirectory){
            if(!Local(executable)||!string.Equals(Path.GetFileName(executable),"chrome.exe",StringComparison.OrdinalIgnoreCase)||
                 !File.Exists(executable)||(File.GetAttributes(executable)&FileAttributes.ReparsePoint)!=0)
                throw new IOException("未找到可用的 Chrome 程序");
            if(!Local(profileDirectory)||!Directory.Exists(profileDirectory)||
                Path.GetFileName(profileDirectory)!="LaniakeaQuotaProfile")
                throw new IOException("需要独立额度目录");
            for(var d=new DirectoryInfo(profileDirectory);d!=null;d=d.Parent){
                if((d.Attributes&FileAttributes.ReparsePoint)!=0||d.Name.Equals("User Data",StringComparison.OrdinalIgnoreCase))
                    throw new IOException("无法使用此额度目录");
            }
            string profile=Path.Combine(profileDirectory,"Default");
            if(Directory.Exists(profile)&&(File.GetAttributes(profile)&FileAttributes.ReparsePoint)!=0)
                throw new IOException("无法使用链接目录");
            try{
                commands=new AnonymousPipeServerStream(PipeDirection.Out,HandleInheritability.Inheritable,65536);
                replies=new AnonymousPipeServerStream(PipeDirection.In,HandleInheritability.Inheritable,65536);
                child=Launch(executable,profileDirectory,commands.ClientSafePipeHandle.DangerousGetHandle(),
                    replies.ClientSafePipeHandle.DangerousGetHandle(),out job);
                commands.DisposeLocalCopyOfClientHandle();
                replies.DisposeLocalCopyOfClientHandle();
                reader=new Thread(ReadLoop){IsBackground=true,Name="LaniakeaChromePipe"};
                reader.Start();
            }catch{
                Dispose();
                throw;
            }
        }
        static bool Local(string path)=>!string.IsNullOrWhiteSpace(path)&&path.Length>3&&path[1]==':'&&
            path[2]=='\\'&&path.IndexOf('"')<0&&path.IndexOf(':',2)<0&&Path.GetFullPath(path)==path;

        static SafeProcessHandle Launch(string exe,string folder,IntPtr input,IntPtr output,out SafeWaitHandle job){
            const uint ExtendedStartup=0x00080000,NoConsole=0x08000000,CreateSuspended=0x00000004;
            var handles=new IntPtr(0x00020002); // PROC_THREAD_ATTRIBUTE_HANDLE_LIST
            string pipes=checked((uint)input.ToInt64()).ToString(CultureInfo.InvariantCulture)+","+
                checked((uint)output.ToInt64()).ToString(CultureInfo.InvariantCulture);
            string deElevate=ProcessElevation.IsElevated()?" --do-not-de-elevate":"";
            var cmd=new StringBuilder("\""+exe+"\" --headless=new --remote-debugging-pipe --remote-debugging-io-pipes="+pipes+
                " --user-data-dir=\""+folder+"\" --no-first-run --no-default-browser-check --disable-background-mode"+
                " --disable-background-networking --disable-component-update --disable-sync"+deElevate+
                " --disable-extensions --window-size=1360,930 --mute-audio about:blank");
            IntPtr size=IntPtr.Zero,values=IntPtr.Zero;
            InitializeProcThreadAttributeList(IntPtr.Zero,1,0,ref size);
            if(size.ToInt64()<=0)throw LaunchError();
            var list=Marshal.AllocHGlobal(size);
            bool initialized=false;
            SafeWaitHandle jobHandle=null;
            try{
                initialized=InitializeProcThreadAttributeList(list,1,0,ref size);
                if(!initialized)throw LaunchError();
                values=Marshal.AllocHGlobal(2*IntPtr.Size);
                Marshal.WriteIntPtr(values,input);
                Marshal.WriteIntPtr(values,IntPtr.Size,output);
                if(!UpdateProcThreadAttribute(list,0,handles,values,new IntPtr(2*IntPtr.Size),IntPtr.Zero,IntPtr.Zero))
                    throw LaunchError();
                var startup=new StartupInfoEx{cb=Marshal.SizeOf(typeof(StartupInfoEx)),attributes=list};
                if(!CreateProcessW(exe,cmd,IntPtr.Zero,IntPtr.Zero,true,ExtendedStartup|NoConsole|CreateSuspended,
                    IntPtr.Zero,Path.GetDirectoryName(exe),ref startup,out var pi))throw LaunchError();
                try{
                    jobHandle=CreateJobObjectW(IntPtr.Zero,null);
                    var limits=new JobExtendedLimit{LimitFlags=0x00002000}; // KILL_ON_JOB_CLOSE
                    if(jobHandle==null||jobHandle.IsInvalid||
                       !SetInformationJobObject(jobHandle,9,ref limits,Marshal.SizeOf(typeof(JobExtendedLimit)))||
                       !AssignProcessToJobObject(jobHandle,pi.process)){
                        jobHandle?.Dispose();
                        jobHandle=null;
                    }
                    ResumeThread(pi.thread);
                    job=jobHandle;
                    jobHandle=null;
                    return new SafeProcessHandle(pi.process,true);
                }catch{
                    jobHandle?.Dispose();
                    TerminateProcessHandle(pi.process,1);
                    CloseHandle(pi.process);
                    throw;
                }finally{CloseHandle(pi.thread);}
            }finally{
                if(initialized)DeleteProcThreadAttributeList(list);
                Marshal.FreeHGlobal(values);
                Marshal.FreeHGlobal(list);
            }
        }
        static IOException LaunchError()=>new IOException("无法启动独立额度查询 ("+Marshal.GetLastWin32Error()+")");

        void FailAll(Exception error){
            foreach(var kv in pending)
                if(pending.TryRemove(kv.Key,out var call))call.Done.TrySetException(error);
        }
        void ReadLoop(){
            var chunk=new byte[16384];
            int start=0,end=0;
            try{
                while(Volatile.Read(ref disposed)==0){
                    D answer=null;
                    using(var frame=new MemoryStream()){
                        for(;;){
                            if(start==end){
                                start=0;
                                end=replies.Read(chunk,0,chunk.Length);
                                if(end==0)throw new EndOfStreamException();
                            }
                            int zero=Array.IndexOf(chunk,(byte)0,start,end-start);
                            int until=zero<0?end:zero;
                            if(frame.Length+until-start>MaxFrame)throw new InvalidDataException();
                            frame.Write(chunk,start,until-start);
                            start=until;
                            if(zero<0)continue;
                            start++;
                            if(frame.Length>0){
                                answer=J.Parse(Utf8.GetString(frame.GetBuffer(),0,(int)frame.Length));
                                break;
                            }
                        }
                    }
                    if(answer==null||!answer.ContainsKey("id"))continue;
                    int id=J.Int(answer,"id");
                    if(!pending.TryRemove(id,out var call))continue;
                    if(J.Str(answer,"sessionId")!=call.Session){
                        call.Done.TrySetException(new IOException("独立额度响应不匹配"));
                        continue;
                    }
                    if(answer.ContainsKey("error")){
                        call.Done.TrySetException(new PageError(call.Method,J.Int(J.Obj(answer,"error"),"code")));
                        continue;
                    }
                    if(!answer.TryGetValue("result",out var result)||!(result is D value)){
                        call.Done.TrySetException(new IOException("独立额度请求未完成"));
                        continue;
                    }
                    call.Done.TrySetResult(value);
                }
            }catch{
                FailAll(new IOException("独立额度查询未响应"));
            }
        }

        internal async Task<D> Call(string method,D args,string session,CancellationToken token){
            token.ThrowIfCancellationRequested();
            if(Volatile.Read(ref disposed)!=0)throw new ObjectDisposedException(nameof(ChromePipe));
            string sid=session??"";
            int id=Interlocked.Increment(ref sequence);
            var call=new PendingCall(method,sid);
            pending[id]=call;
            var message=new D{["id"]=id,["method"]=method,["params"]=args??new D()};
            if(sid.Length>0)message["sessionId"]=sid;
            byte[] data=Utf8.GetBytes(J.Json(message)+"\0");
            if(data.Length>MaxFrame){
                pending.TryRemove(id,out _);
                throw new InvalidDataException();
            }
            try{
                await writeGate.WaitAsync(token).ConfigureAwait(false);
                try{
                    if(Volatile.Read(ref disposed)!=0)throw new ObjectDisposedException(nameof(ChromePipe));
                    commands.Write(data,0,data.Length);
                }finally{writeGate.Release();}
            }catch(OperationCanceledException){
                pending.TryRemove(id,out _);
                throw;
            }catch(ObjectDisposedException){
                pending.TryRemove(id,out _);
                throw;
            }catch{
                pending.TryRemove(id,out _);
                throw new IOException("独立额度查询未响应");
            }

            using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(token)){
                deadline.CancelAfter(45000);
                using(deadline.Token.Register(()=>{
                    if(pending.TryRemove(id,out var c)){
                        if(token.IsCancellationRequested)c.Done.TrySetCanceled(token);
                        else c.Done.TrySetException(new TimeoutException());
                    }
                })){
                    return await call.Done.Task.ConfigureAwait(false);
                }
            }
        }
        void Abort(){
            try{
                if(child!=null&&!child.IsClosed&&WaitForSingleObject(child,0)==258)TerminateProcess(child,1);
            }catch(ObjectDisposedException){}
        }
        public void Dispose(){
            if(Interlocked.Exchange(ref disposed,1)!=0)return;
            FailAll(new ObjectDisposedException(nameof(ChromePipe)));
            if(writeGate.Wait(200)){
                try{commands?.Write(CloseCommand,0,CloseCommand.Length);}catch{}
                finally{writeGate.Release();}
            }else Abort();
            commands?.Dispose();
            replies?.Dispose();
            if(child!=null){
                if(WaitForSingleObject(child,1500)==258){
                    Abort();
                    WaitForSingleObject(child,500);
                }
                child.Dispose();
            }
            job?.Dispose();
        }

        [StructLayout(LayoutKind.Sequential)]
        struct JobExtendedLimit {
            public long PerUserTimeLimit,PerJobTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinWorkingSet,MaxWorkingSet;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass,SchedulingClass;
            public ulong IoReadOps,IoWriteOps,IoOtherOps,IoReadBytes,IoWriteBytes,IoOtherBytes;
            public UIntPtr ProcessMemoryLimit,JobMemoryLimit,PeakProcessMemory,PeakJobMemory;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct StartupInfoEx {
            public int cb;
            public IntPtr reserved,desktop,title;
            public int x,y,width,height,cols,rows,fill,flags;
            public short show,reservedLength;
            public IntPtr reservedBytes,stdin,stdout,stderr,attributes;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct ProcessInfo {public IntPtr process,thread;public uint processId,threadId;}
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool InitializeProcThreadAttributeList(IntPtr list,int count,int flags,ref IntPtr size);
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool UpdateProcThreadAttribute(IntPtr list,int flags,IntPtr key,IntPtr value,IntPtr bytes,IntPtr old,IntPtr returned);
        [DllImport("kernel32.dll")]
        static extern void DeleteProcThreadAttributeList(IntPtr list);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true,SetLastError=true)]
        static extern bool CreateProcessW(string exe,StringBuilder command,IntPtr processSecurity,IntPtr threadSecurity,
            bool inherit,uint flags,IntPtr environment,string directory,ref StartupInfoEx startup,out ProcessInfo info);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll")] static extern uint ResumeThread(IntPtr thread);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern SafeWaitHandle CreateJobObjectW(IntPtr attributes,string name);
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool SetInformationJobObject(SafeWaitHandle job,int infoClass,ref JobExtendedLimit info,int length);
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool AssignProcessToJobObject(SafeWaitHandle job,IntPtr process);
        [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(SafeProcessHandle process,uint timeout);
        [DllImport("kernel32.dll")] static extern bool TerminateProcess(SafeProcessHandle process,uint exitCode);
        [DllImport("kernel32.dll",EntryPoint="TerminateProcess")]
        static extern bool TerminateProcessHandle(IntPtr process,uint exitCode);
    }
}
