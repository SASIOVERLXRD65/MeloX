using MeloX.Audio;
using System;
using MeloX.Lyrics;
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
