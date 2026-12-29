using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MeloX.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MeloX;

sealed partial class Desktop
{
    SongCollection? collection;
    CancellationTokenSource? collectionWork;
    int collectionStart;
    Button? previousSongs,nextSongs,stopCollection;

    void CancelCollection()
    {
        collectionWork?.Cancel();
        collectionWork=null;
        collection=null;
        previousSongs=nextSongs=stopCollection=null;
        collectionStart=0;
    }

    async Task OpenCollection(Item? playlist=null,SongCollection? fixture=null)
    {
        Page(true);
        var ct=browse.Token;
        searchBar.Visibility=Visibility.Collapsed;
        actions.Children.Clear();
        results.Items.Clear();
        visible=[];
        openedList=playlist;
        bool favorites=playlist==null;
        if(favorites) Highlight("收藏歌曲");
        notice.Text="读取曲目列表…";
        var reload=ActionButton("刷新",async (_,_)=>await OpenCollection(playlist,fixture));
        actions.Children.Add(reload);
        if(favorites && api.User==null && fixture==null) {
            notice.Text="登录网易云后查看收藏歌曲";
            actions.Children.Add(ActionButton("登录",(_,_)=>AccountAction()));
            return;
        }
        try {
            var service=api;
            if(fixture!=null) collection=fixture;
            else {
                long[] ids;
                if(favorites) {
                    ids=await service.FavoriteOrder(ct);
                    ct.ThrowIfCancellationRequested();
                    liked=ids.ToHashSet();
                } else {
                    var detail=await service.PlaylistIndex(playlist!,ct);
                    ct.ThrowIfCancellationRequested();
                    ids=detail.ids;
                    openedList=detail.list;
                }
                collection=new SongCollection(ids,(batch,token)=>service.Songs(batch,token));
            }
            ct.ThrowIfCancellationRequested();
            if(favorites) {
                try {collection.SetOrder(Store.Read("favorites-order.v1") is [1]);} catch(Exception) {}
                libraryFilter=new TextBox{PlaceholderText="搜索全部收藏歌曲",CornerRadius=new CornerRadius(20)};
                libraryFilter.TextChanged+=async (_,_)=>{
                    if(!ct.IsCancellationRequested) await ShowSongs(0,search:true);
                };
                LibraryHeading(libraryFilter);
            } else {
                var header=new Grid{ColumnSpacing=18,Margin=new Thickness(6,18,6,4)};
                header.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
                header.ColumnDefinitions.Add(new ColumnDefinition());
                header.Children.Add(Thumb(openedList!,100));
                var labels=new StackPanel{Spacing=6,VerticalAlignment=VerticalAlignment.Center};
                var name=Label(openedList!.Name,23,true);
                name.MaxLines=2;
                name.TextWrapping=TextWrapping.Wrap;
                labels.Children.Add(name);
                labels.Children.Add(Label($"歌单  ·  {collection.Count} 首"+(openedList.Plays>0?$"  ·  {openedList.Plays:N0} 次播放":""),14));
                Grid.SetColumn(labels,1);
                header.Children.Add(labels);
                catalog.Children.Add(header);
                ct.Register(()=>catalog.Children.Remove(header));
            }
            stopCollection=ActionButton("取消",(_,_)=>collectionWork?.Cancel());
            stopCollection.Visibility=Visibility.Collapsed;
            actions.Children.Add(stopCollection);
            actions.Children.Add(ActionButton("播放全部",async (_,_)=>await ShowSongs(0,play:true)));
            actions.Children.Add(ActionButton("随机播放",async (_,_)=>await ShowSongs(0,play:true,shuffle:true)));
            previousSongs=ActionButton("上一页",async (_,_)=>await ShowSongs(Math.Max(0,collectionStart-100)));
            nextSongs=ActionButton("下一页",async (_,_)=>await ShowSongs(collectionStart+100));
            actions.Children.Add(previousSongs);
            actions.Children.Add(nextSongs);
            var extra=ActionButton("•••",(_,_)=>{});
            var menu=new MenuFlyout();
            var enqueue=new MenuFlyoutItem{Text="加入本页到队列"};
            enqueue.Click+=(_,_)=>{foreach(var song in visible) queue.Items.Add(new Entry(song,null));};
            var download=new MenuFlyoutItem{Text="下载本页"};
            download.Click+=(_,_)=>{if(visible.Length>0) Download(visible);};
            menu.Items.Add(enqueue);
            menu.Items.Add(download);
            extra.Flyout=menu;
            actions.Children.Add(extra);
            foreach(Button button in actions.Children) button.Padding=new Thickness(10,6,10,6);
            await ShowSongs(0);
        } catch(Exception ex) {if(!ct.IsCancellationRequested) notice.Text=Message(ex);}
    }

    async Task OrderFavorites(bool oldest)
    {
        if(libraryFilter==null || collection==null) return;
        collectionWork?.Cancel();
        collection.SetOrder(oldest);
        bool saved=true;
        try {Store.Save("favorites-order.v1",[(byte)(oldest?1:0)]);} catch(Exception){saved=false;}
        await ShowSongs(0);
        if(!saved && libraryFilter!=null) notice.Text+=" · 排序未保存";
    }

    async Task ShowSongs(int start,bool search=false,bool play=false,bool shuffle=false,Item? selected=null,int occurrence=-1)
    {
        if(collection is not {} source) return;
        collectionWork?.Cancel();
        using var work=CancellationTokenSource.CreateLinkedTokenSource(browse.Token);
        collectionWork=work;
        var ct=work.Token;
        var term=libraryFilter?.Text.Trim()??"";
        var stop=stopCollection!;
        stop.Visibility=Visibility.Visible;
        try {
            if(search) await Task.Delay(220,ct);
            void Progress()=>notice.Text=$"正在读取 {source.Loaded} / {source.Count} 首…";
            Progress();
            await source.Ensure(play || term!=""?source.Count:start+100,ct,Progress);
            ct.ThrowIfCancellationRequested();
            var matches=source.Matches(term,libraryFilter==null?null:liked);
            while(!source.Complete && matches.Length<start+100) {
                await source.Ensure(source.Loaded+100,ct,Progress);
                ct.ThrowIfCancellationRequested();
                matches=source.Matches(term,libraryFilter==null?null:liked);
            }
            if(play) {
                if(matches.Length==0) {notice.Text="没有匹配的歌曲";return;}
                int index=-1;
                if(selected!=null) {
                    index=occurrence>=0 && occurrence<matches.Length && matches[occurrence].Id==selected.Id
                        ?occurrence:Array.FindIndex(matches,s=>s.Id==selected.Id);
                    if(index<0) {notice.Text="所选歌曲已不在当前列表，请刷新";return;}
                }
                if(work!=collectionWork || source!=collection) return;
                collectionWork=null;
                stop.Visibility=Visibility.Collapsed;
                ReplaceQueue(matches,shuffle,index);
                notice.Text=$"已将 {matches.Length} 首加入播放队列";
                return;
            }
            collectionStart=Math.Min(start,Math.Max(0,(matches.Length-1)/100*100));
            visible=matches.Skip(collectionStart).Take(100).ToArray();
            previousSongs!.IsEnabled=collectionStart>0;
            nextSongs!.IsEnabled=!source.Complete || collectionStart+100<matches.Length;
            RenderResults();
            notice.Text=(libraryFilter==null?"":source.OldestFirst?"最早收藏优先  ·  ":"最近收藏优先  ·  ")+(visible.Length==0?"没有匹配的歌曲":
                $"第 {collectionStart+1}–{collectionStart+visible.Length} 首  ·  "+(term!=""?$"匹配 {matches.Length} 首":$"共 {source.Count} 首")+
                (source.Complete && term=="" && matches.Length<source.Count?$"  ·  {source.Count-matches.Length} 首未返回":""));
        } catch(Exception ex) {
            if(collectionWork==work) notice.Text=ct.IsCancellationRequested?"已取消读取":Message(ex);
        } finally {
            if(collectionWork==work) {stop.Visibility=Visibility.Collapsed;collectionWork=null;}
        }
    }
}
