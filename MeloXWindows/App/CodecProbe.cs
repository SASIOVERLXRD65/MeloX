using System;
using System.IO;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MeloX.Audio;
using Windows.Storage;

namespace MeloX;

sealed partial class Desktop
{
    async Task<string> CheckLocalCodecs()
    {
        var results=new List<string>();
        var failures=new List<string>();
        string corrupt=Path.Combine(smokeFolder,"corrupt.mp3");
        File.WriteAllBytes(corrupt,new byte[256]);
        bool rejected=await Task.Run(()=>{
            try {using var reader=WaveDeck.Open(corrupt); return reader.Read(new(Target.Preset(Mode.Original),1))==0;}
            catch(Exception e) when(e is InvalidDataException or System.Runtime.InteropServices.COMException) {return true;}
        });
        File.Delete(corrupt);
        if(!rejected) throw new InvalidDataException("Invalid media accepted");
        foreach(string ext in CodecProbe.Formats) {
            File.AppendAllText("codec.result","decode "+ext+"\n");
            string report=await Task.Run(()=>CodecProbe.Check(ext)).WaitAsync(TimeSpan.FromSeconds(10));
            File.AppendAllText("codec.result",report+"\n");
            results.Add(report);
        }
        foreach(string ext in CodecProbe.Formats) {
            try {
                string path=CodecProbe.Fixture(ext);
                File.AppendAllText("codec.result","select "+ext+"\n");
                // Select the installed fixture through the normal queue handler.
                var file=await StorageFile.GetFileFromPathAsync(path);
                var entry=new Entry(null,file);
                queue.Items.Add(entry);
                int before=waveStarts;
                queue.SelectedItem=entry;
                for(int i=0;i<100 && waveStarts==before;i++) await Task.Delay(40);
                if(waveStarts!=before+1 || !ReferenceEquals(queue.SelectedItem,entry))
                    throw new InvalidOperationException("DSP media source not selected");
                var running=wave;
                StopTrack();
                if(running!=null) await running.Finished.WaitAsync(TimeSpan.FromSeconds(3));
                queue.Items.Clear();
                File.AppendAllText("codec.result",ext+" selected and stopped\n");
            } catch(Exception error) {
                File.AppendAllText("codec.result",ext+" "+error.GetType().Name+" "+error.Message+"\n");
                StopTrack();
                queue.Items.Clear();
                failures.Add(ext);
            }
        }
        if(failures.Count!=0) throw new InvalidDataException("Failed format checks: "+string.Join(",",failures));
        return string.Join("; ",results);
    }
}
