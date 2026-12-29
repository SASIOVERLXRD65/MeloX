namespace MeloX.Audio;

// Port of MeloX/Core/Playback/Queue/SmartShuffle.swift (808db501). A position
// identifies an entry; the same recording may legitimately occur several times.
public enum Strategy { Pure, Balanced, Custom }
public enum Repeat { Off, All, One }
public sealed record Preferences(Strategy Strategy=Strategy.Balanced,double Frequency=.5,double Similarity=.5);
public readonly record struct SongKey(string Id,string? Artist=null,string? Album=null,double? Tempo=null)
{
    public double Affinity(SongKey other)
    {
        double value=0;
        if(!string.IsNullOrEmpty(Artist) && Artist==other.Artist) value+=.65;
        if(!string.IsNullOrEmpty(Album) && Album==other.Album) value+=.35;
        if(Tempo is >0 and <double.PositiveInfinity && other.Tempo is >0 and <double.PositiveInfinity)
            value+=.5*(1-Math.Min(1,Math.Abs(Tempo.Value-other.Tempo.Value)/45));
        return value;
    }
}

public static class SmartShuffle
{
    public static int[] Order(SongKey[] songs,int[] order,int keep,Preferences options,IEnumerable<string> history,Random rng)
    {
        if(keep<0 || keep>order.Length || order.Length!=songs.Length ||
           order.Any(i=>i<0 || i>=songs.Length) || order.Distinct().Count()!=order.Length) throw new ArgumentException();
        var pool=order[keep..];
        rng.Shuffle(pool);
        if(options.Strategy==Strategy.Pure || pool.Length<2) return [..order[..keep],..pool];
        var starts=history.TakeLast(512).ToArray();
        var counts=starts.GroupBy(x=>x).ToDictionary(g=>g.Key,g=>g.Count());
        var recent=starts.TakeLast(12).ToHashSet();
        bool balanced=options.Strategy==Strategy.Balanced;
        double frequency=balanced?-.4:2*Math.Clamp(options.Frequency,0,1)-1;
        double similarity=balanced?-.85:2*Math.Clamp(options.Similarity,0,1)-1;
        var result=order.ToArray();
        for(int at=keep;at<result.Length;at++) {
            int last=result.Length-at-1,winner=last;
            double best=double.NegativeInfinity;
            for(int slot=Math.Max(0,last-11);slot<=last;slot++) {
                var song=songs[pool[slot]];
                double count=counts.GetValueOrDefault(song.Id);
                double score=rng.NextDouble()+frequency*count/(count+2)*1.8;
                if(at>0) {
                    var previous=songs[result[at-1]];
                    score+=similarity*song.Affinity(previous);
                    if(song.Id.Length>0 && previous.Id==song.Id) score-=5;
                }
                if(balanced) {
                    if(at-keep<5 && recent.Contains(song.Id)) score-=1;
                    if(at>=2 && !string.IsNullOrEmpty(song.Artist) && song.Artist==songs[result[at-2]].Artist) score-=.45;
                }
                if(score>best) {best=score;winner=slot;}
            }
            result[at]=pool[winner];
            pool[winner]=pool[last];
        }
        return result;
    }

    public static int[] Upcoming(int[] order,int current,bool wrap)
    {
        int at=Array.IndexOf(order,current);
        if(at<0) return order.ToArray();
        return wrap?[..order[(at+1)..],..order[..at]]:order[(at+1)..];
    }
}
