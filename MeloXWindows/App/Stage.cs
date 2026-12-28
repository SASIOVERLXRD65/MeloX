using System;
using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Automation;
using Windows.Media.Playback;

namespace MeloX;

sealed partial class Desktop
{
    readonly Grid chrome=new(){Visibility=Visibility.Collapsed};
    readonly Grid levelGlass=new(),panelGlass=new();
    readonly StackPanel upNext=new(){Spacing=5};
    readonly ScrollViewer nextPanel=new(){VerticalScrollBarVisibility=ScrollBarVisibility.Hidden,Visibility=Visibility.Collapsed};
    readonly TextBlock emptySong=Label("暂无歌词",23,true);
    readonly TextBlock stageClock=Label("0:00",12),stageEnd=Label("−0:00",12);
    readonly TransportMark stagePlay=new(0,37);
    readonly Slider stageSeek=new(){Minimum=0,Maximum=1,StepFrequency=.01,Opacity=0,IsEnabled=false};
    readonly Slider stageVolume=new(){Minimum=0,Maximum=1,StepFrequency=.01,Opacity=0};
    readonly Border playedLine=new(),levelLine=new();
    Button selectLyrics=null!,selectQueue=null!;
    bool syncingStage,wasHome,wasCatalog;
    double previousAnchor;

    Button StageButton(FrameworkElement icon,string name,Action action,double size)
    {
        var b=Bare(icon,name,action);
        b.Width=b.Height=size;
        b.HorizontalContentAlignment=HorizontalAlignment.Center;
        b.VerticalContentAlignment=VerticalAlignment.Center;
        b.CornerRadius=new CornerRadius(size/2);
        b.Foreground=Paint(0xffffff);
        ToolTipService.SetToolTip(b,name);
        Feedback(b,1.06f,.91f);
        return b;
    }

    Grid Meter(Slider slider,Border fill,string label,double height)
    {
        var box=new Grid{Height=30};
        var rail=new Grid{VerticalAlignment=VerticalAlignment.Center,Height=height,
            Background=Paint(0xffffff,62),CornerRadius=new CornerRadius(4)};
        fill.Background=Paint(0xffffff,220);
        fill.HorizontalAlignment=HorizontalAlignment.Left;
        fill.CornerRadius=new CornerRadius(4);
        void Sync()=>fill.Width=rail.ActualWidth*Math.Clamp(slider.Value/Math.Max(.01,slider.Maximum),0,1);
        rail.SizeChanged+=(_,_)=>Sync();
        slider.ValueChanged+=(_,_)=>Sync();
        slider.IsThumbToolTipEnabled=false;
        slider.MinHeight=0;
        slider.Margin=new Thickness(-8,0,-8,0);
        AutomationProperties.SetName(slider,label);
        rail.Children.Add(fill);
        box.Children.Add(rail);
        box.Children.Add(slider);
        return box;
    }

    void SetupStage()
    {
        Grid.SetRowSpan(chrome,3);
        root.Children.Add(chrome);
        chrome.RequestedTheme=ElementTheme.Dark;
        now.RequestedTheme=ElementTheme.Dark;
        chrome.SizeChanged+=(_,_)=>RefreshCapsules();
        var exit=StageButton(Symbol("\uE711",14),"退出沉浸播放",()=>Full(false),32);
        exit.Background=Paint(0xffffff,26);
        exit.HorizontalAlignment=HorizontalAlignment.Left;
        exit.VerticalAlignment=VerticalAlignment.Top;
        exit.Margin=new Thickness(19,15,0,0);
        chrome.Children.Add(exit);
        void Pill(Grid host,bool top)
        {
            host.HorizontalAlignment=HorizontalAlignment.Right;
            host.VerticalAlignment=top?VerticalAlignment.Top:VerticalAlignment.Bottom;
            host.Margin=new Thickness(0,16,22,20);
            host.Height=40;
            host.CornerRadius=new CornerRadius(20);
            host.BorderBrush=Paint(0xffffff,64);
            host.BorderThickness=new Thickness(1);
            host.Background=Paint(0x131728,165);
            chrome.Children.Add(host);
        }
        Pill(levelGlass,true);
        Pill(panelGlass,false);
        var volumeRow=new StackPanel{Orientation=Orientation.Horizontal,Spacing=10,Margin=new Thickness(15,0,15,0)};
        volumeRow.Children.Add(Symbol("\uE767",15));
        var volumeMeter=Meter(stageVolume,levelLine,"音量",4);
        volumeMeter.Width=98;
        volumeRow.Children.Add(volumeMeter);
        levelGlass.Children.Add(volumeRow);
        stageVolume.ValueChanged+=(_,_)=>{if(!syncingStage && full) transport.Volume=stageVolume.Value;};
        var toggle=new StackPanel{Orientation=Orientation.Horizontal,Spacing=3,Margin=new Thickness(4,0,4,0)};
        selectLyrics=StageButton(Symbol("\uE90A",16),"歌词",()=>SwitchPanel(false),32);
        selectQueue=StageButton(Symbol("\uE8FD",16),"播放队列",()=>SwitchPanel(true),32);
        toggle.Children.Add(selectLyrics);
        toggle.Children.Add(selectQueue);
        panelGlass.Children.Add(toggle);
        now.Spacing=4;
        now.MaxWidth=double.PositiveInfinity;
        now.VerticalAlignment=VerticalAlignment.Top;
        title.FontSize=23;
        title.MaxLines=1;
        title.TextTrimming=artist.TextTrimming=TextTrimming.CharacterEllipsis;
        title.FontWeight=Microsoft.UI.Text.FontWeights.Bold;
        title.Foreground=artist.Foreground=Paint(0xffffff);
        artist.FontSize=16;
        var meter=Meter(stageSeek,playedLine,"播放进度",5);
        meter.Margin=new Thickness(0,9,0,-6);
        now.Children.Add(meter);
        var times=new Grid{Opacity=.74};
        stageEnd.HorizontalAlignment=HorizontalAlignment.Right;
        times.Children.Add(stageClock);
        times.Children.Add(stageEnd);
        now.Children.Add(times);
        var keys=new StackPanel{Orientation=Orientation.Horizontal,Spacing=25,HorizontalAlignment=HorizontalAlignment.Center};
        keys.Children.Add(StageButton(new TransportMark(-1,32).View,"上一首",()=>Next(-1),46));
        keys.Children.Add(StageButton(stagePlay.View,"播放或暂停",TogglePlayback,48));
        keys.Children.Add(StageButton(new TransportMark(1,32).View,"下一首",()=>Next(1),46));
        now.Children.Add(keys);
        stageSeek.ValueChanged+=(_,_)=>{if(!syncingStage && full) transport.SeekTo(stageSeek.Value);};
        transport.Changed+=SyncStage;
        nextPanel.Content=upNext;
        nextPanel.RequestedTheme=ElementTheme.Dark;
        Grid.SetColumn(nextPanel,2);
        body.Children.Add(nextPanel);
        Grid.SetColumn(emptySong,2);
        emptySong.Foreground=Paint(0xffffff,148);
        emptySong.Visibility=Visibility.Collapsed;
        body.Children.Add(emptySong);
        queue.SelectionChanged+=(_,_)=>{if(full && immersiveQueue) DrawQueue();};
    }

    void SyncStage()
    {
        if(!full) return;
        syncingStage=true;
        try {
            stageVolume.Value=transport.Volume;
            stageSeek.IsEnabled=transport.CanSeek;
            stageSeek.Maximum=transport.Duration;
            stageSeek.Value=transport.Seconds;
            if(stagePlay.Pause!=transport.Playing) stagePlay.Pause=transport.Playing;
            stageClock.Text=transport.PositionLabel;
            stageEnd.Text="−"+transport.RemainingLabel;
        } finally {syncingStage=false;}
    }

    // DesktopNowPlayingLayout: player centered at 1/4, inspector begins at 1/2.
    void SizeStage()
    {
        if(!full || body.ActualHeight<1) return;
        double w=body.ActualWidth,h=body.ActualHeight;
        double progress=Math.Clamp((h-600)/168,0,1);
        double scale=Math.Max(1,Math.Min(w/1200,h/768));
        now.Width=Math.Max(160,Math.Min(w*.5-46,(320+102*progress)*scale));
        double size=Math.Min(now.Width,Math.Min((214+94*progress)*scale,Math.Max(90,h-240)));
        double top=Math.Clamp(48+(54-Math.Clamp(600-h,0,50)+60*progress)*scale,12,Math.Max(12,h-size-190));
        cover.Width=cover.Height=size;
        now.Margin=new Thickness(0,top,0,0);
        title.Margin=new Thickness(0,Math.Clamp(h-top-size-174,12,(70+10*progress)*scale),0,0);
        double right=Math.Max(32,w*.045);
        lyrics.View.Margin=new Thickness(0,88,right,74);
        nextPanel.Margin=new Thickness(22,90,right,82);
        emptySong.Margin=new Thickness(26,0,0,0);
        lyrics.Anchor=Math.Clamp((top+size*.5-88)/Math.Max(1,h-162),.10,.78);
        lyrics.StageFont(Math.Clamp(w*.032,24,46));
        RefreshCapsules();
    }

    void DrawQueue(int? start=null)
    {
        upNext.Children.Clear();
        int count=queue.Items.Count;
        int first=start??Math.Max(0,queue.SelectedIndex/40*40);
        var heading=Label($"播放队列   ·   {count}",22,true);
        heading.Margin=new Thickness(8,0,0,16);
        upNext.Children.Add(heading);
        var modes=new StackPanel{Orientation=Orientation.Horizontal,Spacing=8,Margin=new Thickness(8,0,0,12)};
        var advance=ActionButton("",(_,_)=>{});
        void RefreshMode() {
            advance.Content=advanceQueue?"自动连播 · 开":"自动连播 · 关";
            advance.Background=Paint(0xffffff,advanceQueue?(byte)60:(byte)22);
        }
        advance.Click+=(_,_)=>{advanceQueue=!advanceQueue;RefreshMode();};
        advance.CornerRadius=new CornerRadius(20);
        RefreshMode();
        modes.Children.Add(advance);
        var mix=ActionButton("自动过渡 · 未接入",(_,_)=>{});
        mix.CornerRadius=new CornerRadius(20);
        mix.IsEnabled=false;
        modes.Children.Add(mix);
        upNext.Children.Add(modes);
        if(first>0) upNext.Children.Add(ActionButton("上一页",(_,_)=>DrawQueue(first-40)));
        for(int i=first;i<Math.Min(count,first+40);i++) {
            if(queue.Items[i] is not Entry entry) continue;
            bool selected=i==queue.SelectedIndex;
            var line=new Grid{ColumnSpacing=14,Padding=new Thickness(12,10,12,10)};
            line.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(44)});
            line.ColumnDefinitions.Add(new ColumnDefinition());
            line.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            if(entry.Song is {Cover:not null} song) line.Children.Add(Thumb(song,44));
            else line.Children.Add(selected?Symbol("\uE8D6",17):Label($"{i+1:00}",14));
            var text=new StackPanel{Spacing=3};
            text.Children.Add(Label(entry.Song?.Name??entry.DisplayName,17,true));
            var by=Label(entry.Song?.Artist??"本地音乐",13);
            by.Opacity=.65;
            text.Children.Add(by);
            Grid.SetColumn(text,1);
            line.Children.Add(text);
            var duration=Label(entry.Song?.Duration??"",13);
            duration.Opacity=.68;
            Grid.SetColumn(duration,2);
            line.Children.Add(duration);
            var action=Bare(line,entry.DisplayName,()=>{
                if(!queue.Items.Contains(entry)) return;
                if(ReferenceEquals(queue.SelectedItem,entry)) TogglePlayback();
                else queue.SelectedItem=entry;
            });
            action.HorizontalAlignment=HorizontalAlignment.Stretch;
            action.Background=Paint(0xffffff,selected?(byte)38:(byte)0);
            action.Foreground=Paint(0xffffff);
            upNext.Children.Add(action);
        }
        if(first+40<count) upNext.Children.Add(ActionButton("下一页",(_,_)=>DrawQueue(first+40)));
        if(nextPanel.IsLoaded) nextPanel.ChangeView(null,0,null,true);
    }

    void SwitchPanel(bool queueMode,bool animate=true)
    {
        immersiveQueue=queueMode;
        if(queueMode) DrawQueue(); else lyrics.ResumeFocus();
        foreach(var item in upNext.Children)
            if(item is Button b) b.IsTabStop=queueMode;
        selectQueue.Background=Paint(0xffffff,queueMode?(byte)55:(byte)0);
        selectLyrics.Background=Paint(0xffffff,queueMode?(byte)0:(byte)55);
        emptySong.Visibility=!queueMode && !lyrics.HasText?Visibility.Visible:Visibility.Collapsed;
        nextPanel.Visibility=Visibility.Visible;
        void Move(FrameworkElement view,bool visible,float side)
        {
            view.IsHitTestVisible=visible;
            if(view is Control control) control.IsTabStop=visible;
            AutomationProperties.SetAccessibilityView(view,visible?Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Content:Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
            var v=ElementCompositionPreview.GetElementVisual(view);
            var dest=new Vector3(visible?1:.94f,visible?1:.94f,1);
            v.CenterPoint=new Vector3((float)view.ActualWidth*side,0,0);
            if(!animate || reduced) {
                v.StopAnimation("Opacity");v.StopAnimation("Scale");
                v.Opacity=visible?1:0;v.Scale=dest;
                return;
            }
            var fade=v.Compositor.CreateScalarKeyFrameAnimation();
            fade.InsertExpressionKeyFrame(0,"this.StartingValue");
            fade.InsertKeyFrame(1,visible?1:0,v.Compositor.CreateCubicBezierEasingFunction(new Vector2(.42f,0),new Vector2(.58f,1)));
            fade.Duration=TimeSpan.FromMilliseconds(280);
            v.StartAnimation("Opacity",fade);
            var spring=v.Compositor.CreateSpringVector3Animation();
            spring.Period=TimeSpan.FromSeconds(2*Math.PI/Math.Sqrt(visible?420:500));
            spring.DampingRatio=visible?.86f:.90f;
            spring.FinalValue=dest;
            v.StartAnimation("Scale",spring);
        }
        Move(lyrics.View,!queueMode,0);
        Move(nextPanel,queueMode,1);
    }
}
