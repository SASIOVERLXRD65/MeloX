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
    readonly TransportMark miniBack=new(-1,22),miniPlay=new(0,25),miniNext=new(1,22);
    bool showingPause;
    readonly StackPanel controls=new(){Orientation=Orientation.Horizontal,Spacing=4,HorizontalAlignment=HorizontalAlignment.Center};

    void TintPlayer(bool dark,bool highContrast)
    {
        miniBack.Tone(dark);miniPlay.Tone(dark);miniNext.Tone(dark);
        gradient.GradientStops.Clear();
        if(!highContrast) {
            gradient.GradientStops.Add(new GradientStop{Offset=0,Color=dark?
                Windows.UI.Color.FromArgb(255,35,66,109):Windows.UI.Color.FromArgb(255,203,223,246)});
            gradient.GradientStops.Add(new GradientStop{Offset=.58,Color=dark?
                Windows.UI.Color.FromArgb(255,20,32,62):Windows.UI.Color.FromArgb(255,227,229,246)});
            gradient.GradientStops.Add(new GradientStop{Offset=1,Color=dark?
                Windows.UI.Color.FromArgb(255,57,38,65):Windows.UI.Color.FromArgb(255,244,216,226)});
        }
        backdrop.Background=highContrast?null:sky==null?gradient:skyBrush;
        if(full) RefreshCapsules();
        compact.Background=highContrast?null:gradient;
        lyrics.Contrast=highContrast;
    }

    Button MediaButton(FrameworkElement icon,string label,Action handler)
    {

        var b=ActionButton(icon,(_,_)=>handler());
        AutomationProperties.SetName(b,label);
        ToolTipService.SetToolTip(b,label);
        b.Padding=new Thickness(0);
        Feedback(b,1.05f,.86f);
        b.Background=Paint(0,0);
        b.Width=42;
        b.Height=30;
        b.MinHeight=0;
        b.MinWidth=0;
        return b;
    }

    readonly TextBlock qualityDetails=Label("",13);
    readonly Button qualityPill=ActionButton("",(_,_)=>{});
    void SetQuality(string badge,string detail)
    {
        qualityDetails.Text=detail==""?"暂无音质信息":detail;
        qualityPill.Content=badge;
        qualityPill.Visibility=badge==""?Visibility.Collapsed:Visibility.Visible;
    }

    void SetupViews(StackPanel side,Border panel)
    {
        browser=panel;
        miniPlay.Quiet=stagePlay.Quiet=transport.Glyph.Quiet=QuietMotion;
        Grid.SetRowSpan(backdrop,3);
        root.Children.Insert(0,backdrop);
        var imageBox=new Grid();
        imageBox.Children.Add(new FontIcon{Glyph="\uE8D6",FontSize=86,Opacity=.55});
        imageBox.Children.Add(artwork);
        cover.Background=new SolidColorBrush(Windows.UI.Color.FromArgb(64,130,148,184));
        cover.Child=imageBox;
        now.Children.Add(cover);
        now.Children.Add(title);
        var byline=new Grid{ColumnSpacing=10};
        byline.ColumnDefinitions.Add(new ColumnDefinition());
        byline.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        byline.Children.Add(artist);
        qualityPill.FontSize=11;
        qualityPill.MinHeight=0;
        qualityPill.Padding=new Thickness(9,2,9,2);
        qualityPill.CornerRadius=new CornerRadius(14);
        qualityPill.Background=Paint(0xffffff,42);
        qualityPill.Foreground=Paint(0xffffff);
        qualityDetails.TextWrapping=TextWrapping.Wrap;
        qualityDetails.MaxWidth=270;
        qualityPill.Flyout=new Flyout{Content=qualityDetails};
        AutomationProperties.SetName(qualityPill,"当前音质详情");
        Grid.SetColumn(qualityPill,1);
        byline.Children.Add(qualityPill);
        now.Children.Add(byline);
        SetQuality("","");
        var specs=ActionButton("当前音质详情",(_,_)=>{});
        var data=Label("",13);
        data.TextWrapping=TextWrapping.Wrap;
        data.MaxWidth=260;
        data.SetBinding(TextBlock.TextProperty,new Microsoft.UI.Xaml.Data.Binding{Source=qualityDetails,Path=new PropertyPath("Text")});
        specs.Flyout=new Flyout{Content=data};
        side.Children.Add(specs);
        SetupStage();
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
        controls.Children.Add(MediaButton(miniBack.View,"上一首",()=>Next(-1)));
        controls.Children.Add(MediaButton(miniPlay.View,"播放或暂停",TogglePlayback));
        controls.Children.Add(MediaButton(miniNext.View,"下一首",()=>Next(1)));
        controls.Children.Add(MediaButton(Symbol("\uE8A7",15),"展开",()=>Mini(false)));
        miniTitle.HorizontalAlignment=HorizontalAlignment.Center;
        miniLine.HorizontalAlignment=HorizontalAlignment.Center;
        var miniArt=new Image{Stretch=Stretch.UniformToFill};
        miniArt.SetBinding(Image.SourceProperty,new Microsoft.UI.Xaml.Data.Binding{
            Source=artwork,Path=new PropertyPath("Source"),Mode=Microsoft.UI.Xaml.Data.BindingMode.OneWay});
        var miniFrame=new Border{Child=miniArt,Width=54,Height=54,CornerRadius=new CornerRadius(11),
            Margin=new Thickness(0,0,0,6),HorizontalAlignment=HorizontalAlignment.Center};
        compact.Children.Add(miniFrame);
        compact.Children.Add(miniTitle);
        compact.Children.Add(miniLine);
        root.SizeChanged+=(_,_)=>{
            miniFrame.Visibility=root.ActualHeight>=172?Visibility.Visible:Visibility.Collapsed;
            miniLine.Visibility=root.ActualHeight>=104?Visibility.Visible:Visibility.Collapsed;
            foreach(Button b in controls.Children) b.Width=Math.Clamp((root.ActualWidth-28)/4,26,50);
        };
        compact.Children.Add(controls);
        Grid.SetRowSpan(compact,3);
        root.Children.Add(compact);
        lyrics.Changed+=LayoutPlayer;
        body.SizeChanged+=(_,_)=>SizeStage();
        CompositionTarget.Rendering+=RenderLyrics;
        Closed+=(_,_)=>CompositionTarget.Rendering-=RenderLyrics;
    }

    void RenderLyrics(object? sender,object e)
    {
        if(stopped) return;
        if(djOpen){SpinDj();return;}
        if(!mini && !(full && (immersiveQueue || centered))) lyrics.FollowFrame();
        if(!media.IsValueCreated) return;
        if(mini) {
            bool playing=active!=null && player.PlaybackSession.PlaybackState==Windows.Media.Playback.MediaPlaybackState.Playing;
            if(showingPause!=playing) {
                showingPause=playing;
                miniPlay.Pause=playing;
            }
        }
        if(active==null || !lyrics.HasText) return;
        if(full && (immersiveQueue || centered)) return;
        if(!mini && lyrics.View.Visibility==Visibility.Collapsed) return;
        if((!reduced || mini || full) && player.PlaybackSession.PlaybackState==Windows.Media.Playback.MediaPlaybackState.Playing)
            lyrics.Update(TrackSeconds(player.PlaybackSession.Position.TotalSeconds));
        if(mini && miniLine.Text!=lyrics.Focus) miniLine.Text=lyrics.Focus;
    }

    void LayoutPlayer()
    {
        if(stopped || djOpen || browser==null) return;
        root.RowDefinitions[2].Height=new GridLength(0);
        body.Padding=full?new Thickness(0):new Thickness(10,0,10,0);
        body.ColumnSpacing=full?0:14;
        compact.Visibility=mini?Visibility.Visible:Visibility.Collapsed;
        body.Visibility=mini?Visibility.Collapsed:Visibility.Visible;
        transport.View.Visibility=mini||full?Visibility.Collapsed:Visibility.Visible;
        chrome.Visibility=now.Visibility=backdrop.Visibility=full?Visibility.Visible:Visibility.Collapsed;
        sidebar.Visibility=full?Visibility.Collapsed:Visibility.Visible;
        body.ColumnDefinitions[0].Width=new GridLength(full?0:208);
        body.ColumnDefinitions[2].Width=full?new GridLength(1,GridUnitType.Star):GridLength.Auto;
        browser.Visibility=full || home.Visibility==Visibility.Visible?Visibility.Collapsed:Visibility.Visible;
        if(!full && !mini) FitHome(); else RefreshGlass();
        lyrics.View.MaxWidth=full?double.PositiveInfinity:360;
        lyrics.View.MaxHeight=full?double.PositiveInfinity:lyrics.View.Items.Count<=4 ? Math.Max(140,lyrics.View.Items.Count*84+68) : double.PositiveInfinity;
        lyrics.View.Visibility=lyrics.HasText?Visibility.Visible:Visibility.Collapsed;
        lyrics.View.VerticalAlignment=full?VerticalAlignment.Stretch:VerticalAlignment.Center;
        lyrics.View.RequestedTheme=full?ElementTheme.Dark:ElementTheme.Default;
        if(full) {
            if(artwork.Source==null) DefaultScene();
            SizeStage();
            SwitchPanel(immersiveQueue,false,centered);
            SyncStage();
        } else {
            nextPanel.Visibility=emptySong.Visibility=Visibility.Collapsed;
            lyrics.View.Margin=new Thickness(0);
            lyrics.StageFont(0);
            lyrics.View.IsHitTestVisible=lyrics.View.IsTabStop=true;
            AutomationProperties.SetAccessibilityView(lyrics.View,Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Content);
            var visual=Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(lyrics.View);
            visual.StopAnimation("Scale");
            visual.StopAnimation("Opacity");
            visual.Scale=Vector3.One;
            visual.Opacity=1;
            if(lyrics.HasText) lyrics.ResumeFocus();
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
        PresentMotion();
        if(!mini) Drag();
    }

    static readonly System.Net.Http.HttpClient covers=new(new System.Net.Http.HttpClientHandler {
        AllowAutoRedirect=false,UseCookies=false
    }) {Timeout=TimeSpan.FromSeconds(10),MaxResponseContentBufferSize=5*1024*1024};

    async Task LoadCover(MeloX.Services.Item song,CancellationToken ct)
    {
        try {
            if(song.Cover==null) return;
            var address=MeloX.Services.Netease.CheckedCover(song.Cover);
            var bytes=await covers.GetByteArrayAsync(address,ct);
            ct.ThrowIfCancellationRequested();
            using var stream=new Windows.Storage.Streams.InMemoryRandomAccessStream();
            using var writer=new Windows.Storage.Streams.DataWriter(stream);
            writer.WriteBytes(bytes);
            await writer.StoreAsync();
            writer.DetachStream();
            stream.Seek(0);
            var bitmap=new BitmapImage{DecodePixelWidth=800};
            await bitmap.SetSourceAsync(stream);
            ct.ThrowIfCancellationRequested();
            artwork.Source=bitmap;
            transport.SetCover(bitmap);
            await ReadPalette(stream,ct);
        } catch(Exception) { /* Keep the local illustration on CDN failure. */ }
    }

    async Task ArtworkAndLyrics(Entry entry,CancellationToken ct)
    {
        try {
            if(entry.File is {} file) {
                using var embedded=await Embedded(file);
                if(ct.IsCancellationRequested) return;
                if(embedded!=null) {
                    var art=new BitmapImage{DecodePixelWidth=800};
                    await art.SetSourceAsync(embedded);
                    if(!ct.IsCancellationRequested) { artwork.Source=art;transport.SetCover(art);await ReadPalette(embedded,ct); }
                    return;
                }
                using var thumb=await file.GetThumbnailAsync(ThumbnailMode.MusicView,640,ThumbnailOptions.UseCurrentScale);
                if(thumb!=null && thumb.Type==ThumbnailType.Image && !ct.IsCancellationRequested) {
                    var bitmap=new BitmapImage();
                    await bitmap.SetSourceAsync(thumb);
                    if(!ct.IsCancellationRequested) { artwork.Source=bitmap;transport.SetCover(bitmap);await ReadPalette(thumb,ct); }
                }
            } else if(entry.Song is {} song) {
                _=LoadCover(song,ct);
                var texts=await api.Lyrics(song.Id,ct);
                ct.ThrowIfCancellationRequested();
                var parsed=await Task.Run(()=>{
                    var main=new Timeline(texts[0],texts[1]);
                    var original=new Timeline("",texts[1]);
                    return (main,translation:Annotation.Align(main,original,texts[2],texts[3]),
                        roman:Annotation.Align(main,original,texts[4],texts[5]));
                },ct);
                if(!ct.IsCancellationRequested) lyrics.Display(parsed.main,translations:parsed.translation,romanization:parsed.roman);
            }
        } catch(Exception) { /* Artwork and lyrics must not interrupt an authorized stream. */ }
    }

    void PresentTrack(Entry entry)
    {
        title.Text=entry.Song?.Name??entry.DisplayName;
        artist.Text=entry.Song?.Artist??entry.Metadata?.Artist??"本地音乐";
        miniTitle.Text=title.Text;
        miniLine.Text=artist.Text;
        artwork.Source=null;
        DefaultScene();
        _=ArtworkAndLyrics(entry,selection.Token);
    }
}
