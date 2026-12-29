using System;
using System.IO;

namespace MeloX;

internal static class DjPulse
{
    internal static byte[] Signal(double bpm,double phase,double change=0)
    {
        const int rate=48000,frames=rate*12;
        using var stream=new MemoryStream();
        using var w=new BinaryWriter(stream);
        w.Write("RIFF"u8);w.Write(36+frames*2);w.Write("WAVEfmt "u8);w.Write(16);
        w.Write((short)1);w.Write((short)1);w.Write(rate);w.Write(rate*2);
        w.Write((short)2);w.Write((short)16);w.Write("data"u8);w.Write(frames*2);
        for(int i=0;i<frames;i++){
            double t=i/(double)rate;
            double d=t-phase;
            if(change>0 && t>=6){d-=6;bpm=change;}
            bool pulse=bpm>0 && d>=0 && d%(60/bpm)<.018;
            w.Write((short)((pulse?3500:120)*Math.Sin(2*Math.PI*500*t)));
        }
        return stream.ToArray();
    }
}
