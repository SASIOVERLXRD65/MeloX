using System;
using MeloX.Lyrics;
var plain = new Timeline("invalid","[00:03:25][00:01.25]测试\n[ar:x]");
if(plain.Lines.Count!=2 || plain.Lines[0].Duration!=2 || plain.At(3.25)!=1 ||
   plain.At(1.25)!=0 || plain.At(1)!=-1) throw new Exception("LRC/seek");
var timed = new Timeline("[1000,900](1000,200,0)合(1200,700)成","[00:01]忽略");
if(timed.Lines[0].Text!="合成" || timed.Lines[0].Words[1]!=new Word(1.2,.7,"成"))
    throw new Exception("YRC");
Console.WriteLine("LRC, YRC and seek passed");
