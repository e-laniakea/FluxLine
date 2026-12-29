using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using D = System.Collections.Generic.Dictionary<string,object>;

namespace Laniakea
{
    internal static class AgyTests
    {
        static void Check(bool condition) {
            if(!condition)throw new Exception("Antigravity CLI quota check failed");
        }
        static void Invalid(string s) {
            try { AgyUsage.Parse(s); } catch(FormatException){return;}
            throw new Exception("Invalid CLI quota accepted");
        }
        internal static void Run() {
            const string switchName="AGY_CLI_DISABLE_AUTO_UPDATE";
            string before=Environment.GetEnvironmentVariable(switchName);
            var launch=AgyUsage.QueryInfo();
            Check(launch.FileName==Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "agy","bin","agy.exe") && launch.WorkingDirectory==Environment.SystemDirectory);
            Check(!launch.UseShellExecute && launch.CreateNoWindow && launch.WindowStyle==ProcessWindowStyle.Hidden);
            Check(launch.RedirectStandardInput && launch.RedirectStandardOutput && launch.RedirectStandardError);
            Check(launch.EnvironmentVariables[switchName]=="true" && Environment.GetEnvironmentVariable(switchName)==before);
            string help="Available subcommands:\r\n  usage          Show account quota usage\r\n";
            Check(AgyUsage.Supported("1.5.22",help));
            Check(AgyUsage.Supported("1.5.30\n",help));
            Check(!AgyUsage.Supported("1.5.1",help));
            Check(!AgyUsage.Supported("1.5.22","Usage of agy.exe:"));
            const string line="Gemini Models\tWeekly Limit Remaining\t94%\t2026-12-19T04:30:38Z";
            var result=AgyUsage.Parse("private@example.invalid\n"+line+
                "\r\nClaude and GPT models\tFive Hour Limit Remaining\t100%\t\r\n"+
                "Gemini Models\tFive Hour Limit Remaining\t15\t2026-12-12T15:28:17Z\n");
            Check(!J.Json(result).Contains("private") && J.Num(result,"at")>0);
            var rows=(D[])result["rows"];
            Check(rows.Length==3 && J.Num(rows[0],"remaining")==94 && J.Str(rows[0],"period")=="week" &&
                J.Num(rows[0],"resetAt")==new DateTimeOffset(2026,12,19,4,30,38,TimeSpan.Zero).ToUnixTimeMilliseconds());
            Check(J.Str(rows[1],"period")=="5h" && J.Num(rows[1],"resetAt")==0 && J.Str(rows[1],"unit")=="%");
            Check(J.Str(rows[2],"unit")=="count" && J.Num(rows[2],"remaining")==15);
            Invalid(line.Replace("94%","101%"));
            Invalid(line.Replace("94%","-1"));
            Invalid(line.Replace("Gemini Models","private@example.invalid"));
            Invalid(line+"\n"+line);
            Invalid(new string('a',32769));
            bool cancelled=false;
            try {AgyUsage.ReadAsync(new CancellationToken(true)).GetAwaiter().GetResult();}
            catch(OperationCanceledException){cancelled=true;}
            Check(cancelled);
            Console.WriteLine("OK  agy quiet launch, child-only updater opt-out, version/usage gates, TSV, timestamps, privacy filtering and cancellation");
        }
#if AGY_TEST
        static void Main(string[] args) {
            Run();
            if(args.Length>0 && args[0]=="--live") {
                var q=AgyUsage.ReadAsync(CancellationToken.None).GetAwaiter().GetResult();
                Console.WriteLine("Live: "+J.Arr(q,"rows").Length+" rows");
            }
        }
#endif
    }
}
