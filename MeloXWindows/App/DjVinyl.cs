using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Media.Playback;

namespace MeloX;

sealed partial class Desktop
{
    readonly RotateTransform[] spindle={new(){CenterX=150,CenterY=150},new(){CenterX=150,CenterY=150}};
    readonly TransportMark djPlay=new(0,28);
    readonly TextBlock djClock=DeskText("0:00",16,0xffffff,true);
    readonly Grid[] labelHubs={new(),new()};
    readonly Viewbox[] turntables={new(){Width=200,Height=200},new(){Width=200,Height=200}};
    readonly TextBlock[] djNames=new TextBlock[2],djArtists=new TextBlock[2],djBpms=new TextBlock[2],djSlot=new TextBlock[2];
    readonly Entry?[] sleeves=new Entry?[2];
    Entry? leftSlot,rightSlot;

    void BuildDeck(int side,uint accent)
    {
        var table=turntables[side];
        var disc=new Grid{Width=300,Height=300};
        table.Child=disc;
        void Ring(double size,uint color,byte alpha,double thickness=1){
            disc.Children.Add(new Ellipse{Width=size,Height=size,Stroke=Paint(color,alpha),StrokeThickness=thickness});
        }
        disc.Children.Add(new Ellipse{Fill=Wash(0x3c3841,0x09090c,0x292832,0x090a0e)});
        Ring(299,accent,135,2);Ring(292,0x070709,255,6);
        for(int i=0;i<60;i++) Ring(282-i*2.65,i%3==0?0xffffffu:0x000000u,(byte)(i%3==0?21:105),.9);
        foreach(int angle in new[]{-38,142}){
            var sheen=new LinearGradientBrush{StartPoint=new(.36,.1),EndPoint=new(.64,.1)};
            foreach(var v in new[]{(0d,0),(.42,28),(.5,36),(1d,0)})
                sheen.GradientStops.Add(new GradientStop{Color=Ink(0xf5edf7,(byte)v.Item2),Offset=v.Item1});
            var wedge=new Polygon{Points=new PointCollection{new(110,16),new(149,5),new(190,16),new(150,150)},
                Fill=sheen,RenderTransform=new RotateTransform{CenterX=150,CenterY=150,Angle=angle}};
            disc.Children.Add(wedge);
        }
        Ring(117,0xffffff,40);Ring(111,accent,165,2);
        var rotor=new Grid{Width=300,Height=300,RenderTransform=spindle[side]};
        disc.Children.Add(rotor);
        var hub=labelHubs[side];
        hub.Width=hub.Height=104;
        hub.CornerRadius=new(52);
        hub.Background=Wash(accent,side==0?0x521829u:0x352360u);
        rotor.Children.Add(hub);
        rotor.Children.Add(new Border{Background=Paint(0xffffff,224),CornerRadius=new(2),Width=4,Height=15,
            VerticalAlignment=VerticalAlignment.Top,Margin=new Thickness(0,14,0,0)});
        rotor.Children.Add(new Ellipse{Width=13,Height=13,Fill=Paint(0x09090d),Stroke=Paint(0xffffff,120)});
        var card=new StackPanel{Spacing=3,VerticalAlignment=VerticalAlignment.Center};
        TextBlock Caption(int size,uint color,bool bold=false){
            var label=DeskText("",size,color,bold);
            label.TextAlignment=TextAlignment.Center;
            card.Children.Add(label);
            return label;
        }
        djSlot[side]=Caption(12,accent,true);
        card.Children.Add(table);
        djNames[side]=Caption(17,0xffffff,true);
        djArtists[side]=Caption(12,0xbdb8c7);
        djBpms[side]=Caption(14,accent,true);
        Grid.SetColumn(card,side*2);djCards.Children.Add(card);
    }

    void FillDeck(int side,Entry? entry,MeloX.Audio.DjGrid? grid,bool same)
    {
        string state=entry==null?"待选曲":entry==queue.SelectedItem?"已选":side==0?"已交接":"待混";
        djSlot[side].Text=$"DECK  {(side==0?"A":"B")}    /    {state}";
        djNames[side].Text=entry?.Song?.Name??entry?.DisplayName??"从队列选择曲目";
        djArtists[side].Text=entry?.Metadata?.Artist??entry?.Song?.Artist??"";
        djArtists[side].Visibility=djArtists[side].Text==""?Visibility.Collapsed:Visibility.Visible;
        djBpms[side].Text=grid!=null?PulseLabel(grid):entry==null?"—":entry.File==null?"在线 · 不分析":
            !djEnabled?"未分析":same&&djPending?"分析中…":same?"不可用":"等待选曲";
        var hub=labelHubs[side];
        if(sleeves[side]==entry && hub.Children.Count>0) return;
        sleeves[side]=entry;
        hub.Children.Clear();
        if(entry?.File is {} file) hub.Children.Add(LocalArt(file,104));
        else if(entry?.Song is {Cover:not null} song) hub.Children.Add(Thumb(song,104));
        else hub.Children.Add(DeskText(side==0?"A":"B",23,0xffffff,true));
        spindle[side].Angle=0;
    }

    bool djQuiet;
    int djSecond=-1;
    void SpinDj()
    {
        ReapSleeve();
        bool loaded=media.IsValueCreated && active!=null;
        bool running=loaded && player.PlaybackSession.PlaybackState==MediaPlaybackState.Playing;
        if(djPlay.Pause!=running) djPlay.Pause=running;
        double time=loaded?player.PlaybackSession.Position.TotalSeconds:0;
        double local=TrackSeconds(time);
        if(loaded && pair is {Dj:true} current && djData?.Plan is {} transition){
            var lead=DominantSleeve(current.First,current.Second,transition,time);
            if(lead!=centerEntry) SyncSleeve(lead);
            local=current.Timeline.LocalSeconds(time,lead==current.Second);
        }
        int second=(int)local;
        if(second!=djSecond){djQuiet=QuietMotion();djSecond=second;djClock.Text=$"{second/60}:{second%60:00}";}
        if(!running || djQuiet) return;
        // 33 1/3 rpm. The B platter remains still until the first audible B frame.
        if(pair is {Dj:true} p && djData?.Plan is {} plan){
            spindle[0].Angle=(Math.Min(time,p.Timeline.Boundary/1e7)*200)%360;
            spindle[1].Angle=(Math.Max(0,time-plan.Start)*200)%360;
        } else if(currentTrack==leftSlot) spindle[0].Angle=(time*200)%360;
        else if(currentTrack==rightSlot) spindle[1].Angle=(time*200)%360;
    }
}
