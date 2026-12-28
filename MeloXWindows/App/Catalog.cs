using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MeloX.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using QRCoder;
using Windows.Storage.Streams;
using Windows.System;

namespace MeloX;

sealed partial class Desktop
{
    Netease api=new();
    CancellationTokenSource browse=new(),login=new();
    readonly Grid searchBar=new(){ColumnSpacing=8};
    readonly Grid catalog=new(){Visibility=Visibility.Collapsed,RowSpacing=8};
    readonly ListView results=new(){SelectionMode=ListViewSelectionMode.None};
    readonly TextBlock notice=new(){TextWrapping=TextWrapping.Wrap};
    readonly TextBox query=new(){PlaceholderText="搜索网易云音乐",MaxLength=120};
    readonly ComboBox kinds=new(){ItemsSource=new[]{"歌曲","专辑","歌手","歌单","播客"},SelectedIndex=0};
    readonly Image qr=new(){Width=190,Height=190,Visibility=Visibility.Collapsed};
    Button account=null!;
    HashSet<long>? liked;
    Item[] visible=[];
    bool writing;
    bool signingIn;

    void SetupCatalog(StackPanel side,Border panel)
    {
        var host=new Grid();
        panel.Child=null;
        host.Children.Add(queue);
        host.Children.Add(catalog);
        panel.Child=host;
        foreach(var h in new[]{GridLength.Auto,GridLength.Auto,GridLength.Auto,new GridLength(1,GridUnitType.Star)})
            catalog.RowDefinitions.Add(new RowDefinition{Height=h});
        var search=searchBar;
        query.CornerRadius=new CornerRadius(18);
        query.Padding=new Thickness(16,7,12,7);
        query.BorderThickness=new Thickness(0);
        query.Background=Paint(0x888899,40);
        kinds.CornerRadius=new CornerRadius(16);
        kinds.BorderThickness=new Thickness(0);
        notice.Margin=new Thickness(6,14,0,10);
        notice.FontSize=18;
        notice.FontWeight=Microsoft.UI.Text.FontWeights.SemiBold;
        foreach(var w in new[]{new GridLength(1,GridUnitType.Star),GridLength.Auto,GridLength.Auto})
            search.ColumnDefinitions.Add(new ColumnDefinition{Width=w});
        search.Children.Add(query);
        Grid.SetColumn(kinds,1);
        search.Children.Add(kinds);
        var submit=ActionButton("搜索",(_,_)=>Search());
        submit.Background=Paint(0xD00B19);
        submit.Foreground=Paint(0xffffff);
        submit.CornerRadius=new CornerRadius(18);
        submit.Padding=new Thickness(18,6,18,6);
        Grid.SetColumn(submit,2);
        search.Children.Add(submit);
        query.KeyDown+=(_,e)=>{if(e.Key==VirtualKey.Enter) Search();};
        catalog.Children.Add(search);
        Grid.SetRow(notice,1);
        catalog.Children.Add(notice);
        Grid.SetRow(qr,2);
        catalog.Children.Add(qr);
        Grid.SetRow(results,3);
        catalog.Children.Add(results);
        account=ActionButton("网易云扫码登录",(_,_)=>AccountAction());
        var links=new UIElement[]{
            account,
            ActionButton("搜索",(_,_)=>{SearchLanding();}),
            ActionButton("发现歌单",(_,_)=>Load(ct=>api.Discover(ct),"推荐歌单")),
            ActionButton("每日推荐",(_,_)=>Load(ct=>api.Daily(ct),"每日推荐")),
            ActionButton("我的歌单",(_,_)=>Load(ct=>api.MyPlaylists(ct),"我的歌单")),
            ActionButton("收藏歌曲",(_,_)=>Load(async ct=>{
                var ids=await api.Favorites(ct);
                ct.ThrowIfCancellationRequested();
                liked=ids;
                return await api.Songs(ids,ct);
            },"收藏歌曲 · 最多 100 首")),
            ActionButton("播放队列",(_,_)=>Page(false)),
            quality
        };
        for(int i=0;i<links.Length;i++) side.Children.Insert(i+1,links[i]);
        quality.Header="在线播放音质";
        var tools=new StackPanel{Orientation=Orientation.Horizontal,Spacing=6};
        tools.Children.Add(new TextBlock{Text="播放队列",FontSize=22,Margin=new Thickness(8)});
        tools.Children.Add(ActionButton("上移",(_,_)=>EditQueue(-1)));
        tools.Children.Add(ActionButton("下移",(_,_)=>EditQueue(1)));
        tools.Children.Add(ActionButton("移除",(_,_)=>EditQueue(0,true)));
        queue.Header=tools;
        ConfigureLibrary(side);
        checkpoint.Tick+=(_,_)=>SaveState();
        if(!Smoke) root.Loaded+=Restore;
        side.Children.Add(ActionButton("退出并清空队列",(_,_)=>ForgetLogin()));
    }

    async void Restore(object sender,RoutedEventArgs e)
    {
        root.Loaded-=Restore;
        checkpoint.Start();
        var token=login.Token;
        var restore=RestoreState();
        try {
            if(Store.Read("session.v1") is {} data) {
                using var pending=new PendingAccount();
                await pending.Client.Restore(data,token);
                token.ThrowIfCancellationRequested();
                Adopt(pending);
            }
        } catch(Exception) {
            if(!token.IsCancellationRequested) status.Text="会话未恢复，请重新扫码或检查网络";
        }
        await restore;
    }

    void Page(bool show)
    {
        home.Visibility=Visibility.Collapsed;
        if(!full) browser.Visibility=Visibility.Visible;
        searchBar.Visibility=Visibility.Visible;
        browse.Cancel();
        if(show && !stopped) {
            browse.Dispose();
            browse=new();
        }
        if(qr.Source!=null || signingIn) login.Cancel();
        qr.Source=null;
        qr.Visibility=Visibility.Collapsed;
        catalog.Visibility=show?Visibility.Visible:Visibility.Collapsed;
        queue.Visibility=show?Visibility.Collapsed:Visibility.Visible;
    }

    void SearchLanding()
    {
        Highlight("搜索");
        Page(true);
        visible=[];
        results.Items.Clear();
        actions.Children.Clear();
        notice.Text="搜索音乐";
        var intro=new StackPanel{Spacing=12,Margin=new Thickness(6,12,0,0)};
        intro.Children.Add(Label("搜索歌曲、专辑、歌手、歌单或播客",16));
        var choices=new StackPanel{Orientation=Orientation.Horizontal,Spacing=10};
        choices.Children.Add(ActionButton("浏览推荐歌单",(_,_)=>Load(ct=>api.Discover(ct),"推荐歌单")));
        choices.Children.Add(ActionButton("我的收藏",(_,_)=>Load(async ct=>await api.Songs(await api.Favorites(ct),ct),"收藏歌曲")));
        intro.Children.Add(choices);
        results.Items.Add(intro);
        query.Focus(FocusState.Programmatic);
    }

    void Search()
    {
        string text=query.Text.Trim();
        if(text.Length==0) { SearchLanding(); return; }
        var kind=Enum.GetValues<Kind>()[kinds.SelectedIndex];
        void Find(int offset)=>Load(ct=>api.Search(text,kind,ct,offset),"搜索结果",null,
            offset>0?()=>Find(offset-30):null,()=>Find(offset+30));
        Find(0);
    }

    async void Load(Func<CancellationToken,Task<Item[]>> fetch,string title,Item? context=null,Action? previous=null,Action? next=null)
    {
        Page(true);
        var ct=browse.Token;
        visible=[];
        results.Items.Clear();
        actions.Children.Clear();
        openedList=context;
        actions.Children.Add(ActionButton("刷新",(_,_)=>Load(fetch,title,context,previous,next)));
        if(previous!=null) actions.Children.Add(ActionButton("上一页",(_,_)=>previous()));
        notice.Text="加载中…";
        try {
            var data=await fetch(ct);
            ct.ThrowIfCancellationRequested();
            visible=data;
            if(next!=null && data.Length>0) actions.Children.Add(ActionButton("下一页",(_,_)=>next()));
            if(data.Length>0 && data.All(i=>i.Kind==Kind.Song)) {
                actions.Children.Add(ActionButton("加入队列",(_,_)=>{
                    foreach(var song in data) queue.Items.Add(new Entry(song,null));
                    notice.Text=$"已加入 {data.Length} 首";
                }));
                actions.Children.Add(ActionButton("下载本页",(_,_)=>Download(data)));
            }
            notice.Text=$"{title} · {data.Length} 项";
            RenderResults();
        } catch(Exception error) {
            if(!ct.IsCancellationRequested) notice.Text=Message(error);
        }
    }

    static string Message(Exception error)=>error is ServiceError ? error.Message : "服务暂不可用，请检查网络后重试";

    void RenderResults()
    {
        results.Items.Clear();
        foreach(var item in visible) {
            var row=new StackPanel{Orientation=Orientation.Horizontal,Spacing=5,Margin=new Thickness(0,4,0,4)};
            if(item.Kind==Kind.Song) {
                row.Children.Add(ActionButton("播放",(_,_)=>{
                    var entry=new Entry(item,null);
                    queue.Items.Add(entry);
                    queue.SelectedItem=entry;
                }));
                row.Children.Add(ActionButton("＋",(_,_)=>{queue.Items.Add(new Entry(item,null));notice.Text="已加入队列";}));
                var favorite=liked?.Contains(item.Id)==true;
                row.Children.Add(ActionButton(favorite?"★ 取消":"收藏",(_,_)=>Favorite(item)));
                row.Children.Add(More(item));
            } else {
                row.Children.Add(ActionButton("查看",(_,_)=>OpenDetail(item)));
                if(item.Kind==Kind.Playlist && item.Creator==api.User?.Id)
                    row.Children.Add(ActionButton("删除",(_,_)=>DeleteList(item)));
            }
            row.Children.Add(new TextBlock{Text=item.DisplayName,VerticalAlignment=VerticalAlignment.Center,MaxWidth=380,
                TextTrimming=TextTrimming.CharacterEllipsis});
            results.Items.Add(row);
        }
    }

    async void Favorite(Item song)
    {
        if(writing) return;
        if(api.User==null) {notice.Text="请先扫码登录";return;}
        var ct=browse.Token;
        writing=true;
        try {
            if(liked==null) {
                var ids=await api.Favorites(ct);
                ct.ThrowIfCancellationRequested();
                liked=ids;
                if(ids.Contains(song.Id)) {RenderResults();notice.Text="已收藏，点击星标可取消";return;}
            }
            bool want=!liked.Contains(song.Id);
            await api.Like(song.Id,want,ct);
            ct.ThrowIfCancellationRequested();
            var confirmed=await api.Favorites(ct);
            ct.ThrowIfCancellationRequested();
            liked=confirmed;
            RenderResults();
            notice.Text=confirmed.Contains(song.Id)!=want?"服务端尚未同步，请刷新":want?"已收藏":"已取消收藏";
        } catch(Exception ex) {
            if(!ct.IsCancellationRequested) {liked=null;notice.Text=Message(ex);}
        } finally {writing=false;}
    }

    sealed class PendingAccount:IDisposable
    {
        public readonly Netease Client=new();
        public bool Adopted;
        public void Dispose(){if(!Adopted) Client.Dispose();}
    }

    void Adopt(PendingAccount pending)
    {
        api.Dispose();
        api=pending.Client;
        pending.Adopted=true;
        liked=null;
        try { Store.Save("last-owner.v1",BitConverter.GetBytes(api.User!.Id)); }
        catch(Exception) {status.Text="离线记录无法保存";}
        profileText.Text=api.User!.Name;
        _=RefreshHome();
        notice.Text="已验证网易云账号";
    }

    async void ForgetLogin()
    {
        var dialog=new ContentDialog {
            XamlRoot=root.XamlRoot,Title="退出并清空此设备的队列？",
            Content="会移除此设备的登录信息与播放队列，保留音乐文件和云端收藏。",
            PrimaryButtonText="退出并清空",CloseButtonText="取消",DefaultButton=ContentDialogButton.Close
        };
        try { if(await dialog.ShowAsync()!=ContentDialogResult.Primary || stopped) return; }
        catch(System.Runtime.InteropServices.COMException) {return;}
        Page(true);
        login.Cancel();
        downloading?.Cancel();
        results.Items.Clear();
        actions.Children.Clear();
        visible=[];
        try {
            Store.Delete("session.v1");
            Store.Delete("last-owner.v1");
            StopTrack();
            queue.Items.Clear();
            api.Dispose();
            api=new();
            liked=null;
            profileText.Text="登录网易云音乐";
            _=RefreshHome();
            Store.Delete("queue.v1");
            notice.Text="已从此设备退出并清空队列";
            status.Text="队列为空";
        } catch(Exception) {notice.Text="无法清除本地数据，请重试";}
    }

    async void AccountAction()
    {
        Page(true);
        results.Items.Clear();
        actions.Children.Clear();
        visible=[];
        if(api.User!=null) { ForgetLogin();return; }
        login.Cancel();
        login.Dispose();
        login=new();
        var ct=login.Token;
        using var pending=new PendingAccount();
        searchBar.Visibility=Visibility.Collapsed;
        Highlight("");
        signingIn=true;
        int retries=0;
        actions.Children.Add(ActionButton("刷新二维码",(_,_)=>AccountAction()));
        try {
            notice.Text="正在请求网易云二维码…";
            string key=await pending.Client.BeginLogin(ct);
            ct.ThrowIfCancellationRequested();
            using var generator=new QRCodeGenerator();
            using var data=generator.CreateQrCode("https://music.163.com/login?codekey="+Uri.EscapeDataString(key),QRCodeGenerator.ECCLevel.M);
            using var code=new PngByteQRCode(data);
            using var stream=new InMemoryRandomAccessStream();
            using var writer=new DataWriter(stream);
            writer.WriteBytes(code.GetGraphic(8));
            await writer.StoreAsync();
            writer.DetachStream();
            stream.Seek(0);
            var image=new BitmapImage();
            await image.SetSourceAsync(stream);
            ct.ThrowIfCancellationRequested();
            qr.Source=image;
            qr.Visibility=Visibility.Visible;
            notice.Text="请用网易云音乐 App 扫码，切换页面可取消";
            for(int i=0;i<120;i++) {
                await Task.Delay(1000,ct);
                int result;
                try { result=await pending.Client.Poll(key,ct); retries=0; }
                catch(Exception ex) when(!ct.IsCancellationRequested && retries<2 &&
                    (ex is System.Net.Http.HttpRequestException or TaskCanceledException)) {
                    retries++;
                    notice.Text=$"查询中断，正在重试（{retries}/2）";
                    await Task.Delay(1500*retries,ct);
                    continue;
                }
                ct.ThrowIfCancellationRequested();
                if(result==800) break;
                if(result==801) notice.Text="等待网易云音乐 App 扫码";
                if(result==802) notice.Text="请在手机上确认";
                if(result==803) {
                    try { Store.Save("session.v1",pending.Client.Export()); }
                    catch(Exception) { notice.Text="账号已核验，但 Windows 无法保存会话，请检查本机存储";return; }
                    actions.Children.Clear();
                    Adopt(pending);
                    return;
                }
            }
            notice.Text="二维码已过期，请重新扫码";
        } catch(Exception ex) {
            if(!ct.IsCancellationRequested) notice.Text=Message(ex);
        } finally {
            if(ct==login.Token) signingIn=false;
            if(!ct.IsCancellationRequested) {qr.Source=null;qr.Visibility=Visibility.Collapsed;}
        }
    }
}
