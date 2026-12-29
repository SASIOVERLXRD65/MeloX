namespace MeloX.Audio;

// UI/session thread only. Keep this per transition, not per playlist.
// The renderer can run seconds ahead. Only submit observed presentation positions.
public sealed class TransitionClock
{
    readonly long end;
    long revision=1;
    bool seeking,paused,retired;
    public long Revision=>revision;
    public bool Completed {get;private set;}

    public TransitionClock(long endTicks)
    {
        if(endTicks<=0) throw new ArgumentOutOfRangeException(nameof(endTicks));
        end=endTicks;
    }

    public long BeginSeek()
    {
        if(retired) return 0;
        seeking=true;
        return ++revision;
    }

    public bool EndSeek(long ticket)
    {
        if(retired || !seeking || ticket!=revision) return false;
        seeking=false;
        return true;
    }

    public void Pause(bool value)
    {
        if(!retired) paused=value;
    }

    public void Cancel()
    {
        if(retired) return;
        retired=true;
        ++revision;
    }

    // A queue edit or a new source invalidates the scheduled successor permanently.
    public bool Present(long ticket,long ticks,bool playing,bool samePair)
    {
        if(retired || ticket!=revision) return false;
        if(!samePair) {Cancel();return false;}
        if(paused || seeking || !playing || ticks<end) return false;
        Completed=true;
        Cancel();
        return true;
    }
}

// A two-track seekable source can cross the boundary in either direction.
// The second deck has already played the overlap when the outgoing deck ends.
public readonly record struct PairTimeline(long Boundary,long Offset)
{
    public int Slot(long ticks)=>ticks>=Boundary?1:0;
    public double LocalSeconds(double seconds,bool second)=>
        Math.Max(0,seconds-(second?Offset/(double)TimeSpan.TicksPerSecond:0));
}
