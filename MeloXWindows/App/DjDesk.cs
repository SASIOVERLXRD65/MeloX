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
    const uint Coral=0xff617c,Ice=0x59d6eb;
    void OpenDj()
    {
        Page(false);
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
        djPanel.Background=Wash(0x211c2c,0x111823);
        var stack=new StackPanel{Spacing=10};
        djPanel.Child=stack;
        var bar=new Grid();
        bar.ColumnDefinitions.Add(new ColumnDefinition());
        bar.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        bar.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        bar.ColumnSpacing=10;
        bar.Children.Add(DeskText("DJ 工作台",22,0xffffff,true));
        djSwitch=Bare("开启自动 DJ","切换自动 DJ",ToggleDj);
        var back=Bare("返回队列","返回播放队列",()=>{Page(false);Highlight("播放队列");});
        int column=1;
        foreach(var button in new[]{back,djSwitch}){
            button.Padding=new Thickness(14,6,14,6);
            button.Foreground=Paint(0xffffff);
            button.Background=button==back?Paint(0xffffff,25):Paint(0xd51948);
            button.CornerRadius=new(18);
            Grid.SetColumn(button,column++);bar.Children.Add(button);
        }
        stack.Children.Add(bar);
        djCards.ColumnDefinitions.Add(new ColumnDefinition());
        djCards.ColumnDefinitions.Add(new ColumnDefinition());
        stack.Children.Add(djCards);
        stack.Children.Add(new Border{Child=djWaves,CornerRadius=new(9)});
        djWaves.SizeChanged+=(_,_)=>PlotDj();
        djInfo.Foreground=Paint(0xf5f3fc);
        djInfo.TextWrapping=TextWrapping.Wrap;
        stack.Children.Add(djInfo);
        var note=DeskText("本地双曲一组   /   原速   /   调性与小节未知",12,0xb7b7c7);
        stack.Children.Add(note);
        sideQueue.SizeChanged+=(_,_)=>{
            bool small=sideQueue.ActualHeight<505;
            djWaves.Height=small?42:78;
            note.Visibility=small?Visibility.Collapsed:Visibility.Visible;
            stack.Spacing=small?5:10;
            RenderDj();
        };
    }

    void RenderDj()
    {
        if(djPanel.Visibility!=Visibility.Visible) return;
        djCards.Children.Clear();
        var selected=queue.SelectedItem as Entry;
        bool same=djA!=null && (selected==djA || (selected==djB && pair is {Dj:true}));
        var a=same?djA:selected;
        var b=same?djB:null;
        if(!same && a!=null && repeat!=Repeat.One && Upcoming() is [var index,..] && index<queue.Items.Count)
            b=queue.Items[index] as Entry;
        var data=same?djData:null;
        void Card(Entry? entry,DjGrid? grid,int column,uint accent){
            bool narrow=sideQueue.ActualWidth<630 || sideQueue.ActualHeight<505;
            int size=narrow?40:66;
            var box=new Grid{Padding=new Thickness(narrow?8:12),Background=Paint(accent,21),CornerRadius=new(12),ColumnSpacing=10};
            box.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            box.ColumnDefinitions.Add(new ColumnDefinition());
            if(entry?.File is {} local) box.Children.Add(LocalArt(local,size));
            else if(entry?.Song is {Cover:not null} song) box.Children.Add(Thumb(song,size));
            var lines=new StackPanel{Spacing=2};
            var name=column==0?"A":"B";
            var state=entry==null?"待选曲":entry==selected?"已选":column==0?"已交接":"待混";
            lines.Children.Add(DeskText($"DECK  {name}    /    {state}",11,accent,true));
            lines.Children.Add(DeskText(entry?.Song?.Name??entry?.DisplayName??"从队列选择曲目",narrow?14:16,0xffffff,true));
            string artist=entry?.Metadata?.Artist??entry?.Song?.Artist??"";
            if(artist.Length>0) lines.Children.Add(DeskText(artist,12,0xc0c1cc));
            string text=grid!=null?PulseLabel(grid):entry==null?"—":entry.File==null?"在线 · 不分析":
                !djEnabled?"未分析":same&&djPending?"分析中…":same?"不可用":"等待选曲";
            lines.Children.Add(DeskText(text,12,accent,true));
            Grid.SetColumn(lines,1);box.Children.Add(lines);
            Grid.SetColumn(box,column);djCards.Children.Add(box);
        }
        Card(a,data?.A,0,Coral);Card(b,data?.B,1,Ice);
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
