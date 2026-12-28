using System;
using System.Threading;
using System.Threading.Tasks;
using System.Numerics;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.FileProperties;
using MeloX.Lyrics;

namespace MeloX;

sealed partial class Desktop
{
    readonly Grid body=new(){Padding=new Thickness(10,0,10,0),ColumnSpacing=14};
    readonly Border sidebar=new(){CornerRadius=new CornerRadius(18)};
    readonly StackPanel now=new(){Spacing=16,MaxWidth=420,VerticalAlignment=VerticalAlignment.Center,
        HorizontalAlignment=HorizontalAlignment.Center,Visibility=Visibility.Collapsed};
    readonly Image artwork=new(){Stretch=Stretch.UniformToFill};
    readonly TextBlock title=new(){Text="MeloX",FontSize=28,TextWrapping=TextWrapping.WrapWholeWords,MaxLines=2};
    readonly TextBlock artist=new(){Opacity=.72,FontSize=17};
    readonly TextBlock miniTitle=new(){FontSize=16,TextTrimming=TextTrimming.CharacterEllipsis};
    readonly TextBlock miniLine=new(){Opacity=.75,TextTrimming=TextTrimming.CharacterEllipsis};
    readonly StackPanel compact=new(){Spacing=2,Padding=new Thickness(5,2,5,2),VerticalAlignment=VerticalAlignment.Center,
        Visibility=Visibility.Collapsed};
    readonly Grid backdrop=new(){Visibility=Visibility.Collapsed};
    readonly Border cover=new(){CornerRadius=new CornerRadius(22),Width=320,Height=320};
    Border browser=null!;
    bool mini;
    bool immersiveQueue;
    readonly LinearGradientBrush gradient=new(){StartPoint=new Windows.Foundation.Point(0,0),EndPoint=new Windows.Foundation.Point(1,1)};
    bool showingPause;
    readonly StackPanel controls=new(){Orientation=Orientation.Horizontal,Spacing=4,HorizontalAlignment=HorizontalAlignment.Center};

    void TintPlayer(bool dark,bool highContrast)
    {
        gradient.GradientStops.Clear();
        if(!highContrast) {
            gradient.GradientStops.Add(new GradientStop{Offset=0,Color=dark?
                Windows.UI.Color.FromArgb(255,35,66,109):Windows.UI.Color.FromArgb(255,203,223,246)});
            gradient.GradientStops.Add(new GradientStop{Offset=.58,Color=dark?
                Windows.UI.Color.FromArgb(255,20,32,62):Windows.UI.Color.FromArgb(255,227,229,246)});
            gradient.GradientStops.Add(new GradientStop{Offset=1,Color=dark?
                Windows.UI.Color.FromArgb(255,57,38,65):Windows.UI.Color.FromArgb(255,244,216,226)});
        }
        backdrop.Background=highContrast?null:gradient;
        compact.Background=highContrast?null:gradient;
        lyrics.Contrast=highContrast;
    }

    static Button MediaButton(string glyph,string label,Action handler)
    {
        var icon=new FontIcon{Glyph=glyph,FontSize=15};
        var b=ActionButton(icon,(_,_)=>handler());
        AutomationProperties.SetName(b,label);
        ToolTipService.SetToolTip(b,label);
        b.Padding=new Thickness(0);
        b.Width=42;
        b.Height=30;
        b.MinHeight=0;
        b.MinWidth=0;
        return b;
    }

    void SetupViews(StackPanel side,Border panel)
    {
        browser=panel;
        Grid.SetRowSpan(backdrop,3);
        root.Children.Insert(0,backdrop);
        var imageBox=new Grid();
        imageBox.Children.Add(new FontIcon{Glyph="\uE8D6",FontSize=86,Opacity=.55});
        imageBox.Children.Add(artwork);
        cover.Background=new SolidColorBrush(Windows.UI.Color.FromArgb(64,130,148,184));
        cover.Child=imageBox;
        now.Children.Add(cover);
        now.Children.Add(title);
        now.Children.Add(artist);
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,Spacing=8};
        buttons.Children.Add(ActionButton("退出全屏",(_,_)=>Full(false)));
        buttons.Children.Add(ActionButton("歌词 / 队列",(_,_)=>{immersiveQueue=!immersiveQueue;LayoutPlayer();}));
        now.Children.Add(buttons);
        Grid.SetColumn(now,1);
        body.Children.Add(now);
        side.Children.Insert(1,ActionButton("沉浸播放   F11",(_,_)=>Full(true)));
        side.Children.Insert(2,ActionButton("迷你播放器",(_,_)=>Mini(true)));
        var offset=new Slider{Minimum=-3,Maximum=3,StepFrequency=.05,Header="歌词提前量 · 秒"};
        offset.ValueChanged+=(_,e)=>lyrics.Offset=e.NewValue;
        side.Children.Add(offset);
        var anchor=new Slider{Minimum=5,Maximum=80,Value=25,StepFrequency=1,Header="歌词焦点位置 · %"};
        anchor.ValueChanged+=(_,e)=>lyrics.Anchor=e.NewValue/100;
        side.Children.Add(anchor);
        side.Children.Add(ActionButton("回到当前歌词",(_,_)=>lyrics.ResumeFocus()));
        controls.Children.Add(MediaButton("\uE892","上一首",()=>Next(-1)));
        controls.Children.Add(MediaButton("\uE768","播放或暂停",TogglePlayback));
        controls.Children.Add(MediaButton("\uE893","下一首",()=>Next(1)));
        controls.Children.Add(MediaButton("\uE8A7","展开",()=>Mini(false)));
        miniTitle.HorizontalAlignment=HorizontalAlignment.Center;
        miniLine.HorizontalAlignment=HorizontalAlignment.Center;
        compact.Children.Add(miniTitle);
        compact.Children.Add(miniLine);
        root.SizeChanged+=(_,_)=>{
            miniLine.Visibility=root.ActualHeight>=104?Visibility.Visible:Visibility.Collapsed;
            foreach(Button b in controls.Children) b.Width=Math.Clamp((root.ActualWidth-28)/4,26,50);
        };
        compact.Children.Add(controls);
        Grid.SetRowSpan(compact,3);
        root.Children.Add(compact);
        lyrics.Changed+=LayoutPlayer;
        body.SizeChanged+=(_,_)=>{
            double size=Math.Clamp(Math.Min(body.ActualHeight-235,body.ActualWidth*.36),100,420);
            cover.Width=cover.Height=size;
        };
        CompositionTarget.Rendering+=RenderLyrics;
        Closed+=(_,_)=>CompositionTarget.Rendering-=RenderLyrics;
    }

    void RenderLyrics(object? sender,object e)
    {
        if(stopped) return;
        if(!mini) lyrics.FollowFrame();
        if(!media.IsValueCreated) return;
        if(mini) {
            bool playing=active!=null && player.PlaybackSession.PlaybackState==Windows.Media.Playback.MediaPlaybackState.Playing;
            if(showingPause!=playing) {
                showingPause=playing;
                ((FontIcon)((Button)controls.Children[1]).Content).Glyph=playing?"\uE769":"\uE768";
            }
        }
        if(active==null || !lyrics.HasText || reduced) return;
        if(!mini && lyrics.View.Visibility==Visibility.Collapsed) return;
        if(player.PlaybackSession.PlaybackState==Windows.Media.Playback.MediaPlaybackState.Playing)
            lyrics.Update(player.PlaybackSession.Position.TotalSeconds);
        if(mini && miniLine.Text!=lyrics.Focus) miniLine.Text=lyrics.Focus;
    }

    void LayoutPlayer()
    {
        if(stopped || browser==null) return;
        bool showLyrics=lyrics.HasText && (!full || !immersiveQueue);
        root.RowDefinitions[2].Height=new GridLength(0);
        if(full) transport.Inset(26);
        body.Padding=new Thickness(10,0,10,full?76:0);
        compact.Visibility=mini?Visibility.Visible:Visibility.Collapsed;
        body.Visibility=transport.View.Visibility=mini?Visibility.Collapsed:Visibility.Visible;
        now.Visibility=backdrop.Visibility=full?Visibility.Visible:Visibility.Collapsed;
        sidebar.Visibility=full?Visibility.Collapsed:Visibility.Visible;
        body.ColumnDefinitions[0].Width=new GridLength(full?0:208);
        body.ColumnDefinitions[2].Width=full?new GridLength(1,GridUnitType.Star):GridLength.Auto;
        Grid.SetColumn(browser,full?2:1);
        browser.Visibility=(full && showLyrics) || (!full && home.Visibility==Visibility.Visible)?Visibility.Collapsed:Visibility.Visible;
        if(!full && !mini) FitHome(); else RefreshGlass();
        lyrics.View.MaxWidth=full?680:360;
        if(showLyrics) lyrics.ResumeFocus();
        lyrics.View.VerticalAlignment=VerticalAlignment.Center;
        lyrics.View.MaxHeight=lyrics.View.Items.Count<=4 ? Math.Max(140,lyrics.View.Items.Count*84+68) : double.PositiveInfinity;
        lyrics.View.Visibility=showLyrics?Visibility.Visible:Visibility.Collapsed;
        if(full) {
            catalog.Visibility=Visibility.Collapsed;
            queue.Visibility=Visibility.Visible;
        }
    }

    void Mini(bool value)
    {
        if(mini==value) return;
        if(full) Full(false);
        try {
            if(value) {
                var presenter=CompactOverlayPresenter.Create();
                presenter.InitialSize=CompactOverlaySize.Medium;
                AppWindow.SetPresenter(presenter);
            } else AppWindow.SetPresenter(normal);
        } catch(Exception) {status.Text="此系统不支持迷你窗口";return;}
        mini=value;
        root.RowDefinitions[0].Height=new GridLength(mini?0:44);
        bar.Visibility=mini?Visibility.Collapsed:Visibility.Visible;
        input.ClearRegionRects(Microsoft.UI.Input.NonClientRegionKind.Caption);
        LayoutPlayer();
        if(!mini) Drag();
    }

    async Task ArtworkAndLyrics(Entry entry,CancellationToken ct)
    {
        try {
            if(entry.File is {} file) {
                using var thumb=await file.GetThumbnailAsync(ThumbnailMode.MusicView,640,ThumbnailOptions.UseCurrentScale);
                if(thumb!=null && thumb.Type==ThumbnailType.Image && !ct.IsCancellationRequested) {
                    var bitmap=new BitmapImage();
                    await bitmap.SetSourceAsync(thumb);
                    if(!ct.IsCancellationRequested) { artwork.Source=bitmap;transport.SetCover(bitmap); }
                }
            } else if(entry.Song is {} song) {
                var texts=await api.Lyrics(song.Id,ct);
                ct.ThrowIfCancellationRequested();
                var parsed=await Task.Run(()=>(new Timeline(texts[0],texts[1]),
                    new Timeline(texts[2],texts[3]),new Timeline(texts[4],texts[5])),ct);
                if(!ct.IsCancellationRequested) lyrics.Display(parsed.Item1,parsed.Item2,parsed.Item3);
            }
        } catch(Exception) { /* Artwork and lyrics must not interrupt an authorized stream. */ }
    }

    void PresentTrack(Entry entry)
    {
        title.Text=entry.Song?.Name??entry.DisplayName;
        artist.Text=entry.Song?.Artist??"本地音乐";
        miniTitle.Text=entry.DisplayName;
        miniLine.Text=artist.Text;
        artwork.Source=null;
        _=ArtworkAndLyrics(entry,selection.Token);
    }
}
