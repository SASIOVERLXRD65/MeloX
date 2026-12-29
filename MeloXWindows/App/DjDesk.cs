using System;
using System.Linq;
using MeloX.Audio;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Shapes;

namespace MeloX;

sealed partial class Desktop
{
    StackPanel queueHeading=null!;
    readonly Grid djCards=new(){ColumnSpacing=10};
    readonly Canvas djWaves=new(){Height=78,Background=Paint(0x090b11)};
    Entry? djA,djB;
    DjResult? djData;
    const uint Coral=0xff617c,Ice=0xb59afa;
    readonly Viewbox djCover=new(){Width=150,Height=150};
    readonly Slider djVolume=new(){Minimum=0,Maximum=1,StepFrequency=.01,Opacity=0};
    Entry? centerEntry;
    bool djOpen;
    readonly TextBlock djError=DeskText("",12,0xff9fac);
    Grid normalQueueHost=null!;
    readonly Border studio=new(){Background=Wash(0x19121c,0x08090e,0x131022),RequestedTheme=ElementTheme.Dark};
    void ExitDj()
    {
        if(!djOpen) return;
        djOpen=false;
        studio.Child=null;
        root.Children.Remove(studio);
        normalQueueHost.Children.Insert(1,sideQueue);
        djPanel.Visibility=Visibility.Collapsed;
        queueHeading.Visibility=body.Visibility=bar.Visibility=transport.View.Visibility=Visibility.Visible;
        LayoutPlayer();
        Highlight("播放队列");
        Drag();
        RefreshSideQueue(true);
    }
    void OpenDj()
    {
        if(djOpen) return;
        Page(false);
        djOpen=true;
        djVolume.Value=transport.Volume;
        djQuiet=QuietMotion();
        normalQueueHost=(Grid)sideQueue.Parent;
        normalQueueHost.Children.Remove(sideQueue);
        studio.Child=sideQueue;
        Grid.SetRowSpan(studio,3);
        Canvas.SetZIndex(studio,12);
        root.Children.Add(studio);
        input.ClearRegionRects(Microsoft.UI.Input.NonClientRegionKind.Caption);
        body.Visibility=transport.View.Visibility=bar.Visibility=Visibility.Collapsed;
        searchBar.Visibility=queueHeading.Visibility=Visibility.Collapsed;
        djPanel.Visibility=Visibility.Visible;
        RenderDj();
    }
    void ClearDjView()
    {
        djA=djB=null;djData=null;
        RenderDj();
    }
    static TextBlock DeskText(string title,int size,uint color,bool bold=false)
    {
        var label=Label(title,size,bold);label.Foreground=Paint(color);
        return label;
    }
    void SetupDj()
    {
        djPanel.Background=Paint(0x000000,0);
        djPanel.Padding=new Thickness(0);
        var stack=new StackPanel{Spacing=10};
        djPanel.Child=stack;
        var header=new Grid{ColumnSpacing=14};
        header.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        Button Pill(string text,Action run){
            var b=Bare(text,text,run);
            b.Padding=new Thickness(14,6,14,6);
            b.Foreground=Paint(0xffffff);
            b.Background=Paint(0xffffff,22);
            b.CornerRadius=new(18);
            return b;
        }
        var back=Pill("‹   返回    Esc",ExitDj);
        header.Children.Add(back);
        var brand=DeskText("MeloX    /    DJ 工作台",18,0xffffff,true);
        brand.TextAlignment=TextAlignment.Center;
        Grid.SetColumn(brand,1);header.Children.Add(brand);
        var library=Pill("本地音乐",()=>{ExitDj();Highlight("本地音乐");_=LocalMusic();});
        Grid.SetColumn(library,2);header.Children.Add(library);
        stack.Children.Add(header);
        stack.Children.Add(new Border{Child=djWaves,CornerRadius=new(10)});
        djWaves.SizeChanged+=(_,_)=>PlotDj();
        djCards.ColumnDefinitions.Add(new ColumnDefinition());
        djCards.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        djCards.ColumnDefinitions.Add(new ColumnDefinition());
        BuildDeck(0,Coral);BuildDeck(1,Ice);
        var mix=new StackPanel{Spacing=12,VerticalAlignment=VerticalAlignment.Center,MaxWidth=300};
        Grid.SetColumn(mix,1);djCards.Children.Add(mix);
        djSwitch=Pill("开启自动 DJ",ToggleDj);
        djSwitch.Background=Wash(0xc51f45,0x91376f);
        djSwitch.HorizontalAlignment=HorizontalAlignment.Center;
        mix.Children.Add(djCover);
        var options=new StackPanel{Orientation=Orientation.Horizontal,Spacing=10,HorizontalAlignment=HorizontalAlignment.Center};
        options.Children.Add(djClock);options.Children.Add(djSwitch);
        djInfo.Foreground=Paint(0xf1edf6);djInfo.FontSize=14;
        djInfo.TextWrapping=TextWrapping.Wrap;djInfo.TextAlignment=TextAlignment.Center;

        djError.TextAlignment=TextAlignment.Center;
        djError.TextWrapping=TextWrapping.Wrap;
        djError.MaxLines=2;
        djError.Visibility=Visibility.Collapsed;

        djClock.TextAlignment=TextAlignment.Center;
        djClock.FontSize=15;
        var controls=new StackPanel{HorizontalAlignment=HorizontalAlignment.Center,Orientation=Orientation.Horizontal,Spacing=10};
        controls.Children.Add(StageButton(new TransportMark(-1,21).View,"上一首",()=>Next(-1),40));
        controls.Children.Add(StageButton(djPlay.View,"播放或暂停",TogglePlayback,50));
        controls.Children.Add(StageButton(new TransportMark(1,21).View,"下一首",()=>Next(1),40));
        mix.Children.Add(controls);
        mix.Children.Add(options);
        mix.Children.Add(djInfo);
        mix.Children.Add(djError);
        var sound=new Grid{ColumnSpacing=12,MaxWidth=215};
        sound.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        sound.ColumnDefinitions.Add(new ColumnDefinition());
        sound.Children.Add(Symbol("\uE767",14));
        var meter=Meter(djVolume,new Border(),"DJ 音量",4);
        Grid.SetColumn(meter,1);sound.Children.Add(meter);
        djVolume.ValueChanged+=(_,_)=>{if(djOpen) transport.Volume=djVolume.Value;};
        mix.Children.Add(sound);
        var note=DeskText("两首一组 · 原速 · 调性与小节未知",12,0xada7bc);
        note.TextAlignment=TextAlignment.Center;
        mix.Children.Add(note);
        stack.Children.Add(djCards);
        stack.Children.Add(DeskText("播放队列",16,0xe6e2ee,true));
        studio.SizeChanged+=(_,_)=>{
            bool small=studio.ActualHeight<665;
            double pad=Math.Clamp(studio.ActualWidth*.05,12,95);
            studio.Padding=new Thickness(pad,small?10:20,pad,8);
            djWaves.Height=small?46:Math.Clamp(studio.ActualHeight*.11,60,110);
            double size=Math.Clamp(Math.Min(studio.ActualWidth*.272,studio.ActualHeight*.36),96,410);
            foreach(var v in turntables) v.Width=v.Height=size;
            djCover.Width=djCover.Height=Math.Clamp(Math.Min(size*.74,studio.ActualHeight*.23),88,240);
            stack.Spacing=small?5:10;mix.Spacing=small?3:6;
            note.Visibility=small?Visibility.Collapsed:Visibility.Visible;

        };
    }

    void RenderDj()
    {
        if(djPanel.Visibility!=Visibility.Visible) return;

        var selected=queue.SelectedItem as Entry;
        if(centerEntry!=selected || djCover.Child==null){
            centerEntry=selected;
            Border cover=selected?.File is {} file?LocalArt(file,320):new Border{Width=320,Height=320,
                Background=Wash(0x492d46,0x191625),Child=selected?.Song is {Cover:not null} song?CoverImage(song,640):Symbol("\uE8D6",54)};
            cover.CornerRadius=new(28);
            djCover.Child=cover;
        }
        bool same=djA!=null && (selected==djA || (selected==djB && pair is {Dj:true}));
        var a=same?djA:selected;
        var b=same?djB:null;
        if(!same && a!=null && repeat!=Repeat.One && Upcoming() is [var index,..] && index<queue.Items.Count)
            b=queue.Items[index] as Entry;
        var data=same?djData:null;
        leftSlot=a;rightSlot=b;
        FillDeck(0,a,data?.A,same);FillDeck(1,b,data?.B,same);
        PlotDj();
    }
    void PlotDj()
    {
        djWaves.Children.Clear();
        double width=djWaves.ActualWidth,height=djWaves.Height;
        if(width<1) return;
        if(djData?.Left is not {} x || djData.Right is not {} y || (queue.SelectedItem!=djA && queue.SelectedItem!=djB)){
            var empty=DeskText(djPending?"正在提取节拍…":"分析完成后显示交叠区波形",12,0xa1a0b1);
            Canvas.SetLeft(empty,12);Canvas.SetTop(empty,height/2-9);djWaves.Children.Add(empty);
            return;
        }
        double peak=Math.Max(.001f,Math.Max(x.Peaks.Max(),y.Peaks.Max()));
        void Trace(DjPreview trace,double center,uint color){
            var brush=Paint(color);
            int n=trace.Peaks.Length;
            for(int i=0;i<n;i++){
                double h=trace.Peaks[i]/peak*height*.44;
                if(h==0) continue;
                var bar=new Rectangle{Width=Math.Max(1,width/n-.55),Height=h,Fill=brush};
                Canvas.SetTop(bar,center-h/2);Canvas.SetLeft(bar,i*width/n);djWaves.Children.Add(bar);
            }
            foreach(double beat in trace.Beats){
                var tick=new Rectangle{Width=1,Height=height*.48,Fill=Paint(0xffffff,120)};
                Canvas.SetLeft(tick,beat*(width-1));Canvas.SetTop(tick,center-height*.24);djWaves.Children.Add(tick);
            }
        }
        Trace(x,height*.25,Coral);Trace(y,height*.75,Ice);
    }
}
