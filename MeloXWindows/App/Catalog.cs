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
    bool isolatedSearch;
    CancellationTokenSource browse=new(),login=new();
    readonly Grid searchBar=new(){ColumnSpacing=8};
    readonly Grid catalog=new(){Visibility=Visibility.Collapsed,RowSpacing=8};
    readonly ListView results=new(){SelectionMode=ListViewSelectionMode.None};
    readonly TextBlock notice=new(){TextWrapping=TextWrapping.Wrap};
    readonly TextBox query=new(){MaxLength=120};
    readonly TextBlock prompt=new(){VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(34,0,0,0),
        IsHitTestVisible=false,TextTrimming=TextTrimming.CharacterEllipsis};
    readonly string[] categories={"歌曲","专辑","歌手","歌单","播客"};
    readonly StackPanel filters=new(){Orientation=Orientation.Horizontal,Spacing=5};
    int category;
    void Filter(int selected) {
        category=selected;
        for(int i=0;i<filters.Children.Count;i++) {
            var b=(Button)filters.Children[i];
            b.Background=i==selected?Paint(0xD00B19):Paint(0x888899,26);
            if(i==selected) b.Foreground=Paint(0xffffff);
            else b.ClearValue(Control.ForegroundProperty);
        }
        prompt.Text="搜索"+categories[selected];
    }
    readonly Image qr=new(){Width=190,Height=190,Visibility=Visibility.Collapsed};

    HashSet<long>? liked;
    Item[] visible=[];
    TextBox? libraryFilter;
    bool writing;
    bool signingIn;

    void SetupCatalog(StackPanel side,Border panel)
    {
        var host=new Grid();
        panel.Child=null;
        host.Children.Add(queue);
        SetupSideQueue(host);
        host.Children.Add(catalog);
        panel.Child=host;
        foreach(var h in new[]{GridLength.Auto,GridLength.Auto,GridLength.Auto,new GridLength(1,GridUnitType.Star)})
            catalog.RowDefinitions.Add(new RowDefinition{Height=h});
        var search=searchBar;
        query.CornerRadius=new CornerRadius(18);
        query.Padding=new Thickness(34,7,12,7);
        query.BorderThickness=new Thickness(0);
        query.Background=Paint(0x888899,40);
        for(int i=0;i<categories.Length;i++) {
            int choice=i;
            var filter=ActionButton(categories[i],(_,_)=>{
                Filter(choice);
                if(query.Text.Trim().Length>0) Search(); else query.Focus(FocusState.Programmatic);
            });
            filter.Padding=new Thickness(11,5,11,5);
            filter.CornerRadius=new CornerRadius(15);
            filters.Children.Add(filter);
        }
        Filter(0);
        search.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        search.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        filters.Margin=new Thickness(0,14,0,0);
        Grid.SetRow(filters,1);
        Grid.SetColumnSpan(filters,3);
        search.Children.Add(filters);
        query.Resources["TextControlPlaceholderForegroundFocused"]=Paint(0x909096);
        query.Resources["TextControlBackgroundFocused"]=Paint(0x888899,48);
        query.Resources["TextControlForegroundFocused"]=new Microsoft.UI.Xaml.Media.SolidColorBrush(
            root.RequestedTheme==ElementTheme.Light?Microsoft.UI.Colors.Black:Microsoft.UI.Colors.White);
        notice.Margin=new Thickness(6,14,0,10);
        notice.FontSize=18;
        notice.FontWeight=Microsoft.UI.Text.FontWeights.SemiBold;
        foreach(var w in new[]{new GridLength(1,GridUnitType.Star),GridLength.Auto,GridLength.Auto})
            search.ColumnDefinitions.Add(new ColumnDefinition{Width=w});
        search.Children.Add(query);
        var magnifier=Symbol("\uE721",14);
        magnifier.IsHitTestVisible=false;
        magnifier.HorizontalAlignment=HorizontalAlignment.Left;
        magnifier.Margin=new Thickness(12,0,0,0);
        magnifier.Opacity=.65;
        search.Children.Add(magnifier);
        search.Children.Add(prompt);
        query.TextChanged+=(_,_)=>prompt.Visibility=query.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(query,"搜索网易云音乐");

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

        var links=new UIElement[]{

            ActionButton("搜索",(_,_)=>{SearchLanding();}),
            ActionButton("发现歌单",(_,_)=>DiscoverPage("推荐")),
            ActionButton("每日推荐",(_,_)=>Load(ct=>api.Daily(ct),"每日推荐")),
            ActionButton("我的歌单",(_,_)=>MyLists()),
            ActionButton("收藏歌曲",async (_,_)=>await OpenCollection()),
            ActionButton("播放队列",(_,_)=>{Page(false);Reveal(sideQueue);}),
            quality
        };
        for(int i=0;i<links.Length;i++) side.Children.Insert(i+1,links[i]);
        quality.Header="在线播放音质";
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
        if(djOpen) ExitDj();
        isolatedSearch=false;
        CancelCollection();
        RememberSection();
        libraryFilter=null;
        home.Visibility=Visibility.Collapsed;
        RefreshGlass();
        if(!full) browser.Visibility=Visibility.Visible;
        searchBar.Visibility=Visibility.Visible;
        notice.HorizontalAlignment=HorizontalAlignment.Stretch;
        actions.HorizontalAlignment=HorizontalAlignment.Left;
        notice.Margin=new Thickness(6,14,0,10);
        browse.Cancel();
        if(show && !stopped) {
            browse.Dispose();
            browse=new();
        }
        if(qr.Source!=null || signingIn) { login.Cancel(); signingIn=false; }
        qr.Source=null;
        qr.Visibility=Visibility.Collapsed;
        catalog.Visibility=show?Visibility.Visible:Visibility.Collapsed;
        djPanel.Visibility=Visibility.Collapsed;queueHeading.Visibility=Visibility.Visible;
        sideQueue.Visibility=show?Visibility.Collapsed:Visibility.Visible;
        if(!show) RefreshSideQueue(true);
        if(show) Reveal(catalog);
    }

    void SearchLanding()
    {
        Highlight("搜索");
        Page(true);
        visible=[];
        results.Items.Clear();
        actions.Children.Clear();
        notice.Text="探索音乐";
        var intro=new StackPanel{Spacing=12,Margin=new Thickness(6,12,0,0)};

        var choices=new StackPanel{Orientation=Orientation.Horizontal,Spacing=10};
        choices.Children.Add(ActionButton("浏览推荐歌单",(_,_)=>DiscoverPage("推荐")));
        choices.Children.Add(ActionButton("我的收藏",async (_,_)=>await OpenCollection()));
        intro.Children.Add(choices);
        results.Items.Add(intro);
        if(recommendations.Length>0) {
            var heading=Label("推荐歌单",18,true);
            heading.Margin=new Thickness(6,20,0,8);
            results.Items.Add(heading);
            int index=0;
            foreach(var item in recommendations.Take(12)) {
                int i=index++;
                var row=new Grid{ColumnSpacing=14,Margin=new Thickness(4,4,0,4)};
                row.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
                row.ColumnDefinitions.Add(new ColumnDefinition());
                var art=new Grid{Width=48,Height=48,CornerRadius=new CornerRadius(10),
                    Background=Wash(palette[i%6],palette[(i+2)%6],0x181522)};
                PlaylistArt(art,item,120);
                row.Children.Add(art);
                var title=Label(item.Name,15,true);
                Grid.SetColumn(title,1);
                row.Children.Add(title);
                var open=Bare(row,item.Name,()=>OpenDetail(item));
                open.CornerRadius=new CornerRadius(12);
                open.HorizontalAlignment=HorizontalAlignment.Stretch;
                open.MaxWidth=Math.Max(200,body.ActualWidth-340);
                results.Items.Add(open);
            }
        }
        query.Focus(FocusState.Programmatic);
    }

    void Search()
    {
        string text=query.Text.Trim();
        if(text.Length==0) { SearchLanding(); return; }
        var kind=Enum.GetValues<Kind>()[category];
        void Find(int offset)=>Load(ct=>api.Search(text,kind,ct,offset),"搜索结果",null,
            offset>0?()=>Find(offset-30):null,()=>Find(offset+30),single:true);
        Find(0);
    }

    async void Load(Func<CancellationToken,Task<Item[]>> fetch,string title,Item? context=null,Action? previous=null,Action? next=null,bool single=false)
    {
        Page(true);
        var ct=browse.Token;
        isolatedSearch=single;
        visible=[];
        results.Items.Clear();
        actions.Children.Clear();
        openedList=context;
        actions.Children.Add(ActionButton("刷新",(_,_)=>Load(fetch,title,context,previous,next,single)));
        if(previous!=null) actions.Children.Add(ActionButton("上一页",(_,_)=>previous()));
        notice.Text="加载中…";
        try {
            var data=await fetch(ct);
            ct.ThrowIfCancellationRequested();
            visible=data;
            if(next!=null && data.Length>0) actions.Children.Add(ActionButton("下一页",(_,_)=>next()));
            if(data.Length>0 && data.All(i=>i.Kind==Kind.Song)) {
                if(!single) {
                    actions.Children.Add(ActionButton("播放全部",(_,_)=>ReplaceQueue(data,false)));
                    actions.Children.Add(ActionButton("随机播放",(_,_)=>ReplaceQueue(data,true)));
                }
                actions.Children.Add(ActionButton("加入队列",(_,_)=>{
                    var matches=FilteredSongs();
                    foreach(var song in matches) queue.Items.Add(new Entry(song,null));
                    notice.Text=$"已加入 {matches.Length} 首";
                }));
                actions.Children.Add(ActionButton("下载本页",(_,_)=>{
                    var matches=FilteredSongs();
                    if(matches.Length>0) Download(matches);
                }));
            }
            notice.Text=data.Length==0?$"{title} · 暂无内容":$"{title} · {data.Length} 项";
            RenderResults();
        } catch(Exception error) {
            if(!ct.IsCancellationRequested) notice.Text=Message(error);
        }
    }

    static string Message(Exception error)=>error is ServiceError ? error.Message : "服务暂不可用，请检查网络后重试";

    Item[] FilteredSongs()
    {
        if(libraryFilter==null) return visible;
        string term=libraryFilter.Text.Trim();
        return visible.Where(item=>item.DisplayName.Contains(term,StringComparison.OrdinalIgnoreCase)
            && liked?.Contains(item.Id)!=false).ToArray();
    }

    void RenderResults()
    {
        results.Items.Clear();
        var matches=FilteredSongs();
        if(libraryFilter!=null) notice.Text=$"收藏歌曲 · {matches.Length} 首";
        foreach(var item in matches) {
            var row=new StackPanel{Orientation=Orientation.Horizontal,Spacing=5,Margin=new Thickness(0,4,0,4)};
            if(item.Kind==Kind.Song) {
                var grid=new Grid{ColumnSpacing=9,Padding=new Thickness(0,10,0,10),BorderBrush=Paint(0x888890,52),BorderThickness=new Thickness(0,0,0,1)};
                grid.ColumnDefinitions.Add(new ColumnDefinition());
                grid.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
                var info=new Grid{ColumnSpacing=10};
                foreach(int size in new[]{48,0,50,24})
                    info.ColumnDefinitions.Add(new ColumnDefinition{Width=size==0?new GridLength(1,GridUnitType.Star):new GridLength(size)});
                info.Children.Add(Thumb(item,48));
                var text=new StackPanel{Spacing=2,VerticalAlignment=VerticalAlignment.Center};
                text.Children.Add(Label(item.Name,15,true));
                var by=Label(item.Artist,13);
                by.Opacity=.65;
                text.Children.Add(by);
                Grid.SetColumn(text,1);
                info.Children.Add(text);
                var duration=Label(item.Duration,13);
                duration.Opacity=.7;
                Grid.SetColumn(duration,2);
                info.Children.Add(duration);
                bool favorite=liked?.Contains(item.Id)==true;
                if(favorite) {
                    var star=Label("★",14);
                    star.Foreground=Paint(0x929298);
                    Grid.SetColumn(star,3);
                    info.Children.Add(star);
                }
                int rowIndex=results.Items.Count;
                var source=collection;
                var token=browse.Token;
                bool single=isolatedSearch;
                int occurrence=collectionStart+rowIndex;
                var play=Bare(info,"播放 "+item.DisplayName,()=>{
                    if(token.IsCancellationRequested || source!=collection) return;
                    if(source!=null) _=ShowSongs(0,play:true,selected:item,occurrence:occurrence);
                    else if(single) PlaySong(item);
                    else ReplaceQueue(matches,false,rowIndex);
                });
                play.HorizontalAlignment=HorizontalAlignment.Stretch;
                grid.Children.Add(play);
                row.Children.Add(More(item));
                Grid.SetColumn(row,1);
                grid.Children.Add(row);
                results.Items.Add(new ListViewItem{Tag=item.Id,Content=grid,HorizontalContentAlignment=HorizontalAlignment.Stretch});
                continue;
            } else {
                if(item.Kind==Kind.Playlist) { results.Items.Add(PlaylistRow(item)); continue; }
                row.Children.Add(ActionButton("查看",(_,_)=>OpenDetail(item)));
            }
            row.Children.Add(new TextBlock{Text=item.DisplayName,VerticalAlignment=VerticalAlignment.Center,MaxWidth=380,
                TextTrimming=TextTrimming.CharacterEllipsis});
            results.Items.Add(row);
        }
        if(libraryFilter!=null && results.Items.Count==0) results.Items.Add(Label("没有匹配的收藏歌曲",14));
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
            if(collection!=null) await ShowSongs(collectionStart); else RenderResults();
            ct.ThrowIfCancellationRequested();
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
        if(api.User is {} previous && previous.Id!=pending.Client.User?.Id) {
            StopTrack();
            queue.Items.Clear();
            shuffled=null;autoplay=false;starts.Clear();
        }
        api.Dispose();
        api=pending.Client;
        AccountChanged();
        ResetSections();
        pending.Adopted=true;
        liked=null;
        try { Store.Save("last-owner.v1",BitConverter.GetBytes(api.User!.Id)); }
        catch(Exception) {status.Text="离线记录无法保存";}
        RefreshAvatar();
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
            starts.Clear();shuffled=null;autoplay=false;repeat=MeloX.Audio.Repeat.Off;
            api.Dispose();
            api=new();
            AccountChanged();
            ResetSections();
            liked=null;
            RefreshAvatar();
            _=RefreshHome();
            Store.Delete("queue.v1");
            notice.Text="已从此设备退出并清空队列";
            status.Text="队列为空";
        } catch(Exception) {notice.Text="无法清除本地数据，请重试";}
    }

    DateTimeOffset nextSms;
    void CompleteLogin(PendingAccount pending)
    {
        try { Store.Save("session.v1",pending.Client.Export()); }
        catch(Exception) { throw new ServiceError("账号已核验，但 Windows 无法保存会话，请检查本机存储"); }
        actions.Children.Clear();
        Adopt(pending);
        ShowHome();
    }

    Button BrowserChoice(CancellationToken ct,Uri safety)
    {
        var target=safety;
        return ActionButton("打开网易云安全页",async (_,_)=>{
            if(ct.IsCancellationRequested) return;
            bool opened=false;
            try { opened=await Launcher.LaunchUriAsync(target); }
            catch(Exception) { }
            if(!ct.IsCancellationRequested) notice.Text=opened
                ?"安全页仅用于处理提示。请返回并选择应用内网页登录。"
                :"无法打开浏览器，请检查默认浏览器或使用网易云官方 App。";
        });
    }

    void LoginError(Exception ex,CancellationToken ct,bool sms)
    {
        if(ct.IsCancellationRequested) return;
        notice.Text=Message(ex);
        if(ex is not ServiceError {SecurityCheck:true} check) return;
        actions.Children.Clear();
        actions.Children.Add(WebChoice());
        if(check.VerificationPage is Uri safety) actions.Children.Add(BrowserChoice(browse.Token,safety));
        actions.Children.Add(ActionButton(sms?"返回短信登录":"重新扫码",(_,_)=>AccountAction(sms)));
        actions.Children.Add(ActionButton("取消",(_,_)=>AccountAction()));
    }

    void SmsForm(CancellationToken ct)
    {
        var pending=new PendingAccount();
        var phone=new TextBox { PlaceholderText="+86  手机号",MaxLength=11,CornerRadius=new CornerRadius(16) };
        var pin=new PasswordBox { PlaceholderText="短信验证码",MaxLength=8,CornerRadius=new CornerRadius(16) };
        var box=new StackPanel { Width=288,Spacing=12 };
        var buttons=new StackPanel { Orientation=Orientation.Horizontal,Spacing=8 };
        box.Children.Add(phone);
        box.Children.Add(pin);
        box.Children.Add(buttons);
        notice.Text="中国大陆手机号 · 点击发送后由网易云下发短信";
        buttons.Children.Add(ActionButton("发送验证码",(_,_)=>Submit(true)));
        buttons.Children.Add(ActionButton("登录",(_,_)=>Submit(false)));
        buttons.Children.Add(ActionButton("改用扫码",(_,_)=>AccountAction(false)));
        actions.Children.Add(box);
        ct.Register(()=>{
            phone.Text="";
            pin.Password="";
            pending.Dispose();
            signingIn=false;
        });
        async void Submit(bool send)
        {
            if(ct.IsCancellationRequested || !box.IsHitTestVisible) return;
            box.IsHitTestVisible=false;
            phone.IsEnabled=pin.IsEnabled=false;
            try {
                if(send) {
                    var left=(nextSms-DateTimeOffset.UtcNow).TotalSeconds;
                    if(left>0) { notice.Text=$"请在 {Math.Ceiling(left)} 秒后再发送"; return; }
                    notice.Text="正在请求验证码…";
                    await pending.Client.SendSms(phone.Text,ct);
                    ct.ThrowIfCancellationRequested();
                    nextSms=DateTimeOffset.UtcNow.AddSeconds(60);
                    notice.Text="已请求短信，请输入验证码";
                } else {
                    notice.Text="正在核验账号…";
                    await pending.Client.LoginSms(phone.Text,pin.Password,ct);
                    ct.ThrowIfCancellationRequested();
                    CompleteLogin(pending);
                }
            } catch(Exception ex) {
                LoginError(ex,ct,true);
            } finally {
                pin.Password="";
                phone.IsEnabled=pin.IsEnabled=box.IsHitTestVisible=true;
            }
        }
    }

    async void AccountAction(bool? sms=null)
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
        searchBar.Visibility=Visibility.Collapsed;
        notice.HorizontalAlignment=HorizontalAlignment.Center;
        actions.HorizontalAlignment=HorizontalAlignment.Center;
        notice.Margin=new Thickness(8,36,8,18);
        Highlight("");
        signingIn=true;
        if(sms==null) {
            notice.Text="外部浏览器登录不会同步。遇到 8821，请选应用内网页登录，在新页面完成验证。";
            actions.Children.Add(ActionButton("手机扫码",(_,_)=>AccountAction(false)));
            actions.Children.Add(ActionButton("短信验证码登录",(_,_)=>AccountAction(true)));
            actions.Children.Add(WebChoice());
            return;
        }
        if(sms==true) { SmsForm(ct); return; }
        using var pending=new PendingAccount();
        actions.Children.Add(ActionButton("短信验证码登录",(_,_)=>AccountAction(true)));
        int retries=0;
        actions.Children.Add(ActionButton("刷新二维码",(_,_)=>AccountAction(false)));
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
            for(int i=0;i<60;i++) {
                await Task.Delay(2000,ct);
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
                if(result==800) { notice.Text="二维码已过期，请重新扫码"; return; }
                if(result==801) notice.Text="等待网易云音乐 App 扫码";
                if(result==802) notice.Text="已扫码 · 请在手机上确认登录";
                if(result==803) {
                    CompleteLogin(pending);
                    return;
                }
            }
            notice.Text="等待扫码超时，请刷新二维码";
        } catch(Exception ex) {
            LoginError(ex,ct,false);
        } finally {
            if(ct==login.Token) signingIn=false;
            if(!ct.IsCancellationRequested) {qr.Source=null;qr.Visibility=Visibility.Collapsed;}
        }
    }
}
