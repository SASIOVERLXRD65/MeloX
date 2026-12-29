namespace MeloX.Audio;

// Local steady pulse estimator. A pulse is not evidence of a bar or musical key.
public sealed record DjGrid(double Bpm,double Confidence,double First,double Last)
{
    public bool Stable=>Confidence>=.76 && Bpm>0;
    public static readonly DjGrid Unknown=new(0,0,0,0);
    public static DjGrid Measure(WaveDeck deck,bool tail,CancellationToken ct)
    {
        long start=tail?Math.Max(0,deck.Frames-24L*deck.Rate):0;
        int hop=(int)Math.Round(deck.Rate*.005);
        int count=(int)(Math.Min(deck.Frames-start,24L*deck.Rate)/hop);
        if(count<600) return Unknown;
        var envelope=new double[count];
        var dry=new Effect(Target.Preset(Mode.Original),1);
        try {
            deck.Seek(deck.Ticks(start));
            long end=start+count*hop;
            while(deck.Position<end){
                ct.ThrowIfCancellationRequested();
                int n=deck.Read(dry,(int)(end-deck.Position));
                if(n==0) throw new EndOfStreamException();
                var samples=deck.Samples(n);
                for(int i=0;i<samples.Length;i++){
                    int bin=(int)((deck.Position-n-start+i/deck.Channels)/hop);
                    envelope[bin]+=samples[i]*samples[i];
                }
            }
        } finally {deck.Seek(0);}
        double dt=(double)hop/deck.Rate;
        var rises=new double[count];
        double prior=0;
        for(int i=0;i<count;i++){
            double energy=Math.Sqrt(envelope[i]/(hop*deck.Channels));
            rises[i]=Math.Max(0,energy-prior*1.18);
            prior=.68*prior+.32*energy;
        }
        double threshold=Math.Max(.003,Math.Max(rises.Average()*3,rises.Max()*.13));
        var peaks=new List<int>();
        for(int i=0;i<count;i++){
            if(rises[i]<threshold) continue;
            if(peaks.Count==0 || (i-peaks[^1])*dt>.12) peaks.Add(i);
            else if(rises[i]>rises[peaks[^1]]) peaks[^1]=i;
        }
        if(peaks.Count<7) return Unknown;
        // Score both coverage of transients and occupied grid positions. This
        // penalizes a double-speed grid full of holes and a half-speed alias.
        double best=0,period=0,phase=0;
        for(int bpm=65;bpm<=185;bpm++){
            ct.ThrowIfCancellationRequested();
            double step=60d/bpm/dt;
            foreach(int anchor in peaks.Take(6)){
                double t=step,p=anchor;
                for(int pass=0;pass<3;pass++){
                    double sx=0,sy=0,sxx=0,sxy=0;
                    int n=0;
                    foreach(int y in peaks){
                        double x=Math.Round((y-p)/t);
                        if(Math.Abs(y-p-x*t)*dt>(pass==0?.058:.031)) continue;
                        n++;sx+=x;sy+=y;sxx+=x*x;sxy+=x*y;
                    }
                    if(n<7 || n*sxx<=sx*sx) break;
                    t=(n*sxy-sx*sy)/(n*sxx-sx*sx);
                    p=(sy-t*sx)/n;
                    if(pass!=2 || t*dt is <.32 or >.94) continue;
                    double score=2d*n/(peaks.Count+Math.Max(n,(peaks[^1]-peaks[0])/t+1));
                    if(score>best){best=score;period=t;phase=p;}
                }
            }
        }
        if(best<.55 || (peaks[^1]-peaks[0])<count*.58 ||
            (tail?count-peaks[^1]:peaks[0])>period*2) return Unknown;
        double Beat(int bin)=>start/(double)deck.Rate+(phase+period*Math.Round((bin-phase)/period))*dt;
        return new(60/(period*dt),best,Math.Max(0,Beat(peaks[0])),Beat(peaks[^1]));
    }

    public static MixPlan Plan(double a,double b,DjGrid left,DjGrid right)
    {
        if(left.Stable && right.Stable){
            double aligned=new[]{right.Bpm/2,right.Bpm,right.Bpm*2}.MinBy(v=>Math.Abs(v-left.Bpm));
            double period=60/left.Bpm;
            double start=left.Last-4*period;
            double duration=a-start;
            if(start>=.5 && start>=left.First-.01 && duration<=6*period &&
               right.First+duration<=Math.Min(b-.25,right.Last+.05) &&
               Math.Abs(aligned/left.Bpm-1)*duration<=.02)
                return new(MixKind.Smart,start,duration,right.First,1,1,Fade.EqualPower,Math.Min(left.Confidence,right.Confidence));
        }
        return MixPlanner.Plan(new(TailBars:0,FixedSeconds:1),a,b,null,null)!;
    }
}

public sealed class DjCache
{
    readonly Dictionary<(string path,long length,long modified,bool tail),DjGrid> items=new();
    public DjGrid Get(string path,WaveDeck deck,bool tail,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var file=new FileInfo(path);
        var key=(path,file.Length,file.LastWriteTimeUtc.Ticks,tail);
        lock(items) if(items.TryGetValue(key,out var hit)) return hit;
        var result=DjGrid.Measure(deck,tail,token);
        token.ThrowIfCancellationRequested();
        file.Refresh();
        if(file.Length!=key.Length || file.LastWriteTimeUtc.Ticks!=key.Ticks) throw new IOException();
        lock(items){
            if(items.Count>=96) items.Remove(items.Keys.First());
            items[key]=result;
        }
        return result;
    }
}
