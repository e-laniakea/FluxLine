using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace Laniakea {
    // Headless Chrome (--headless=new --remote-debugging-pipe) auto-de-elevates
    // and exits when spawned by an Administrator process, severing inherited pipes.
    // Drop excess UAC elevation cleanly to the desktop shell's standard user token.
    internal static class ProcessElevation {
        internal const string GuardArg="--no-de-elevate";

        internal static bool IsElevated(){
            try{
                using(var identity=WindowsIdentity.GetCurrent())
                    return TokenInt(identity.Token,20)!=0; // TokenElevation
            }catch{return false;}
        }
        internal static bool IsSplitElevated(){
            try{
                using(var identity=WindowsIdentity.GetCurrent())
                    return TokenInt(identity.Token,18)==2; // TokenElevationTypeFull
            }catch{return false;}
        }
        static int TokenInt(IntPtr token,int infoClass){
            return GetTokenInformation(token,infoClass,out int value,4,out _)?value:0;
        }
        static string Quote(string arg){
            if(string.IsNullOrEmpty(arg))return "\"\"";
            if(arg.IndexOfAny(new[]{' ','\t','\n','\v','"'})<0)return arg;
            string escaped=arg.Replace("\\\"","\\\\\"").Replace("\"","\\\"");
            if(escaped.EndsWith("\\",StringComparison.Ordinal))escaped+="\\";
            return "\""+escaped+"\"";
        }
        internal static string BuildArgs(string[] args){
            var parts=new List<string>();
            if(args!=null){
                foreach(string arg in args){
                    if(string.IsNullOrEmpty(arg)||string.Equals(arg,GuardArg,StringComparison.OrdinalIgnoreCase))continue;
                    parts.Add(Quote(arg));
                }
            }
            parts.Add(GuardArg);
            return string.Join(" ",parts);
        }
        internal static bool TryRelaunchUnelevated(string[] args){
            if(args!=null&&Array.Exists(args,a=>string.Equals(a,GuardArg,StringComparison.OrdinalIgnoreCase)))return false;
            if(!IsSplitElevated())return false;
            IntPtr shellProc=IntPtr.Zero,shellToken=IntPtr.Zero,primaryToken=IntPtr.Zero;
            try{
                IntPtr shellWnd=GetShellWindow();
                if(shellWnd==IntPtr.Zero)return false;
                GetWindowThreadProcessId(shellWnd,out uint shellPid);
                if(shellPid==0)return false;
                shellProc=OpenProcess(0x1000,false,shellPid); // PROCESS_QUERY_LIMITED_INFORMATION
                if(shellProc==IntPtr.Zero)return false;
                if(!OpenProcessToken(shellProc,0x0002|0x0008,out shellToken))return false; // TOKEN_DUPLICATE | TOKEN_QUERY
                if(TokenInt(shellToken,18)==2)return false; // shell itself is elevated
                if(!DuplicateTokenEx(shellToken,0x018B,IntPtr.Zero,2,1,out primaryToken))return false;
                string exe=typeof(ProcessElevation).Assembly.Location;
                if(string.IsNullOrEmpty(exe)||!File.Exists(exe))return false;
                string cmdLine=Quote(exe)+" "+BuildArgs(args);
                var si=new StartupInfo{cb=Marshal.SizeOf(typeof(StartupInfo))};
                if(!CreateProcessWithTokenW(primaryToken,0,exe,cmdLine,0,IntPtr.Zero,Path.GetDirectoryName(exe),ref si,out var pi))
                    return false;
                CloseHandle(pi.thread);
                CloseHandle(pi.process);
                return true;
            }catch{return false;}
            finally{
                if(primaryToken!=IntPtr.Zero)CloseHandle(primaryToken);
                if(shellToken!=IntPtr.Zero)CloseHandle(shellToken);
                if(shellProc!=IntPtr.Zero)CloseHandle(shellProc);
            }
        }

        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        struct StartupInfo {
            public int cb;
            public string reserved,desktop,title;
            public int x,y,width,height,xCountChars,yCountChars,fillAttribute,flags;
            public short showWindow,cbReserved2;
            public IntPtr lpReserved2,stdInput,stdOutput,stdError;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct ProcessInfo {public IntPtr process,thread;public uint processId,threadId;}

        [DllImport("user32.dll")] static extern IntPtr GetShellWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd,out uint processId);
        [DllImport("kernel32.dll",SetLastError=true)] static extern IntPtr OpenProcess(uint access,bool inherit,uint pid);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
        [DllImport("advapi32.dll",SetLastError=true)] static extern bool OpenProcessToken(IntPtr process,uint access,out IntPtr token);
        [DllImport("advapi32.dll",SetLastError=true)] static extern bool GetTokenInformation(IntPtr token,int infoClass,out int info,int len,out int needed);
        [DllImport("advapi32.dll",SetLastError=true)] static extern bool DuplicateTokenEx(IntPtr token,uint access,IntPtr attrs,int impLevel,int tokenType,out IntPtr dup);
        [DllImport("advapi32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern bool CreateProcessWithTokenW(IntPtr token,uint logonFlags,string appName,string cmdLine,uint flags,IntPtr env,string dir,ref StartupInfo si,out ProcessInfo pi);
    }
}
