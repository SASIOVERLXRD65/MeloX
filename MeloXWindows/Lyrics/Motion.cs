using System.Globalization;

namespace MeloX.Lyrics;

public static class Motion
{
    // DesktopSynchronizedLyricText.opacity(for:at:), measured on the media clock.
    public static double Opacity(Word word,double seconds)
    {
        if(seconds>=word.Start+word.Duration) return 1;
        if(seconds<=word.Start) return .64;
        return .76+.24*Math.Clamp((seconds-word.Start)/Math.Max(.01,word.Duration),0,1);
    }

    // Gaps retain completed words but have no pulse. Recompute on backwards seeks.
    public static (int sung,int active) Progress(Word[] words,double time)
    {
        int sung=-1,active=-1;
        for(int i=0;i<words.Length;i++) {
            var word=words[i];
            if(word.Start>time) break;
            sung=i;
            active=time<word.Start+word.Duration?i:-1;
        }
        return (sung,active);
    }

    public static Word[] Segments(Line line)
    {
        if(line.Words.Length>0) return line.Words;
        var boundaries=StringInfo.ParseCombiningCharacters(line.Text);
        if(boundaries.Length is 0 or >160 || line.Duration<=0) return [];
        double span=line.Duration/boundaries.Length;
        return boundaries.Select((start,i)=>new Word(line.Start+i*span,span,
            line.Text[start..(i+1<boundaries.Length?boundaries[i+1]:line.Text.Length)])).ToArray();
    }

    public static string? Near(Timeline? track,double time)
    {
        if(track==null || track.Lines.Count==0) return null;
        var i=track.At(time);
        Line? nearest=i<0?null:track.Lines[i];
        if(i+1<track.Lines.Count && (nearest==null || track.Lines[i+1].Start-time<time-nearest.Start))
            nearest=track.Lines[i+1];
        return nearest!=null && Math.Abs(time-nearest.Start)<=.45?nearest.Text:null;
    }

    public static double Pulse(Word word,double time)
    {
        if(word.Duration<=0 || time<=word.Start || time>=word.Start+word.Duration) return 0;
        return Math.Sin(Math.PI*(time-word.Start)/word.Duration)*Math.Min(1,word.Duration/.7);
    }

    public static int Countdown(Timeline timeline,double time)
    {
        int i=timeline.At(time);
        if(i+1>=timeline.Lines.Count) return 0;
        double next=timeline.Lines[i+1].Start;
        double end=i<0 ? 0 : timeline.Lines[i].Words.LastOrDefault() is {} last ?
            last.Start+last.Duration : timeline.Lines[i].Start+timeline.Lines[i].Duration;
        return time>=end && next-end>=4 && next-time<=3 ? (int)Math.Ceiling(next-time) : 0;
    }
}
