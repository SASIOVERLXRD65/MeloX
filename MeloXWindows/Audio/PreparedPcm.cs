namespace MeloX.Audio;

public sealed partial class WaveDeck
{
    // Only for explicitly selected local pairs. Stop at EOF or the declared
    // presentation duration (AAC can contain trailing padding). Cache raw floats so DSP can still change during playback.
    const int BlockSamples=16384, MaxBlocks=2048; // 128 MiB per deck
    readonly List<float[]>? cache;

    public static WaveDeck PrepareLocal(string path,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if(Path.GetExtension(path).Equals(".wav",StringComparison.OrdinalIgnoreCase)) return Open(path);
        if(Path.GetExtension(path).ToLowerInvariant() is not (".flac" or ".mp3" or ".aac" or ".m4a"))
            throw new NotSupportedException();
        using var decoder=new LocalReader(path,out int rate,out int channels,out _,out long duration);
        long limit=(duration*rate+TimeSpan.TicksPerSecond/2)/TimeSpan.TicksPerSecond;
        if(limit*channels>BlockSamples*MaxBlocks)
            throw new NotSupportedException("PCM budget");
        return new WaveDeck(rate,channels,decoder,limit,token);
    }

    WaveDeck(int rate,int channels,LocalReader decoder,long limit,CancellationToken token)
    {
        Rate=rate;Channels=channels;bits=32;
        cache=[];
        long total=0;
        int capacity=BlockSamples/channels;
        while(total<limit) {
            token.ThrowIfCancellationRequested();
            var block=new float[BlockSamples];
            int n=decoder.Read(block,(int)Math.Min(capacity,limit-total));
            if(n==0) break;
            if(cache.Count>=MaxBlocks) throw new NotSupportedException("PCM budget");
            cache.Add(block);
            total+=n;
            if(n<capacity) break;
        }
        token.ThrowIfCancellationRequested();
        if(total==0) throw new InvalidDataException();
        Frames=total;
        bytes=[];
        samples=new float[PacketFrames*channels];
        graph=new Graph(rate,channels);
    }

    void CopyCache(int frames)
    {
        int index=checked((int)(Position*Channels));
        var dest=samples.AsSpan(0,frames*Channels);
        while(!dest.IsEmpty) {
            int offset=index%BlockSamples;
            int take=Math.Min(BlockSamples-offset,dest.Length);
            cache![index/BlockSamples].AsSpan(offset,take).CopyTo(dest);
            index+=take;
            dest=dest[take..];
        }
    }
}
