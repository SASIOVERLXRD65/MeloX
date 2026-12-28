using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.Media.Playback;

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
    public Grid View { get; } = new() { ColumnSpacing = 12, Margin = new Thickness(28,0,28,0) };

    public Transport(Lazy<MediaPlayer> media, StackPanel buttons, TextBlock title, LyricPane lyrics)
    {
        this.media = media;
        this.lyrics = lyrics;
        lyrics.Seek += seconds => { if (seek.IsEnabled) seek.Value = Math.Min(seconds,seek.Maximum); };
        AutomationProperties.SetName(seek,"播放进度");
        AutomationProperties.SetName(volume,"应用音量");
        foreach (var width in new[]{GridLength.Auto,new GridLength(1,GridUnitType.Star),GridLength.Auto,GridLength.Auto})
            View.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        View.Children.Add(buttons);
        var center = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        center.Children.Add(title);
        center.Children.Add(seek);
        Grid.SetColumn(center,1);
        Grid.SetColumn(elapsed,2);
        Grid.SetColumn(volume,3);
        View.Children.Add(center);
        View.Children.Add(elapsed);
        View.Children.Add(volume);
        volume.ValueChanged += (_,e) => { if (media.IsValueCreated) media.Value.Volume = e.NewValue; };
        seek.ValueChanged += (_,e) => {
            if (updating || !seek.IsEnabled || !media.IsValueCreated) return;
            var session = media.Value.PlaybackSession;
            if (session.CanSeek && e.NewValue <= session.NaturalDuration.TotalSeconds)
                { lyrics.ResumeFocus(); session.Position = TimeSpan.FromSeconds(e.NewValue); }
        };
        timer.Tick += (_,_) => Refresh();
        View.Loaded += (_,_) => timer.Start();
        View.Unloaded += (_,_) => timer.Stop();
    }

    public void Reset()
    {
        media.Value.Volume = volume.Value;
        seek.IsEnabled = false;
        seek.Value = 0;
        elapsed.Text = "0:00 / 0:00";
    }

    public double Volume { get => volume.Value; set => volume.Value=value; }
    public void Stop() => timer.Stop();

    static string Clock(TimeSpan t) => $"{(int)t.TotalMinutes}:{t.Seconds:00}";

    void Refresh()
    {
        if (!media.IsValueCreated) return;
        var session = media.Value.PlaybackSession;
        if (session.PlaybackState is MediaPlaybackState.None or MediaPlaybackState.Opening) return;
        var duration = session.NaturalDuration;
        var position = session.Position;
        updating = true;
        try {
            seek.Maximum = Math.Max(.01,duration.TotalSeconds);
            seek.StepFrequency = .01;
            seek.IsEnabled = session.CanSeek && duration > TimeSpan.Zero;
            seek.Value = Math.Clamp(position.TotalSeconds,0,seek.Maximum);
            lyrics.Update(position.TotalSeconds);
            elapsed.Text = $"{Clock(position)} / {Clock(duration)}";
        } finally { updating = false; }
    }
}
