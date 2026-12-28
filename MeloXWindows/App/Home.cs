using System;
using System.Collections.Generic;
using System.Linq;
using MeloX.Services;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.UI;
using Microsoft.UI.Xaml.Automation;

namespace MeloX;

sealed partial class Desktop
{
    readonly ScrollViewer home=new(){Visibility=Visibility.Collapsed,VerticalScrollBarVisibility=ScrollBarVisibility.Hidden};
    readonly StackPanel shelf=new(){Orientation=Orientation.Horizontal,Spacing=20};
    readonly StackPanel navigation=new(){Spacing=2,Padding=new Thickness(8,0,8,8)};
    readonly Dictionary<string,Button> destinations=new();
    readonly StackPanel content=new(){Spacing=0};
    readonly Grid heroes=new(){ColumnSpacing=20};
    readonly TextBlock profileText=Label("登录网易云音乐",13);
    readonly TextBlock greeting=Label("首页",42,true);

    bool homeReady,glassOn=true,contrastMode,darkMode=true;
    static Color Ink(uint hex,byte alpha=255)=>Color.FromArgb(alpha,(byte)(hex>>16),(byte)(hex>>8),(byte)hex);
    static SolidColorBrush Paint(uint hex,byte alpha=255)=>new(Ink(hex,alpha));
    static LinearGradientBrush Wash(params uint[] colors)
    {
        var gradient=new LinearGradientBrush { StartPoint=new Windows.Foundation.Point(.15,0),EndPoint=new Windows.Foundation.Point(.55,1) };
        for(int i=0;i<colors.Length;i++)
            gradient.GradientStops.Add(new GradientStop {Offset=(double)i/(colors.Length-1),Color=Ink(colors[i])});
        return gradient;
    }
    static TextBlock Label(string text,double size,bool strong=false)=>new(){
        Text=text,FontSize=size,FontWeight=strong?Microsoft.UI.Text.FontWeights.Bold:Microsoft.UI.Text.FontWeights.Normal,
        VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis };
    static FontIcon Symbol(string glyph,double size)=>new(){Glyph=glyph,FontSize=size,VerticalAlignment=VerticalAlignment.Center};
    static Button Bare(object face,string name,Action action)
    {
        var b=ActionButton(face,(_,_)=>action());
        b.Background=Paint(0,0);
        b.BorderThickness=new Thickness(0);
        b.Padding=new Thickness(0);
        b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        b.VerticalContentAlignment=VerticalAlignment.Stretch;
        AutomationProperties.SetName(b,name);
        return b;
    }

    void Highlight(string name)
    {
        foreach(var (key,b) in destinations) {
            b.Background=key==name?Paint(0xD00B19):Paint(0,0);
            if(key==name) b.Foreground=Paint(0xffffff);
            else b.ClearValue(Control.ForegroundProperty);
        }
    }

    void Navigate(string name,string glyph,Button button)
    {
        var row=new StackPanel {Orientation=Orientation.Horizontal,Spacing=9,Margin=new Thickness(10,0,0,0)};
        row.Children.Add(Symbol(glyph,15));
        row.Children.Add(Label(name,14));
        button.Content=row;
        button.Height=33;
        button.Padding=new Thickness(0);
        button.HorizontalAlignment=HorizontalAlignment.Stretch;
        button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        button.BorderThickness=new Thickness(0);
        button.CornerRadius=new CornerRadius(8);
        button.Click+=(_,_)=>Highlight(name);
        AutomationProperties.SetName(button,name);
        navigation.Children.Add(button);
        destinations[name]=button;
    }

    void SideSection(string name)
    {
        var section=Label(name,12,true);
        section.Margin=new Thickness(10,16,0,4);
        section.Opacity=.52;
        navigation.Children.Add(section);
    }

    void ApplySurface()
    {
        if(!homeReady) return;
        if(!glassOn || contrastMode) ResetGlint(glassPointer);
        sidebar.Background=contrastMode?null:Paint(darkMode?0x14151Au:0xF2F2F6u,glassOn?(byte)218:(byte)255);
        sidebar.BorderBrush=Paint(darkMode?0xFFFFFFu:0x000000u,28);
        sidebar.BorderThickness=new Thickness(1);
        browser.Background=null;
        root.Background=contrastMode?null:Paint(darkMode?0x070708u:0xFAFAFCu);
        query.Foreground=Paint(darkMode?0xffffffu:0x19191Au);
        prompt.Foreground=Paint(darkMode?0xBEBEC4u:0x64646Au);
        query.Resources["TextControlForegroundFocused"]=Paint(darkMode?0xffffffu:0x141414u);
        transport.Surface(darkMode,glassOn,contrastMode);
        RefreshGlass();
    }

    void SetupHome(StackPanel old)
    {
        var rows=old.Children.ToArray();
        old.Children.Clear();
        Button Take(string name)=>rows.OfType<Button>().First(x=>x.Content as string==name);
        sidebar.Child=null;
        sidebar.CornerRadius=new CornerRadius(16);
        sidebar.Margin=new Thickness(0,-36,0,9);
        var stack=new Grid{Padding=new Thickness(0,40,0,0)};
        stack.RowDefinitions.Add(new RowDefinition());
        stack.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        stack.Children.Add(new ScrollViewer{Content=navigation,VerticalScrollBarVisibility=ScrollBarVisibility.Hidden});
        sidebar.Child=stack;
        Navigate("搜索","\uE721",Take("搜索"));
        Navigate("主页","\uE80F",ActionButton("",(_,_)=>ShowHome()));
        Navigate("新发现","\uECA5",Take("发现歌单"));
        Navigate("播放队列","\uE8FD",Take("播放队列"));
        SideSection("音乐库");
        Navigate("收藏歌曲","\uEB51",Take("收藏歌曲"));
        Navigate("我的歌单","\uE8FD",Take("我的歌单"));
        Navigate("每日推荐","\uE787",Take("每日推荐"));
        Navigate("下载","\uE896",Take("下载管理"));
        Navigate("本地音乐","\uE8D6",Take("＋  添加本地音乐"));
        SideSection("播放器");
        LoadSound();
        Navigate("本地音效","\uE9D9",ActionButton("",(_,_)=>SoundDialog()));
        Navigate("沉浸播放","\uE740",Take("沉浸播放   F11"));
        Navigate("迷你播放器","\uE8A7",Take("迷你播放器"));
        var prefs=new StackPanel{Spacing=9,Width=220};
        foreach(var child in rows) {
            if(child==account || child is TextBlock && child!=downloadStatus || child is Button b && destinations.ContainsValue(b)) continue;
            if(child is Button btn) {btn.HorizontalAlignment=HorizontalAlignment.Stretch;btn.BorderThickness=new Thickness(0);}
            prefs.Children.Add(child);
        }
        var settings=ActionButton("",(_,_)=>{});
        settings.Flyout=new Flyout{Content=new ScrollViewer{Content=prefs,MaxHeight=420}};
        Navigate("设置与工具","\uE713",settings);
        var profile=new Grid{ColumnSpacing=9,Height=50,Padding=new Thickness(10,9,8,9),BorderThickness=new Thickness(0,1,0,0),BorderBrush=Paint(0x888890,50)};
        profile.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        profile.ColumnDefinitions.Add(new ColumnDefinition());
        profile.Children.Add(new Border{Width=30,Height=30,CornerRadius=new CornerRadius(16),Background=Wash(0xF86553,0x8D205E),Child=new FontIcon{Glyph="\uE77B",FontSize=16,Foreground=Paint(0xffffff)}});
        Grid.SetColumn(profileText,1);
        profile.Children.Add(profileText);
        account.Content=profile;
        account.Background=Paint(0,0);
        account.BorderThickness=account.Padding=new Thickness(0);
        account.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        account.HorizontalAlignment=HorizontalAlignment.Stretch;
        AutomationProperties.SetName(account,"网易云账号");
        Grid.SetRow(account,1);
        stack.Children.Add(account);

        home.Content=content;
        Grid.SetColumn(home,1);
        body.Children.Add(home);
        content.Children.Add(greeting);
        content.Children.Add(Segments(["推荐","音乐","播客","云盘"],"推荐",name=>{
            if(name=="音乐") DiscoverPage("推荐");
            else if(name=="云盘" && api.User==null) AccountAction();
            else if(name!="推荐") Load(ct=>api.Browse(name,ct),name);
        }));
        content.Children.Add(heroes);
        for(int i=0;i<2;i++) {
            bool daily=i==0;
            heroes.ColumnDefinitions.Add(new ColumnDefinition());
            var name=daily?"每日推荐":"热歌榜";
            var b=Bare(Hero(i,name,daily?"为你定制的音乐":"当下热门歌曲",""),name,()=>{
                if(!daily) { OpenDetail(new Item(3778678,"热歌榜",Kind.Playlist)); return; }
                if(api.User==null) {AccountAction();return;}
                Load(ct=>api.Daily(ct),"每日推荐");
            });
            b.HorizontalAlignment=HorizontalAlignment.Stretch;
            b.VerticalAlignment=VerticalAlignment.Stretch;
            b.CornerRadius=new CornerRadius(16);
            Grid.SetColumn(b,i);
            heroes.Children.Add(b);
        }
        var recommended=Label("推荐歌单",21,true);
        recommended.Margin=new Thickness(0,32,0,16);
        content.Children.Add(recommended);
        var albums=new ScrollViewer{Content=shelf,HorizontalScrollMode=ScrollMode.Enabled,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollMode=ScrollMode.Disabled,
            VerticalScrollBarVisibility=ScrollBarVisibility.Disabled};
        content.Children.Add(albums);
        content.Children.Add(trending);
        content.Children.Add(moreHome);
        albums.ViewChanged+=(_,_)=>{albumOffset=albums.HorizontalOffset;RefreshGlass();};
        home.ViewChanged+=(_,_)=>RefreshGlass();
        shelf.SizeChanged+=(_,_)=>InvalidateArt();
        transport.View.SizeChanged+=(_,_)=>RefreshGlass();
        home.SizeChanged+=(_,_)=>FitHome();
        body.SizeChanged+=(_,_)=>FitHome();
        MotionBindings();
        BindGlint();
        homeReady=true;
        ApplySurface();
        if(!Smoke) { ShowHome(); root.Loaded+=FirstHome; }
        else FitHome();
    }

    async void FirstHome(object sender,RoutedEventArgs e)
    {
        root.Loaded-=FirstHome;
        await RefreshHome();
    }

    async System.Threading.Tasks.Task RefreshHome()
    {
        trending.Children.Clear();
        moreHome.Children.Clear();
        shelf.Children.Clear();
        recommendations=[];
        shelf.Children.Add(Label("正在载入推荐歌单…",14));
        var session=api;
        try {
            var data=await session.Discover(default);
            if(stopped || session!=api) return;
            if(data.Length==0) { shelf.Children.Clear(); shelf.Children.Add(Label("暂无推荐歌单",14)); return; }
            ShowShelf(data);
            AddStrip(moreHome,"更多推荐",data.Skip(10));
            try {
                var hot=await session.Trending(default);
                if(!stopped && session==api) AddStrip(trending,"近期云村热播",hot);
            } catch(Exception) {
                if(!stopped && session==api) trending.Children.Add(Label("近期云村热播暂不可用",14));
            }
        } catch(Exception) {
            if(stopped || session!=api) return;
            shelf.Children.Clear();
            shelf.Children.Add(ActionButton("推荐暂不可用，点击重试",async (_,_)=>await RefreshHome()));
        }
    }

    void ShowHome()
    {
        Page(false);
        home.Content=content;
        home.Visibility=Visibility.Visible;
        browser.Visibility=Visibility.Collapsed;
        Highlight("主页");
        Reveal(home);
        SettleHome();
        FitHome();
    }

    int revealGeneration;
    async void SettleHome()
    {
        int id=++revealGeneration;
        await System.Threading.Tasks.Task.Delay(350);
        if(id==revealGeneration && CanSample) InvalidateArt();
    }

    void FitHome()
    {
        double w=body.ActualWidth;
        if(!homeReady || full || mini || w<1) return;
        double left=w<760?154:w<900?181:199;
        body.ColumnDefinitions[0].Width=new GridLength(left);
        double width=home.ActualWidth>0?home.ActualWidth:w-left-12;
        double pad=width<610?16:width<790?30:38;
        double gap=width<620?10:20;
        content.Margin=new Thickness(pad,22,pad,108);
        heroes.ColumnSpacing=gap;
        heroes.Height=Math.Clamp((width-2*pad-gap)*.22,145,216);
        greeting.FontSize=width<620?32:42;
        foreach(var child in heroes.Children) {
            var tile=child is Button button?(Grid)button.Content:(Grid)child;
            double unit=heroes.Height/320;
            var art=(Viewbox)tile.Children[0];
            art.Width=art.Height=Math.Clamp(104*unit,48,140);
            var caption=(StackPanel)tile.Children[2];
            caption.Margin=new Thickness(width<600?9:20,0,4,width<600?11:21);
            ((TextBlock)caption.Children[1]).FontSize=Math.Clamp(25*unit,16,30);
            caption.Children[2].Visibility=width<530?Visibility.Collapsed:Visibility.Visible;
        }
        transport.Inset(left+36);
        RefreshGlass();
    }

    Grid Hero(int index,string name,string subtitle,string tag)
    {
        var tile=new Grid{CornerRadius=new CornerRadius(16),Background=index switch {
            0=>Wash(0xFF3059,0xFF5443),
            1=>Wash(0xFF8B23,0xFF5041),
            _=>Wash(0x65DADA,0x6860CD,0xA63898,0x240F32)}};
        var art=new Grid{Width=100,Height=100};
        if(index==0) {
            var ink=Paint(0xFFFFFF,90);
            art.Children.Add(new Border{Margin=new Thickness(3,7,3,7),CornerRadius=new CornerRadius(11),
                BorderBrush=ink,BorderThickness=new Thickness(7,20,7,7)});
            for(int i=1;i<12;i++) art.Children.Add(new Border{Width=7,Height=7,CornerRadius=new CornerRadius(1.5),
                Background=ink,HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top,
                Margin=new Thickness(21+i%4*17,37+i/4*17,0,0)});
        } else if(index==1) {
            var heart=Symbol("\uE8D6",93);
            heart.Foreground=Paint(0xFFFFFF,92);
            art.Children.Add(heart);
        } else {
            art.Children.Add(new Ellipse{Width=80,Height=80,Fill=Wash(0xFDF4DE,0xF395C6,0x8647C0)});
            art.Children.Add(new Ellipse{Width=110,Height=25,Stroke=Paint(0xFFFAFF,180),StrokeThickness=3,
                RenderTransformOrigin=new Windows.Foundation.Point(.5,.5),RenderTransform=new RotateTransform{Angle=-26}});
        }
        tile.Children.Add(new Viewbox{Child=art,Margin=new Thickness(0,0,0,42)});
        var mark=Label("♫  MeloX",13,true);
        mark.Margin=new Thickness(0,15,15,0);
        mark.VerticalAlignment=VerticalAlignment.Top;
        mark.HorizontalAlignment=HorizontalAlignment.Right;
        mark.Foreground=Paint(0xffffff);
        tile.Children.Add(mark);
        var labels=new StackPanel{VerticalAlignment=VerticalAlignment.Bottom,Spacing=4};
        foreach(var label in new[]{Label(tag,12),Label(name,25,true),Label(subtitle,13,true)}) {
            label.Foreground=Paint(0xffffff);
            labels.Children.Add(label);
        }
        tile.Children.Add(labels);
        if(index==2) tile.Children.Add(Orbit(2));
        return tile;
    }

    static Viewbox Orbit(int seed)
    {
        var canvas=new Canvas{Width=230,Height=230,RenderTransformOrigin=new Windows.Foundation.Point(.5,.5),RenderTransform=new RotateTransform{Angle=seed*53}};
        for(int j=0;j<8;j++){
            var ring=new Ellipse{Width=260-j*24,Height=260-j*24,Stroke=Paint(0xffffff,65),StrokeThickness=1.6};
            Canvas.SetLeft(ring,-75+j*17+seed*6);
            Canvas.SetTop(ring,-50+j*11);
            canvas.Children.Add(ring);
        }
        return new Viewbox{Child=canvas,IsHitTestVisible=false,Stretch=Stretch.Uniform};
    }

    Item[] recommendations=[];
    static readonly uint[] palette={0x1F7897,0xC95F42,0x7364B5,0x008D75,0xCD7F3C,0x58678A};
    void ShowShelf(Item[] items)
    {
        shelf.Children.Clear();
        InvalidateArt();
        recommendations=items;
        int index=0;
        foreach(var item in items.Take(10)) {
            int i=index++;
            var square=new Grid{Height=148,Width=148,CornerRadius=new CornerRadius(12),
                Background=Wash(palette[i%6],palette[(i+2)%6],0x151322)};
            square.Children.Add(Orbit(i%6));
            var note=Symbol(i%2==0?"\uE8D6":"\uE8FD",40);
            note.Foreground=Paint(0xffffff,188);
            square.Children.Add(note);
            if(item.Cover!=null) square.Children.Add(CoverImage(item,320));
            var panel=new StackPanel{Spacing=7,Width=148};
            panel.Children.Add(square);
            var title=Label(item.Name,13,true);
            title.TextWrapping=TextWrapping.WrapWholeWords;
            title.MaxLines=2;
            panel.Children.Add(title);
            shelf.Children.Add(Bare(panel,item.Name,()=>OpenDetail(item)));
        }
    }
}
