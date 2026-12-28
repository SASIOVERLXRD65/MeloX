using System;
using System.Threading;
using System.Threading.Tasks;
using System.Numerics;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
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
    readonly StackPanel compact=new(){Spacing=5,Padding=new Thickness(14),VerticalAlignment=VerticalAlignment.Center,
        Visibility=Visibility.Collapsed};
    readonly Grid backdrop=new(){Visibility=Visibility.Collapsed};
    readonly Border cover=new(){CornerRadius=new CornerRadius(22),Width=320,Height=320};
    Border browser=null!;
    bool mini;
    bool immersiveQueue;

    void SetupViews(StackPanel side,Border panel)
    {
        browser=panel;
        Grid.SetRowSpan(backdrop,3);
        root.Children.Insert(0,backdrop);
        var gradient=new LinearGradientBrush{StartPoint=new Windows.Foundation.Point(0,0),EndPoint=new Windows.Foundation.Point(1,1)};
        gradient.GradientStops.Add(new GradientStop{Offset=0,Color=Windows.UI.Color.FromArgb(145,75,105,155)});
        gradient.GradientStops.Add(new GradientStop{Offset=1,Color=Windows.UI.Color.FromArgb(45,130,80,112)});
        backdrop.Background=gradient;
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
        var controls=new StackPanel{Orientation=Orientation.Horizontal,Spacing=4};
        controls.Children.Add(ActionButton("上首",(_,_)=>Next(-1)));
        controls.Children.Add(ActionButton("播放 / 暂停",(_,_)=>TogglePlayback()));
        controls.Children.Add(ActionButton("下首",(_,_)=>Next(1)));
        controls.Children.Add(ActionButton("展开",(_,_)=>Mini(false)));
        compact.Children.Add(miniTitle);
        compact.Children.Add(miniLine);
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
        if(stopped || active==null || !lyrics.HasText || reduced || !media.IsValueCreated) return;
        if(!mini && lyrics.View.Visibility==Visibility.Collapsed) return;
        if(player.PlaybackSession.PlaybackState==Windows.Media.Playback.MediaPlaybackState.Playing)
            lyrics.Update(player.PlaybackSession.Position.TotalSeconds);
        if(mini && miniLine.Text!=lyrics.Focus) miniLine.Text=lyrics.Focus;
    }

    void LayoutPlayer()
    {
        if(stopped || browser==null) return;
        bool showLyrics=lyrics.HasText && (!full || !immersiveQueue);
        compact.Visibility=mini?Visibility.Visible:Visibility.Collapsed;
        body.Visibility=transport.View.Visibility=mini?Visibility.Collapsed:Visibility.Visible;
        now.Visibility=backdrop.Visibility=full?Visibility.Visible:Visibility.Collapsed;
        sidebar.Visibility=full?Visibility.Collapsed:Visibility.Visible;
        body.ColumnDefinitions[0].Width=new GridLength(full?0:208);
        body.ColumnDefinitions[2].Width=full?new GridLength(1,GridUnitType.Star):GridLength.Auto;
        Grid.SetColumn(browser,full?2:1);
        browser.Visibility=full && showLyrics?Visibility.Collapsed:Visibility.Visible;
        lyrics.View.MaxWidth=full?680:360;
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
                    if(!ct.IsCancellationRequested) artwork.Source=bitmap;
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
