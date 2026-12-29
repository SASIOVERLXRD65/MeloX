using System;
using System.Threading;
using MeloX.Audio;

static class PreparedChecks
{
    static void Check(bool value) {if(!value) throw new Exception("Predecoded source contract");}
    public static void Run(string ext)
    {
        var path=CodecProbe.Fixture(ext);
        var dry=new Effect(Target.Preset(Mode.Original),1);
        using var sequential=WaveDeck.Open(path);
        using var a=WaveDeck.PrepareLocal(path,default);
        using var b=WaveDeck.PrepareLocal(path,default);
        Check(a.Frames>=a.Rate*1.8 && a.Frames<a.Rate*2.2 && a.Frames==b.Frames);
        int n;
        long compared=0;
        while((n=sequential.Read(dry))!=0) {
            Check(a.Read(dry)==n);
            var actual=a.Samples(n);
            var expected=sequential.Samples(n);
            for(int i=0;i<actual.Length;i++) Check(Math.Abs(actual[i]-expected[i])<.00001);
            compared+=n;
        }
        Check(compared>=a.Rate*1.8 && compared==a.Frames);
        a.Seek(0);
        double seconds=a.Frames/(double)a.Rate;
        using var pair=new OverlapDeck(a,b,new(MixKind.Fixed,seconds-1,1,0,1,1,Fade.EqualPower,null));
        long total=0;
        double energy=0;
        while((n=pair.Read(dry))!=0) {
            foreach(float sample in pair.Samples(n)) energy+=sample*sample;
            total+=n;
        }
        Check(total==a.Frames*2-a.Rate && energy>1);
        pair.Seek(12000000);
        var before=pair.Samples(pair.Read(dry)).ToArray();
        pair.Seek(12000000);
        Check(pair.Samples(pair.Read(dry)).SequenceEqual(before));
        Console.WriteLine($"Prepared {ext} {a.Rate} Hz x {a.Channels}: decoded={a.Frames} compared={compared} mixed={total} seek=ok");
    }
}
