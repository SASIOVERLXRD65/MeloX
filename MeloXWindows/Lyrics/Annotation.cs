using System.Text;

namespace MeloX.Lyrics;

// Desktop LyricParser.transferSecondaryLyrics: align on the LRC clock first,
// then transfer to YRC in order. Never share a translation between neighbors.
public static class Annotation
{
    const double Tolerance=.75,Window=5;
    static string Key(string value)=>string.Concat(value.Normalize(NormalizationForm.FormKD)
        .Where(char.IsLetterOrDigit)).ToUpperInvariant();

    public static string?[] Attach(Timeline primary,Timeline? secondary)
    {
        var lines=primary.Lines;
        var result=new string?[lines.Count];
        if(secondary==null || lines.Count==0) return result;
        int i=0;
        foreach(var sub in secondary.Lines) {
            double d=Math.Abs(lines[i].Start-sub.Start);
            while(i+1<lines.Count) {
                double next=Math.Abs(lines[i+1].Start-sub.Start);
                if(next>d || next==d && (lines[i].Words.Length>0 || lines[i+1].Words.Length==0)) break;
                i++; d=next;
            }
            if(d<=Tolerance && sub.Text.Trim()!=lines[i].Text.Trim()) result[i]??=sub.Text.Trim();
        }
        return result;
    }

    public static string?[] Align(Timeline display,Timeline original,string synced,string plain)
    {
        var direct=Attach(display,new Timeline(synced,synced));
        var standard=new Timeline("",plain);
        if(standard.Lines.Count==0) return direct;
        if(original.Lines.Count==0 || !display.Lines.Any(l=>l.Words.Length!=0)) {
            var fallback=Attach(display,standard);
            for(int i=0;i<direct.Length;i++) direct[i]??=fallback[i];
            return direct;
        }
        var source=Attach(original,standard);
        var keys=display.Lines.Select(l=>Key(l.Text)).ToArray();
        var result=new string?[keys.Length];
        int first=0;
        for(int i=0;i<source.Length && first<keys.Length;i++) {
            if(source[i]==null) continue;
            var line=original.Lines[i];
            string key=Key(line.Text);
            int match=-1,near=-1;
            double best=Window+1,closest=Tolerance+1;
            while(first<keys.Length && display.Lines[first].Start<line.Start-Window) first++;
            for(int j=first;j<keys.Length && display.Lines[j].Start<=line.Start+Window;j++) {
                var candidate=display.Lines[j];
                double delta=Math.Abs(candidate.Start-line.Start);
                if(key!="" && key==keys[j] && delta<best) {best=delta;match=j;}
                if(candidate.Words.Length>0 && delta<=Tolerance && delta<closest) {closest=delta;near=j;}
            }
            if(match<0) match=near;
            if(match>=0) {result[match]=source[i]; first=match+1;}
        }
        for(int i=0;i<result.Length;i++) {
            if(result[i]!=null || direct[i] is not string text) continue;
            if(i>0 && result[i-1] is {} before && Key(before)==Key(text)) continue;
            if(i+1<result.Length && result[i+1] is {} after && Key(after)==Key(text)) continue;
            result[i]=text;
        }
        return result;
    }
}
