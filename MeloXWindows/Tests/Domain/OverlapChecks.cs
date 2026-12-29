using System;
using System.IO;
using MeloX.Audio;

static class OverlapChecks
{
    static void Check(bool value) { if(!value) throw new Exception("Overlap contract"); }
    internal static byte[] Tone(int rate,int channels,int frequency)
    {
        using var stream=new MemoryStream();
        using var w=new BinaryWriter(stream);
        int bytes=rate*3*channels*2;
        w.Write("RIFF"u8);w.Write(bytes+36);w.Write("WAVEfmt "u8);w.Write(16);
        w.Write((short)1);w.Write((short)channels);w.Write(rate);w.Write(rate*channels*2);
        w.Write((short)(channels*2));w.Write((short)16);w.Write("data"u8);w.Write(bytes);
        for(int i=0;i<3*rate;i++)
            for(int c=0;c<channels;c++)
                w.Write((short)(28000*Math.Sin(Math.Tau*(frequency+c*30)*i/rate)));
        return stream.ToArray();
    }
    public static void Run()
    {
        var twoSongs=new PairTimeline(60000000,50000000);
        Check(twoSongs.LyricTarget(2,true)==7 && twoSongs.LyricTarget(2,false)==2);
        Check(twoSongs.LyricTarget(0,true)==6 && twoSongs.LyricTarget(.95,true)==6);
        Check(twoSongs.LyricTarget(12,false)<6);
        foreach(var second in new[]{true,false})
        for(int i=0;i<5000;i++) {
            double position=(second?6:0)+i*.001;
            double local=twoSongs.LocalSeconds(position,second);
            Check(Math.Abs(twoSongs.LyricTarget(local,second)-position)<1e-8);
        }
        Console.WriteLine("Lyric taps: B 2s -> 7s, overlap -> 6s, 10000 round trips");
        var timeline=new PairTimeline(20000000,10000000);
        int slot=0,changes=0;
        foreach(long ticks in new long[]{0,19999999,20000000,20000000,21500000,5000000,21000000,30000000}) {
            int next=timeline.Slot(ticks);
            if(next!=slot) {changes++;slot=next;}
            var local=timeline.LocalSeconds(ticks/1e7,slot==1);
            Check(Math.Abs(local-(ticks<20000000?ticks:ticks-10000000)/1e7)<1e-8);
        }
        Check(changes==3 && slot==1);
        var clock=new TransitionClock(200);
        long old=clock.Revision;
        Check(!clock.Present(old,199,true,true));
        clock.Pause(true);
        Check(!clock.Present(old,240,true,true));
        long stale=clock.BeginSeek();
        long current=clock.BeginSeek();
        Check(!clock.EndSeek(stale) && !clock.Present(current,220,true,true));
        Check(clock.EndSeek(current));
        clock.Pause(false);
        Check(!clock.Present(old,300,true,true) && !clock.Present(current,100,true,true));
        Check(!clock.Present(current,200,false,true));
        Check(clock.Present(current,200,true,true) && !clock.Present(current,201,true,true));
        Check(clock.Completed && clock.BeginSeek()==0);
        var replaced=new TransitionClock(200);
        Check(!replaced.Present(1,200,true,false) && !replaced.Present(1,201,true,true));
        var aborted=new TransitionClock(200);
        aborted.Cancel();
        Check(!aborted.Present(1,201,true,true) && !aborted.Completed);
        var dry=new Effect(Target.Preset(Mode.Original),1);
        foreach(int rate in new[]{8000,44100,48000,96000})
        foreach(int channels in new[]{1,2}) {
            var a=Tone(rate,channels,220);
            var b=Tone(rate,channels,440);
            var plan=new MixPlan(MixKind.Fixed,1.125,1.25,.25,1,1,Fade.EqualPower,null);
            var x=WaveDeck.OpenSynthetic(a);
            var y=WaveDeck.OpenSynthetic(b);
            try {using var invalid=new OverlapDeck(x,y,plan with {StartRate=1.04});throw new Exception();}
            catch(NotSupportedException) {}
            using var mix=new OverlapDeck(x,y,plan);
            long first=(long)Math.Round(rate*plan.Start),length=rate*5/4;
            long total=first+3*rate-rate/4;
            Check(total==mix.Frames);
            var presentation=new TransitionClock(mix.Ticks(first+length));
            int n;
            while((n=mix.Read(dry))!=0) {
                var samples=mix.Samples(n);
                for(int k=0;k<samples.Length;k++) {
                    int frame=(int)(mix.Position-n)+k/channels;
                    int j=frame-(int)first+rate/4;
                    double phase=Math.Clamp((frame-first)/(double)(length-1),0,1);
                    double angle=phase*phase*(3-2*phase)*Math.PI/2;
                    double expected=(frame<3*rate?BitConverter.ToInt16(a,44+2*(frame*channels+k%channels))*Math.Cos(angle):0)
                        +(j>=0?BitConverter.ToInt16(b,44+2*(j*channels+k%channels))*Math.Sin(angle):0);
                    Check(Math.Abs(samples[k]-Math.Clamp(expected/32768,-1,1))<1e-6);
                }
            }
            Check(!presentation.Completed && !presentation.Present(1,mix.Ticks(first),true,true));
            Check(presentation.Present(1,mix.Ticks(first+length),true,true));
            Check(mix.IncomingOnly && !mix.Cancel() && mix.Position==total);
            mix.Seek(mix.Ticks(first+31));
            var copy=mix.Samples(mix.Read(dry)).ToArray();
            mix.Seek(mix.Ticks(first+31));
            Check(mix.Samples(mix.Read(dry)).SequenceEqual(copy));
            long before=GC.GetAllocatedBytesForCurrentThread();
            for(int i=0;i<20;i++) mix.Read(dry);
            Check(GC.GetAllocatedBytesForCurrentThread()==before);
            Check(mix.Cancel() && !mix.Cancel() && mix.Frames==3*rate);
            int pos=(int)mix.Position;
            Check(mix.Read(dry)>0 && mix.Samples(1)[0]==BitConverter.ToInt16(a,44+pos*2*channels)/32768f);
            mix.Seek(0);
            Check(!mix.IncomingOnly && mix.Position==0);
        }
        Console.WriteLine("Overlap: 8 PCM layouts, offset, unaligned cuts, clipping, reverse seek, cancellation, no read allocations");
    }
}
