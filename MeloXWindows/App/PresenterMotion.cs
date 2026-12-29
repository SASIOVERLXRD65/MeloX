using System;
using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;

namespace MeloX;

sealed partial class Desktop
{
    bool QuietMotion()=>reduced || contrastMode ||
        Windows.System.Power.PowerManager.EnergySaverStatus==Windows.System.Power.EnergySaverStatus.On;

    // The OS owns the presenter bounds. Animate the incoming content, never resize the HWND per frame.
    int presentationGeneration;
    void PresentMotion()
    {
        var generation=++presentationGeneration;
        var surface=mini?(FrameworkElement)compact:body;
        var visual=ElementCompositionPreview.GetElementVisual(surface);
        var quiet=QuietMotion();
        visual.StopAnimation("Opacity");
        visual.StopAnimation("Scale");
        visual.Scale=Vector3.One;
        visual.Opacity=quiet?1:.65f;
        if(quiet) return;
        DispatcherQueue.TryEnqueue(()=>{
            if(stopped || generation!=presentationGeneration) return;
            visual.Opacity=1;
            if(QuietMotion()) return;
            visual.CenterPoint=new Vector3((float)surface.ActualWidth*.5f,(float)surface.ActualHeight*.78f,0);
            var c=visual.Compositor;
            var ease=c.CreateCubicBezierEasingFunction(new Vector2(.42f,0),new Vector2(.58f,1));
            var fade=c.CreateScalarKeyFrameAnimation();
            fade.InsertKeyFrame(0,.65f);
            fade.InsertKeyFrame(1,1,ease);
            fade.Duration=TimeSpan.FromMilliseconds(180);
            visual.StartAnimation("Opacity",fade);
            float start=full?.91f:mini?.95f:1.035f;
            var resize=c.CreateVector3KeyFrameAnimation();
            resize.InsertKeyFrame(0,new Vector3(start,start,1));
            resize.InsertKeyFrame(1,Vector3.One,c.CreateCubicBezierEasingFunction(new Vector2(.18f,.82f),new Vector2(.24f,1)));
            resize.Duration=TimeSpan.FromMilliseconds(full?480:300);
            visual.StartAnimation("Scale",resize);
        });
    }
}
