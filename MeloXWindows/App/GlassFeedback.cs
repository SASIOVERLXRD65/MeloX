using System;
using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace MeloX;

sealed partial class Desktop
{
    readonly Border glint=new(){Width=140,Height=54,HorizontalAlignment=HorizontalAlignment.Left,
        IsHitTestVisible=false,Opacity=0};
    Microsoft.UI.Composition.SpringVector3NaturalMotionAnimation? movement;
    uint? glassPointer;
    double glintX;

    void BindGlint()
    {
        var bar=transport.View;
        var radial=new RadialGradientBrush();
        radial.GradientStops.Add(new GradientStop{Color=Ink(0xffffff,55),Offset=0});
        radial.GradientStops.Add(new GradientStop{Color=Ink(0xffffff,0),Offset=1});
        glint.Background=radial;
        Grid.SetColumnSpan(glint,5);
        bar.Children.Insert(1,glint);
        void Bind(RoutedEvent evt,PointerEventHandler handler)=>bar.AddHandler(evt,handler,true);
        Bind(UIElement.PointerPressedEvent,(_,e)=>Glint(e.Pointer.PointerId,e.GetCurrentPoint(bar).Position.X,true));
        Bind(UIElement.PointerMovedEvent,(_,e)=>Glint(e.Pointer.PointerId,e.GetCurrentPoint(bar).Position.X,false));
        PointerEventHandler stop=(_,e)=>ResetGlint(e.Pointer.PointerId);
        Bind(UIElement.PointerReleasedEvent,stop);
        Bind(UIElement.PointerCaptureLostEvent,stop);
        Bind(UIElement.PointerCanceledEvent,stop);
        bar.PointerExited+=stop;
        bar.SizeChanged+=(_,_)=>ResetGlint(glassPointer);
        Activated+=(_,e)=>{if(e.WindowActivationState==WindowActivationState.Deactivated) ResetGlint(glassPointer);};
    }

    void Glint(uint id,double x,bool down)
    {
        if(reduced || !glassOn || contrastMode || !double.IsFinite(x)) return;
        if(down && glassPointer==null) glassPointer=id;
        if(glassPointer!=id) return;
        glintX=Math.Clamp(x,0,transport.View.ActualWidth);
        glint.Opacity=1;
        var v=ElementCompositionPreview.GetElementVisual(glint);
        var destination=new Vector3((float)glintX-80,0,0);
        if(down) {
            if(movement!=null) glint.StopAnimation(movement);
            glint.Translation=destination;
            ScaleTo(transport.View,1.008f,1.04f,160,true);
        } else {
            var spring=movement??=v.Compositor.CreateSpringVector3Animation();
            spring.DampingRatio=.5f;
            spring.Period=TimeSpan.FromSeconds(2*Math.PI/Math.Sqrt(300));
            spring.FinalValue=destination;
            spring.Target="Translation";
            glint.StartAnimation(spring);
        }
    }

    void ResetGlint(uint? id)
    {
        if(glassPointer==null || id!=glassPointer) return;
        glassPointer=null;
        glint.Opacity=0;
        if(movement!=null) glint.StopAnimation(movement);
        glint.Translation=Vector3.Zero;
        ScaleTo(transport.View,1,1,160,true);
    }
}
