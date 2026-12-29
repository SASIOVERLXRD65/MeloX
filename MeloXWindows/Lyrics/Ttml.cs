using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace MeloX.Lyrics;

// Local TTML only. Resolve role and agent by local name regardless of namespace prefix.
public sealed partial class Timeline
{
    Timeline(Line[] lines)=>Lines=lines;

    public static Timeline Ttml(string xml)
    {
        using var reader=XmlReader.Create(new StringReader(xml),new XmlReaderSettings {
            DtdProcessing=DtdProcessing.Prohibit, XmlResolver=null, MaxCharactersInDocument=1048576
        });
        var document=XDocument.Load(reader,LoadOptions.PreserveWhitespace);
        if(document.Root?.Name.LocalName!="tt" || document.Descendants().Take(40001).Count()>40000)
            throw new FormatException();
        static string? Attr(XElement e,string name)=>e.Attributes().FirstOrDefault(a=>a.Name.LocalName==name)?.Value;
        static string Role(XElement e)=>Attr(e,"role")??"";
        static double? Clock(string? raw)
        {
            if(raw==null) return null;
            bool ms=raw.EndsWith("ms",StringComparison.Ordinal);
            var fields=(ms?raw[..^2]:raw.TrimEnd('s')).Split(':');
            if(fields.Length is 0 or >3) return null;
            double value=0;
            foreach(var field in fields) {
                if(!double.TryParse(field,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var part) ||
                    !double.IsFinite(part) || part<0) return null;
                value=value*60+part;
            }
            if(ms) value/=1000;
            return value<=86400?value:null;
        }
        static Line? Read(XElement element,double start,double end,bool flipped)
        {
            var words=new List<Word>();
            string? translation=null,roman=null;
            var text=new System.Text.StringBuilder();
            foreach(var node in element.Nodes()) {
                if(node is XText bare) {
                    string value=bare.Value;
                    if(value.Contains('\n') && string.IsNullOrWhiteSpace(value)) continue;
                    if(value.Length>0 && words.Count>0 && string.IsNullOrWhiteSpace(value))
                        words[^1]=words[^1] with {Text=words[^1].Text+value};
                    text.Append(value);
                    continue;
                }
                if(node is not XElement child) continue;
                switch(Role(child)) {
                    case "x-bg": continue;
                    case "x-translation": translation??=child.Value.Trim();continue;
                    case "x-roman": roman??=child.Value.Trim();continue;
                }
                text.Append(child.Value);
                if(Clock(Attr(child,"begin")) is double a && Clock(Attr(child,"end")) is double b && b>=a &&
                   child.Value.Length!=0 && (words.Count==0 || a>=words[^1].Start))
                    words.Add(new Word(a,b-a,child.Value));
            }
            var lyric=text.ToString().Trim();
            if(lyric.Length==0 || lyric.Length>8192) return null;
            if(string.Concat(words.Select(w=>w.Text)).Trim()!=lyric) words.Clear();
            return new Line(start,end-start,lyric,words.ToArray()){
                Right=flipped,Translation=translation,Roman=roman
            };
        }
        string? primary=null;
        var rows=new List<Line>();
        foreach(var p in document.Descendants().Where(e=>e.Name.LocalName=="p")) {
            if(Clock(Attr(p,"begin")) is not double start || Clock(Attr(p,"end")) is not double end || end<start) continue;
            var singer=Attr(p,"agent");
            primary??=singer;
            bool right=singer!=null && singer!=primary;
            if(Read(p,start,end,right) is not {} line) continue;
            var bg=p.Elements().FirstOrDefault(e=>Role(e)=="x-bg");
            if(bg!=null) {
                var a=Clock(Attr(bg,"begin"))??Clock(Attr(bg.Elements().FirstOrDefault()??bg,"begin"))??start;
                var b=Clock(Attr(bg,"end"))??Clock(Attr(bg.Elements().LastOrDefault()??bg,"end"))??end;
                if(b>a) line=line with {Backing=Read(bg,a,b,right)};
            }
            rows.Add(line);
            if(rows.Count>4000) throw new FormatException();
        }
        if(rows.Count==0) throw new FormatException();
        return new Timeline(rows.OrderBy(r=>r.Start).ToArray());
    }
}
