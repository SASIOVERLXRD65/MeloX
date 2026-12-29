using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using MeloX.Services;

namespace MeloX;

sealed partial class Desktop
{
    readonly Dictionary<string,Button> tabButtons=new();
    readonly Dictionary<string,double> offsets=new();
    readonly Dictionary<string,Item[]> feeds=new();
    readonly Dictionary<string,Item[]> discoveryCache=new();
    readonly StackPanel sectionBody=new(){Spacing=8};
    string section="推荐",area="全部";
    int cloudPage;
    CancellationTokenSource sectionRequest=new();
    string FeedKey=>section switch {"音乐"=>section+area,"云盘"=>section+cloudPage,_=>section};

    void ResetSections()
    {
        sectionRequest.Cancel();
        feeds.Clear();
        discoveryCache.Clear();
        offsets.Clear();
        sectionBody.Children.Clear();
        section="推荐";
        cloudPage=0;
    }

    void RememberSection()
    {
        if(home.Content==content && home.Visibility==Visibility.Visible) offsets[FeedKey]=home.VerticalOffset;
        sectionRequest.Cancel();
    }

    async Task SelectSection(string selected,Item[]? fixture=null,bool refresh=false,string? region=null,int? page=null)
    {
        if(selected!=section || region!=null || page!=null) RememberSection(); else sectionRequest.Cancel();
        sectionRequest.Dispose();
        sectionRequest=new();
        var ct=sectionRequest.Token;
        section=selected;
        if(region!=null) area=region;
        if(page!=null) cloudPage=page.Value;
        string key=FeedKey;
        bool main=section=="推荐";
        foreach(var pair in tabButtons)
            pair.Value.Background=pair.Key==section?Paint(0x94949c,124):Paint(0,0);
        foreach(FrameworkElement element in content.Children.Skip(2))
            element.Visibility=(element==sectionBody)!=main?Visibility.Visible:Visibility.Collapsed;
        if(refresh) {feeds.Remove(key); offsets.Remove(key);}
        var restore=offsets.GetValueOrDefault(key);
        void RestoreScroll()=>DispatcherQueue.TryEnqueue(()=>{
            if(!ct.IsCancellationRequested && home.Content==content) {
                home.UpdateLayout();
                home.ChangeView(null,restore,null,true);
                InvalidateArt();
            }
        });
        if(main) {RestoreScroll();return;}
        var host=sectionBody;
        host.Children.Clear();
        var heading=new Grid();
        heading.Children.Add(Label(section=="音乐"?"新歌速递":section=="播客"?"精选播客":"我的云盘",23,true));
        var retry=ActionButton("刷新",async (_,_)=>await SelectSection(section,refresh:true));
        retry.HorizontalAlignment=HorizontalAlignment.Right;
        heading.Children.Add(retry);
        host.Children.Add(heading);
        if(section=="音乐") host.Children.Add(Segments(Netease.Regions,area,async value=>await SelectSection("音乐",region:value)));
        if(section=="云盘" && api.User==null) {
            host.Children.Add(Label("登录网易云音乐后查看云盘歌曲",15));
            host.Children.Add(ActionButton("登录",(_,_)=>AccountAction()));
            RestoreScroll();
            return;
        }
        var hint=Label("正在加载…",14);
        host.Children.Add(hint);
        home.ChangeView(null,0,null,true);
        try {
            if(!feeds.TryGetValue(key,out var items)) {
                items=fixture??(section switch {
                    "音乐"=>await api.Releases(area,ct),
                    "播客"=>await api.Podcasts(ct),
                    _=>await api.CloudPage(checked(cloudPage*100),ct)
                });
                ct.ThrowIfCancellationRequested();
                if(items.Length>0) feeds[key]=items;
            }
            hint.Text=items.Length==0?"暂无内容":$"{items.Length} 项";
            if(section=="播客" && items.Length>0) {
                host.Children.Add(Tile(items[0],double.NaN,true,"本期精选"));
                AddStrip(host,"更多播客",items.Skip(1));
            } else {
                if(section=="云盘") {
                    var pager=new StackPanel{Orientation=Orientation.Horizontal,Spacing=10};
                    if(cloudPage>0) pager.Children.Add(ActionButton("上一页",async (_,_)=>await SelectSection("云盘",page:cloudPage-1)));
                    pager.Children.Add(Label($"第 {cloudPage+1} 页",14));
                    if(items.Length==100) pager.Children.Add(ActionButton("下一页",async (_,_)=>await SelectSection("云盘",page:cloudPage+1)));
                    host.Children.Add(pager);
                }
                if(items.Length>0) host.Children.Add(ActionButton("播放本页",(_,_)=>ReplaceQueue(items,false)));
                foreach(var song in items) {
                    var row=new Grid{ColumnSpacing=14,Padding=new Thickness(4)};
                    foreach(double size in new[]{48,0,52})
                        row.ColumnDefinitions.Add(new ColumnDefinition{Width=size==0?new GridLength(1,GridUnitType.Star):new GridLength(size)});
                    row.Children.Add(Thumb(song,48));
                    var text=new StackPanel{VerticalAlignment=VerticalAlignment.Center,Spacing=3};
                    text.Children.Add(Label(song.Name,15,true));
                    var by=Label(song.Artist,13);
                    by.Opacity=.65;
                    text.Children.Add(by);
                    Grid.SetColumn(text,1);
                    row.Children.Add(text);
                    var duration=Label(song.Duration,13);
                    Grid.SetColumn(duration,2);
                    row.Children.Add(duration);
                    var button=Bare(row,song.DisplayName,()=>ReplaceQueue(items,false,Array.IndexOf(items,song)));
                    button.HorizontalAlignment=HorizontalAlignment.Stretch;
                    host.Children.Add(button);
                }
            }
            RestoreScroll();
            Reveal(host);
        } catch(Exception ex) {if(!ct.IsCancellationRequested) hint.Text=Message(ex);}
    }

    void ReplaceQueue(Item[] songs,bool shuffle,int chosen=-1)
    {
        ReplaceEntries(songs.Select(s=>new Entry(s,null)).ToArray(),shuffle,chosen);
    }

    void ReplaceEntries(Entry[] entries,bool shuffle,int chosen)
    {
        if(entries.Length==0 || chosen>=entries.Length) return;
        bool random=shuffle || shuffled!=null;
        int index=Math.Max(0,chosen);
        List<Entry>? permutation=null;
        if(random) {
            var order=Enumerable.Range(0,entries.Length).ToArray();
            if(chosen>=0) (order[0],order[chosen])=(order[chosen],order[0]);
            var indices=MeloX.Audio.SmartShuffle.Order(entries.Select(KeyOf).ToArray(),order,
                chosen>=0?1:0,preferences,starts,Random.Shared);
            index=indices[0];
            permutation=indices.Select(i=>entries[i]).ToList();
        }
        // Resolve the entire list before touching the old queue or cancelling audio.
        editing=true;
        try {
            queue.Items.Clear();
            foreach(var entry in entries) queue.Items.Add(entry);
            shuffled=permutation;
        } finally {editing=false;}
        queue.SelectedIndex=index;
    }
}
