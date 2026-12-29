using System;
using System.IO;
using System.Threading;
using MeloX.Services;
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
    sealed record Pair(Entry First,Entry Second,PairTimeline Timeline,string FirstBadge,string SecondBadge,string Detail="1 秒固定交叉淡化",bool Dj=false);
    volatile Pair? pair;
    Button? pairButton;
    long preparingPair;

    CancellationTokenSource? pendingPair;
    void CancelPairPreparation()
    {
        preparingPair++;
        if(pendingPair!=null) outputReport.Text="";
        pendingPair?.Cancel();
        pendingPair=null;
        djPending=false;
    }

    bool PairCandidate(Entry entry)=>entry.File!=null
        ?entry.File.FileType.ToLowerInvariant() is ".wav" or ".mp3" or ".flac" or ".m4a" or ".aac"
        :entry.Song is {Kind:Kind.Song,Id:>0} && entry.WavLevel!=null && entry.WavLevel==(string)quality.SelectedItem;

    Entry? PairNext(Entry first)
    {
        if(repeat==Repeat.One || !PairCandidate(first) || !ReferenceEquals(queue.SelectedItem,first)) return null;
        var order=Upcoming();
        if(order.Length==0 || queue.Items[order[0]] is not Entry second ||
           ReferenceEquals(second,first) || !PairCandidate(second)) return null;
        return second;
    }

    readonly record struct PairSource(string? Path,Uri? Stream,string Badge="",bool Fixture=false)
    {
        public WaveDeck Open(CancellationToken token)=>Path!=null?WaveDeck.PrepareLocal(Path,token):
            Fixture?WaveDeck.PrepareLoopback(Stream!,token):WaveDeck.PrepareStream(Stream!,token);
    }

    async Task<PairSource> ResolvePair(Entry entry,string level,CancellationToken token)
    {
        if(Smoke && pairFixtures.TryGetValue(entry,out var fixture)) return new(null,fixture,"",true);
        if(entry.File!=null) return new(entry.File.Path,null);
        if(Smoke) throw new NotSupportedException();
        var grant=await api.Stream(entry.Song!.Id,level,token);
        if(!grant.uri.AbsolutePath.EndsWith(".wav",StringComparison.OrdinalIgnoreCase)) {
            entry.WavLevel=null;
            if(full && immersiveQueue) DrawQueue();
            throw new NotSupportedException();
        }
        return new(null,grant.uri,grant.badge);
    }

    static (OverlapDeck deck,long boundary,long offset) OpenPair(string first,string second)=>
        OpenPair(new PairSource(first,null),new PairSource(second,null),default);

    static (OverlapDeck deck,long boundary,long offset) OpenPair(PairSource first,PairSource second,CancellationToken token)
    {
        var a=first.Open(token);
        WaveDeck? b=null;
        try {
            token.ThrowIfCancellationRequested();
            b=second.Open(token);
            token.ThrowIfCancellationRequested();
            if(a.Frames<2L*a.Rate || b.Frames<2L*b.Rate) throw new InvalidDataException();
            var plan=MixPlanner.Plan(new(Fixed:true,FixedSeconds:1),a.Frames/(double)a.Rate,b.Frames/(double)b.Rate,null,null)!;
            return (new OverlapDeck(a,b,plan),a.Ticks(a.Frames),a.Ticks(a.Frames-a.Rate));
        } catch {a.Dispose();b?.Dispose();throw;}
    }

    async Task PlayPair(Entry first,Entry second)
    {
        if(!ReferenceEquals(PairNext(first),second)) return;
        CancelPairPreparation();
        long ticket=preparingPair;
        var token=selection.Token;
        using var pending=CancellationTokenSource.CreateLinkedTokenSource(token);
        pendingPair=pending;
        pending.CancelAfter(TimeSpan.FromSeconds(25));
        var ct=pending.Token;
        var service=api;
        string level=(string)quality.SelectedItem;
        OverlapDeck? deck=null;
        try {
            outputReport.Text="正在准备两首音频…";
            var x=await ResolvePair(first,level,ct);
            ct.ThrowIfCancellationRequested();
            var y=await ResolvePair(second,level,ct);
            var ready=await Task.Run(()=>OpenPair(x,y,ct),ct);
            deck=ready.deck;
            ct.ThrowIfCancellationRequested();
            if(stopped || ticket!=preparingPair || service!=api || level!=(string)quality.SelectedItem ||
               !ReferenceEquals(PairNext(first),second)) return;
            var prepared=new Pair(first,second,new(ready.boundary,ready.offset),x.Badge,y.Badge);
            var input=deck;
            deck=null;
            pendingPair=null;
            outputReport.Text="";
            await Start(first,prepared:prepared,overlap:input);
        } catch(Exception ex) {
            if(!stopped && ticket==preparingPair && !token.IsCancellationRequested)
                status.Text=outputReport.Text="无法交叉播放 · "+(ex switch {
                    UnauthorizedAccessException or ServiceError=>"未取得有效播放授权，请重新选择歌曲",
                    OperationCanceledException=>"准备超时，请检查网络",
                    System.Net.Http.HttpRequestException or EndOfStreamException=>"网络或音源中断",
                    _=>"需要至少 2 秒、同采样率和声道的音频。线上仅支持允许分段读取的 PCM WAV，本地解码每首上限 128 MiB"
                });
        } finally {
            if(ReferenceEquals(pendingPair,pending)) pendingPair=null;
            deck?.Dispose();
        }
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
        if(target.File!=null) lyrics.Show(target.File);
        SetQuality(ReferenceEquals(target,p.Second)?p.SecondBadge:p.FirstBadge,p.Detail);
        transport.SetCover(null);
        PresentTrack(target);
        status.Text=target.DisplayName+" · "+p.Detail;
        var props=item.GetDisplayProperties();
        props.Type=MediaPlaybackType.Music;
        props.MusicProperties.Title=target.Song?.Name??target.DisplayName;
        props.MusicProperties.Artist=target.Song?.Artist??target.Metadata?.Artist??"";
        item.ApplyDisplayProperties(props);
        if(full && immersiveQueue) DrawQueue();
    }

    void ValidatePair()
    {
        CancelPairPreparation();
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
