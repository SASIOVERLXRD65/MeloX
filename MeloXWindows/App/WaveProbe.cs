using System;
using System.IO;
using System.Threading.Tasks;
using MeloX.Audio;
using Windows.Devices.Enumeration;
using Windows.Media.Core;
using Windows.Media.MediaProperties;
using Windows.Media.Playback;
using Windows.Media.Transcoding;
using Windows.Storage.Streams;

namespace MeloX;

// No user audio, credentials, endpoint names or file paths. Everything stays in memory.
static class WaveProbe
{
    const int Rate=48000,Frames=Rate*2;
    internal static byte[] Tone(int frequency=220)
    {
        using var stream=new MemoryStream();
        using var w=new BinaryWriter(stream);
        w.Write("RIFF"u8); w.Write(36+Frames*2); w.Write("WAVEfmt "u8); w.Write(16);
        w.Write((short)1); w.Write((short)1); w.Write(Rate); w.Write(Rate*2);
        w.Write((short)2); w.Write((short)16); w.Write("data"u8); w.Write(Frames*2);
        for(int i=0;i<Frames;i++) {
            double gain=Math.Min(1,Math.Min(i,Frames-1-i)/480.0);
            w.Write((short)(gain*900*Math.Sin(2*Math.PI*frequency*i/Rate)));
        }
        return stream.ToArray();
    }

    static OverlapDeck Pair(byte[] first,byte[] second)
    {
        var plan=MixPlanner.Plan(new(Fixed:true,FixedSeconds:1),2,2,null,null)!;
        var a=WaveDeck.OpenSynthetic(first);
        WaveDeck? b=null;
        try {
            b=WaveDeck.OpenSynthetic(second);
            return new OverlapDeck(a,b,plan);
        } catch {a.Dispose();b?.Dispose();throw;}
    }

    static Task<byte[]> Encode(byte[] tone,Mode mode,byte[]? next=null)=>
        EncodeDeck(next==null?WaveDeck.OpenSynthetic(tone):Pair(tone,next),mode,next==null?Frames:Rate*3);

    static async Task<byte[]> EncodeDeck(IPcmDeck input,Mode mode,long expected)
    {
        using var wav=new WaveSource(input,new(Target.Preset(mode),1));
        using var output=new InMemoryRandomAccessStream();
        var profile=MediaEncodingProfile.CreateWav(AudioEncodingQuality.High);
        profile.Audio=AudioEncodingProperties.CreatePcm(Rate,1,16);
        var engine=new MediaTranscoder{AlwaysReencode=true};
        var plan=await engine.PrepareMediaStreamSourceTranscodeAsync(wav.Source,output,profile);
        if(!plan.CanTranscode) throw new InvalidOperationException("DSP transcode: "+plan.FailureReason);
        await plan.TranscodeAsync();
        if(wav.Delivered!=expected || output.Size>1000000) throw new InvalidDataException($"DSP frames {wav.Delivered}");
        output.Seek(0);
        using var reader=new DataReader(output);
        var result=new byte[(int)output.Size];
        if(await reader.LoadAsync((uint)result.Length)!=result.Length) throw new EndOfStreamException();
        reader.ReadBytes(result);
        return result;
    }

    internal static async Task<int> CheckFixturePair(OverlapDeck deck,byte[] second)
    {
        // Tests/Codecs/generate.py defines the mono FLAC as 330 Hz then 770 Hz.
        var result=await EncodeDeck(deck,Mode.Original,3*Rate);
        int start=DataOffset(result),max=0;
        for(int i=0;i<3*Rate;i++) {
            double t=Math.Clamp((i-Rate)/(Rate-1d),0,1);
            double angle=t*t*(3-2*t)*Math.PI/2;
            double left=i<Frames?(short)(1000*Math.Sin(Math.Tau*(i<Rate?330:770)*i/Rate)):0;
            double right=i>=Rate?BitConverter.ToInt16(second,44+2*(i-Rate)):0;
            double expected=left*Math.Cos(angle)+right*Math.Sin(angle);
            max=Math.Max(max,(int)Math.Ceiling(Math.Abs(BitConverter.ToInt16(result,start+i*2)-expected)));
        }
        if(max>5) throw new InvalidDataException($"FLAC range pair error {max}");
        return max;
    }

    static int DataOffset(byte[] bytes)
    {
        using var file=new MemoryStream(bytes);
        using var r=new BinaryReader(file);
        file.Position=12;
        while(file.Position+8<=file.Length) {
            uint id=r.ReadUInt32(),size=r.ReadUInt32();
            if(id==0x61746164 && size>=Frames*2 && file.Length-file.Position>=Frames*2)
                return (int)file.Position;
            file.Position+=size+(size&1);
        }
        throw new InvalidDataException("DSP output missing PCM");
    }

    public static async Task<string> Offline()
    {
        byte[] input=Tone();
        var dry=await Encode(input,Mode.Original);
        var wet=await Encode(input,Mode.Night);
        int a=DataOffset(dry),b=DataOffset(wet),maxError=0,peak=0;
        double energy=0,change=0;
        for(int i=0;i<Frames*2;i+=2) {
            int x=BitConverter.ToInt16(input,44+i),y=BitConverter.ToInt16(dry,a+i),z=BitConverter.ToInt16(wet,b+i);
            maxError=Math.Max(maxError,Math.Abs(y-x));
            peak=Math.Max(peak,Math.Abs(z));
            energy+=x*x;
            change+=(double)(z-y)*(z-y);
        }
        double delta=Math.Sqrt(change/energy);
        if(maxError>4 || peak is <100 or >=32767 || delta<.03)
            throw new InvalidDataException($"DSP error={maxError} peak={peak} delta={delta:F4}");
        var next=Tone(440);
        var mixed=await Encode(input,Mode.Original,next);
        int data=DataOffset(mixed),error=0;
        for(int i=0;i<3*Rate;i++) {
            double t=Math.Clamp((i-Rate)/(Rate-1d),0,1);
            double angle=t*t*(3-2*t)*Math.PI/2;
            double expected=(i<Frames?BitConverter.ToInt16(input,44+2*i)*Math.Cos(angle):0)
                +(i>=Rate?BitConverter.ToInt16(next,44+2*(i-Rate))*Math.Sin(angle):0);
            error=Math.Max(error,(int)Math.Ceiling(Math.Abs(BitConverter.ToInt16(mixed,data+2*i)-expected)));
        }
        if(error>4) throw new InvalidDataException($"Overlap PCM error={error}");
        return $"双路交叉淡化 {Rate*3} 帧，误差 {error} · MF DSP frames={Frames} dryError={maxError} wetPeak={peak} delta={delta:F3}";
    }

    public static async Task<string> Listen(System.Threading.CancellationToken token,DeviceInformation? output=null)
    {
        if((await DeviceInformation.FindAllAsync(DeviceClass.AudioRender)).Count==0)
            return "未检测到音频输出设备，无法验证播放";
        using var wav=new WaveSource(Pair(Tone(),Tone(440)),new(Target.Preset(Mode.Original),1));
        using var source=MediaSource.CreateFromMediaStreamSource(wav.Source);
        using var player=new MediaPlayer{AutoPlay=false,Volume=.35};
        if(output!=null) player.AudioDevice=output;
        player.CommandManager.IsEnabled=false;
        var item=new MediaPlaybackItem(source);
        player.Source=item;
        token.ThrowIfCancellationRequested();
        player.Play();
        var clock=player.PlaybackSession;
        var presentation=new TransitionClock(TimeSpan.FromSeconds(2).Ticks);

        for(int i=0;i<50 && clock.Position.TotalSeconds<.2;i++) await Task.Delay(100,token);
        if(clock.Position.TotalSeconds<.2 || wav.Delivered==0) return "播放时钟未推进";
        presentation.Pause(true);
        player.Pause();
        await Task.Delay(150,token);
        double paused=clock.Position.TotalSeconds;
        await Task.Delay(220,token);
        if(Math.Abs(clock.Position.TotalSeconds-paused)>.04 || !clock.CanSeek) return "暂停或定位未验证";
        long ticket=presentation.BeginSeek();
        clock.Position=TimeSpan.FromSeconds(1.1);
        await Task.Delay(350,token);
        if(Math.Abs(clock.Position.TotalSeconds-1.1)>.09) return "暂停定位未通过";
        token.ThrowIfCancellationRequested();
        presentation.EndSeek(ticket);
        presentation.Pause(false);
        player.Play();
        for(int i=0;i<60;i++) {
            await Task.Delay(50,token);
            token.ThrowIfCancellationRequested();
            if(presentation.Present(ticket,clock.Position.Ticks,
                clock.PlaybackState==MediaPlaybackState.Playing,ReferenceEquals(player.Source,item))) break;
        }
        if(presentation.Completed) await Task.Delay(450,token);
        return presentation.Completed?"时钟、暂停、定位与继续通过，请确认低音过渡到高音":"恢复播放未通过";
    }
}
