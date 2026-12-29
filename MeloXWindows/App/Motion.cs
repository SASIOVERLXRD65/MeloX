using System;
using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;

namespace MeloX;

sealed partial class Desktop
{
    // DesktopHomeQuickActionsView, DesktopMainWindowMetrics and DesktopBottomSeekBar.
    // StartingValue is sampled by the compositor, including during a reversal.
    void ScaleTo(FrameworkElement element,float x,float y,int milliseconds,bool easeOut=false)
    {
        var visual=ElementCompositionPreview.GetElementVisual(element);
        visual.CenterPoint=new Vector3((float)element.ActualWidth/2,(float)element.ActualHeight/2,0);
        var target=new Vector3(x,y,1);
        if(reduced) {
            visual.StopAnimation("Scale");
            visual.Scale=target;
            return;
        }
        var c=visual.Compositor;
        var animation=c.CreateVector3KeyFrameAnimation();
        animation.Duration=TimeSpan.FromMilliseconds(milliseconds);
        animation.InsertExpressionKeyFrame(0,"this.StartingValue");
        animation.InsertKeyFrame(1,target,c.CreateCubicBezierEasingFunction(
            easeOut?Vector2.Zero:new Vector2(.42f,0),new Vector2(.58f,1)));
        visual.StartAnimation("Scale",animation);
    }

    void Feedback(FrameworkElement target,float hover,float pressed)
    {
        void AnimateScale(float value) {
            if(reduced || target is not Button) {ScaleTo(target,value,value,160,true);return;}
            var v=ElementCompositionPreview.GetElementVisual(target);
            v.CenterPoint=new Vector3((float)target.ActualWidth/2,(float)target.ActualHeight/2,0);
            var spring=v.Compositor.CreateSpringVector3Animation();
            spring.DampingRatio=.78f;
            spring.Period=TimeSpan.FromMilliseconds(265);
            spring.FinalValue=new Vector3(value,value,1);
            v.StartAnimation("Scale",spring);
        }
        target.PointerEntered+=(_,_)=>AnimateScale(reduced?1:hover);
        target.PointerExited+=(_,_)=>AnimateScale(1);
        target.AddHandler(UIElement.PointerPressedEvent,new Microsoft.UI.Xaml.Input.PointerEventHandler(
            (_,_)=>AnimateScale(reduced?1:pressed)),true);
        target.AddHandler(UIElement.PointerReleasedEvent,new Microsoft.UI.Xaml.Input.PointerEventHandler(
            (_,e)=>AnimateScale(!reduced && e.Pointer.PointerDeviceType==Microsoft.UI.Input.PointerDeviceType.Mouse?hover:1)),true);
        target.PointerCaptureLost+=(_,_)=>AnimateScale(1);
        target.PointerCanceled+=(_,_)=>AnimateScale(1);
    }

    void MotionBindings()
    {
        foreach(FrameworkElement hero in heroes.Children) Feedback(hero,1.012f,.985f);
        foreach(var button in destinations.Values) Feedback(button,1,.965f);
        foreach(var element in transport.View.Children) {
            if(element is Button button) Feedback(button,1.07f,.91f);
            if(element is StackPanel panel) foreach(Button control in panel.Children) Feedback(control,1.07f,.91f);
        }
        transport.BindScrub((expanded,pressed)=>ScrubMotion(expanded,pressed));
    }

    void ScrubMotion(bool expanded,bool pressed)
        =>ScaleTo(transport.Track,expanded?1:1/.97f,(expanded?3.5f:1)*(pressed?1.14f:1),160,true);

    void Reveal(FrameworkElement panel)
    {
        if(!panel.IsLoaded || panel.Visibility!=Visibility.Visible) return;
        var visual=ElementCompositionPreview.GetElementVisual(panel);
        if(reduced || Windows.System.Power.PowerManager.EnergySaverStatus==Windows.System.Power.EnergySaverStatus.On) {
            visual.StopAnimation("Opacity");
            visual.Opacity=1;
            return;
        }
        var c=visual.Compositor;
        var fade=c.CreateScalarKeyFrameAnimation();
        fade.Duration=TimeSpan.FromMilliseconds(215);
        fade.InsertExpressionKeyFrame(0,"Min(this.StartingValue, 0.72)");
        fade.InsertKeyFrame(1,1,c.CreateCubicBezierEasingFunction(new Vector2(.42f,0),new Vector2(.58f,1)));
        visual.StartAnimation("Opacity",fade);
    }
}
