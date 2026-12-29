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
    // Keep the template in the executable for self-contained, unpackaged launches.
    static Style? chromeButton;
    internal static Style ChromeButton => chromeButton ??= (Style)Microsoft.UI.Xaml.Markup.XamlReader.Load("""
      <Style xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="Button">
        <Setter Property="HorizontalContentAlignment" Value="Center"/>
        <Setter Property="VerticalContentAlignment" Value="Center"/>
        <Setter Property="Padding" Value="12,6"/>
        <Setter Property="UseSystemFocusVisuals" Value="True"/>
        <Setter Property="Template">
          <Setter.Value>
            <ControlTemplate TargetType="Button">
              <Grid x:Name="Surface" CornerRadius="{TemplateBinding CornerRadius}" Background="{TemplateBinding Background}">
                <VisualStateManager.VisualStateGroups>
                  <VisualStateGroup x:Name="CommonStates">
                    <VisualState x:Name="Normal"/>
                    <VisualState x:Name="PointerOver">
                      <VisualState.Setters><Setter Target="Light.Opacity" Value=".10"/></VisualState.Setters>
                    </VisualState>
                    <VisualState x:Name="Pressed">
                      <VisualState.Setters><Setter Target="Surface.Opacity" Value=".68"/></VisualState.Setters>
                    </VisualState>
                    <VisualState x:Name="Disabled">
                      <VisualState.Setters><Setter Target="Surface.Opacity" Value=".38"/></VisualState.Setters>
                    </VisualState>
                  </VisualStateGroup>
                </VisualStateManager.VisualStateGroups>
                <ContentPresenter Content="{TemplateBinding Content}" Padding="{TemplateBinding Padding}"
                  Foreground="{TemplateBinding Foreground}" HorizontalContentAlignment="{TemplateBinding HorizontalContentAlignment}"
                  VerticalContentAlignment="{TemplateBinding VerticalContentAlignment}"/>
                <Border x:Name="Light" IsHitTestVisible="False" Background="#FF9B9BA4" Opacity="0"/>
              </Grid>
            </ControlTemplate>
          </Setter.Value>
        </Setter>
      </Style>
    """);

    Window? window;
    public App()
    {
        if(Environment.GetCommandLineArgs().Contains("--smoke"))
            UnhandledException+=(_,e)=>File.AppendAllText("smoke.error",e.Exception.ToString());
        InitializeComponent();
    }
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

sealed partial class Desktop : Window
{
    readonly LyricPane lyrics = new();
    readonly Grid root = new();
    readonly Grid bar = new();
    readonly StackPanel lights = new() { Orientation = Orientation.Horizontal };
    readonly ListView queue = new() { DisplayMemberPath = "DisplayName" };
    readonly Lazy<MediaPlayer> media;
    readonly Transport transport;
    MediaPlayer player => media.Value;
    readonly TextBlock status = new() { Text = "MeloX  ·  暂未播放", VerticalAlignment = VerticalAlignment.Center };
    readonly OverlappedPresenter normal;
    readonly InputNonClientPointerSource input;
    readonly string folder = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MeloX");
    bool full, right, reduced;

    public Desktop()
    {
        Title = "MeloX";
        var iconFile=System.IO.Path.Combine(AppContext.BaseDirectory,"mark.ico");
        if(File.Exists(iconFile)) AppWindow.SetIcon(iconFile);
        root.RequestedTheme=ElementTheme.Dark;
        Content = root;
        normal = (OverlappedPresenter)AppWindow.Presenter;
        normal.SetBorderAndTitleBar(true, false);
        input = InputNonClientPointerSource.GetForWindowId(AppWindow.Id);

        AppWindow.Resize(new SizeInt32(1200,768));
        foreach (var height in new[]{new GridLength(44), new GridLength(1,GridUnitType.Star), new GridLength(0)})
            root.RowDefinitions.Add(new RowDefinition { Height = height });
        root.Children.Add(bar);
        Canvas.SetZIndex(bar,8);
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
        bool checkedLaunch=false;
        root.Loaded += async (_,_) => {
            if(checkedLaunch) return;
            checkedLaunch=true;
            root.XamlRoot.Changed += (_,_) => Drag();
            Drag();
            if (Environment.GetCommandLineArgs().Contains("--smoke"))
            {
                if (lights.Children.Count != 3 || queue.ActualWidth <= 0) {
                    File.WriteAllText("smoke.error",$"lights={lights.Children.Count}, queue={queue.ActualWidth}");
                    Environment.Exit(3);
                }
                await SmokeCheck();
                DispatcherQueue.TryEnqueue(Close);
            }
        };
        Key(VirtualKey.F11, () => Full(!full));
        Key(VirtualKey.Escape, () => { if(mini) Mini(false); else Full(false); });


        Grid.SetRow(body,1);
        root.Children.Add(body);
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(208) });
        body.ColumnDefinitions.Add(new ColumnDefinition());
        var side = new StackPanel { Spacing = 8, Padding = new Thickness(12) };
        sidebar.Child=new ScrollViewer{Content=side};
        body.Children.Add(sidebar);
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
        var themes=new StackPanel{Orientation=Orientation.Horizontal,Spacing=3};
        string[] modes={"系统","浅色","深色"};
        void SelectTheme(int selection) {
            for(int i=0;i<themes.Children.Count;i++) {
                var item=(Button)themes.Children[i];
                item.Background=Paint(i==selection?0xCC1220u:0x888899u,i==selection?(byte)255:(byte)32);
                if(i==selection) item.Foreground=Paint(0xffffff);
                else item.ClearValue(Control.ForegroundProperty);
            }
            root.RequestedTheme=(ElementTheme)selection;
        }
        for(int i=0;i<modes.Length;i++) {
            int index=i;
            themes.Children.Add(ActionButton(modes[i],(_,_)=>SelectTheme(index)));
        }
        SelectTheme(2);
        side.Children.Add(themes);
        void Option(string label,bool on,Action<bool> change) {
            var mark=new Border{Width=30,Height=18,CornerRadius=new CornerRadius(9),Padding=new Thickness(2)};
            var knob=new Ellipse{Width=14,Height=14,Fill=Paint(0xffffff)};
            mark.Child=knob;
            var row=new StackPanel{Orientation=Orientation.Horizontal,Spacing=8};
            row.Children.Add(mark);
            row.Children.Add(Label(label,13));
            void Sync() {
                mark.Background=on?Paint(0xCB1022):Paint(0x85858A);
                knob.HorizontalAlignment=on?HorizontalAlignment.Right:HorizontalAlignment.Left;
                AutomationProperties.SetName(row,label+(on?" 开":" 关"));
            }
            Sync();
            side.Children.Add(ActionButton(row,(_,_)=>{on=!on;Sync();change(on);}));
        }
        Option("玻璃与背景材质",glassOn,on=>{glassOn=on;ApplySurface();});
        Option("播放条折射",optics,on=>{optics=on;glassGeneration++;RefreshGlass();});
        Option("减少动态效果",reduced,on=>{reduced=lyrics.Reduced=on;ResetGlint(glassPointer);Animate();});
        Animate();
        var panel = new Border { CornerRadius = new CornerRadius(20), Padding = new Thickness(20,12,20,76),
            Child = queue };
        var accessibility = new Windows.UI.ViewManagement.AccessibilitySettings();
        bool closing = false;
        AppWindow.Closing += (_,_) => closing = true;
        Closed += (_,_) => closing = true;
        void Palette()
        {
            if (closing) return;
            bool dark = root.ActualTheme == ElementTheme.Dark;
            bool highContrast;
            try { highContrast = accessibility.HighContrast; }
            catch (System.Runtime.InteropServices.COMException) { highContrast = true; }
            darkMode=dark;contrastMode=highContrast;
            TintPlayer(dark,highContrast);
            if(homeReady) { ApplySurface(); return; }
            byte shade = dark ? (byte)32 : (byte)247;
            root.Background = highContrast ? null :
                new SolidColorBrush(Windows.UI.Color.FromArgb(255,shade,shade,shade));
            sidebar.Background = highContrast ? null : new SolidColorBrush(Windows.UI.Color.FromArgb(42,112,112,126));
            panel.Background = highContrast ? null :
                new SolidColorBrush(Windows.UI.Color.FromArgb(dark ? (byte)16 : (byte)154,255,255,255));
        }
        // Desktop hosts can reject the WinRT HighContrastChanged subscription.
        // Refresh on window activation and XAML theme changes instead.
        Activated += (_,e) => { if (e.WindowActivationState != WindowActivationState.Deactivated) Palette(); };
        root.ActualThemeChanged += (_,_) => Palette();

        Palette();
        Grid.SetColumn(panel,1);
        body.Children.Add(panel);
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(lyrics.View,2);
        body.Children.Add(lyrics.View);
        side.Children.Add(ActionButton("载入本地歌词", async (_,_) => {
            if (queue.SelectedItem is not Entry {File:{} song}) { status.Text = "请先选择歌曲"; return; }
            try { await lyrics.Attach(this,song,()=>ReferenceEquals((queue.SelectedItem as Entry)?.File,song)); }
            catch (Exception) { status.Text = "无法读取歌词，请选择有效的 LRC 或 YRC"; }
        }));
        media = new Lazy<MediaPlayer>(CreatePlayer);
        var strip = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
        transport = new Transport(media,strip,status,lyrics,()=>Next(-1),TogglePlayback,()=>Next(1),
            ()=>{ if(!lyrics.HasText){status.Text="当前没有歌词，请先播放歌曲或载入本地歌词";return;}
                if(full){immersiveQueue=false;LayoutPlayer();}
                else {lyrics.View.Visibility=lyrics.View.Visibility==Visibility.Visible?Visibility.Collapsed:Visibility.Visible;Reveal(lyrics.View);}
            },()=>{if(full){immersiveQueue=true;LayoutPlayer();}else{Page(false);Highlight("播放队列");}},()=>Full(true));
        Closed += (_,_) => Shutdown();
        queue.SelectionChanged += async (_,_) => {
            if (!editing && queue.SelectedItem is Entry entry) {
                resumeAt=0;
                await Start(entry);
            }
        };
        SetupCatalog(side,panel);
        SetupViews(side,panel);
        Grid.SetRow(transport.View,1);
        root.Children.Add(transport.View);
        SetupHome(side);

    }

    void Animate() => queue.ItemContainerTransitions = reduced ? new TransitionCollection() :
        new TransitionCollection { new EntranceThemeTransition(), new ReorderThemeTransition() };

    async void Pick(object sender, RoutedEventArgs args)
    {
        Page(false);
        try {
            var picker = new FileOpenPicker();
            WinRT.Interop.InitializeWithWindow.Initialize(picker,WinRT.Interop.WindowNative.GetWindowHandle(this));
            foreach (var ext in new[]{".wav",".flac",".mp3",".m4a",".aac"}) picker.FileTypeFilter.Add(ext);
            foreach (var file in await picker.PickMultipleFilesAsync()) queue.Items.Add(new Entry(null,file));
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
        var b = new Button { Style=App.ChromeButton, Content = content, CornerRadius = new CornerRadius(12), BorderThickness=new Thickness(0),Background=Paint(0x888890,32) };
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
        if (root.XamlRoot == null || bar.ActualWidth < 112 || full || mini) return;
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
        if (mini) Mini(false);
        if (value == full) return;
        if(value) {
            wasHome=home.Visibility==Visibility.Visible;
            wasCatalog=catalog.Visibility==Visibility.Visible && !signingIn;
            previousAnchor=lyrics.Anchor;
            if(wasHome) home.Visibility=Visibility.Collapsed;
            else if(!wasCatalog) Page(false);
            immersiveQueue=!lyrics.HasText && queue.Items.Count>0;
        }
        full = value;
        input.ClearRegionRects(NonClientRegionKind.Caption);
        if (full) AppWindow.SetPresenter(AppWindowPresenterKind.FullScreen);
        else AppWindow.SetPresenter(normal);
        bar.Visibility = full ? Visibility.Collapsed : Visibility.Visible;
        root.RowDefinitions[0].Height = new GridLength(full ? 0 : 44);
        if(!full) {
            lyrics.Anchor=previousAnchor;
            if(wasHome) {home.Visibility=Visibility.Visible;Reveal(home);}
            else if(wasCatalog) Reveal(catalog);
            else Highlight("播放队列");
        }
        LayoutPlayer();
        PresentMotion();
        Drag();
    }

    void Key(VirtualKey key, Action run)
    {
        var shortcut = new KeyboardAccelerator { Key = key };
        shortcut.Invoked += (_,e) => { run(); e.Handled = true; };
        root.KeyboardAccelerators.Add(shortcut);
    }
}
