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
            Full(true);
            SwitchPanel(true,false);
            await Task.Delay(450);
            if(pairButton==null) throw new Exception("Pair command missing");
            pairStarted=new(TaskCreationOptions.RunContinuationsAsynchronously);
            int startsBefore=waveStarts;
            ((IInvokeProvider)FrameworkElementAutomationPeer.CreatePeerForElement(pairButton)).Invoke();
            var selected=await pairStarted.Task.WaitAsync(TimeSpan.FromSeconds(8));
            if(waveStarts!=startsBefore+1) throw new Exception("Pair source count");
            string state="no verified device clock";
            if(pair!=null && player.PlaybackSession.PlaybackState==MediaPlaybackState.Playing) {
                TogglePlayback();
                await Task.Delay(160);
                var clock=player.PlaybackSession;
                if(pair!=null && clock.PlaybackState==MediaPlaybackState.Paused && clock.CanSeek) {
                    clock.Position=TimeSpan.FromSeconds(2.2);
                    await Task.Delay(350);
                    if(queue.SelectedIndex!=1 || Math.Abs(TrackSeconds(clock.Position.TotalSeconds)-1.2)>.1)
                        throw new Exception("Pair forward seek");
                    clock.Position=TimeSpan.FromSeconds(.5);
                    await Task.Delay(350);
                    if(queue.SelectedIndex!=0 || waveStarts!=startsBefore+1) throw new Exception("Pair backward seek");
                    TogglePlayback();
                    state="device seek verified";
                }
            }
            StopTrack();
            await selected.Finished.WaitAsync(TimeSpan.FromSeconds(4));
            if(pair!=null || wave!=null || active!=null) throw new Exception("Pair release");
            return "Queue WAV command -> MediaPlayer, seekable 144000 frames, released; "+state;
        } finally {
            pairStarted=null;
            StopTrack();
            Full(false);
            editing=true;
            try {queue.Items.Clear();} finally {editing=false;}
        }
    }
}
