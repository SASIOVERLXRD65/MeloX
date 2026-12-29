namespace MeloX.Audio;

// Peak envelopes in shared transition time; no decoded sample data is persisted.
public sealed record DjPreview(float[] Peaks,double[] Beats)
{
    public static DjPreview Read(WaveDeck deck,DjGrid grid,double offset,double seconds,CancellationToken token)
    {
        var bins=new float[256];
        long length=(long)Math.Round(seconds*deck.Rate);
        var dry=new Effect(Target.Preset(Mode.Original),1);
        try {
            deck.Seek(TimeSpan.FromSeconds(offset).Ticks);
            for(long done=0;done<length;){
                token.ThrowIfCancellationRequested();
                int n=deck.Read(dry,(int)(length-done));
                if(n==0) throw new EndOfStreamException();
                var samples=deck.Samples(n);
                for(int i=0;i<samples.Length;i++){
                    int j=(int)((done+i/deck.Channels)*bins.Length/length);
                    bins[j]=Math.Max(bins[j],Math.Abs(samples[i]));
                }
                done+=n;
            }
        } finally {deck.Seek(0);}
        var beats=new List<double>();
        if(grid.Stable)
            for(double t=grid.First;t<offset+seconds && t<=grid.Last+.001;t+=60/grid.Bpm)
                if(t>=offset-.001) beats.Add(Math.Max(0,(t-offset)/seconds));
        return new(bins,beats.ToArray());
    }
}
