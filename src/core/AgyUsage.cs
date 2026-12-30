using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using D = System.Collections.Generic.Dictionary<string,object>;

namespace FluxLine
{
    // Only the supported CLI interface is used. No account files, login automation,
    // prompt execution, shell, or raw output in the public API.
    internal static class AgyUsage
    {
        const int MaxText=32768;
        static readonly SemaphoreSlim Gate=new SemaphoreSlim(1,1);
        const string Update="请安装 Google 官方 Antigravity CLI 1.5.22 或更新版本，确认支持 agy usage。";
        const string Unavailable="未取得 Antigravity 额度。请在终端运行 agy usage，核对账号登录和网络。API Key 登录不支持此查询。";
        const string Invalid="未识别到有效额度，请在终端用 agy usage 核对输出。";
        static readonly Regex Model=new Regex(@"^(?:Gemini|Claude and GPT|Claude|GPT)(?: models?)?$",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly Regex Amount=new Regex(@"^(?:[0-9]{1,3}(?:\.[0-9]{1,4})?%|[0-9]{1,9})$");

        // Keep diagnostics, user identifiers and unknown fields out of telemetry.
        // The CLI returns group, window, remaining percent/count, optional UTC reset.
        internal static D Parse(string text) {
            if(string.IsNullOrWhiteSpace(text) || text.Length>MaxText)throw new FormatException(Invalid);
            var rows=new List<D>();
            var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var raw in text.Split('\n')) {
                if(raw.Length>512) continue;
                var parts=raw.TrimEnd('\r').Split('\t');
                if(parts.Length<3 || parts.Length>4) continue;
                string group=parts[0].Trim(), label=parts[1].Trim(), value=parts[2].Trim();
                if(!Model.IsMatch(group) || !Amount.IsMatch(value)) continue;
                string period;
                switch(label.ToLowerInvariant()) {
                    case "weekly limit remaining": period="week"; break;
                    case "five hour limit remaining":
                    case "five-hour limit remaining":
                    case "5 hour limit remaining": period="5h"; break;
                    case "daily limit remaining": period="day"; break;
                    case "monthly limit remaining": period="month"; break;
                    default: continue;
                }
                bool percent=value.EndsWith("%",StringComparison.Ordinal);
                decimal number=decimal.Parse(value.TrimEnd('%'),CultureInfo.InvariantCulture);
                if(percent && number>100) continue;
                long reset=0;
                if(parts.Length==4 && !string.IsNullOrWhiteSpace(parts[3])) {
                    DateTimeOffset dt;
                    if(!DateTimeOffset.TryParseExact(parts[3].Trim(),
                        new[]{"yyyy-MM-dd'T'HH:mm:ssK","yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK"},
                        CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out dt)
                        || dt.Year<2000 || dt.Year>2100) continue;
                    reset=dt.ToUnixTimeMilliseconds();
                }
                if(!seen.Add(group+"\t"+period) || rows.Count>=32) throw new FormatException(Invalid);
                rows.Add(new D {["group"]=group,["period"]=period,["remaining"]=number,
                    ["unit"]=percent?"%":"count",["resetAt"]=reset});
            }
            if(rows.Count==0) throw new FormatException(Invalid);
            return new D {["at"]=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),["rows"]=rows.ToArray()};
        }

        internal static bool Supported(string version, string help) {
            if(version==null || help==null || version.Length>1024 || help.Length>MaxText*2)return false;
            var match=Regex.Match(version.Trim(),@"^(?:(?:agy|Antigravity CLI)(?: version)?\s+)?v?([0-9]+\.[0-9]+\.[0-9]+)(?:[ +\-].*)?$",RegexOptions.IgnoreCase);
            Version v;
            return match.Success && Version.TryParse(match.Groups[1].Value, out v) &&
                v.CompareTo(new Version(1,5,22))>=0 &&
                Regex.IsMatch(help,@"(?m)^[ \t]*usage[ \t]+[^\r\n]+");
        }

        // Use only the install location under LocalAppData. Never search a
        // project folder or accept a caller-supplied executable/argument.
        internal static async Task<D> ReadAsync(CancellationToken ct) {
            ct.ThrowIfCancellationRequested();
            if(!Gate.Wait(0)) throw new InvalidOperationException("正在刷新 Antigravity 额度，请稍候。");
            try {
                return await Task.Run(()=>Query(ct),ct).ConfigureAwait(false);
            } catch(OperationCanceledException) {throw;}
            catch(QueryError) {throw;}
            catch(FormatException) {throw new QueryError(Invalid);}
            catch(Exception) {throw new QueryError(Unavailable);}
            finally { Gate.Release(); }
        }
        internal sealed class QueryError : Exception {
            internal readonly bool Retry;
            internal QueryError(string message,bool retry=false):base(message){Retry=retry;}
        }
        internal static ProcessStartInfo QueryInfo() {
            string local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if(string.IsNullOrEmpty(local) || !Path.IsPathRooted(local)) throw new QueryError(Update);
            var info=new ProcessStartInfo(Path.Combine(local,"agy","bin","agy.exe")) {
                UseShellExecute=false,WorkingDirectory=Environment.SystemDirectory,
                CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,
                RedirectStandardOutput=true,RedirectStandardError=true,RedirectStandardInput=true,
                StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8
            };
            info.EnvironmentVariables["NO_COLOR"]="1";
            // A detached agy updater can start its own visible console on Windows
            // (google-antigravity/antigravity-cli#942). Keep quota checks read-only.
            // Child process environment only. Normal CLI launches still update.
            info.EnvironmentVariables["AGY_CLI_DISABLE_AUTO_UPDATE"]="true";
            return info;
        }
        static D Query(CancellationToken ct) {
            var info=QueryInfo();
            string exe=info.FileName;
            if(!File.Exists(exe)) throw new QueryError(Update);
            // Prevent replacement during verification and execution.
            using(var file=File.Open(exe,FileMode.Open,FileAccess.Read,FileShare.Read)) {
                if(!TrustedCli.SignedBy(exe,"Google LLC")) throw new QueryError("未能验证 agy.exe 的 Google LLC 数字签名，已停止查询。");
                string version=Run(info,"--version",ct,5000);
                string help=Run(info,"--help",ct,5000);
                if(!Supported(version,help))throw new QueryError(Update);
                return Parse(Run(info,"usage",ct,45000));
            }
        }
        static async Task<string> ReadBounded(StreamReader stream) {
            var buffer=new char[1024];
            var text=new StringBuilder();
            int n;
            while((n=await stream.ReadAsync(buffer,0,buffer.Length).ConfigureAwait(false))>0) {
                if(n+text.Length>MaxText)throw new QueryError(Invalid);
                text.Append(buffer,0,n);
            }
            return text.ToString();
        }
        static string Run(ProcessStartInfo info,string command,CancellationToken ct,int timeoutMs) {
            ct.ThrowIfCancellationRequested();
            info.Arguments=command;
            using(var p=Process.Start(info)) {
                try {
                    p.StandardInput.Close();
                    var stdout=ReadBounded(p.StandardOutput);
                    var stderr=ReadBounded(p.StandardError);
                    var timer=Stopwatch.StartNew();
                    while(!p.HasExited || !stdout.IsCompleted || !stderr.IsCompleted) {
                        if(stdout.IsFaulted || stderr.IsFaulted) throw new QueryError(Invalid);
                        if(timer.ElapsedMilliseconds>=timeoutMs)throw new QueryError("查询 Antigravity 额度超时，请检查网络后重试。",true);
                        if(ct.WaitHandle.WaitOne(50))ct.ThrowIfCancellationRequested();
                    }
                    if(p.ExitCode!=0)throw new QueryError(command=="usage"?Unavailable:Update);
                    var output=stdout.GetAwaiter().GetResult();
                    var diagnostic=stderr.GetAwaiter().GetResult();
                    if(command=="--help")return output+"\n"+diagnostic;
                    if(command=="--version" && string.IsNullOrWhiteSpace(output))return diagnostic;
                    return output;
                } finally { try { if(!p.HasExited)p.Kill(); } catch { } }
            }
        }

    }

    internal static class TrustedCli {
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        struct FileInfoNative {
            public uint Size;
            [MarshalAs(UnmanagedType.LPWStr)]public string Path;
            public IntPtr Handle,KnownSubject;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct TrustData {
            public uint Size;
            public IntPtr Policy,Sip;
            public uint UI,Revocation,Choice;
            public IntPtr File;
            public uint Action;
            public IntPtr State,Url;
            public uint Flags,Context;
            public IntPtr Settings;
        }
        [DllImport("wintrust.dll",ExactSpelling=true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int WinVerifyTrust(IntPtr hwnd,ref Guid action,ref TrustData data);
        internal static bool SignedBy(string exe,string publisher) {
            var action=new Guid("00AAC56B-CD44-11D0-8CC2-00C04FC295EE");
            var file=new FileInfoNative { Size=(uint)Marshal.SizeOf(typeof(FileInfoNative)),Path=exe };
            var memory=Marshal.AllocHGlobal((int)file.Size);
            try {
                Marshal.StructureToPtr(file,memory,false);
                // WTD_UI_NONE, WTD_CHOICE_FILE, WTD_CACHE_ONLY_URL_RETRIEVAL.
                var data=new TrustData {Size=(uint)Marshal.SizeOf(typeof(TrustData)),UI=2,Choice=1,
                    File=memory,Flags=0x1000};
                if(WinVerifyTrust(new IntPtr(-1),ref action,ref data)!=0)return false;
                using(var cert=X509Certificate.CreateFromSignedFile(exe))
                using(var signer=new X509Certificate2(cert))
                    return signer.GetNameInfo(X509NameType.SimpleName,false)==publisher
                        && Regex.IsMatch(signer.Subject,@"(?:^|, )O="+Regex.Escape(
                            publisher.Contains(",")?"\""+publisher+"\"":publisher)+@"(?:,|$)");
            } catch {return false;}
            finally {Marshal.DestroyStructure(memory,typeof(FileInfoNative));Marshal.FreeHGlobal(memory);}
        }
    }
}
