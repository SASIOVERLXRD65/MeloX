using System;
using System.Numerics;
using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using MeloX.Audio;

namespace MeloX;

sealed partial class Desktop
{
    readonly Grid sleevesHost=new();
    StackPanel? frontSleeve;
    Viewbox djCover=new();
    int sleeveChanges;
    long slideStarted;
    // Reap only from the existing presentation tick. No late compositor
    // callbacks into a removed visual tree or closing dispatcher.
    void ReapSleeve(bool all=false)
    {
        if(all){
            sleevesHost.Children.Clear();
            centerEntry=null;
            frontSleeve=null;
        }else if(slideStarted!=0 && Stopwatch.GetElapsedTime(slideStarted).TotalMilliseconds>=350){
            while(sleevesHost.Children.Count>1) sleevesHost.Children.RemoveAt(0);
        }else return;
        slideStarted=0;
    }

    // All current DJ plans use symmetric gains at unity speed. Presentation
    // time, not buffer generation or animation completion, owns the sleeve.
    static Entry DominantSleeve(Entry a,Entry b,MixPlan plan,double time)=>
        time>=plan.Start+plan.Duration*.5?b:a;

    void SyncSleeve(Entry? entry)
    {
        if(centerEntry==entry && frontSleeve!=null) return;
        var previous=frontSleeve;
        bool animate=centerEntry!=null && entry!=null && previous!=null && sleevesHost.IsLoaded && !QuietMotion();
        bool reverse=entry==leftSlot && centerEntry==rightSlot;
        centerEntry=entry;
        sleeveChanges++;
        while(sleevesHost.Children.Count>1) sleevesHost.Children.RemoveAt(0);
        if(!animate) sleevesHost.Children.Clear();
        Border cover=entry?.File is {} file?LocalArt(file,320):new Border{Width=320,Height=320,
            Background=Wash(0x492d46,0x191625),Child=entry?.Song is {Cover:not null} song?CoverImage(song,640):Symbol("\uE8D6",54)};
        cover.CornerRadius=new(28);
        var size=djCover.Width>0?djCover.Width:150;
        djCover=new Viewbox{Width=size,Height=size,Child=cover};
        var caption=DeskText(entry?.Song?.Name??entry?.DisplayName??"选择起始曲目",14,0xfaf7fd,true);
        caption.TextAlignment=TextAlignment.Center;
        var incoming=frontSleeve=new StackPanel{Spacing=4};
        incoming.Children.Add(djCover);
        incoming.Children.Add(caption);
        sleevesHost.Children.Add(incoming);
        if(!animate) return;
        var compositor=ElementCompositionPreview.GetElementVisual(sleevesHost).Compositor;

        var ease=compositor.CreateCubicBezierEasingFunction(new(.22f,.68f),new(.23f,1));
        var shift=new Vector3((float)size*(reverse?-.32f:.32f),0,0);
        void Move(StackPanel face,bool enter)
        {
            ElementCompositionPreview.SetIsTranslationEnabled(face,true);
            var visual=ElementCompositionPreview.GetElementVisual(face);
            var slide=compositor.CreateVector3KeyFrameAnimation();
            var fade=compositor.CreateScalarKeyFrameAnimation();
            slide.Duration=fade.Duration=TimeSpan.FromMilliseconds(335);
            if(enter){
                slide.InsertKeyFrame(0,shift);fade.InsertKeyFrame(0,0);
            }else{
                slide.InsertExpressionKeyFrame(0,"this.StartingValue");
                fade.InsertExpressionKeyFrame(0,"this.StartingValue");
            }
            slide.InsertKeyFrame(1,enter?Vector3.Zero:-shift,ease);
            fade.InsertKeyFrame(1,enter?1:0,ease);
            visual.StartAnimation("Translation",slide);
            visual.StartAnimation("Opacity",fade);
        }
        Move(previous!,false);Move(incoming,true);
        slideStarted=Stopwatch.GetTimestamp();
    }
}
