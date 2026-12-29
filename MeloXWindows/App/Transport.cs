using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.Media.Playback;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI;
using Windows.UI;

namespace MeloX;

// Position is always sampled from the active media session. Dispatcher ticks
// never accumulate elapsed time and never access the audio callback.
sealed class Transport
{
    readonly Slider seek = new() { Minimum = 0, Maximum = 1, IsEnabled = false };
    readonly Slider volume = new() { Minimum = 0, Maximum = 1, Value = 1,
        StepFrequency = .01, Width = 108, Margin = new Thickness(12,0,0,0) };
    readonly TextBlock elapsed = new() { Text = "0:00 / 0:00", VerticalAlignment = VerticalAlignment.Center };
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(50) };
    readonly Lazy<MediaPlayer> media;
    readonly LyricPane lyrics;
    bool updating;
    public Grid View { get; } = new() { ColumnSpacing=9, MaxWidth=700, Height=54,
        VerticalAlignment=VerticalAlignment.Bottom,CornerRadius=new CornerRadius(27),
        Padding=new Thickness(9,0,9,0),BorderThickness=new Thickness(1) };
    readonly Image thumbnail=new(){Stretch=Stretch.UniformToFill};
    readonly Border played=new(){HorizontalAlignment=HorizontalAlignment.Left,CornerRadius=new CornerRadius(3)};
    readonly Grid rail=new(){Height=2,CornerRadius=new CornerRadius(2),VerticalAlignment=VerticalAlignment.Center};
    readonly StackPanel trailing=new(){Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
    readonly TransportMark play=new(0,23),back=new(-1,21),forward=new(1,21);
    public Grid Track=>rail;
    public void BindScrub(Action<bool,bool> update)
    {
        bool over=false,down=false;
        seek.PointerEntered+=(_,_)=>{over=true;update(true,down);};
        seek.PointerExited+=(_,_)=>{over=false;update(down,down);};
        seek.AddHandler(UIElement.PointerPressedEvent,new Microsoft.UI.Xaml.Input.PointerEventHandler(
            (_,_)=>{down=true;update(true,true);}),true);
        seek.AddHandler(UIElement.PointerReleasedEvent,new Microsoft.UI.Xaml.Input.PointerEventHandler(
            (_,_)=>{down=false;update(over,false);}),true);
        seek.PointerCaptureLost+=(_,_)=>{down=false;update(over,false);};
    }
    internal Image Artwork=>thumbnail;
    ImageSource? placeholder;
    public void SetCover(ImageSource? source)=>thumbnail.Source=source??placeholder;
    public void Inset(double left)=>View.Margin=new Thickness(left,0,26,10);
    readonly Border frost=new(){Margin=new Thickness(-9,0,-9,0),IsHitTestVisible=false};
    bool translucent;
    public void SetBackdrop(ImageBrush? image)
    {
        View.Background=image;
        frost.Opacity=translucent && image!=null?.69:1;
    }
    public void Surface(bool dark,bool glass,bool contrast)
    {
        play.Tone(dark);back.Tone(dark);forward.Tone(dark);
        var bg=dark?Color.FromArgb(255,23,22,26):Color.FromArgb(255,248,247,250);
        if(!glass || contrast) View.Background=null;
        translucent=glass && !contrast;
        frost.Opacity=translucent && View.Background!=null?.69:1;
        frost.Background=glass && !contrast ? new AcrylicBrush{TintColor=bg,TintOpacity=dark?.38:.49,
            TintLuminosityOpacity=.27,FallbackColor=Color.FromArgb(160,bg.R,bg.G,bg.B)}
            :new SolidColorBrush(bg);
        var rim=new LinearGradientBrush{EndPoint=new Windows.Foundation.Point(.08,1)};
        rim.GradientStops.Add(new GradientStop{Offset=0,Color=Color.FromArgb(dark?(byte)108:(byte)230,255,255,255)});
        rim.GradientStops.Add(new GradientStop{Offset=.46,Color=Color.FromArgb(34,168,168,185)});
        rim.GradientStops.Add(new GradientStop{Offset=1,Color=Color.FromArgb(74,115,115,125)});
        View.BorderBrush=rim;
        rail.Background=new SolidColorBrush(Color.FromArgb(70,146,146,153));
        played.Background=new SolidColorBrush(dark?Colors.White:Colors.Black);
    }

    static Button ControlIcon(FrameworkElement icon,string name,Action click)
    {
        var b=new Button{Style=App.ChromeButton,Content=icon,Padding=new Thickness(0),BorderThickness=new Thickness(0),
            Background=new SolidColorBrush(Colors.Transparent),Width=36,Height=36,CornerRadius=new CornerRadius(18)};
        AutomationProperties.SetName(b,name);
        ToolTipService.SetToolTip(b,name);
        b.Click+=(_,_)=>click();
        return b;
    }

    public Transport(Lazy<MediaPlayer> media, StackPanel buttons, TextBlock title, LyricPane lyrics,
        Action previous,Action toggle,Action next,Action showLyrics,Action showQueue,Action expand)
    {
        this.media=media;
        this.lyrics=lyrics;
        lyrics.Seek+=seconds=>{
            if(!double.IsFinite(seconds) || seconds<0) return;
            double target=LyricTarget(seconds);
            if(CanSeek && media.IsValueCreated) RequestPosition(Math.Min(target,Duration));
        };
        AutomationProperties.SetName(seek,"播放进度");
        AutomationProperties.SetName(volume,"应用音量");
        foreach(var width in new[]{GridLength.Auto,GridLength.Auto,new GridLength(1,GridUnitType.Star),GridLength.Auto,GridLength.Auto})
            View.ColumnDefinitions.Add(new ColumnDefinition{Width=width});
        Grid.SetColumnSpan(frost,5);
        View.Children.Add(frost);
        buttons.Spacing=1;
        trailing.Spacing=1;
        buttons.Children.Add(ControlIcon(back.View,"上一首",previous));
        buttons.Children.Add(ControlIcon(play.View,"播放或暂停",toggle));
        buttons.Children.Add(ControlIcon(forward.View,"下一首",next));
        View.Children.Add(buttons);
        var art=new Grid{Width=36,Height=36,CornerRadius=new CornerRadius(7),
            Background=new SolidColorBrush(Color.FromArgb(180,77,85,122))};
        placeholder=Desktop.PlaceholderCover();
        SetCover(null);
        art.Children.Add(thumbnail);
        var cover=ControlIcon(art,"沉浸播放",expand);
        cover.CornerRadius=new CornerRadius(7);
        cover.Width=cover.Height=36;
        Grid.SetColumn(cover,1);
        View.Children.Add(cover);
        var center=new Grid{VerticalAlignment=VerticalAlignment.Center,Height=39};
        title.FontSize=13;
        title.FontWeight=Microsoft.UI.Text.FontWeights.SemiBold;
        title.TextTrimming=TextTrimming.CharacterEllipsis;
        title.VerticalAlignment=VerticalAlignment.Top;
        center.Children.Add(title);
        rail.Children.Add(played);
        rail.Margin=new Thickness(0,21,0,0);
        center.Children.Add(rail);
        seek.Margin=new Thickness(-8,10,-8,-5);
        seek.Height=27;
        seek.MinHeight=0;
        seek.Opacity=0;
        seek.IsThumbToolTipEnabled=false;
        center.Children.Add(seek);
        Grid.SetColumn(center,2);
        View.Children.Add(center);
        elapsed.FontSize=11;
        elapsed.Opacity=.84;
        Grid.SetColumn(elapsed,3);
        View.Children.Add(elapsed);
        trailing.Children.Add(ControlIcon(new FontIcon{Glyph="\uE90A",FontSize=16},"歌词",showLyrics));
        trailing.Children.Add(ControlIcon(new FontIcon{Glyph="\uE8FD",FontSize=16},"播放队列",showQueue));
        var sound=ControlIcon(new FontIcon{Glyph="\uE767",FontSize=16},"音量",()=>{});
        sound.Flyout=new Flyout{Content=volume};
        trailing.Children.Add(sound);
        Grid.SetColumn(trailing,4);
        View.Children.Add(trailing);
        View.SizeChanged+=(_,_)=>{
            double cluster=View.ActualWidth>=640?148:110;
            buttons.Width=cluster;
            buttons.Spacing=(cluster-108)/2;
            elapsed.Visibility=View.ActualWidth<555?Visibility.Collapsed:Visibility.Visible;
            cover.Visibility=View.ActualWidth<395?Visibility.Collapsed:Visibility.Visible;
        };
        volume.ValueChanged += (_,e) => { if (media.IsValueCreated) media.Value.Volume = e.NewValue; };
        seek.ValueChanged += (_,e) => {
            if (updating || !seek.IsEnabled || !media.IsValueCreated) return;
            RequestPosition(e.NewValue);
        };
        timer.Tick += (_,_) => Refresh();
        View.Loaded += (_,_) => timer.Start();
        View.Unloaded += (_,_) => timer.Stop();
    }

    // Keep lyric targets at media-clock precision. The visual slider has
    // its own step size and may round an exact boundary into track A.
    void RequestPosition(double seconds)
    {
        var session=media.Value.PlaybackSession;
        if(!session.CanSeek || seconds>session.NaturalDuration.TotalSeconds) return;
        SeekRequested?.Invoke();
        lyrics.ResumeFocus();
        session.Position=TimeSpan.FromTicks((long)Math.Round(seconds*TimeSpan.TicksPerSecond));
    }

    public void Reset()
    {
        media.Value.Volume = volume.Value;
        ClearProgress();
    }

    public void ClearProgress()
    {
        play.Pause=false;
        played.Width=0;
        seek.IsEnabled = false;
        seek.Maximum=.01;
        seek.Value = 0;
        elapsed.Text = "0:00 / 0:00";
        Changed?.Invoke();
    }

    public Func<double,double> LyricTarget {get;set;}=value=>value;
    public Func<double,double> TrackTime {get;set;}=value=>value;
    public event Action? Changed;
    public event Action? SeekRequested;
    public double Seconds=>seek.Value;
    public double Duration=>seek.Maximum;
    public bool CanSeek=>seek.IsEnabled;
    internal TransportMark Glyph=>play;
    public bool Playing=>play.Pause;
    public void PreviewMark(bool playing)=>play.Pause=playing;
    public string PositionLabel=>Clock(TimeSpan.FromSeconds(Seconds));
    public string RemainingLabel=>Clock(TimeSpan.FromSeconds(Math.Max(0,Duration-Seconds)));
    public void SeekTo(double seconds) { if(CanSeek) seek.Value=Math.Clamp(seconds,0,Duration); }
    public double Volume { get => volume.Value; set => volume.Value=value; }
    public void Stop() => timer.Stop();

    static string Clock(TimeSpan t) => $"{(int)t.TotalMinutes}:{t.Seconds:00}";

    void Refresh()
    {
        if (!media.IsValueCreated || media.Value.Source==null) return;
        var session = media.Value.PlaybackSession;
        bool playing=session.PlaybackState==MediaPlaybackState.Playing;
        if(play.Pause!=playing) play.Pause=playing;
        if (session.PlaybackState is MediaPlaybackState.None or MediaPlaybackState.Opening) return;
        var duration = session.NaturalDuration;
        var position = session.Position;
        updating = true;
        try {
            seek.Maximum = Math.Max(.01,duration.TotalSeconds);
            seek.StepFrequency = .01;
            seek.IsEnabled = session.CanSeek && duration > TimeSpan.Zero;
            seek.Value = Math.Clamp(position.TotalSeconds,0,seek.Maximum);
            played.Width=rail.ActualWidth*seek.Value/seek.Maximum;
            lyrics.Update(TrackTime(position.TotalSeconds));
            elapsed.Text = $"{Clock(position)} / {Clock(duration)}";
        } finally { updating = false; }
        Changed?.Invoke();
    }
}
