using System;
using System.Numerics;
using System.Linq;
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
    readonly Grid panelGlass=new();
    readonly Grid volumeRow=new(){ColumnSpacing=10};
    readonly Border volumeThumb=new(){Width=13,Height=13,CornerRadius=new CornerRadius(7),IsHitTestVisible=false,
        VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Left};
    readonly TextBlock outputReport=Label("",11);
    readonly ItemsRepeater queueRows=new();
    readonly StackPanel upNext=new(){Spacing=5};
    readonly ScrollViewer nextPanel=new(){VerticalScrollBarVisibility=ScrollBarVisibility.Hidden,Visibility=Visibility.Collapsed};
    readonly TextBlock emptySong=Label("暂无歌词",23,true);
    readonly TextBlock stageClock=Label("0:00",12),stageEnd=Label("−0:00",12);
    readonly TransportMark stagePlay=new(0,37);
    readonly Slider stageSeek=new(){Minimum=0,Maximum=1,StepFrequency=.01,Opacity=0,IsEnabled=false};
    readonly Slider stageVolume=new(){Minimum=0,Maximum=1,StepFrequency=.01,Opacity=0};
    Grid stageMeter=null!;
    readonly Border playedLine=new(),levelLine=new();
    Button selectLyrics=null!,selectQueue=null!;
    bool centered;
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
        void Sync() {
            fill.Width=rail.ActualWidth*Math.Clamp(slider.Value/Math.Max(.01,slider.Maximum),0,1);
            if(slider==stageVolume) volumeThumb.Translation=new Vector3((float)fill.Width-6.5f,0,0);
        }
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
        Pill(panelGlass,false);
        foreach(int size in new[]{17,0,17,32})
            volumeRow.ColumnDefinitions.Add(new ColumnDefinition{Width=size==0?new GridLength(1,GridUnitType.Star):new GridLength(size)});
        void Place(FrameworkElement view,int column) {Grid.SetColumn(view,column);volumeRow.Children.Add(view);}
        Place(Symbol("\uE993",14),0);
        var volumeMeter=Meter(stageVolume,levelLine,"应用音量",4);
        volumeThumb.Background=Paint(0xffffff);
        volumeMeter.Children.Add(volumeThumb);
        stageVolume.SmallChange=.02;
        stageVolume.LargeChange=.1;
        stageVolume.GotFocus+=(_,_)=>volumeThumb.BorderThickness=new Thickness(2);
        stageVolume.LostFocus+=(_,_)=>volumeThumb.BorderThickness=new Thickness(0);
        volumeThumb.BorderBrush=Paint(0xf34254);
        Place(volumeMeter,1);
        Place(Symbol("\uE995",15),2);
        Place(OutputButton(outputReport,default,true),3);
        outputReport.HorizontalAlignment=HorizontalAlignment.Center;
        stageVolume.ValueChanged+=(_,_)=>{if(!syncingStage && full) transport.Volume=stageVolume.Value;};
        var toggle=new StackPanel{Orientation=Orientation.Horizontal,Spacing=3,Margin=new Thickness(4,0,4,0)};
        selectLyrics=StageButton(Symbol("\uE90A",16),"歌词",()=>TogglePanel(false),32);
        selectQueue=StageButton(Symbol("\uE8FD",16),"播放队列",()=>TogglePanel(true),32);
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
        var meter=stageMeter=Meter(stageSeek,playedLine,"播放进度",5);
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
        now.Children.Add(volumeRow);
        now.Children.Add(outputReport);
        stageSeek.ValueChanged+=(_,_)=>{if(!syncingStage && full) transport.SeekTo(stageSeek.Value);};
        transport.Changed+=SyncStage;
        queueRows.ItemTemplate=(DataTemplate)Microsoft.UI.Xaml.Markup.XamlReader.Load(
            "<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'><Grid Height='56'/></DataTemplate>");
        queueRows.ElementPrepared+=(_,args)=>{
            var host=(Grid)args.Element;
            host.Children.Clear();
            if(args.Index>=0 && args.Index<queue.Items.Count && queue.Items[args.Index] is Entry entry)
                BuildQueueRow(host,args.Index,entry);
        };
        queueRows.ElementClearing+=(_,args)=>{
            var host=(Grid)args.Element;
            host.Tag=null;
            host.Children.Clear();
        };
        nextPanel.Content=upNext;
        nextPanel.RequestedTheme=ElementTheme.Dark;
        Grid.SetColumn(nextPanel,2);
        body.Children.Add(nextPanel);
        Grid.SetColumn(emptySong,2);
        emptySong.Foreground=Paint(0xffffff,148);
        emptySong.Visibility=Visibility.Collapsed;
        body.Children.Add(emptySong);
        queue.SelectionChanged+=(_,_)=>{if(full && immersiveQueue && !editing) DrawQueue(true);};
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
        Grid.SetColumnSpan(now,2);
        now.TranslationTransition=QuietMotion()?null:new Vector3Transition{Duration=TimeSpan.FromMilliseconds(365)};
        now.Translation=new Vector3(centered?0:(float)(-w*.25),0,0);
        now.Width=Math.Max(160,Math.Min(w*(centered?.85:.5)-46,(320+102*progress)*scale*(centered?1.12:1)));
        double size=Math.Min(now.Width,Math.Min((238+112*progress)*scale*(centered?1.18:1),Math.Max(78,h-(centered?280:303))));
        double top=Math.Clamp(38+(42-Math.Clamp(600-h,0,50)+20*progress)*scale,12,Math.Max(12,h-size-256));
        cover.Width=cover.Height=size;
        if(centered) top=Math.Max(10,(h-size-256)*.5);
        now.Margin=new Thickness(0,top,0,0);
        title.Margin=new Thickness(0,Math.Clamp(h-top-size-260,12,42*scale),0,0);
        stageMeter.Margin=new Thickness(0,Math.Clamp((h-570)*.09+9,9,26),0,-6);
        volumeRow.Margin=new Thickness(8,Math.Clamp((h-585)*.08,0,17),8,0);
        double right=Math.Max(32,w*.045);
        lyrics.View.Margin=new Thickness(0,88,right,74);
        nextPanel.Margin=new Thickness(22,90,right,82);
        emptySong.Margin=new Thickness(26,0,0,0);
        lyrics.Anchor=Math.Clamp((top+size*.5-88)/Math.Max(1,h-162),.10,.78);
        lyrics.StageFont(Math.Clamp(w*.032,24,46));
        RefreshCapsules();
    }

    void DrawQueue(bool reveal=false)
    {
        upNext.Children.Clear();
        int count=queue.Items.Count;
        double offset=nextPanel.VerticalOffset;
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
        upNext.Children.Add(queueRows);
        queueRows.ItemsSource=new System.Collections.ObjectModel.ObservableCollection<object>(Enumerable.Range(0,count).Cast<object>());
        if(count==0) upNext.Children.Add(Label("队列为空",14));
        int current=queue.SelectedIndex;
        DispatcherQueue.TryEnqueue(()=>{
            if(!full || !immersiveQueue || current!=queue.SelectedIndex) return;
            if(reveal && current>=0 && current<queue.Items.Count && queueRows.IsLoaded && queueRows.ItemsSourceView.Count>current) {
                var row=queueRows.GetOrCreateElement(current);
                row.StartBringIntoView(new BringIntoViewOptions{AnimationDesired=!reduced,VerticalAlignmentRatio=.35});
            } else if(offset>0) nextPanel.ChangeView(null,offset,null,true);
        });
    }

    void ChangeQueueRow(Entry entry,int delta,bool remove)
    {
        int from=queue.Items.IndexOf(entry);
        var current=queue.SelectedItem;
        if(from<0 || (remove && ReferenceEquals(entry,current)) ||
           (!remove && (from+delta<0 || from+delta>=queue.Items.Count))) return;
        editing=true;
        try {
            queue.Items.RemoveAt(from);
            if(!remove) queue.Items.Insert(from+delta,entry);
            queue.SelectedItem=current;
        } finally { editing=false; }
        if(full && immersiveQueue) DrawQueue();
    }

    async void LocalRow(Grid host,Entry entry,TextBlock by,TextBlock duration,Grid line)
    {
        if(entry.Metadata!=null || entry.File is not {} file) return;
        bool Current()=>!stopped && ReferenceEquals(host.Tag,entry);
        try {
            var meta=await file.Properties.GetMusicPropertiesAsync();
            if(!Current()) return;
            if(!string.IsNullOrWhiteSpace(meta.Artist)) by.Text=meta.Artist;
            if(meta.Duration>TimeSpan.Zero) duration.Text=$"{(int)meta.Duration.TotalMinutes}:{meta.Duration.Seconds:00}";
            using var thumb=await file.GetThumbnailAsync(Windows.Storage.FileProperties.ThumbnailMode.MusicView,84);
            if(!Current() || thumb?.Type!=Windows.Storage.FileProperties.ThumbnailType.Image) return;
            var image=new Microsoft.UI.Xaml.Media.Imaging.BitmapImage{DecodePixelWidth=84};
            await image.SetSourceAsync(thumb);
            if(!Current()) return;
            line.Children.RemoveAt(0);
            line.Children.Add(new Border{Width=40,Height=40,CornerRadius=new CornerRadius(5),
                Child=new Image{Source=image,Stretch=Stretch.UniformToFill}});
        } catch(Exception) { /* Metadata is optional and never blocks playback. */ }
    }

    void BuildQueueRow(Grid host,int i,Entry entry)
    {
        bool selected=i==queue.SelectedIndex;
        var line=new Grid{ColumnSpacing=11,Padding=new Thickness(15,7,5,7)};
        line.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(40)});
        line.ColumnDefinitions.Add(new ColumnDefinition());
        line.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        if(entry.Song is {Cover:not null} song) line.Children.Add(Thumb(song,40));
        else if(entry.Metadata!=null && entry.File is {} localFile) line.Children.Add(LocalArt(localFile,40));
        else line.Children.Add(new Border{Width=40,Height=40,CornerRadius=new CornerRadius(8),
            Background=Paint(0xffffff,selected?(byte)52:(byte)20),
            Child=selected?Symbol("\uE8D6",18):new TextBlock{Text=$"{i+1:00}",HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center}});
        var text=new StackPanel{Spacing=3};
        text.Children.Add(Label(entry.Song?.Name??entry.DisplayName,14,true));
        var by=Label(entry.Song?.Artist??entry.Metadata?.Artist??"本地音乐",12);
        by.Opacity=.65;
        text.Children.Add(by);
        Grid.SetColumn(text,1);
        line.Children.Add(text);
        var duration=Label(entry.Song?.Duration??entry.Metadata?.Duration??"",13);
        duration.Opacity=.68;
        Grid.SetColumn(duration,2);
        line.Children.Add(duration);
        var action=Bare(line,entry.DisplayName,()=>{
            if(!queue.Items.Contains(entry)) return;
            if(ReferenceEquals(queue.SelectedItem,entry)) TogglePlayback();
            else queue.SelectedItem=entry;
        });
        action.HorizontalAlignment=HorizontalAlignment.Stretch;
        action.CornerRadius=new CornerRadius(12);
        Feedback(action,1.01f,.975f);
        action.Background=Paint(0xffffff,selected?(byte)38:(byte)0);
        action.Foreground=Paint(0xffffff);
        host.ColumnDefinitions.Clear();
        host.ColumnDefinitions.Add(new ColumnDefinition());
        host.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(36)});
        host.Children.Add(action);
        var menu=new MenuFlyout();
        void Add(string label,Action execute) {
            var item=new MenuFlyoutItem{Text=label};
            item.Click+=(_,_)=>execute();
            menu.Items.Add(item);
        }
        Add(selected?"播放或暂停":"播放",()=>{
            if(!queue.Items.Contains(entry)) return;
            if(ReferenceEquals(queue.SelectedItem,entry)) TogglePlayback(); else queue.SelectedItem=entry;
        });
        if(i>0) Add("上移",()=>ChangeQueueRow(entry,-1,false));
        if(i+1<queue.Items.Count) Add("下移",()=>ChangeQueueRow(entry,1,false));
        if(!selected) Add("从队列移除",()=>ChangeQueueRow(entry,0,true));
        var more=Bare(Symbol("\uE712",15),"队列操作 · "+entry.DisplayName,()=>{});
        more.Width=more.Height=28;
        more.Flyout=menu;
        Grid.SetColumn(more,1);
        host.Children.Add(more);
        host.Tag=entry;
        LocalRow(host,entry,by,duration,line);
    }

    void TogglePanel(bool queueMode)
    {
        bool close=!centered && immersiveQueue==queueMode;
        SwitchPanel(queueMode,true,close);
    }

    void SwitchPanel(bool queueMode,bool animate=true,bool close=false)
    {
        var previous=cover.ActualWidth;
        var changed=centered!=close;
        centered=close;
        if(changed) {
            SizeStage();
            if(previous>0 && !QuietMotion()) {
                var v=ElementCompositionPreview.GetElementVisual(cover);
                v.CenterPoint=new Vector3((float)cover.Width/2,(float)cover.Height/2,0);
                var spring=v.Compositor.CreateSpringVector3Animation();
                spring.Period=TimeSpan.FromMilliseconds(355);
                spring.DampingRatio=.91f;
                spring.InitialValue=new Vector3((float)(previous/cover.Width),(float)(previous/cover.Width),1);
                spring.FinalValue=Vector3.One;
                v.StartAnimation("Scale",spring);
            }
        }
        if(close) queueMode=false;
        immersiveQueue=queueMode;
        if(queueMode) DrawQueue(true); else lyrics.ResumeFocus();
        nextPanel.IsEnabled=queueMode;
        foreach(var item in upNext.Children)
            if(item is Button b) b.IsTabStop=queueMode;
        selectQueue.Background=Paint(0xffffff,queueMode?(byte)55:(byte)0);
        selectLyrics.Background=Paint(0xffffff,queueMode || close?(byte)0:(byte)55);
        emptySong.Visibility=!close && !queueMode && !lyrics.HasText?Visibility.Visible:Visibility.Collapsed;
        nextPanel.Visibility=Visibility.Visible;
        void Move(FrameworkElement view,bool visible,float side)
        {
            view.IsHitTestVisible=visible;
            if(view is Control control) control.IsTabStop=visible;
            AutomationProperties.SetAccessibilityView(view,visible?Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Content:Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
            var v=ElementCompositionPreview.GetElementVisual(view);
            var dest=new Vector3(visible?1:.94f,visible?1:.94f,1);
            v.CenterPoint=new Vector3((float)view.ActualWidth*side,0,0);
            if(!animate || QuietMotion()) {
                v.StopAnimation("Opacity");v.StopAnimation("Scale");
                v.Opacity=visible?1:0;v.Scale=dest;
                return;
            }
            var fade=v.Compositor.CreateScalarKeyFrameAnimation();
            fade.InsertExpressionKeyFrame(0,"this.StartingValue");
            fade.InsertKeyFrame(1,visible?1:0,v.Compositor.CreateCubicBezierEasingFunction(new Vector2(.42f,0),new Vector2(.58f,1)));
            fade.Duration=TimeSpan.FromMilliseconds(180);
            v.StartAnimation("Opacity",fade);
            var spring=v.Compositor.CreateSpringVector3Animation();
            spring.Period=TimeSpan.FromSeconds(2*Math.PI/Math.Sqrt(visible?350:500));
            spring.DampingRatio=visible?1f:.90f;
            spring.FinalValue=dest;
            v.StartAnimation("Scale",spring);
        }
        Move(lyrics.View,!queueMode && !close,0);
        Move(nextPanel,queueMode,1);
    }
}
