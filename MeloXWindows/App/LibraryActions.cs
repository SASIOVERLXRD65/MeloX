using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MeloX.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage;

namespace MeloX;

sealed partial class Desktop
{
    Item? openedList;
    CancellationTokenSource? downloading;
    readonly TextBlock downloadStatus=new(){TextWrapping=TextWrapping.Wrap};
    readonly StackPanel actions=new(){Orientation=Orientation.Horizontal,Spacing=6};
    record Offline(Item Song,string Level,string Filename,long Size);
    string DownloadDir=>Path.Combine(folder,"Downloads");
    string IndexName(long owner)=>$"downloads-{owner}.v1";

    void ConfigureLibrary(StackPanel side)
    {
        results.Header=actions;
        side.Children.Insert(7,ActionButton("新建歌单",(_,_)=>CreateList()));
        side.Children.Insert(8,ActionButton("下载管理",(_,_)=>ShowDownloads()));
        side.Children.Insert(9,downloadStatus);
        side.Children.Insert(10,ActionButton("取消下载",(_,_)=>downloading?.Cancel()));
    }

    async Task<bool> Confirm(string title,object content,string button)
    {
        var dialog=new ContentDialog { XamlRoot=root.XamlRoot, Title=title,Content=content,
            PrimaryButtonText=button,CloseButtonText="取消",DefaultButton=ContentDialogButton.Close };
        try {return await dialog.ShowAsync()==ContentDialogResult.Primary && !stopped;}
        catch(System.Runtime.InteropServices.COMException) {return false;}
    }

    async void CreateList()
    {
        Page(true);
        if(api.User==null) {notice.Text="请先扫码登录";return;}
        var name=new TextBox{PlaceholderText="歌单名",MaxLength=40};
        var hidden=new CheckBox{Content="私密歌单",IsChecked=true};
        var fields=new StackPanel{Spacing=12};
        fields.Children.Add(name);
        fields.Children.Add(hidden);
        if(!await Confirm("新建网易云歌单",fields,"创建")) return;
        var ct=browse.Token;
        try {
            var id=await api.CreatePlaylist(name.Text,hidden.IsChecked==true,ct);
            if(!ct.IsCancellationRequested) Load(token=>api.MyPlaylists(token),"我的歌单 · 已创建 "+id);
        } catch(Exception e){if(!ct.IsCancellationRequested) notice.Text=Message(e)+"，请刷新确认";}
    }

    async void DeleteList(Item item)
    {
        var ct=browse.Token;
        if(!await Confirm("从网易云删除歌单？",item.Name+" 将从账号中删除，此操作无法在本机撤销。","删除")) return;
        try {
            ct.ThrowIfCancellationRequested();
            await api.DeletePlaylist(item,ct);
            if(!ct.IsCancellationRequested) Load(token=>api.MyPlaylists(token),"我的歌单");
        } catch(Exception e){if(!ct.IsCancellationRequested) notice.Text=Message(e)+"，请刷新确认";}
    }

    async void ChangeMembership(Item song,Item? removeFrom)
    {
        var ct=browse.Token;
        try {
            if(api.User==null) throw new ServiceError("请先扫码登录");
            var target=removeFrom;
            if(target==null) {
                var own=(await api.MyPlaylists(ct)).Where(p=>p.Creator==api.User?.Id).ToArray();
                ct.ThrowIfCancellationRequested();
                if(own.Length==0) throw new ServiceError("未找到自己创建的歌单");
                var list=new ComboBox{ItemsSource=own,DisplayMemberPath="Name",SelectedIndex=0,MinWidth=240};
                if(!await Confirm("添加「"+song.Name+"」到歌单",list,"添加")) return;
                target=(Item)list.SelectedItem;
            } else if(!await Confirm("移出歌单？",$"从「{target.Name}」移出「{song.Name}」","移出")) return;
            ct.ThrowIfCancellationRequested();
            await api.ChangeTrack(target,song,removeFrom==null,ct);
            if(ct.IsCancellationRequested) return;
            if(removeFrom!=null) OpenDetail(target);
            else notice.Text="已加入「"+target.Name+"」";
        } catch(Exception e){if(!ct.IsCancellationRequested) notice.Text=Message(e);}
    }

    void OpenDetail(Item item,int offset=0)
    {
        if(item.Kind==Kind.Playlist)
            Load(ct=>api.PlaylistPage(item.Id,offset,ct),item.Name,item,
                offset>0?()=>OpenDetail(item,offset-100):null,()=>OpenDetail(item,offset+100));
        else Load(ct=>api.Open(item,ct),item.Name);
    }

    Button More(Item song)
    {
        var menu=new MenuFlyout();
        void Add(string name,Action run) {
            var action=new MenuFlyoutItem{Text=name};
            action.Click+=(_,_)=>run();
            menu.Items.Add(action);
        }
        Add("加入播放队列",()=>{queue.Items.Add(new Entry(song,null));notice.Text="已加入队列";});
        Add(liked?.Contains(song.Id)==true?"取消收藏":"收藏",()=>Favorite(song));
        Add("加入歌单",()=>ChangeMembership(song,null));
        if(openedList is {} list && list.Creator==api.User?.Id)
            Add("从此歌单移出",()=>ChangeMembership(song,list));
        Add("下载所选音质",()=>Download([song]));
        Add("查看歌曲信息",async ()=>{
            var ct=browse.Token;
            try {
                var details=await api.Songs([song.Id],ct);
                if(!ct.IsCancellationRequested && details.Length>0)
                    await Confirm(details[0].Name,$"歌手  {details[0].Artist}\n网易云 ID  {song.Id}","知道了");
            } catch(Exception e) {if(!ct.IsCancellationRequested) notice.Text=Message(e);}
        });
        var more=Bare(Symbol("\uE712",16),"更多操作",()=>{});
        more.Width=36;
        more.Flyout=menu;
        return more;
    }

    Offline[] ReadIndex(long owner)
    {
        var bytes=Store.Read(IndexName(owner));
        if(bytes==null) return [];
        var entries=JsonSerializer.Deserialize<Offline[]>(bytes)??[];
        return entries.Where(e=>e.Filename==Path.GetFileName(e.Filename) &&
            e.Filename.StartsWith($"{owner}-{e.Song.Id}-",StringComparison.Ordinal)).ToArray();
    }

    async void Download(Item[] songs)
    {
        if(api.User is not {} user) {notice.Text="请先扫码登录";return;}
        if(downloading!=null) {notice.Text="已有下载任务";return;}
        var level=(string)quality.SelectedItem;
        if(!await Confirm("下载到本机",$"共 {songs.Length} 首，音质 {level}。仅下载获授权的歌曲，已存在的同档文件将重新校验并替换。","下载")) return;
        if(api.User!=user || downloading!=null) return;
        using var work=new CancellationTokenSource();
        downloading=work;
        int success=0,failed=0;
        string reason="";
        try {
            var entries=ReadIndex(user.Id).ToList();
            foreach(var song in songs) {
                work.Token.ThrowIfCancellationRequested();
                downloadStatus.Text=$"下载 {success+failed+1} / {songs.Length}";
                try {
                    var grant=await api.AuthorizeDownload(song,level,work.Token);
                    string path=await Downloads.Fetch(grant,DownloadDir,work.Token);
                    work.Token.ThrowIfCancellationRequested();
                    entries.RemoveAll(e=>e.Filename==grant.Name);
                    entries.Add(new(song,grant.Quality,grant.Name,new FileInfo(path).Length));
                    Store.Save(IndexName(user.Id),JsonSerializer.SerializeToUtf8Bytes(entries));
                    success++;
                } catch(OperationCanceledException) when(work.IsCancellationRequested) {throw;}
                catch(Exception e) {failed++; reason=Message(e);}
            }
            downloadStatus.Text=$"完成 {success}，失败 {failed} "+reason;
        } catch(OperationCanceledException) {if(!stopped) downloadStatus.Text=$"已取消，完成 {success} 首";}
        catch(Exception) {if(!stopped) downloadStatus.Text="无法读取下载记录";}
        finally {downloading=null;}
    }

    long CachedOwner()
    {
        if(api.User is {} user) return user.Id;
        try {
            if(Store.Read("session.v1")!=null && Store.Read("last-owner.v1") is {Length:8} bytes)
                return BitConverter.ToInt64(bytes,0);
        } catch(Exception) { }
        return 0;
    }

    void ShowDownloads()
    {
        Page(true);
        results.Items.Clear();
        actions.Children.Clear();
        visible=[];
        long owner=CachedOwner();
        if(owner<=0) {notice.Text="请先扫码登录";return;}
        try {
            var entries=ReadIndex(owner);
            notice.Text=(api.User==null?"离线记录 · ":"")+$"已下载 · {entries.Length} 项，退出账号保留本机文件";
            foreach(var saved in entries) {
                var path=Path.Combine(DownloadDir,saved.Filename);
                var row=new StackPanel{Orientation=Orientation.Horizontal,Spacing=6};
                row.Children.Add(ActionButton("播放",async (_,_)=>{
                    try {
                        if(new FileInfo(path).Length!=saved.Size) throw new InvalidDataException();
                        var local=await StorageFile.GetFileFromPathAsync(path);
                        if(CachedOwner()!=owner || stopped) return;
                        var entry=new Entry(saved.Song,local);
                        queue.Items.Add(entry);
                        queue.SelectedItem=entry;
                    } catch(Exception) {notice.Text="文件已丢失或损坏，请重新下载";}
                }));
                row.Children.Add(ActionButton("重下",(_,_)=>Download([saved.Song])));
                row.Children.Add(ActionButton("删除",async (_,_)=>{
                    if(downloading!=null || !await Confirm("删除本机下载？",saved.Song.Name,"删除")) return;
                    if(CachedOwner()!=owner || downloading!=null) return;
                    try {
                        File.Delete(path);
                        Store.Save(IndexName(owner),JsonSerializer.SerializeToUtf8Bytes(ReadIndex(owner).Where(e=>e.Filename!=saved.Filename)));
                        ShowDownloads();
                    } catch(Exception) {notice.Text="删除失败，请先停止播放";}
                }));
                row.Children.Add(new TextBlock{Text=$"{saved.Song.DisplayName} · {saved.Level}",VerticalAlignment=VerticalAlignment.Center});
                results.Items.Add(row);
            }
        } catch(Exception) {notice.Text="下载记录不可用";}
    }
}
