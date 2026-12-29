using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Windows.Storage;
using Windows.Media.Playback;

namespace MeloX;

sealed partial class Desktop
{
    readonly System.Collections.Generic.Dictionary<Entry,Uri> pairFixtures=new();
    TaskCompletionSource<WaveSource>? pairStarted;

    async Task<string> CheckQueuePair()
    {
        if(!Smoke || queue.Items.Count!=0) throw new InvalidOperationException("Pair fixture isolation");
        async Task<Entry> Tone(int hz) {
            var path=Path.Combine(smokeFolder,$"pair-{hz}.wav");
            await File.WriteAllBytesAsync(path,WaveProbe.Tone(hz));
            return new Entry(null,await StorageFile.GetFileFromPathAsync(path));
        }
        var first=await Tone(220);
        var second=await Tone(440);
        var third=await Tone(660);
        byte[] networkTone=WaveProbe.Tone(440);
        await using var server=new PairFixture(networkTone);
        var broken=Path.Combine(smokeFolder,"pair-truncated.wav");
        await File.WriteAllBytesAsync(broken,WaveProbe.Tone(330)[..60]);
        try {
            using var unexpected=OpenPair(first.File!.Path,broken).deck;
            throw new Exception("Truncated successor accepted");
        } catch(InvalidDataException) { }
        using(var released=File.Open(first.File!.Path,FileMode.Open,FileAccess.Read,FileShare.None)) { }
        var prepared=OpenPair(first.File!.Path,second.File!.Path);
        using(var input=prepared.deck) {
            if(input.Frames!=144000 || prepared.boundary!=20000000 || prepared.offset!=10000000)
                throw new Exception("Pair timeline");
            input.Seek(15000000);
            var dry=new MeloX.Audio.Effect(MeloX.Audio.Target.Preset(MeloX.Audio.Mode.Original),1);
            var before=input.Samples(input.Read(dry)).ToArray();
            input.Seek(15000000);
            if(!input.Samples(input.Read(dry)).SequenceEqual(before)) throw new Exception("Pair seek");
        }
        editing=true;
        try {
            queue.Items.Add(first);
            queue.Items.Add(second);
            queue.Items.Add(third);
            queue.SelectedIndex=0;
        } finally {editing=false;}
        try {
            var invalid=new Entry(null,await StorageFile.GetFileFromPathAsync(broken));
            queue.Items.Insert(1,invalid);
            var prior=active;
            int count=waveStarts;
            await PlayPair(first,invalid);
            if(queue.SelectedIndex!=0 || !ReferenceEquals(active,prior) || waveStarts!=count ||
                pair!=null || !outputReport.Text.StartsWith("无法交叉播放"))
                throw new Exception("Invalid pair changed selection or started playback");
            queue.Items.RemoveAt(1);
            pairFixtures[second]=server.Address("denied");
            await PlayPair(first,second);
            if(waveStarts!=count || active!=prior || !outputReport.Text.Contains("授权"))
                throw new Exception("Denied source selected");
            pairFixtures[second]=server.Address("slow");
            var obsolete=PlayPair(first,second);
            await server.Stalled.Task.WaitAsync(TimeSpan.FromSeconds(5));
            CancelPairPreparation();
            await obsolete.WaitAsync(TimeSpan.FromSeconds(3));
            if(waveStarts!=count || active!=prior || queue.SelectedIndex!=0)
                throw new Exception("Obsolete preparation committed");
            pairFixtures[second]=server.Address("good");
            var flac=await StorageFile.GetFileFromPathAsync(MeloX.Audio.CodecProbe.Fixture("flac"));
            editing=true;
            try {
                first=new Entry(null,flac);
                queue.Items[0]=first;
                queue.SelectedIndex=0;
            } finally {editing=false;}
            var left=await ResolvePair(first,"standard",default);
            var right=await ResolvePair(second,"standard",default);
            var decoded=await Task.Run(()=>OpenPair(left,right,default));
            var maxError=await WaveProbe.CheckFixturePair(decoded.deck,networkTone).WaitAsync(TimeSpan.FromSeconds(15));
            int requests=server.Requests;
            outputReport.Text="";
            Full(true);
            SwitchPanel(true,false);
            await Task.Delay(450);
            if(pairButton==null) throw new Exception("Pair command missing");
            pairStarted=new(TaskCreationOptions.RunContinuationsAsynchronously);
            int startsBefore=waveStarts;
            ((IInvokeProvider)FrameworkElementAutomationPeer.CreatePeerForElement(pairButton)).Invoke();
            var selected=await pairStarted.Task.WaitAsync(TimeSpan.FromSeconds(8));
            if(waveStarts!=startsBefore+1 || server.Requests<=requests) throw new Exception("Pair source count");
            string state="no verified device clock";
            if((await Windows.Devices.Enumeration.DeviceInformation.FindAllAsync(
                Windows.Devices.Enumeration.DeviceClass.AudioRender)).Count>0) {
                for(int i=0;i<80 && pair!=null && player.PlaybackSession.Position.TotalSeconds<.1;i++)
                    await Task.Delay(40);
                if(pair==null || player.PlaybackSession.PlaybackState!=MediaPlaybackState.Playing ||
                   player.PlaybackSession.Position.TotalSeconds<.1) throw new Exception("Pair clock unavailable");
                TogglePlayback();
                await Task.Delay(160);
                var clock=player.PlaybackSession;
                if(pair!=null && clock.PlaybackState==MediaPlaybackState.Paused && clock.CanSeek) {
                    var paused=clock.Position;
                    await Task.Delay(200);
                    if((clock.Position-paused).Duration().TotalMilliseconds>40) throw new Exception("Pair paused drift");
                    clock.Position=TimeSpan.FromSeconds(2.2);
                    await Task.Delay(350);
                    if(queue.SelectedIndex!=1 || Math.Abs(TrackSeconds(clock.Position.TotalSeconds)-1.2)>.1)
                        throw new Exception("Pair forward seek");
                    clock.Position=TimeSpan.FromSeconds(.5);
                    await Task.Delay(350);
                    if(queue.SelectedIndex!=0 || waveStarts!=startsBefore+1) throw new Exception("Pair backward seek");
                    TogglePlayback();
                    for(int i=0;i<120 && queue.SelectedIndex==0;i++) await Task.Delay(40);
                    if(queue.SelectedIndex!=1 || waveStarts!=startsBefore+1 || !ReferenceEquals(currentTrack,second))
                        throw new Exception("Pair resume or A/B handoff");
                    for(int i=0;i<120 && waveStarts==startsBefore+1;i++) await Task.Delay(40);
                    if(queue.SelectedIndex!=2 || waveStarts!=startsBefore+2 || !ReferenceEquals(currentTrack,third))
                        throw new Exception("Pair natural advance to C");
                    state="device pause, resume, seek and A/B/C advance verified";
                } else throw new Exception("Pair did not pause or cannot seek");
            }
            StopTrack();
            await selected.Finished.WaitAsync(TimeSpan.FromSeconds(4));
            if(pair!=null || wave!=null || active!=null) throw new Exception("Pair release");
            return $"MF FLAC/HTTP maxError={maxError}; Queue FLAC + HTTP Range WAV -> MediaPlayer, denial and cancellation checked, seekable 144000 frames, released; "+state;
        } finally {
            pairFixtures.Clear();
            pairStarted=null;
            StopTrack();
            Full(false);
            editing=true;
            try {queue.Items.Clear();} finally {editing=false;}
        }
    }
}
