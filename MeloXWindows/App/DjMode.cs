using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using MeloX.Audio;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Media.Playback;

namespace MeloX;

sealed partial class Desktop
{
    readonly Border djPanel=new(){Visibility=Visibility.Collapsed,CornerRadius=new(17),Padding=new(15,12,15,12)};
    readonly TextBlock djInfo=Label("开启后选择队列中的本地歌曲",12);
    readonly DjCache djCache=new();
    readonly SemaphoreSlim djWorker=new(1);
    Button djSwitch=null!;
    bool djEnabled,djPending;
    void ToggleDj()
    {
        djEnabled=!djEnabled;
        ClearDjView();
        djSwitch.Content=djEnabled?"关闭自动 DJ":"开启自动 DJ";
        djInfo.Text=djEnabled?"从本地音乐或队列选择起始曲目":"普通播放";
        if(!djEnabled && (djPending || pair is {Dj:true})){
            var entry=queue.SelectedItem as Entry;
            bool playing=active!=null && player.PlaybackSession.PlaybackState==MediaPlaybackState.Playing;
            double time=active==null?resumeAt:TrackSeconds(player.PlaybackSession.Position.TotalSeconds);
            StopTrack();resumeAt=time;
            if(playing && entry!=null) _=Start(entry,time);
            else djInfo.Text="按播放继续";
        }
        if(full && immersiveQueue) DrawQueue();
    }

    sealed record DjResult(DjGrid A,DjGrid? B=null,MixPlan? Plan=null,OverlapDeck? Deck=null,PairTimeline Timeline=default,DjPreview? Left=null,DjPreview? Right=null);
    DjResult Analyze(string first,string? second,CancellationToken ct)
    {
        var a=WaveDeck.PrepareLocal(first,ct);
        WaveDeck? b=null;
        bool transferred=false;
        try{
            var left=djCache.Get(first,a,true,ct);
            if(second==null) return new(left);
            b=WaveDeck.PrepareLocal(second,ct);
            var right=djCache.Get(second,b,false,ct);
            if(a.Rate!=b.Rate || a.Channels!=b.Channels || a.Frames<2*a.Rate || b.Frames<2*b.Rate)
                return new(left,right);
            var plan=DjGrid.Plan(a.Frames/(double)a.Rate,b.Frames/(double)b.Rate,left,right);
            long start=(long)Math.Round(plan.Start*a.Rate);
            long length=(long)Math.Round(plan.Duration*a.Rate);
            long skip=(long)Math.Round(plan.Incoming*a.Rate);
            var timeline=new PairTimeline(a.Ticks(start+length),a.Ticks(start-skip));
            ct.ThrowIfCancellationRequested();
            var outgoing=DjPreview.Read(a,left,plan.Start,plan.Duration,ct);
            var incoming=DjPreview.Read(b,right,plan.Incoming,plan.Duration,ct);
            var deck=new OverlapDeck(a,b,plan);
            transferred=true;
            return new(left,right,plan,deck,timeline,outgoing,incoming);
        } finally {if(!transferred){a.Dispose();b?.Dispose();}}
    }

    static string PulseLabel(DjGrid pulse)=>pulse.Stable?$"{pulse.Bpm:0.#} BPM · 置信度 {pulse.Confidence:P0}":"节拍不确定";
    async Task<DjResult?> PrepareDj(Entry first,Entry? second,CancellationToken token)
    {
        string path=first.File!.Path;
        string? next=second?.File?.Path;
        using var pending=CancellationTokenSource.CreateLinkedTokenSource(token);
        pendingPair=pending;djPending=true;
        pending.CancelAfter(TimeSpan.FromSeconds(20));
        ClearDjView();
        djA=first;djB=second;
        status.Text="正在分析本地节拍…";
        djInfo.Text=first.DisplayName;
        RenderDj();
        try{
            await djWorker.WaitAsync(pending.Token);
            try{
                var result=await Task.Run(()=>Analyze(path,next,pending.Token),pending.Token);
                if(pending.IsCancellationRequested){result.Deck?.Dispose();pending.Token.ThrowIfCancellationRequested();}
                djData=result with{Deck=null};
                djInfo.Text=result.Plan switch{
                    {Kind:MixKind.Smart} p=>$"节拍对齐 · {p.Duration:0.00} 秒 · 入拍 {p.Incoming:0.000} 秒",
                    not null=>"节拍不稳或速度不匹配 · 回退到 1 秒交叉淡化",
                    _=>next==null?"无可配对本地下一首 · 普通播放":"格式或长度不兼容 · 普通播放"
                };
                RenderDj();
                return result;
            } finally {djWorker.Release();}
        } catch(Exception ex){
            if(!token.IsCancellationRequested){
                djPending=false;
                RenderDj();
                djInfo.Text=ex is OperationCanceledException?"分析取消或超时 · 普通播放":"无法准备本地双曲 · 普通播放";
            }
            return null;
        } finally {if(ReferenceEquals(pendingPair,pending)){pendingPair=null;djPending=false;}}
    }
}
