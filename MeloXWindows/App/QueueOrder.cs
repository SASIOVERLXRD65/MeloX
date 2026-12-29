using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MeloX.Audio;
using MeloX.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Media.Playback;

namespace MeloX;

sealed partial class Desktop
{
    sealed record Modes(bool Randomized,Repeat Repeat,bool Autoplay,Preferences Options,int[] Permutation,string[] History);
    Preferences preferences=new();
    Repeat repeat;
    bool autoplay;
    bool testingQueue;
    List<Entry>? shuffled;
    readonly Queue<string> starts=new();
    MediaPlaybackItem? recorded;
    Entry? currentTrack;

    static SongKey KeyOf(Entry entry)
    {
        if(entry.Song is {} song) return new(song.Id.ToString(),
            song.ArtistId>0?song.ArtistId.ToString():null,song.AlbumId>0?song.AlbumId.ToString():null);
        var tag=entry.Metadata;
        return new(entry.File?.Path??"",tag?.Artist=="未知艺人"?null:tag?.Artist,
            tag?.Album=="未知专辑"?null:tag?.Album);
    }

    void ObserveStart()
    {
        if(active==null || active==recorded || currentTrack==null || !media.IsValueCreated ||
            player.PlaybackSession.PlaybackState!=MediaPlaybackState.Playing) return;
        recorded=active;
        var id=KeyOf(currentTrack).Id;
        if(id.Length==0) return;
        starts.Enqueue(id);
        while(starts.Count>512) starts.Dequeue();
    }

    int[] Order()
    {
        if(shuffled==null) return Enumerable.Range(0,queue.Items.Count).ToArray();
        var rows=queue.Items.Cast<Entry>().ToArray();
        var positions=rows.Select((entry,i)=>(entry,i)).ToDictionary(x=>x.entry,x=>x.i);
        shuffled.RemoveAll(row=>!positions.ContainsKey(row));
        var seen=shuffled.ToHashSet();
        shuffled.AddRange(rows.Where(e=>!seen.Contains(e)));
        return shuffled.Select(e=>positions[e]).ToArray();
    }

    int[] Upcoming()=>SmartShuffle.Upcoming(Order(),queue.SelectedIndex,repeat==Repeat.All);

    void Randomize(bool enabled,bool preserve=true)
    {
        if(!enabled) shuffled=null;
        else {
            var entries=queue.Items.Cast<Entry>().ToArray();
            var order=Order();
            int keep=preserve?Array.IndexOf(order,queue.SelectedIndex)+1:0;
            var permutation=SmartShuffle.Order(entries.Select(KeyOf).ToArray(),order,keep,preferences,starts,Random.Shared);
            shuffled=permutation.Select(i=>entries[i]).ToList();
        }
        if(preserve) ModesChanged();
    }

    Modes SnapshotModes()=>new(shuffled!=null,repeat,autoplay,preferences,Order(),starts.ToArray());

    void RestoreModes(Modes? saved,Dictionary<int,Entry> available)
    {
        if(saved==null) return;
        if(Enum.IsDefined(saved.Repeat)) repeat=saved.Repeat;
        autoplay=saved.Autoplay;
        preferences=saved.Options??new();
        starts.Clear();
        foreach(var id in (saved.History??[]).TakeLast(512)) starts.Enqueue(id);
        shuffled=saved.Randomized?(saved.Permutation??[]).Distinct().Where(available.ContainsKey).Select(i=>available[i]).ToList():null;
    }

    void ModesChanged()
    {
        ValidatePair();
        RefreshSideQueue();
        if(full && immersiveQueue) DrawQueue();
        SaveState();
    }

    async void Advance(int delta,bool ended=false)
    {
        if(stopped || queue.Items.Count==0) return;
        CancelPairPreparation();
        if(!ended) collectionWork?.Cancel();
        int index=queue.SelectedIndex;
        if(ended && repeat==Repeat.One && queue.SelectedItem is Entry one) {
            await Start(one);
            return;
        }
        var order=Order();
        int position=Array.IndexOf(order,index)+delta;
        if(repeat==Repeat.All) position=(position+order.Length)%order.Length;
        if(position>=0 && position<order.Length) {
            if(order[position]!=index) queue.SelectedIndex=order[position];
            else if(queue.SelectedItem is Entry same) await Start(same);
            return;
        }
        if(delta<=0 || !autoplay || (Smoke && !testingQueue) ||
           queue.SelectedItem is not Entry {Song:{Kind:Kind.Song} song,File:null} seed) return;
        if(!api.CanRecommend) {SetTailMessage(SessionHint());return;}
        var service=api;
        if(loadingTail==seed) return;
        CancelTail();
        using var work=System.Threading.CancellationTokenSource.CreateLinkedTokenSource(selection.Token);
        tailWork=work;
        var token=work.Token;
        loadingTail=seed;
        SetTailMessage("正在查找相似歌曲…");
        try {
            var candidates=await service.Similar(song.Id,token);
            if(token.IsCancellationRequested || service!=api || !autoplay || queue.SelectedItem!=seed ||
               repeat!=Repeat.Off || Upcoming().Length!=0 || !service.CanRecommend) return;
            var additions=Netease.NewRecommendations(candidates,queue.Items.Cast<Entry>().Select(e=>e.Song?.Id??0));
            if(additions.Length==0) {SetTailMessage("没有新的相似歌曲");return;}
            foreach(var candidate in additions) queue.Items.Add(new Entry(candidate,null));
            SetTailMessage("");
            Advance(1);
            SaveState();
        } catch(Exception) {
            if(!token.IsCancellationRequested && service==api)
                SetTailMessage(service.CanRecommend?"自动续播暂不可用，点下一首重试":SessionHint());
        } finally {
            if(tailWork==work) {
                tailWork=null;
                loadingTail=null;
                if(tailHint.Text=="正在查找相似歌曲…") SetTailMessage("");
            }
        }
    }

    Entry? loadingTail;
    System.Threading.CancellationTokenSource? tailWork;
    readonly TextBlock tailHint=Label("",12);
    string SessionHint()=>api.User==null?"请登录网易云后使用自动续播":"官网会话已失效，请重新登录";
    void CancelTail()
    {
        tailWork?.Cancel();
        tailWork=null;
        loadingTail=null;
        tailHint.Text="";
        tailHint.Visibility=Visibility.Collapsed;
    }
    void SetTailMessage(string text)
    {
        tailHint.Text=text;
        tailHint.Visibility=text.Length==0?Visibility.Collapsed:Visibility.Visible;
        if(full && immersiveQueue) DrawQueue();
    }
    void AccountChanged()
    {
        CancelTail();
        if(full && immersiveQueue) DrawQueue();
    }
    void ToggleContinuation()
    {
        CancelTail();
        if(!api.CanRecommend) {
            autoplay=false;
            SetTailMessage(SessionHint());
            return;
        }
        autoplay=!autoplay;
        ModesChanged();
    }

    async void ShuffleOptions()
    {
        var panel=new StackPanel{Spacing=14};
        var method=new ComboBox{ItemsSource=new[]{"纯随机","均衡","自定义"},SelectedIndex=(int)preferences.Strategy};
        var frequency=new Slider{Header="少听                         常听",Minimum=0,Maximum=1,StepFrequency=.01,Value=preferences.Frequency};
        var similarity=new Slider{Header="风格跳跃                  相似",Minimum=0,Maximum=1,StepFrequency=.01,Value=preferences.Similarity};
        void Refresh()=>frequency.IsEnabled=similarity.IsEnabled=method.SelectedIndex==2;
        method.SelectionChanged+=(_,_)=>Refresh();
        Refresh();
        panel.Children.Add(method);
        panel.Children.Add(frequency);
        panel.Children.Add(similarity);
        if(!await Confirm("智能随机",panel,"应用")) return;
        preferences=new((Strategy)method.SelectedIndex,frequency.Value,similarity.Value);
        Randomize(true);
    }
}
