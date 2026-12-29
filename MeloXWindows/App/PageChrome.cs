using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using Windows.System;

namespace MeloX;

sealed partial class Desktop
{
    readonly Image avatarSource=new();
    Button homeAvatar=null!;

    void RefreshAvatar()
    {
        avatarSource.Source=null;
        if(api.User?.Avatar is string url)
            avatarSource.Source=new Microsoft.UI.Xaml.Media.Imaging.BitmapImage{DecodePixelWidth=96,UriSource=new Uri(url)};
    }

    void OpenProfile(Button anchor)
    {
        if(api.User is not {} user) {AccountAction();return;}
        var menu=new MenuFlyout();
        menu.Items.Add(new MenuFlyoutItem{Text=user.Name,IsEnabled=false});
        menu.Items.Add(new MenuFlyoutItem{Text=api.MusicSessionAvailable?"音乐接口有会话 · 权限以播放响应为准":"仅官网有会话 · 音乐接口未获授权",IsEnabled=false});
        var lists=new MenuFlyoutItem{Text="我的歌单"};
        lists.Click+=(_,_)=>Load(ct=>api.MyPlaylists(ct),"我的歌单");
        menu.Items.Add(lists);
        var logout=new MenuFlyoutItem{Text="退出登录并清空队列…"};
        logout.Click+=(_,_)=>ForgetLogin();
        menu.Items.Add(logout);
        menu.ShowAt(anchor);
    }

    Grid Heading(FrameworkElement title)
    {
        var header=new Grid();
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        header.Children.Add(title);
        var tools=new StackPanel {Orientation=Orientation.Horizontal,Spacing=4};
        void Tool(string icon,string name,Action action,bool profile=false) {
            var symbol=Symbol(icon,17);
            symbol.Foreground=Paint(profile?0xffffffu:0xff4154u);
            var b=Bare(symbol,name,action);
            b.HorizontalContentAlignment=HorizontalAlignment.Center;
            b.VerticalContentAlignment=VerticalAlignment.Center;
            b.Width=b.Height=32;
            b.CornerRadius=new CornerRadius(16);
            if(profile) {
                b.Content=null;
                var face=new Grid{Width=32,Height=32,CornerRadius=new CornerRadius(16),Background=Wash(0x707684,0x363947)};
                face.Children.Add(symbol);
                var picture=new Image{Stretch=Microsoft.UI.Xaml.Media.Stretch.UniformToFill};
                picture.SetBinding(Image.SourceProperty,new Microsoft.UI.Xaml.Data.Binding{
                    Source=avatarSource,Path=new PropertyPath("Source"),Mode=Microsoft.UI.Xaml.Data.BindingMode.OneWay});
                face.Children.Add(picture);
                b.Content=face;
                b.Click+=(_,_)=>OpenProfile(b);
                if(title==greeting) homeAvatar=b;
            }
            ToolTipService.SetToolTip(b,name);
            Feedback(b,1.06f,.9f);
            tools.Children.Add(b);
        }
        Tool("\uE8BD","私信（在网易云官网打开）",async ()=>{
            try {if(await Launcher.LaunchUriAsync(new Uri("https://music.163.com/#/msg/private"))) return;}
            catch(Exception) {}
            status.Text="无法打开网易云官网私信";
        });
        Tool("\uE9D9","本地音效",()=>SoundDialog());
        Tool("\uE77B","登录或查看网易云账号",()=>{},true);
        var pill=new Border{Child=tools,Padding=new Thickness(5,4,5,4),CornerRadius=new CornerRadius(24),
            VerticalAlignment=VerticalAlignment.Center,Background=Paint(0x85858a,47),
            BorderBrush=Paint(0x999999,76),BorderThickness=new Thickness(1)};
        Grid.SetColumn(pill,1);
        header.Children.Add(pill);
        return header;
    }

    Border HomeTabs()
    {
        var tabs=new Grid();
        foreach(var name in new[]{"推荐","音乐","播客","云盘"}) {
            var b=Bare(Label(name,14,true),name,()=>{
                if(name=="推荐") home.ChangeView(null,0,null,reduced);
                else if(name=="音乐") DiscoverPage("推荐");
                else if(name=="云盘" && api.User==null) AccountAction();
                else Load(ct=>api.Browse(name,ct),name);
            });
            b.HorizontalAlignment=HorizontalAlignment.Stretch;
            b.HorizontalContentAlignment=HorizontalAlignment.Center;
            b.Height=32;
            b.CornerRadius=new CornerRadius(16);
            if(name=="推荐") b.Background=Paint(0x94949c,124);
            Grid.SetColumn(b,tabs.Children.Count);
            tabs.ColumnDefinitions.Add(new ColumnDefinition());
            Feedback(b,1.015f,.95f);
            tabs.Children.Add(b);
        }
        return new Border{Child=tabs,CornerRadius=new CornerRadius(19),Padding=new Thickness(3),
            Margin=new Thickness(0,18,0,16),Background=Paint(0x888890,53)};
    }

    void LibraryHeading(TextBox field)
    {
        var title=Bare(Label("音乐库  ﹀",25,true),"音乐库选项",()=>{});
        title.HorizontalAlignment=HorizontalAlignment.Left;
        var menu=new MenuFlyout();
        void Option(string name,Action action) {
            var item=new MenuFlyoutItem{Text=name};
            item.Click+=(_,_)=>action();
            menu.Items.Add(item);
        }
        Option("我的歌单",()=>Load(ct=>api.MyPlaylists(ct),"我的歌单"));
        Option("播放队列",()=>{Page(false);Reveal(queue);});

        title.Flyout=menu;
        field.HorizontalAlignment=HorizontalAlignment.Stretch;
        field.Background=Paint(0x888890,50);
        field.BorderBrush=Paint(0x999999,70);
        field.Padding=new Thickness(39,8,16,8);
        field.CornerRadius=new CornerRadius(24);
        AutomationProperties.SetName(field,"在收藏歌曲中搜索");
        var search=new Grid();
        search.Children.Add(field);
        var icon=Symbol("\uE721",16);
        icon.HorizontalAlignment=HorizontalAlignment.Left;
        icon.Margin=new Thickness(14,0,0,0);
        icon.IsHitTestVisible=false;
        search.Children.Add(icon);
        var panel=new StackPanel{Spacing=16,Margin=new Thickness(6,16,8,0)};
        panel.Children.Add(Heading(title));
        panel.Children.Add(search);
        catalog.Children.Add(panel);
        browse.Token.Register(()=>catalog.Children.Remove(panel));
        Reveal(catalog);
    }
}
