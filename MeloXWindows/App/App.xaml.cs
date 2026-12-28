using System;
using System.IO;
using System.Linq;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using Windows.Graphics;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.System;

namespace MeloX;

public partial class App : Application
{
    Window? window;
    public App() => InitializeComponent();
    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            window = new Desktop();
            window.Activate();
        }
        catch (Exception error) when (Environment.GetCommandLineArgs().Contains("--smoke"))
        {
            File.WriteAllText("smoke.error",error.ToString());
            Environment.Exit(2);
        }
    }
}

sealed class Desktop : Window
{
    readonly LyricPane lyrics = new();
    readonly Grid root = new();
    readonly Grid bar = new();
    readonly StackPanel lights = new() { Orientation = Orientation.Horizontal };
    readonly ListView queue = new() { DisplayMemberPath = "DisplayName" };
    readonly Lazy<MediaPlayer> media;
    readonly Transport transport;
    MediaPlayer player => media.Value;
    readonly TextBlock status = new() { Text = "选择本地音乐", VerticalAlignment = VerticalAlignment.Center };
    readonly OverlappedPresenter normal;
    readonly InputNonClientPointerSource input;
    readonly string folder = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MeloX");
    bool full, right, reduced;

    public Desktop()
    {
        Title = "MeloX";
        Content = root;
        normal = (OverlappedPresenter)AppWindow.Presenter;
        normal.SetBorderAndTitleBar(true, false);
        input = InputNonClientPointerSource.GetForWindowId(AppWindow.Id);
        SystemBackdrop = new MicaBackdrop();
        AppWindow.Resize(new SizeInt32(1200,768));
        foreach (var height in new[]{new GridLength(44), new GridLength(1,GridUnitType.Star), new GridLength(82)})
            root.RowDefinitions.Add(new RowDefinition { Height = height });
        root.Children.Add(bar);
        bar.Children.Add(lights);
        lights.Margin = new Thickness(12,0,12,0);
        right = File.Exists(System.IO.Path.Combine(folder,"right"));
        Align();
        Light(0xff,0x5f,0x57,"×","关闭",Close);
        Light(0xff,0xbd,0x2e,"−","最小化",normal.Minimize);
        var green = Light(0x28,0xc8,0x40,"⤢","最大化或还原",Maximize);
        var menu = new MenuFlyout();
        var enter = new MenuFlyoutItem { Text = "全屏   F11" };
        enter.Click += (_,_) => Full(true);
        menu.Items.Add(enter);
        green.ContextFlyout = menu;
        Activated += (_,e) => lights.Opacity = e.WindowActivationState == WindowActivationState.Deactivated ? .48 : 1;
        bar.SizeChanged += (_,_) => Drag();
        root.Loaded += (_,_) => {
            root.XamlRoot.Changed += (_,_) => Drag();
            Drag();
            if (Environment.GetCommandLineArgs().Contains("--smoke"))
            {
                if (lights.Children.Count != 3 || queue.ActualWidth <= 0) {
                    File.WriteAllText("smoke.error",$"lights={lights.Children.Count}, queue={queue.ActualWidth}");
                    Environment.Exit(3);
                }
                File.WriteAllText("smoke.ok","loaded");
                DispatcherQueue.TryEnqueue(Close);
            }
        };
        Key(VirtualKey.F11, () => Full(!full));
        Key(VirtualKey.Escape, () => Full(false));

        var body = new Grid { Padding = new Thickness(12,0,12,0), ColumnSpacing = 14 };
        Grid.SetRow(body,1);
        root.Children.Add(body);
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(216) });
        body.ColumnDefinitions.Add(new ColumnDefinition());
        var side = new StackPanel { Spacing = 12, Padding = new Thickness(16) };
        body.Children.Add(side);
        side.Children.Add(new TextBlock { Text = "MeloX", FontSize = 28, FontWeight = Microsoft.UI.Text.FontWeights.Bold });
        side.Children.Add(ActionButton("＋  添加本地音乐", Pick));
        side.Children.Add(ActionButton("窗口按钮换边", (_,_) => {
            try {
                Directory.CreateDirectory(folder);
                var file = System.IO.Path.Combine(folder,"right");
                if (right) File.Delete(file); else File.WriteAllText(file,"1");
                right = !right;
                Align();
            } catch (Exception) { status.Text = "无法保存窗口设置"; }
        }));
        var theme = new ComboBox { ItemsSource = new[]{"跟随系统","浅色","深色"}, SelectedIndex = 0 };
        theme.SelectionChanged += (_,_) => root.RequestedTheme = (ElementTheme)theme.SelectedIndex;
        side.Children.Add(theme);
        var glass = new ToggleSwitch { Header = "云母材质", IsOn = true };
        side.Children.Add(glass);
        var motion = new ToggleSwitch { Header = "减少动态效果" };
        motion.Toggled += (_,_) => { reduced = motion.IsOn; Animate(); };
        side.Children.Add(motion);
        Animate();
        var panel = new Border { CornerRadius = new CornerRadius(20), Padding = new Thickness(16),
            Child = queue };
        var accessibility = new Windows.UI.ViewManagement.AccessibilitySettings();
        bool closing = false, hasMica = true;
        AppWindow.Closing += (_,_) => closing = true;
        Closed += (_,_) => closing = true;
        void Palette()
        {
            if (closing) return;
            bool dark = root.ActualTheme == ElementTheme.Dark;
            bool highContrast;
            try { highContrast = accessibility.HighContrast; }
            catch (System.Runtime.InteropServices.COMException) { highContrast = true; }
            bool mica = glass.IsOn && !highContrast;
            if (mica != hasMica) {
                hasMica = mica;
                SystemBackdrop = mica ? new MicaBackdrop() : null;
            }
            byte shade = dark ? (byte)32 : (byte)247;
            root.Background = mica || highContrast ? null :
                new SolidColorBrush(Windows.UI.Color.FromArgb(255,shade,shade,shade));
            panel.Background = highContrast ? null :
                new SolidColorBrush(Windows.UI.Color.FromArgb(dark ? (byte)16 : (byte)154,255,255,255));
        }
        // Desktop hosts can reject the WinRT HighContrastChanged subscription.
        // Refresh on window activation and XAML theme changes instead.
        Activated += (_,e) => { if (e.WindowActivationState != WindowActivationState.Deactivated) Palette(); };
        root.ActualThemeChanged += (_,_) => Palette();
        glass.Toggled += (_,_) => Palette();
        Palette();
        Grid.SetColumn(panel,1);
        body.Children.Add(panel);
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(lyrics.View,2);
        body.Children.Add(lyrics.View);
        side.Children.Add(ActionButton("载入本地歌词", async (_,_) => {
            if (queue.SelectedItem is not StorageFile song) { status.Text = "请先选择歌曲"; return; }
            try { await lyrics.Attach(this,song,()=>ReferenceEquals(queue.SelectedItem,song)); }
            catch (Exception) { status.Text = "无法读取歌词，请选择有效的 LRC 或 YRC"; }
        }));
        queue.Header = new TextBlock { Text = "播放队列", FontSize = 24, Margin = new Thickness(12) };
        media = new Lazy<MediaPlayer>(() => {
            var instance = new MediaPlayer { AutoPlay = true };
            instance.MediaEnded += (_,_) => DispatcherQueue.TryEnqueue(() => Next(1));
            instance.MediaFailed += (_,_) => DispatcherQueue.TryEnqueue(() => status.Text = "播放失败，请检查格式和文件权限");
            return instance;
        });
        var strip = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
        transport = new Transport(media,strip,status,lyrics);
        Closed += (_,_) => { transport.Stop(); if (media.IsValueCreated) player.Dispose(); };
        queue.SelectionChanged += (_,_) => {
            if (queue.SelectedItem is StorageFile song) {
                status.Text = song.DisplayName;
                lyrics.Show(song);
                try { transport.Reset(); player.Source = MediaSource.CreateFromStorageFile(song); }
                catch (Exception) { status.Text = "无法加载系统媒体组件或文件"; }
            }
        };
        Grid.SetRow(transport.View,2);
        root.Children.Add(transport.View);
        strip.Children.Add(ActionButton("上一首", (_,_) => Next(-1)));
        strip.Children.Add(ActionButton("播放 / 暂停", (_,_) => {
            if (!media.IsValueCreated || player.Source == null) return;
            if (player.PlaybackSession.PlaybackState == MediaPlaybackState.Playing) player.Pause();
            else player.Play();
        }));
        strip.Children.Add(ActionButton("下一首", (_,_) => Next(1)));

    }

    void Animate() => queue.ItemContainerTransitions = reduced ? new TransitionCollection() :
        new TransitionCollection { new EntranceThemeTransition(), new ReorderThemeTransition() };

    async void Pick(object sender, RoutedEventArgs args)
    {
        try {
            var picker = new FileOpenPicker();
            WinRT.Interop.InitializeWithWindow.Initialize(picker,WinRT.Interop.WindowNative.GetWindowHandle(this));
            foreach (var ext in new[]{".wav",".flac",".mp3",".m4a"}) picker.FileTypeFilter.Add(ext);
            foreach (var file in await picker.PickMultipleFilesAsync()) queue.Items.Add(file);
            if (queue.Items.Count > 0 && queue.SelectedIndex < 0) queue.SelectedIndex = 0;
        } catch (Exception) { status.Text = "无法打开文件"; }
    }

    void Next(int delta)
    {
        int index = queue.SelectedIndex + delta;
        if (index >= 0 && index < queue.Items.Count) queue.SelectedIndex = index;
    }

    static Button ActionButton(object content, RoutedEventHandler handler)
    {
        var b = new Button { Content = content, CornerRadius = new CornerRadius(12) };
        b.Click += handler;
        return b;
    }

    Button Light(byte r, byte g, byte b, string glyph, string name, Action click)
    {
        var icon = new TextBlock { Text = glyph, FontSize = 11, Foreground = new SolidColorBrush(Colors.Black),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Opacity = 0 };
        var face = new Grid();
        face.Children.Add(new Ellipse { Width = 13, Height = 13, Fill = new SolidColorBrush(Windows.UI.Color.FromArgb(255,r,g,b)) });
        face.Children.Add(icon);
        var button = ActionButton(face, (_,_) => click());
        button.Width = 28;
        button.Height = 32;
        button.Padding = new Thickness(0);
        button.BorderThickness = new Thickness(0);
        button.Background = new SolidColorBrush(Colors.Transparent);
        button.PointerEntered += (_,_) => icon.Opacity = 1;
        button.PointerExited += (_,_) => icon.Opacity = 0;
        AutomationProperties.SetName(button,name);
        lights.Children.Add(button);
        return button;
    }

    void Align()
    {
        lights.HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        Drag();
    }

    void Drag()
    {
        if (root.XamlRoot == null || bar.ActualWidth < 112 || full) return;
        double s = root.XamlRoot.RasterizationScale;
        input.SetRegionRects(NonClientRegionKind.Caption,new[]{
            new RectInt32(right ? 0 : (int)(110*s), (int)(6*s), (int)((bar.ActualWidth-110)*s), (int)(38*s)) });
    }

    void Maximize()
    {
        if (normal.State == OverlappedPresenterState.Maximized) normal.Restore();
        else normal.Maximize();
    }

    void Full(bool value)
    {
        if (value == full) return;
        full = value;
        input.ClearRegionRects(NonClientRegionKind.Caption);
        if (full) AppWindow.SetPresenter(AppWindowPresenterKind.FullScreen);
        else AppWindow.SetPresenter(normal);
        bar.Visibility = full ? Visibility.Collapsed : Visibility.Visible;
        root.RowDefinitions[0].Height = new GridLength(full ? 0 : 44);
        Drag();
    }

    void Key(VirtualKey key, Action run)
    {
        var shortcut = new KeyboardAccelerator { Key = key };
        shortcut.Invoked += (_,e) => { run(); e.Handled = true; };
        root.KeyboardAccelerators.Add(shortcut);
    }
}
