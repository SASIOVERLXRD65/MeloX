using System;
using System.IO;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MeloX.Audio;
using Windows.Storage;

namespace MeloX;

// The only files used by diagnostics are short, original test tones shipped
// with the application. Never inspect or transcode the user's queue here.
static class CodecProbe
{
    public static readonly string[] Formats=["mp3","m4a","flac"];
    public static string Fixture(string ext)=>Path.Combine(AppContext.BaseDirectory,"Codecs","tone."+ext);
    static readonly Effect Dry=new(Target.Preset(Mode.Original),1);
    static readonly Effect Wet=new(Target.Preset(Mode.Night),1);

    static double Frequency(WaveDeck deck,double seconds)
    {
        long tick=(long)(seconds*TimeSpan.TicksPerSecond);
        if(Math.Abs(deck.Seek(tick)-tick)>200) throw new InvalidDataException("Frame position");
        int crossings=0,frames=0;
        float last=0;
        for(int packet=0;packet<16;packet++) {
            int n=deck.Read(Dry);
            if(n==0) throw new InvalidDataException("Seek returned EOF");
            if(packet<4) continue; // exclude lossy decoder startup
            var samples=deck.Samples(n);
            for(int i=0;i<n;i++) {
                float value=samples[i*deck.Channels];
                if(last<=0 && value>0) crossings++;
                last=value;
            }
            frames+=n;
        }
        return (double)crossings*deck.Rate/frames;
    }

    public static string Check(string ext)
    {
        string file=Fixture(ext);
        using var dry=WaveDeck.Open(file);
        using var wet=WaveDeck.Open(file);
        int rate=ext=="mp3"?44100:48000,channels=ext=="flac"?1:2;
        if(!dry.Decoded || dry.Rate!=rate || dry.Channels!=channels || dry.Frames<1.8*rate || dry.Frames>2.2*rate)
            throw new InvalidDataException($"Unexpected PCM {dry.Rate}/{dry.Channels}/{dry.Frames}");
        double energy=0,delta=0;
        long total=0;
        for(;;) {
            int n=dry.Read(Dry);
            if(wet.Read(Wet)!=n) throw new InvalidDataException("Inconsistent decoded length");
            if(n==0) break;
            var a=dry.Samples(n);
            var b=wet.Samples(n);
            for(int j=0;j<a.Length;j++) {
                if(!float.IsFinite(a[j]) || !float.IsFinite(b[j]) || Math.Abs(b[j])>1)
                    throw new InvalidDataException("Invalid PCM");
                energy+=a[j]*a[j];
                delta+=(a[j]-b[j])*(a[j]-b[j]);
            }
            total+=n;
        }
        double difference=Math.Sqrt(delta/energy);
        if(total<1.8*rate || energy<1 || !double.IsFinite(difference) || difference<.03)
            throw new InvalidDataException($"DSP output frames={total} delta={difference:F3}");
        double high=Frequency(dry,1.25),low=Frequency(dry,.24);
        if(Math.Abs(high-770)>30 || Math.Abs(low-330)>30)
            throw new InvalidDataException($"Seek signal {high:F0}/{low:F0}");
        return $"{ext} {rate}Hz/{channels}ch/{dry.Bits}bit {total} frames Δ={difference:F3} seek={high:F0}/{low:F0}Hz";
    }

    public static async Task<string> Report(CancellationToken token)
    {
        var lines=new List<string>();
        foreach(string ext in Formats) {
            token.ThrowIfCancellationRequested();
            try { lines.Add(await Task.Run(()=>Check(ext),token).WaitAsync(TimeSpan.FromSeconds(8),token)); }
            catch(Exception e) when(!token.IsCancellationRequested) { lines.Add($"{ext} 未通过 0x{e.HResult:X8}"); }
        }
        return string.Join("\n",lines);
    }
}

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
            try {
                string path=CodecProbe.Fixture(ext);
                string report=await Task.Run(()=>CodecProbe.Check(ext)).WaitAsync(TimeSpan.FromSeconds(10));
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
                results.Add(report+" selected");
                File.AppendAllText("codec.result",report+" selected\n");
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
