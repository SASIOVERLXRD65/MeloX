using System;
using System.IO;
using System.Threading.Tasks;
using Windows.Storage;
using Microsoft.UI.Xaml;

namespace MeloX;

sealed partial class Desktop
{
    readonly string smokeFolder=Path.Combine(Path.GetTempPath(),"MeloX-"+Guid.NewGuid().ToString("N"));
    bool verifyingState;

    async Task SmokeCheck()
    {
        try {
            Page(true);
            if(catalog.Visibility!=Visibility.Visible || quality.SelectedIndex!=0 || api.User!=null)
                throw new InvalidOperationException("Unexpected startup state");
            Page(false);
            var path=Path.GetFullPath("signal.wav");
            if(!File.Exists(path)) throw new FileNotFoundException("Missing synthetic test signal");
            var file=await StorageFile.GetFileFromPathAsync(path);
            queue.Items.Add(new Entry(null,file));
            queue.Items.Add(new Entry(null,file));
            editing=true;
            queue.SelectedIndex=0;
            editing=false;
            EditQueue(1);
            if(queue.SelectedIndex!=1) throw new InvalidOperationException("Queue move");
            transport.Volume=.25;
            verifyingState=true;
            SaveState();
            verifyingState=false;
            var encrypted=File.ReadAllBytes(Path.Combine(smokeFolder,"queue.v1"));
            if(System.Text.Encoding.UTF8.GetString(encrypted).Contains("signal.wav")) throw new InvalidDataException("Plain queue");
            queue.Items.Clear();
            transport.Volume=.5;
            await RestoreState();
            if(queue.Items.Count!=2 || queue.SelectedIndex!=1 || transport.Volume!=.25 || media.IsValueCreated)
                throw new InvalidOperationException("Queue restore");
            EditQueue(0,true);
            if(queue.Items.Count!=1) throw new InvalidOperationException("Queue delete");
            string result="loaded; catalog; DPAPI queue restore, reorder, removal and volume passed";
            if(Environment.GetCommandLineArgs().Length>0 && Array.Exists(Environment.GetCommandLineArgs(),s=>s=="--signal")) {
                TogglePlayback();
                double elapsed=0;
                for(int i=0;i<60;i++) {
                    await Task.Delay(100);
                    if(active==null) break;
                    elapsed=Math.Max(elapsed,player.PlaybackSession.Position.TotalSeconds);
                    if(elapsed>.65) break;
                }
                File.WriteAllText("media.result",elapsed>.65 ? $"System media clock advanced {elapsed:F3}s" :
                    "No verified clock advance: "+status.Text);
            }
            File.WriteAllText("smoke.ok",result);
        } catch(Exception error) {
            File.WriteAllText("smoke.error",error.ToString());
            Environment.ExitCode=4;
        } finally {
            if(Directory.Exists(smokeFolder)) Directory.Delete(smokeFolder,true);
        }
    }
}
