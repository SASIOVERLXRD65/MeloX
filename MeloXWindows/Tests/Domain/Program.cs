using System.IO;
using MeloX.Audio;
using System;
using MeloX.Lyrics;
var duet=Timeline.Ttml("""
<tt xmlns:ttm="http://www.w3.org/ns/ttml#metadata"><body><div>
<p begin="00:00.000" end="2s" ttm:agent="v1"><span begin="0s" end="1s">朝</span><span begin="1s" end="2s">阳</span><span ttm:role="x-translation">Sunrise</span><span ttm:role="x-roman">zhāo yáng</span><span ttm:role="x-bg"><span begin="900ms" end="1.9s">啊</span></span></p>
<p begin="2s" end="00:00:04.000" ttm:agent="v2">河岸</p>
</div></body></tt>
""");
if(duet.Lines[0] is not {Text:"朝阳",Words.Length:2,Backing.Start:.9,Translation:"Sunrise",Roman:"zhāo yáng"} ||
    !duet.Lines[1].Right || duet.At(3)!=1 || duet.At(.1)!=0) throw new Exception("TTML vocal roles");
try { Timeline.Ttml("<!DOCTYPE tt><tt/>"); throw new Exception("DTD accepted"); } catch(System.Xml.XmlException) {}
Console.WriteLine("TTML duo, backing, inline annotations, reverse seek and DTD rejection passed");
if(OperatingSystem.IsWindows() && Array.Exists(args,x=>x=="--codecs")) {
    foreach(var ext in CodecProbe.Formats) {
        Console.WriteLine("Native decoder "+ext);
        Console.WriteLine(CodecProbe.Check(ext));
        PreparedChecks.Run(ext);
        using var exclusive=File.Open(CodecProbe.Fixture(ext),FileMode.Open,FileAccess.Read,FileShare.None);
    }
}
var sustained=new Word(3,2,"风");
foreach(var (clock,opacity) in new[]{(2d,.64),(3d,.64),(4d,.88),(5d,1d),(3.5,.82)})
    if(Math.Abs(Motion.Opacity(sustained,clock)-opacity)>1e-6) throw new Exception("Sustained lyric opacity");
ShuffleChecks.Run();
MixChecks.Run();
OverlapChecks.Run();
DjChecks.Run();
RangeChecks.Run().GetAwaiter().GetResult();
GlassChecks.Run();
DeckChecks.Run();
Word[] spaced=[new(1,.2,"晨"),new(2,.5,"光")];
foreach(var (time,sung,active) in new[]{(.9,-1,-1),(1,0,0),(1.5,0,-1),(2,1,1),(2.6,1,-1),(1.6,0,-1),(.8,-1,-1)})
    if(Motion.Progress(spaced,time)!=(sung,active)) throw new Exception("Gap/seek lyric state");
var plain = new Timeline("invalid","[00:03:25][00:01.25]测试\n[ar:x]");
if(plain.Lines.Count!=2 || plain.Lines[0].Duration!=2 || plain.At(3.25)!=1 ||
   plain.At(1.25)!=0 || plain.At(1)!=-1) throw new Exception("LRC/seek");
var timed = new Timeline("[1000,900](1000,200,0)合(1200,700)成","[00:01]忽略");
if(timed.Lines[0].Text!="合成" || timed.Lines[0].Words[1]!=new Word(1.2,.7,"成"))
    throw new Exception("YRC");
Console.WriteLine("LRC, YRC and seek passed");
foreach (var mode in Enum.GetValues<Mode>()) {
    using var graph = new Graph(48000,2);
    graph.Apply(Target.Preset(mode,[2,1,0,0,0,0,0,0,0,0]),1);
    var block = new float[2048];
    bool changed=false;
    for(int b=0;b<64;b++){
        for(int i=0;i<block.Length;i++) block[i]=(float)(.4*Math.Sin((i+b*2048)*.071));
        var dry=(float[])block.Clone();
        graph.Render(block,1024);
        for(int i=0;i<block.Length;i++) {
            if(!float.IsFinite(block[i]) || Math.Abs(block[i])>1) throw new Exception("Peak");
            changed |= block[i]!=dry[i];
        }
    }
    if(mode==Mode.Original && changed || mode==Mode.Bass && !changed) throw new Exception("Mix");
}
Console.WriteLine("Nine DSP targets rendered through native ABI");
var segment=Motion.Segments(new Line(2,3,"春🌙风",[]));
if(segment.Length!=3 || segment[1].Text!="🌙" || Motion.Pulse(segment[1],3.5)!=1 ||
    Motion.Pulse(segment[1],2)!=0 || Motion.Pulse(segment[1],5)!=0) throw new Exception("Grapheme and pulse");
var gap=new Timeline("[5000,500](5000,500)甲\n[12000,500](12000,500)乙","");
if(Motion.Countdown(gap,2)!=3 || Motion.Countdown(gap,10.5)!=2 || Motion.Countdown(gap,12)!=0 ||
    Motion.Near(gap,5.2)!="甲" || Motion.Near(gap,6)!=null) throw new Exception("Interlude and alignment");
Console.WriteLine("Grapheme, clock pulse, countdown and alignment passed");
var display=new Timeline("[2000,1000](2000,1000)晨光！\n[3100,800](3100,800)纸船\n[4200,500](4200,500)水面","");
var original=new Timeline("","[00:01]晨光\n[00:02]纸船");
var aligned=Annotation.Align(display,original,"[00:04.21]Water","[00:01.1]Dawn\n[00:02.5]Paper boat");
if(aligned[0]!="Dawn" || aligned[1]!="Paper boat" || aligned[2]!="Water") throw new Exception("YRC/LRC transfer");
var once=Annotation.Attach(display,new Timeline("","[00:02.65]One"));
if(once[0]!=null || once[1]!="One" || once[2]!=null) throw new Exception("Repeated annotation");
if(FocusScroll.Target(0,100,800,400,1800,.25,0)!=100 || FocusScroll.Target(0,100,800,400,1800,.25,1)!=500)
    throw new Exception("Long row anchor");
var follow=new FocusScroll();
follow.Browse(100);
follow.Request();
if(follow.Ready(2599) || !follow.Ready(2600)) throw new Exception("Manual browsing interrupted");
follow.Browse(3000);
follow.Seek();
if(!follow.Ready(3001)) throw new Exception("Explicit seek did not restore focus");
follow.Reset();
if(follow.Ready(9000)) throw new Exception("Stale track follow");
if(FocusScroll.Target(100,300,100,500,2000,.25)!=300 ||
   FocusScroll.Target(0,0,60,500,2000,.25)!=0 ||
   FocusScroll.Target(1490,450,60,500,2000,.25)!=1500 ||
   FocusScroll.Target(0,120,100,500,400,.25)!=0) throw new Exception("Measured anchors");
foreach(int hz in new[]{60,120,144,165,240}) {
    double x=0;
    for(int j=0;j<hz;j++) x=FocusScroll.Step(x,600,1d/hz,false);
    if(x!=600 || FocusScroll.Step(x,100,.01,true)!=100) throw new Exception("Focus convergence");
    double y=FocusScroll.Step(x,1200,.01,false);
    double z=FocusScroll.Step(y,0,.01,false);
    if(y<=x || z>=y || z<=0) throw new Exception("Interrupted reversal");
}
Console.WriteLine("Variable-height anchors, manual hold, seek, reversal, reduced motion and frame steps passed");
