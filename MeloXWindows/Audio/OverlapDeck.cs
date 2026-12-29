namespace MeloX.Audio;

public interface IPcmDeck : IDisposable
{
    int Rate {get;}
    int Channels {get;}
    int Bits {get;}
    long Frames {get;}
    long Position {get;}
    long Ticks(long frame);
    long Seek(long ticks);
    int Read(Effect effect);
    ReadOnlySpan<float> Samples(int frames);
}

// Single producer, like WaveDeck. MF owns pause and presentation time.
// A rendered boundary is NOT a notification that the listener has heard it.
public sealed class OverlapDeck : IPcmDeck
{
    readonly WaveDeck a,b;
    readonly float[] buffer;
    readonly long start,end,offset;
    readonly Fade curve;
    bool cancelled,disposed;
    public int Rate=>a.Rate;
    public int Channels=>a.Channels;
    public int Bits=>32;
    public long Frames=>cancelled?a.Frames:start+b.Frames-offset;
    public long Position {get;private set;}
    public long Ticks(long frame)=>a.Ticks(frame);
    public ReadOnlySpan<float> Samples(int frames)=>buffer.AsSpan(0,frames*Channels);
    public bool IncomingOnly=>!cancelled && Position>=end;
    public void AbortReads() {a.AbortRead();b.AbortRead();}

    // Ownership transfers only on success. Require exact-length PCM and unity rates.
    public OverlapDeck(WaveDeck outgoing,WaveDeck incoming,MixPlan plan)
    {
        a=outgoing;b=incoming;
        if(a==b || a.Position!=0 || b.Position!=0 || a.Decoded || b.Decoded ||
           a.Channels!=b.Channels || a.Rate!=b.Rate || plan.StartRate!=1 || plan.EndRate!=1)
            throw new NotSupportedException("Requires two matching PCM decks at normal speed");
        long Frame(double seconds)=>checked((long)Math.Round(seconds*Rate));
        start=Frame(plan.Start);
        offset=Frame(plan.Incoming);
        long length=Frame(plan.Duration);
        if(length<2 || start<0 || offset<0 || start>a.Frames-length || offset>b.Frames-length)
            throw new ArgumentOutOfRangeException(nameof(plan));
        end=start+length;
        curve=plan.Curve;
        buffer=new float[a.PacketFrames*Channels];
        if(offset>0) b.Seek(b.Ticks(offset));
    }

    public long Seek(long ticks)
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        long target=(Math.Clamp(ticks,0,Ticks(Frames))*Rate+TimeSpan.TicksPerSecond/2)/TimeSpan.TicksPerSecond;
        a.Seek(Ticks(cancelled?target:Math.Min(target,end)));
        if(!cancelled) b.Seek(Ticks(offset+Math.Max(0,target-start)));
        Position=target;
        return Ticks(target);
    }

    // Producer only, before publishing a replacement duration to the host.
    public bool Cancel()
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        if(cancelled || IncomingOnly) return false;
        cancelled=true;
        b.Dispose();
        return true;
    }

    public int Read(Effect effect)
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        if(Position==Frames) return 0;
        bool left=cancelled || Position<end;
        bool right=!cancelled && Position>=start;
        long stop=left && !cancelled?(right?end:start):Frames;
        int count=(int)Math.Min(a.PacketFrames,stop-Position);
        if((left && a.Read(effect,count)!=count) || (right && b.Read(effect,count)!=count))
            throw new EndOfStreamException();
        if(!left || !right) (left?a:b).Samples(count).CopyTo(buffer);
        else {
            var x=a.Samples(count);
            var y=b.Samples(count);
            for(int i=0,k=0;i<count;i++) {
                var (g,h)=MixPlanner.Gains((Position+i-start)/(double)(end-start-1),curve);
                for(int c=0;c<Channels;c++,k++)
                    buffer[k]=(float)Math.Clamp(g*x[k]+h*y[k],-1,1);
            }
        }
        Position+=count;
        return count;
    }

    public void Dispose()
    {
        if(disposed) return;
        disposed=true;
        a.Dispose();
        if(!cancelled) b.Dispose();
    }
}
