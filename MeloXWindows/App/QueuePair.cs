using System;
using System.IO;
using System.Threading.Tasks;
using MeloX.Audio;
using Microsoft.UI.Xaml.Controls;
using Windows.Media;
using Windows.Media.Playback;

namespace MeloX;

sealed partial class Desktop
{
    // Explicit two-track command. The source has one seekable timeline; the
    // selection and lyrics use the presented (never the produced) frame.
    sealed record Pair(Entry First,Entry Second,PairTimeline Timeline);
    volatile Pair? pair;
    Button? pairButton;
    long preparingPair;

    static bool IsWave(Entry e)=>string.Equals(e.File?.FileType,".wav",StringComparison.OrdinalIgnoreCase);

    Entry? PairNext(Entry first)
    {
        if(repeat==Repeat.One || !IsWave(first) || !ReferenceEquals(queue.SelectedItem,first)) return null;
        var order=Upcoming();
        if(order.Length==0 || queue.Items[order[0]] is not Entry second ||
           ReferenceEquals(second,first) || !IsWave(second)) return null;
        return second;
    }

    static (OverlapDeck deck,long boundary,long offset) OpenPair(string first,string second)
    {
        var a=WaveDeck.Open(first);
        WaveDeck? b=null;
        try {
            b=WaveDeck.Open(second);
            if(a.Frames<2L*a.Rate || b.Frames<2L*b.Rate) throw new InvalidDataException();
            var plan=MixPlanner.Plan(new(Fixed:true,FixedSeconds:1),a.Frames/(double)a.Rate,b.Frames/(double)b.Rate,null,null)!;
            return (new OverlapDeck(a,b,plan),a.Ticks(a.Frames),a.Ticks(a.Frames-a.Rate));
        } catch {a.Dispose();b?.Dispose();throw;}
    }

    async Task PlayPair(Entry first,Entry second)
    {
        long ticket=++preparingPair;
        var token=selection.Token;
        OverlapDeck? deck=null;
        try {
            string x=first.File!.Path,y=second.File!.Path;
            var ready=await Task.Run(()=>OpenPair(x,y),token);
            deck=ready.deck;
            if(stopped || ticket!=preparingPair || token.IsCancellationRequested ||
               !ReferenceEquals(PairNext(first),second)) return;
            var prepared=new Pair(first,second,new(ready.boundary,ready.offset));
            var input=deck;
            deck=null;
            await Start(first,prepared:prepared,overlap:input);
        } catch(Exception) {
            if(!stopped && ticket==preparingPair && !token.IsCancellationRequested)
                status.Text=outputReport.Text="无法交叉播放。请选择两首至少 2 秒、采样率和声道相同的 PCM WAV";
        } finally {deck?.Dispose();}
    }

    double TrackSeconds(double seconds)=>pair is {} p
        ?p.Timeline.LocalSeconds(seconds,ReferenceEquals(currentTrack,p.Second)):seconds;

    void PairPosition(long ticks)
    {
        if(pair is not {} p || stopped || active is not {} item || editing) return;
        var target=p.Timeline.Slot(ticks)==1?p.Second:p.First;
        if(ReferenceEquals(target,currentTrack)) return;
        if(!queue.Items.Contains(target)) {StopTrack();return;}
        editing=true;
        try {queue.SelectedItem=target;} finally {editing=false;}
        selection.Cancel();
        selection.Dispose();
        selection=new();
        currentTrack=target;
        recorded=null;
        ObserveStart();
        lyrics.Display(null);
        lyrics.Show(target.File!);
        transport.SetCover(null);
        PresentTrack(target);
        status.Text=target.DisplayName+" · 双曲连播";
        var props=item.GetDisplayProperties();
        props.Type=MediaPlaybackType.Music;
        props.MusicProperties.Title=target.DisplayName;
        props.MusicProperties.Artist=target.Metadata?.Artist??"";
        item.ApplyDisplayProperties(props);
        if(full && immersiveQueue) DrawQueue();
    }

    void ValidatePair()
    {
        if(pair is not {} p) return;
        if(ReferenceEquals(queue.SelectedItem,p.First) && ReferenceEquals(PairNext(p.First),p.Second)) return;
        if(ReferenceEquals(queue.SelectedItem,p.Second) && repeat!=Repeat.One) {
            var order=Order();
            int i=Array.IndexOf(order,queue.SelectedIndex);
            if(i==0 && repeat==Repeat.All) i=order.Length;
            if(i>0 && ReferenceEquals(queue.Items[order[i-1]],p.First)) return;
        }
        double time=TrackSeconds(player.PlaybackSession.Position.TotalSeconds);
        StopTrack();
        resumeAt=time;
        status.Text="队列已变化，交叉播放已取消。按播放继续";
    }
}
