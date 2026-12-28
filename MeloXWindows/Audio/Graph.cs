using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;

namespace MeloX.Audio;

public enum Mode { Original,Vocal,Wide,Vinyl,Bass,Live,Night,Fidelity,Custom }

// Effects.swift parameters. The adaptive controller supplies its own target.
public sealed record Target(double[] Eq, double Trim=0, double Compression=0, double Bass=0,
    double Width=0, double Room=0, double Drive=0, double Deess=0, bool Match=true, bool Bypass=false)
{
    public static Target Preset(Mode mode, double[]? custom=null, double trim=0) => mode switch {
        Mode.Original => new(new double[10],Bypass:true),
        Mode.Vocal => new([-1,-1,0,-1,0,1,2.5,1.5,0,0],-.6,.23,Deess:.65),
        Mode.Wide => new(new double[10],-.8,Width:.44),
        Mode.Vinyl => new([-2,0,1,.8,0,0,0,-.5,-1,-2],-.9,Drive:.8),
        Mode.Bass => new([2,2,1,0,0,0,0,0,0,0],-1.2,Bass:.6),
        Mode.Live => new(new double[10],-.4,Width:.14,Room:.2),
        Mode.Night => new(new double[10],1.5,.8,Match:false),
        Mode.Fidelity => new(new double[10],Match:false),
        Mode.Custom when custom?.Length==10 => new((double[])custom.Clone(),trim,Match:false),
        _ => throw new ArgumentException("Invalid preset or EQ")
    };
}

public sealed class Graph : SafeHandleZeroOrMinusOneIsInvalid
{
    readonly int channels;
    const string Library="MeloDSP";
    [DllImport(Library)] static extern IntPtr mx_new(double rate,int channels);
    [DllImport(Library)] static extern void mx_free(IntPtr graph);
    [DllImport(Library)] static extern void mx_set(Graph graph, [In] float[] eq, float trim,
        float compression,float bass,float width,float room,float drive,float deess,float match,float wet);
    [DllImport(Library)] static extern void mx_render(Graph graph,[In,Out] float[] pcm,int frames);

    public Graph(double rate,int channels):base(true)
    {
        this.channels=channels;
        SetHandle(mx_new(rate,channels));
        if(IsInvalid) throw new ArgumentException("Unable to initialize DSP");
    }

    protected override bool ReleaseHandle() { mx_free(handle); return true; }

    // One control writer. No UI calls or allocations in Render.
    public void Apply(Target p,double strength)
    {
        if(p.Eq.Length!=10 || !double.IsFinite(strength) || !p.Eq.All(double.IsFinite) ||
           !new[]{p.Trim,p.Compression,p.Bass,p.Width,p.Room,p.Drive,p.Deess}.All(double.IsFinite))
            throw new ArgumentException("Invalid DSP target");
        double mix=p.Bypass?0:Math.Clamp(strength,0,1);
        double amount=Math.Sin(mix*Math.PI/2);
        mx_set(this,Array.ConvertAll(p.Eq,v=>(float)(v*amount)),(float)(p.Trim*amount),
            (float)(p.Compression*mix),(float)(p.Bass*amount),(float)(p.Width*amount),
            (float)(p.Room*mix),(float)(p.Drive*mix),(float)(p.Deess*amount),p.Match?1:0,(float)Math.Min(1,mix*5));
    }

    public void Render(float[] interleaved,int frames)
    {
        if(frames<0 || frames>interleaved.Length/channels) throw new ArgumentOutOfRangeException(nameof(frames));
        mx_render(this,interleaved,frames);
    }
}
