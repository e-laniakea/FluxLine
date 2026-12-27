using System;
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
    // One application-owned, headless Chrome per batch. Never connect to a
    // listening endpoint, find a running browser or operate on a numeric PID.
    internal sealed class ChromePipe : IDisposable {
        // A complete, correlated negative reply leaves the pipe usable. A lost
        // document must not be confused with a broken stream or a failed launch.
        internal sealed class PageError:IOException {
            internal readonly string Method;
            internal readonly int Code;
            internal PageError(string method,int code):base("页面加载期间发生变化"){Method=method;Code=code;}
        }
        readonly AnonymousPipeServerStream commands,replies;
        readonly SafeProcessHandle child;
        SafeWaitHandle job;
        readonly SemaphoreSlim gate=new SemaphoreSlim(1,1);
        readonly byte[] chunk=new byte[16384];
        static readonly Encoding Utf8=new UTF8Encoding(false,true);
        static readonly byte[] CloseCommand=Utf8.GetBytes("{\"id\":999999,\"method\":\"Browser.close\",\"params\":{}}\0");
        const int MaxFrame=1024*1024;
        int start,end,sequence,disposed;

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
            }catch{
                Dispose();
                throw;
            }
        }
        static bool Local(string path)=>!string.IsNullOrWhiteSpace(path)&&path.Length>3&&path[1]==':'&&
            path[2]=='\\'&&path.IndexOf('"')<0&&path.IndexOf(':',2)<0&&Path.GetFullPath(path)==path;

        // Chrome expects inherited read and write HANDLEs in that order, as
        // decimal uint32 values. Only these two handles cross the process boundary.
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

        // The protocol uses NUL-delimited UTF-8. Multiple messages can arrive
        // in one read, and one message can span many reads, even mid-character.
        D Read(){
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
                    if(frame.Length>0)return J.Parse(Utf8.GetString(frame.GetBuffer(),0,(int)frame.Length));
                }
            }
        }
        D Exchange(string method,D args,string session,CancellationToken token){
            token.ThrowIfCancellationRequested();
            int id=++sequence;
            var message=new D{["id"]=id,["method"]=method,["params"]=args??new D()};
            if(!string.IsNullOrEmpty(session))message["sessionId"]=session;
            var data=Utf8.GetBytes(J.Json(message)+"\0");
            if(data.Length>MaxFrame)throw new InvalidDataException();
            commands.Write(data,0,data.Length);
            for(;;){
                token.ThrowIfCancellationRequested();
                var answer=Read();
                if(!answer.ContainsKey("id"))continue; // asynchronous event
                if(J.Int(answer,"id")!=id||J.Str(answer,"sessionId")!=(session??""))
                    throw new IOException("独立额度响应不匹配");
                if(answer.ContainsKey("error"))
                    throw new PageError(method,J.Int(J.Obj(answer,"error"),"code"));
                if(!answer.TryGetValue("result",out var result)||!(result is D value))
                    throw new IOException("独立额度请求未完成");
                return value;
            }
        }
        internal async Task<D> Call(string method,D args,string session,CancellationToken token){
            await gate.WaitAsync(token).ConfigureAwait(false);
            try{
                if(Volatile.Read(ref disposed)!=0)throw new ObjectDisposedException(nameof(ChromePipe));
                using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(token))
                using(deadline.Token.Register(Abort)){
                    deadline.CancelAfter(45000);
                    try{
                        var result=await Task.Run(()=>Exchange(method,args,session,deadline.Token)).ConfigureAwait(false);
                        deadline.Token.ThrowIfCancellationRequested();
                        return result;
                    }catch(PageError){token.ThrowIfCancellationRequested();throw;}
                    catch(Exception){
                        token.ThrowIfCancellationRequested();
                        if(deadline.IsCancellationRequested)throw new TimeoutException();
                        // The JSON parser may include page content in its errors.
                        throw new IOException("独立额度查询未响应");
                    }
                }
            }finally{gate.Release();}
        }
        void Abort(){
            try{
                // Terminating this exact child unblocks a synchronous pipe read
                // or write. Never terminate an independently started browser.
                if(child!=null&&!child.IsClosed&&WaitForSingleObject(child,0)==258)TerminateProcess(child,1);
            }catch(ObjectDisposedException){}
        }
        public void Dispose(){
            if(Interlocked.Exchange(ref disposed,1)!=0)return;
            // Closing the command stream signals Chrome to shut down gracefully.
            // If a request is still in flight, interrupt its blocking I/O first.
            if(gate.CurrentCount==0)Abort();
            else{
                try{commands?.Write(CloseCommand,0,CloseCommand.Length);}catch{}
            }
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
