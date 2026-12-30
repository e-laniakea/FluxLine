using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using D=System.Collections.Generic.Dictionary<string,object>;

namespace FluxLine {
    // Compiled only by the isolated test runner. All services and secrets are synthetic.
    internal sealed partial class Tray {
        internal static async Task TestBackground(string root) {
            string dir=Directory.CreateDirectory(Path.Combine(root,"background")).FullName;
            var fake=new TrialServices();
            var services=fake.Create(Snapshot.Clock);
            int clears=0,uploads=0;
            new Preferences(dir).Save(Sources.Google|Sources.Agy,false);
            using(var signal=new EventWaitHandle(false,EventResetMode.AutoReset))
            using(var tray=new Tray(dir,signal,services)){
                tray.cloud=new GitHubSyncConfig("gho_"+new string('a',36),"e-laniakea","0123456789abcdef0123456789abcdef");
                tray.SendCloud=(cfg,clear,msg,etag,ct)=>{
                    if(clear)clears++;
                    if(msg.ContainsKey("html"))uploads++;
                    return Task.FromResult(new GitHubSyncReply{UpdatedAt=Snapshot.Clock,ETag="\"v1\""});
                };
                tray.Start(false);
                tray.timer.Stop();
                tray.Tick();
                await Task.Delay(850);
                tray.Tick();
                if(fake.Requests.Count!=7||fake.Starts!=1||fake.Clis!=1||tray.window.IsVisible)
                    throw new Exception("Expected silent query, pages="+fake.Requests.Count+" starts="+fake.Starts+" CLI="+fake.Clis);
                await tray.SaveSources(Sources.Agy,false);
                tray.CloudTick();
                if(clears!=1||uploads!=0)throw new Exception("Old board was not cleared before publishing");
                tray.CloudTick();
                tray.CloudTick();
                if(fake.Clis!=2||fake.Requests.Count!=7||tray.window.IsVisible)throw new Exception("Missing, duplicate or disabled quota request");
                tray.cloudChanged=0;tray.cloudNext=0;
                tray.CloudTick();
                if(uploads!=1)throw new Exception("Missing automatic upload");
                await tray.SaveSources(Sources.Google,true);
                tray.CloudTick();tray.CloudTick();
                tray.Tick();
                if(fake.Requests.Count!=7)throw new Exception("Paused source resumed");
                tray.ClearCloud(true);
                tray.CloudTick();tray.CloudTick();
                if(!tray.cloudPaused||tray.refill||uploads!=1||fake.Clis!=2)throw new Exception("Cloud pause ignored");
                if(tray.window.IsVisible)throw new Exception("Unexpected visible window");
                await tray.store.FlushAsync();
            }
            Console.WriteLine("OK  hidden headless refresh, filtered refill, one upload and GitHub sync pause");
        }
    }
}
