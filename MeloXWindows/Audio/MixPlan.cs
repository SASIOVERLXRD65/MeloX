namespace MeloX.Audio;

// MeloX/Core/Playback/AutoMix. Seconds are in media time unless named wall.
// Planning only, never invoke from an audio callback.
public enum MixKind { Smart, Fixed, Fallback }
public enum Fade { EqualPower, Smooth, Linear }
public enum Fallback { Stop, Crossfade, Short }
public sealed record MixConfig(int Bars=8,int TailBars=4,double Minimum=.42,bool MatchTempo=true,
    double MaxPercent=5,bool SkipQuiet=true,Fade Curve=Fade.EqualPower,Fallback Fallback=Fallback.Crossfade,
    double FixedSeconds=8,bool Fixed=false);
public sealed record MixPlan(MixKind Kind,double Start,double Duration,double Incoming,double EndRate,
    double StartRate,Fade Curve,double? Confidence);
public readonly record struct Spectrum(double Energy,double Db,double Low,double Mid,double High,double Novelty);
public sealed record MixAnalysis(double Bpm,double Confidence,double[] Beats,double[] Downbeats,double RegionStart,Spectrum[] Frames)
{
    public Spectrum At(double time)
    {
        int i=(int)Math.Round((time-RegionStart)*50,MidpointRounding.AwayFromZero);
        return i>=0 && i<Frames.Length?Frames[i]:new(0,-120,0,0,0,0);
    }
    internal double Mean(double time,double span)
    {
        int count=Math.Max(1,(int)Math.Round(span*10));
        double sum=0;
        for(int i=0;i<=count;i++) sum+=At(time+i*span/count).Energy;
        return sum/(count+1);
    }
    internal IEnumerable<(double time,int index)> Points()
    {
        int index=0;
        double previous=double.NegativeInfinity;
        foreach(var t in Beats.Concat(Downbeats).Where(double.IsFinite).Order()) {
            if(t-previous<.08) continue;
            previous=t;
            yield return (t,index++);
        }
    }
    internal double Boundary(double t)
    {
        double peak=0;
        for(int j=-8;j<=8;j++) peak=Math.Max(peak,At(Math.Max(t+j*.1,0)).Novelty);
        return Math.Min(.75*peak+.25*Math.Abs(Mean(t,1.5)-Mean(Math.Max(0,t-1.5),1.5)),1);
    }
}

public static class MixPlanner
{
    static double Unit(double x)=>Math.Clamp(x,0,1);
    static double Smooth(double x) {x=Unit(x);return x*x*(3-2*x);}
    public static (double outgoing,double incoming) Gains(double p,Fade curve)
    {
        p=Unit(p);
        if(curve==Fade.Linear) return (1-p,p);
        p=Smooth(p);
        return curve==Fade.Smooth?(1-p,p):(Math.Cos(p*Math.PI/2),Math.Sin(p*Math.PI/2));
    }
    public static (double low,double mid,double high) Eq(double p,bool incoming)
    {
        double bass=Smooth((p-.24)/.52);
        if(incoming) {
            double entry=1-Smooth(p/.48);
            return (-12*(1-bass),-2.5*entry,-entry);
        }
        double exit=Smooth((p-.5)/.5);
        return (-12*bass,-3.5*exit,-1.5*exit);
    }
    public static double Rate(double p,double a,double b)=>Math.Max(.01,a+(b-a)*Smooth(p));
    public static double Content(double wall,double a,double b,double p=1)
    {
        p=Unit(p);
        a=Math.Max(.01,a);b=Math.Max(.01,b);
        return Math.Max(0,wall)*(a*p+(b-a)*p*p*p*(1-p*.5));
    }
    public static double Progress(double content,double wall,double a,double b)
    {
        content=Math.Max(content,0);
        if(content>=Content(wall,a,b)) return 1;
        double left=0,right=1;
        for(int i=0;i<18;i++) {
            double mid=(left+right)*.5;
            if(Content(wall,a,b,mid)<content) left=mid; else right=mid;
        }
        return (left+right)*.5;
    }

    public static MixPlan? Plan(MixConfig config,double outgoing,double incoming,MixAnalysis? a,MixAnalysis? b,
        CancellationToken ct=default)
    {
        ct.ThrowIfCancellationRequested();
        if(!double.IsFinite(outgoing) || !double.IsFinite(incoming) || outgoing<=1 || incoming<=1) return null;
        if(!config.Fixed && a!=null && b!=null &&
           a.Confidence>=config.Minimum && b.Confidence>=config.Minimum &&
           a.Bpm is >0 and <double.PositiveInfinity && b.Bpm is >0 and <double.PositiveInfinity &&
           a.Beats.Length>0 && b.Beats.Length>0) {
            var smart=Smart(config,outgoing,incoming,a,b,ct);
            if(smart!=null) return smart;
        }
        if(!config.Fixed && config.Fallback==Fallback.Stop) return null;
        double end=Math.Max(1,outgoing-(config.Fixed?0:Math.Max(0,config.TailBars)*2d));
        double seconds=!config.Fixed && config.Fallback==Fallback.Short?3:config.FixedSeconds;
        double duration=Math.Min(Math.Max(1,seconds),Math.Min(end,Math.Max(1,incoming-1)));
        return new(config.Fixed?MixKind.Fixed:MixKind.Fallback,end-duration,duration,0,1,1,config.Curve,null);
    }

    static MixPlan? Smart(MixConfig config,double outgoing,double incoming,MixAnalysis a,MixAnalysis b,CancellationToken ct)
    {
        double aligned=new[]{b.Bpm*.5,b.Bpm,b.Bpm*2}.MinBy(x=>Math.Abs(x-a.Bpm));
        double ratio=a.Bpm/aligned;
        bool match=config.MatchTempo && Math.Abs(ratio-1)*100<=config.MaxPercent;
        double endRate=match?Math.Clamp(1/ratio,.92,1.08):1;
        double startRate=match?Math.Clamp(ratio,.92,1.08):1;
        double end=Math.Clamp(outgoing-config.TailBars*240d/a.Bpm,1,outgoing);
        double requested=config.Bars*2d*(60/a.Bpm+60/aligned);
        double cap=Math.Min(32,Math.Min((end-.5)*2/(1+endRate),(incoming-.5)*2/(1+startRate)));
        double duration=Math.Min(Math.Max(3,requested),cap);
        if(duration<1) return null;
        double target=end-Content(duration,1,endRate);
        double latest=Math.Min(Math.Min(incoming*.25,48),incoming-Content(duration,startRate,1)-.25);
        if(target<=0 || latest<0) return null;
        double earliest=Math.Max(a.RegionStart,Math.Max(outgoing*.52,target-Math.Max(2*duration,24)));
        var points=a.Points().Where(x=>x.time<=target+.08).ToArray();
        var exits=points.Where(x=>x.time>=earliest).ToArray();
        if(exits.Length==0) exits=points.TakeLast(48).ToArray();
        var all=b.Points().ToArray();
        if(all.Length==0) return null;
        var entries=all.Where(x=>x.time>=0 && x.time<=latest+.08).ToArray();
        if(entries.Length==0) entries=[(0,0)];
        double best=double.PositiveInfinity;
        MixPlan? plan=null;
        static double Phrase(int i)=>Math.Min(i%16,16-i%16)/8d;
        foreach(var (x,i) in exits) foreach(var (y,j) in entries) {
            ct.ThrowIfCancellationRequested();
            double timing=Unit(Math.Abs(x-target)/Math.Max(duration*1.75,12));
            double phrase=(Phrase(i)+Phrase(j))*.5;
            double boundary=1-(a.Boundary(x)+b.Boundary(y))*.5;
            double contour=.5*(Unit(a.Mean(x,2)-a.Mean(Math.Max(0,x-2),2))+Unit(b.Mean(y,1.5)-b.Mean(y+2,1.5)));
            double quietIn=config.SkipQuiet?Math.Max(0,.2-b.Mean(y,1.5))/.2:0;
            double quietOut=Math.Max(0,.12-a.Mean(x,1.5))/.12;
            double overlap=Overlap(a,b,x,y,duration,endRate,startRate);
            double score=.25*timing+.08*phrase+.19*boundary+.13*contour+.09*quietIn+.05*quietOut+
                .17*overlap+.04*Unit(Math.Abs(startRate-1)/.08);
            if(!(score<best)) continue;
            best=score;
            plan=new(MixKind.Smart,x,duration,y,endRate,startRate,config.Curve,Math.Min(a.Confidence,b.Confidence));
        }
        return plan;
    }

    static double Overlap(MixAnalysis a,MixAnalysis b,double x,double y,double duration,double endRate,double startRate)
    {
        double reference=a.Mean(x,1);
        double dest=b.Mean(Math.Max(y,y+Content(duration,startRate,1)-1),1);
        double total=0;
        for(int i=0;i<=16;i++) {
            double p=i/16d;
            var u=a.At(x+Content(duration,1,endRate,p));
            var v=b.At(y+Content(duration,startRate,1,p));
            var (g,h)=Gains(p,Fade.EqualPower);
            double mix=Math.Min(g,h);
            double jump=Unit(Math.Abs(g*u.Energy+h*v.Energy-(reference+(dest-reference)*p)));
            double bass=Math.Min(u.Low*g,v.Low*h);
            double mid=Math.Min(Math.Max(u.Mid-.3,0)*u.Energy*g,Math.Max(v.Mid-.3,0)*v.Energy*h);
            double spectrum=(Math.Abs(u.Low-v.Low)+Math.Abs(u.Mid-v.Mid)+Math.Abs(u.High-v.High))*mix;
            double db=double.IsFinite(u.Db) && double.IsFinite(v.Db)?Unit(Math.Abs(u.Db-v.Db)/18)*mix:0;
            total+=.36*jump+.22*bass+.17*mid+.1*spectrum+.15*db;
        }
        return Math.Min(1,total/17);
    }
}
