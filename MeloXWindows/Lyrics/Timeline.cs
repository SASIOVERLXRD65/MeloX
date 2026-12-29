using System.Globalization;
using System.Text.RegularExpressions;

namespace MeloX.Lyrics;

public record Word(double Start, double Duration, string Text);
public record Line(double Start, double Duration, string Text, Word[] Words)
{
    public bool Right {get;init;}
    public string? Translation {get;init;}
    public string? Roman {get;init;}
    public Line? Backing {get;init;}
}

public sealed partial class Timeline
{
    static readonly Regex Stamp = Pattern(@"\[([0-9]+):([0-9]+(?:[.:][0-9]+)?)\]");
    static readonly Regex Header = Pattern(@"^\[([0-9]+),([0-9]+)\]");
    static readonly Regex Syllable = Pattern(@"\(([0-9]+),([0-9]+)(?:,[^)]*)?\)");
    static Regex Pattern(string pattern) => new(pattern, RegexOptions.NonBacktracking);
    public IReadOnlyList<Line> Lines { get; }

    public Timeline(string yrc, string lrc)
    {
        var timed = Parse(yrc,true).OrderBy(l=>l.Start).ToArray();
        if (timed.Length > 0) { Lines=timed; return; }
        var lines = Parse(lrc,false).OrderBy(l=>l.Start).ToArray();
        for (int i=0;i<lines.Length;i++) {
            double gap = i+1<lines.Length ? lines[i+1].Start-lines[i].Start : 0;
            int count = StringInfo.ParseCombiningCharacters(string.Concat(lines[i].Text.Where(c=>!char.IsWhiteSpace(c)))).Length;
            lines[i] = lines[i] with { Duration = gap>0 ? gap : Math.Clamp(.32*count,2,8) };
        }
        Lines=lines;
    }

    static IEnumerable<Line> Parse(string source,bool yrc)
    {
        foreach (string row in source.Split(['\r','\n'],StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries)) {
            var stamps=(yrc ? Header : Stamp).Matches(row);
            if (stamps.Count==0) continue;
            string text=row[(stamps[^1].Index+stamps[^1].Length)..].Trim();
            if (text.Length==0) continue;
            foreach (Match m in stamps) {
                if (!int.TryParse(m.Groups[1].Value,out var start)) continue;
                if (!yrc) {
                    if (double.TryParse(m.Groups[2].Value.Replace(':','.'),NumberStyles.AllowDecimalPoint,
                        CultureInfo.InvariantCulture,out var sec) && double.IsFinite(sec))
                        yield return new Line(start*60d+sec,0,text,[]);
                    continue;
                }
                if (!int.TryParse(m.Groups[2].Value,out var duration)) continue;
                var marks=Syllable.Matches(text);
                var words=new List<Word>();
                for (int j=0;j<marks.Count;j++) {
                    var mark=marks[j];
                    int end=j+1<marks.Count ? marks[j+1].Index : text.Length;
                    string part=text[(mark.Index+mark.Length)..end];
                    if (part.Length>0 && int.TryParse(mark.Groups[1].Value,out int ms)
                        && int.TryParse(mark.Groups[2].Value,out int len))
                        words.Add(new Word(ms/1000d,len/1000d,part));
                }
                if (marks.Count>0 && words.Count==0) continue;
                yield return new Line(start/1000d,duration/1000d,
                    words.Count==0 ? text : string.Concat(words.Select(w=>w.Text)),words.ToArray());
            }
        }
    }

    public int At(double seconds)
    {
        int lo=0,hi=Lines.Count;
        while (lo<hi) {
            int mid=lo+(hi-lo)/2;
            if (Lines[mid].Start<=seconds) lo=mid+1;
            else hi=mid;
        }
        return lo-1;
    }
}
