namespace MeloX.Lyrics;

// All distances are logical pixels. A frame always starts at the position
// actually presented by the ScrollViewer, including an interrupted movement.
public sealed class FocusScroll
{
    public const double Default=.25;
    public const double Minimum=.05;
    public const double Maximum=.80;
    public const long HoldMilliseconds=2500;
    long resumeAt;
    public bool Pending {get;private set;}
    public void Reset() {resumeAt=0;Pending=false;}
    public void Request()=>Pending=true;
    public void Browse(long now) {resumeAt=now+HoldMilliseconds;Pending=true;}
    public bool Ready(long now)=>Pending && now>=resumeAt;
    public void Seek() {resumeAt=0;Pending=true;}
    public void Settle()=>Pending=false;

    public static double Target(double offset,double top,double height,double viewport,double extent,double fraction,double progress=0)
    {
        double anchor=Math.Clamp(fraction,Minimum,Maximum);
        // Oversized lines start at their first row and reveal the rest on the media clock.
        if(height>viewport) anchor=Math.Clamp(progress,0,1);
        return Math.Clamp(offset+top-(viewport-height)*anchor,0,Math.Max(0,extent-viewport));
    }

    public static double Step(double actual,double target,double dt,bool reduced)
    {
        if(reduced || Math.Abs(target-actual)<1) return target;
        return actual+(target-actual)*(1-Math.Exp(-18*Math.Clamp(dt,0,.05)));
    }
}
