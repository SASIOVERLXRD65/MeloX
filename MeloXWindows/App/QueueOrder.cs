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
        if(full && immersiveQueue) DrawQueue();
        SaveState();
    }

    async void Advance(int delta,bool ended=false)
    {
        if(stopped || queue.Items.Count==0) return;
        CancelPairPreparation();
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
        if(delta<=0 || !autoplay || Smoke || api.User==null ||
           queue.SelectedItem is not Entry {Song:{Kind:Kind.Song} song,File:null} seed) return;
        var token=selection.Token;
        var service=api;
        if(loadingTail==seed) return;
        loadingTail=seed;
        try {
            var candidates=await service.Similar(song.Id,token);
            if(token.IsCancellationRequested || service!=api || !autoplay || queue.SelectedItem!=seed || Upcoming().Length!=0) return;
            var additions=Netease.NewRecommendations(candidates,queue.Items.Cast<Entry>().Select(e=>e.Song?.Id??0));
            foreach(var candidate in additions) queue.Items.Add(new Entry(candidate,null));
            if(additions.Length!=0) Advance(1);
            else status.Text="没有新的相似歌曲";
        } catch(Exception) {if(!token.IsCancellationRequested && service==api) status.Text="自动续播暂不可用";}
        finally {if(loadingTail==seed) loadingTail=null;}
    }
    Entry? loadingTail;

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
