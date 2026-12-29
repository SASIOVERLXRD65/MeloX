using System;
using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using MeloX.Lyrics;

namespace MeloX;

sealed partial class LyricPane
{
    readonly FocusScroll follow=new();
    readonly Border before=new(),after=new();
    ScrollViewer? scroller;
    long previousFrame;
    bool pressed,reduced;
    long started,lastRetry;
    double fraction=FocusScroll.Default;

    public bool Reduced {
        get=>reduced;
        set {
            if(reduced==value) return;
            reduced=value;ResetSweep();lastTime=double.NaN;
            DepthNear(active);
            if(active>=0) {
                var row=(StackPanel)View.Items[active];
                Emphasize(row,true);
                row.Children[0].Translation=System.Numerics.Vector3.Zero;
            }
            RequestFocus();
        }
    }

    public double Anchor {
        get=>fraction;
        set {fraction=Math.Clamp(value,FocusScroll.Minimum,FocusScroll.Maximum);ResizeInsets();}
    }

    void SetupScroll()
    {
        before.Child=countdown;
        countdown.VerticalAlignment=VerticalAlignment.Bottom;
        View.Header=before;
        View.Footer=after;
        View.Loaded+=(_,_)=>{scroller=FindViewer(View);ResizeInsets();};
        View.Unloaded+=(_,_)=>{scroller=null;pressed=false;};
        View.SizeChanged+=(_,_)=>ResizeInsets();
        View.AddHandler(UIElement.PointerWheelChangedEvent,new PointerEventHandler((_,_)=>Browse()),true);
        View.AddHandler(UIElement.PointerPressedEvent,new PointerEventHandler((_,_)=>{pressed=true;Browse();}),true);
        PointerEventHandler release=(_,_)=>{if(pressed){pressed=false;Browse();}};
        View.AddHandler(UIElement.PointerReleasedEvent,release,true);
        View.AddHandler(UIElement.PointerExitedEvent,release,true);
        View.AddHandler(UIElement.PointerCanceledEvent,release,true);
        View.AddHandler(UIElement.PointerCaptureLostEvent,release,true);
        View.AddHandler(UIElement.PointerMovedEvent,new PointerEventHandler((_,e)=>{
            if(pressed && !e.Pointer.IsInContact) release(View,e);
        }),true);
        View.AddHandler(UIElement.KeyDownEvent,new KeyEventHandler((_,e)=>{
            if(e.Key is Windows.System.VirtualKey.Up or Windows.System.VirtualKey.Down or
                Windows.System.VirtualKey.PageDown or Windows.System.VirtualKey.PageUp or
                Windows.System.VirtualKey.Home or Windows.System.VirtualKey.End) Browse();
        }),true);
    }

    static ScrollViewer? FindViewer(DependencyObject node)
    {
        if(node is ScrollViewer sv) return sv;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)
            if(FindViewer(VisualTreeHelper.GetChild(node,i)) is {} child) return child;
        return null;
    }

    void ResizeInsets()
    {
        bool scrolling=View.Items.Count>4;
        before.Height=scrolling?View.ActualHeight*fraction:double.NaN;
        after.Height=scrolling?View.ActualHeight*(1-fraction):0;
        RequestFocus();
    }

    internal void Browse()
    {
        if(!browsing) {browsing=true;DepthNear(active);}
        follow.Browse(Environment.TickCount64);
        previousFrame=0;
        started=lastRetry=0;
    }

    void RequestFocus()
    {
        started=lastRetry=0;
        follow.Request();
    }

    public void ResumeFocus()
    {
        pressed=false;
        started=lastRetry=0;
        browsing=false;
        DepthNear(active);
        follow.Seek();
    }

    public double? FocusError()
    {
        if(active<0 || scroller==null || View.ContainerFromIndex(active) is not FrameworkElement row ||
            row.ActualHeight<=0 || scroller.ViewportHeight<=0) return null;
        double top=row.TransformToVisual(scroller).TransformPoint(default).Y;
        var line=current!.Lines[active];
        double progress=(lastTime-line.Start)/Math.Max(.1,line.Duration);
        return FocusScroll.Target(scroller.VerticalOffset,top,row.ActualHeight,scroller.ViewportHeight,
            scroller.ExtentHeight,fraction,progress)-scroller.VerticalOffset;
    }

    public void FollowFrame()
    {
        if(browsing && !pressed && follow.Ready(Environment.TickCount64)) {browsing=false;DepthNear(active);}
        if(pressed || active<0 || !follow.Ready(Environment.TickCount64) || View.Visibility!=Visibility.Visible ||
            !View.IsLoaded || View.ActualHeight<=0) return;
        scroller??=FindViewer(View);
        if(scroller==null) return;
        long now=Stopwatch.GetTimestamp();
        if(started==0) started=now;
        if(Stopwatch.GetElapsedTime(started,now).TotalSeconds>2) {
            previousFrame=0;
            follow.Settle();
            return;
        }
        var error=FocusError();
        if(error==null) {
            if(lastRetry==0 || Stopwatch.GetElapsedTime(lastRetry,now).TotalMilliseconds>=120) {
                lastRetry=now;
                View.ScrollIntoView(View.Items[active]);
            }
            return;
        }
        double actual=scroller.VerticalOffset;
        if(previousFrame==0 && !reduced) {previousFrame=now;return;}
        double dt=Stopwatch.GetElapsedTime(previousFrame,now).TotalSeconds;
        previousFrame=now;
        if(Math.Abs(error.Value)<1) {
            follow.Settle();
            previousFrame=0;
            return;
        }
        double next=FocusScroll.Step(actual,actual+error.Value,dt,reduced);
        if(!reduced && Math.Abs(next-actual)<.5) {
            previousFrame=now-(long)(dt*Stopwatch.Frequency);
            return;
        }
        scroller.ChangeView(null,next,null,true);
    }
}
