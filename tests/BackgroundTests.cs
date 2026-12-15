using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using D=System.Collections.Generic.Dictionary<string,object>;

namespace Laniakea {
    // Compiled only by the isolated test runner. All services and secrets are synthetic.
    internal sealed partial class Tray {
        internal static async Task TestBackground(string root) {
            string dir=Directory.CreateDirectory(Path.Combine(root,"background")).FullName;
            var fake=new TrialServices();
            var services=fake.Create(Snapshot.Clock);
            int attempts=0,clears=0,uploads=0;
            services.Register=enable=>{
                attempts++;
                if(attempts==1)throw new IOException("simulate temporary registration failure");
                fake.Registrations+=enable?1:-1;
            };
            new Preferences(dir).Save(Sources.Google|Sources.Agy,false);
            using(var signal=new EventWaitHandle(false,EventResetMode.AutoReset))
            using(var tray=new Tray(dir,signal,services)){
                tray.cloud=new CloudKeys("https://laniakea-0123456789ab.example.workers.dev",new string('a',43),new string('b',43));
                tray.SendCloud=(cfg,clear,msg,ct)=>{
                    if(clear)clears++;
                    if(msg.ContainsKey("blob"))uploads++;
                    return Task.FromResult(new D());
                };
                tray.Start(false);
                tray.timer.Stop();
                tray.MaintainPlugin(Snapshot.Clock);
                if(attempts!=1||fake.Starts!=0||tray.window.IsVisible)throw new Exception("Background retry was not throttled");
                tray.MaintainPlugin(tray.nextPluginCheck);
                tray.MaintainPlugin(long.MaxValue);
                if(attempts!=2||fake.Starts!=1||!fake.Connected)throw new Exception("Silent retry failed");
                // The new Chrome session has a short settling period before its first background read.
                tray.Tick();
                await Task.Delay(850);
                tray.Tick();
                if(fake.Requests.Count!=12||fake.Clis!=1||tray.window.IsVisible)
                    throw new Exception("Expected silent query, pages="+fake.Requests.Count+" CLI="+fake.Clis);
                await tray.SaveSources(Sources.Agy,false,"");
                tray.CloudTick();
                if(clears!=1||uploads!=0)throw new Exception("Old board was not cleared before publishing");
                tray.CloudTick();
                tray.CloudTick();
                if(fake.Clis!=2||fake.Requests.Count!=12||tray.window.IsVisible)throw new Exception("Missing, duplicate or disabled quota request");
                tray.cloudChanged=0;tray.cloudNext=0;
                tray.CloudTick();
                if(uploads!=1)throw new Exception("Missing automatic upload");
                await tray.SaveSources(Sources.Google,true,"");
                tray.CloudTick();tray.CloudTick();
                fake.Connected=false;fake.Registrations=0;
                tray.MaintainPlugin(long.MaxValue);
                if(attempts!=2||fake.Requests.Count!=12)throw new Exception("Paused source resumed");
                tray.ClearCloud(true);
                tray.CloudTick();tray.CloudTick();
                if(!tray.cloudPaused||tray.refill||uploads!=1||fake.Clis!=2)throw new Exception("Cloud pause ignored");
                if(tray.server!=null||tray.window.IsVisible)throw new Exception("Unsolicited LAN listener or visible window");
                await tray.store.FlushAsync();
            }
            Console.WriteLine("OK  hidden registration recovery, filtered refill, one upload, pause and no LAN listener");
        }
    }
}
