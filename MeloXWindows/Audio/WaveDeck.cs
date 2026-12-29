using System.Buffers.Binary;

namespace MeloX.Audio;

// Single producer. Neither the UI nor the audio device callback reads the file.
// Only the producer changes the graph, including resetting filter history on seek.
public sealed record Effect(Target Target,double Strength);

public sealed partial class WaveDeck : IPcmDeck
{
    readonly Stream? stream;
    readonly LocalReader? reader;
    public int Bits=>bits;
    public bool Decoded=>reader!=null;
    readonly long data;
    readonly int stride,bits;
    readonly byte[] bytes;
    readonly float[] samples;
    Graph graph;
    Effect? applied;
    public int Rate { get; }
    public int Channels { get; }
    public long Frames { get; }
    public long Position { get; private set; }
    public long Ticks(long frame)=>frame*TimeSpan.TicksPerSecond/Rate;
    public int PacketFrames=>Rate/50;
    public ReadOnlySpan<float> Samples(int frames)=>samples.AsSpan(0,frames*Channels);

    public static WaveDeck OpenSynthetic(byte[] wave)=>new(new MemoryStream(wave,false));

    public static WaveDeck Open(string path)
    {
        if(Path.GetExtension(path).ToLowerInvariant() is ".flac" or ".mp3" or ".m4a" or ".aac")
            return new WaveDeck(path);
        var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,64*1024,FileOptions.SequentialScan);
        try { return new WaveDeck(stream); }
        catch { stream.Dispose(); throw; }
    }

    WaveDeck(string path)
    {
        reader=new LocalReader(path,out int rate,out int channels,out bits,out long duration);
        try {
            Rate=rate;
            Channels=channels;
            Frames=(duration*rate+TimeSpan.TicksPerSecond/2)/TimeSpan.TicksPerSecond;
            if(Frames<=0) throw new InvalidDataException("Empty media");
            bytes=[];
            samples=new float[PacketFrames*Channels];
            graph=new Graph(Rate,Channels);
        } catch {reader.Dispose();throw;}
    }

    WaveDeck(Stream input)
    {
        stream=input;
        using var reader=new BinaryReader(input,System.Text.Encoding.ASCII,true);
        if(reader.ReadUInt32()!=0x46464952) throw new InvalidDataException();
        long end=8L+reader.ReadUInt32();
        if(end>input.Length || reader.ReadUInt32()!=0x45564157) throw new InvalidDataException();
        for(int chunks=0;chunks<1024 && input.Position+8<=end;chunks++) {
            uint kind=reader.ReadUInt32(),size=reader.ReadUInt32();
            long next=input.Position+size;
            if(next>end) throw new InvalidDataException();
            if(kind==0x20746d66) {
                if(size<16 || Rate!=0 || reader.ReadUInt16()!=1) throw new InvalidDataException();
                Channels=reader.ReadUInt16();
                Rate=reader.ReadInt32();
                int average=reader.ReadInt32();
                stride=reader.ReadUInt16();
                bits=reader.ReadUInt16();
                if(Rate is <8000 or >192000 || Channels is <1 or >2 || bits is not (16 or 24) ||
                    stride!=Channels*(bits/8) || average!=Rate*stride) throw new InvalidDataException();
            } else if(kind==0x61746164) {
                if(stride==0 || size==0 || size%stride!=0) throw new InvalidDataException();
                data=input.Position;
                Frames=size/stride;
                bytes=new byte[PacketFrames*stride];
                samples=new float[PacketFrames*Channels];
                graph=new Graph(Rate,Channels);
                return;
            }
            input.Position=next+(size&1);
        }
        throw new InvalidDataException();
    }

    public long Seek(long ticks)
    {
        long t=Math.Clamp(ticks,0,Ticks(Frames));
        long frame=Math.Min(Frames,(t*Rate+TimeSpan.TicksPerSecond/2)/TimeSpan.TicksPerSecond);
        if(cache==null && reader==null) stream!.Position=data+frame*stride;
        else if(reader!=null && frame<Frames && (frame!=0 || Position!=0)) reader.Seek(Ticks(frame));
        var next=new Graph(Rate,Channels);
        graph.Dispose();
        graph=next;
        applied=null;
        Position=frame;
        return Ticks(frame);
    }

    public int Read(Effect effect)=>Read(effect,PacketFrames);

    internal int Read(Effect effect,int limit)
    {
        int frames=(int)Math.Min(Math.Min(limit,PacketFrames),Frames-Position);
        if(frames==0) return 0;
        if(!ReferenceEquals(applied,effect)) {
            graph.Apply(effect.Target,effect.Strength);
            applied=effect;
        }
        if(reader!=null) {
            frames=reader.Read(samples,frames);
            if(frames==0) {
                if(Position==0) throw new InvalidDataException("Decoder returned no audio");
                return 0;
            }
        } else if(cache!=null) CopyCache(frames);
        else ReadPcm(frames);
        graph.Render(samples,frames);
        Position+=frames;
        return frames;
    }

    void ReadPcm(int frames)
    {
        stream!.ReadExactly(bytes.AsSpan(0,frames*stride));
        for(int i=0,j=0;i<frames*Channels;i++,j+=bits/8) {
            samples[i]=bits==16?BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(j,2))/32768f:
                (bytes[j]|bytes[j+1]<<8|(sbyte)bytes[j+2]<<16)/8388608f;
        }
    }

    public void Dispose()
    {
        graph.Dispose();
        stream?.Dispose();
        reader?.Dispose();
        cache?.Clear();
    }
}
