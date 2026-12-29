using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using MeloX;
using MeloX.Audio;

static class RangeChecks
{
    static void Check(bool value) { if(!value) throw new Exception("HTTP pair contract"); }
    static readonly Effect dry=new(Target.Preset(Mode.Original),1);
    static void Reject<T>(Action operation) where T:Exception
    {
        try {operation();} catch(T) {return;}
        throw new Exception("Missing "+typeof(T).Name);
    }
    public static async Task Run()
    {
        var data=OverlapChecks.Tone(48000,2,220);
        await using var server=new PairFixture(data);
        WaveDeck Open(string name)=>WaveDeck.PrepareLoopback(server.Address(name),default);
        Reject<InvalidDataException>(()=>WaveDeck.PrepareStream(server.Address("good"),default));
        Reject<InvalidDataException>(()=>WaveDeck.PrepareStream(new Uri("https://example.com/audio.wav"),default));
        Check(server.Requests==0);
        Reject<UnauthorizedAccessException>(()=>Open("denied"));
        foreach(string path in new[]{"ignore","redirect","wrong"}) Reject<InvalidDataException>(()=>Open(path));
        Check(server.Requests==4);
        void BeyondWindow(string scenario) {
            using var source=Open(scenario);
            source.Seek(TimeSpan.TicksPerSecond);
            source.Read(dry);
        }
        Reject<InvalidDataException>(()=>BeyondWindow("changed"));
        Reject<UnauthorizedAccessException>(()=>BeyondWindow("expired"));
        Reject<IOException>(()=>BeyondWindow("short"));
        using(var deck=Open("good"))
        using(var local=WaveDeck.OpenSynthetic(data)) {
            int prior=server.Requests;
            await Task.Delay(40);
            Check(server.Requests==prior);
            foreach(long pos in new[]{0L,20000000,500000,29999999,0}) {
                Check(deck.Seek(pos)==local.Seek(pos));
                for(int i=0;i<60;i++) {
                    int n=deck.Read(dry);
                    Check(n==local.Read(dry) && deck.Samples(n).SequenceEqual(local.Samples(n)));
                }
            }
        }
        using(var pair=new OverlapDeck(Open("good"),Open("good"),new(MixKind.Fixed,2,1,0,1,1,Fade.EqualPower,null)))
        using(var reference=new OverlapDeck(WaveDeck.OpenSynthetic(data),WaveDeck.OpenSynthetic(data),
            new(MixKind.Fixed,2,1,0,1,1,Fade.EqualPower,null))) {
            int n;
            while((n=pair.Read(dry))>0)
                Check(n==reference.Read(dry) && pair.Samples(n).SequenceEqual(reference.Samples(n)));
            Check(pair.Position==240000);
            pair.Seek(21500000);reference.Seek(21500000);
            Check(pair.Samples(pair.Read(dry)).SequenceEqual(reference.Samples(reference.Read(dry))));
        }
        using(var pair=new OverlapDeck(Open("hang"),Open("good"),new(MixKind.Fixed,2,1,0,1,1,Fade.EqualPower,null))) {
            pair.Seek(10000000);
            var blocked=Task.Run(()=>Reject<OperationCanceledException>(()=>pair.Read(dry)));
            await server.Stalled.Task.WaitAsync(TimeSpan.FromSeconds(3));
            pair.AbortReads();
            await blocked.WaitAsync(TimeSpan.FromMilliseconds(800));
        }
        await using var slow=new PairFixture(data);
        Reject<OperationCanceledException>(()=>WaveDeck.PrepareLoopback(slow.Address("slow"),default,120));
        Console.WriteLine("Range pair: 240000 frames exact, reverse seek, idle, HTTP denial, redirect, expiry, changed ETag, truncated body, timeout, abort");
    }
}
