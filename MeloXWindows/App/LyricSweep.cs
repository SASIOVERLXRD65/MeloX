using System;
using System.Numerics;
using MeloX.Lyrics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Composition;
using Windows.Foundation;

namespace MeloX;

sealed partial class LyricPane
{
    // Two clipped copies share the same run boundaries, line breaking and font as
    // the base. Only the clipping rectangles change on clock samples.
    sealed class Sweep
    {
        readonly Grid host;
        readonly TextBlock original;
        readonly Run[] spans;
        readonly Word[] timing;
        readonly TextBlock above,live;
        readonly RectangleGeometry upper=new(),edge=new(),halo=new();
        readonly Grid overlay=new(){IsHitTestVisible=false};
        readonly Grid bloom=new(){IsHitTestVisible=false};
        DropShadow? shadow;
        int cached=-1;
        double width,height;
        Rect start,end;
        public Sweep(Grid host,TextBlock text,Word[] words,Run[] runs)
        {
            this.host=host;
            original=text;
            timing=words;
            spans=runs;
            TextBlock Copy(RectangleGeometry clip) {
                var label=new TextBlock{TextWrapping=TextWrapping.Wrap,FontWeight=text.FontWeight,FontSize=text.FontSize,
                    TextAlignment=text.TextAlignment,Foreground=new SolidColorBrush(Microsoft.UI.Colors.White),Clip=clip};
                foreach(var word in words) label.Inlines.Add(new Run{Text=word.Text});
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetAccessibilityView(label,Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
                return label;
            }
            above=Copy(upper);
            live=Copy(edge);
            bloom.Clip=halo;overlay.Children.Add(bloom);
            overlay.Children.Add(above);
            overlay.Children.Add(live);
            host.Children.Add(overlay);
            overlay.Loaded+=Ready;
        }

        void Ready(object sender,RoutedEventArgs args)
        {
            if(shadow!=null) return;
            try {
                var c=ElementCompositionPreview.GetElementVisual(live).Compositor;
                var sprite=c.CreateSpriteVisual();
                sprite.RelativeSizeAdjustment=Vector2.One;
                shadow=c.CreateDropShadow();
                shadow.Color=Microsoft.UI.Colors.White;
                shadow.Mask=live.GetAlphaMask();
                shadow.BlurRadius=14;
                sprite.Shadow=shadow;
                ElementCompositionPreview.SetElementChildVisual(bloom,sprite);
            } catch(Exception) {shadow=null;}
        }

        public void Remove()
        {
            overlay.Loaded-=Ready;
            host.Children.Remove(overlay);
            original.Opacity=1;
            host.Translation=Vector3.Zero;
        }

        public bool Draw(double seconds)
        {
            if(!original.IsLoaded || original.ActualWidth<=0 || original.ActualHeight<=0) return false;
            var (through,index)=Motion.Progress(timing,seconds);
            if(through<0) {original.Opacity=.48;upper.Rect=edge.Rect=default;return false;}
            if(cached!=through || width!=original.ActualWidth || height!=original.ActualHeight) {
                cached=through;
                width=original.ActualWidth;
                height=original.ActualHeight;
                start=spans[through].ContentStart.GetCharacterRect(LogicalDirection.Forward);
                end=spans[through].ContentEnd.GetCharacterRect(LogicalDirection.Backward);
            }
            if(start.Height<=0 || end.Height<=0) return false;
            var word=timing[through];
            double f=index<0?1:Math.Clamp((seconds-word.Start)/Math.Max(.001,word.Duration),0,1);
            double y=start.Y,x=start.X+(end.X-start.X)*f;
            if(end.Y>start.Y+start.Height*.5) {
                double travel=width-start.X+end.X+Math.Max(0,Math.Round((end.Y-start.Y)/start.Height)-1)*width;
                var pos=start.X+travel*f;
                y=Math.Min(end.Y,start.Y+Math.Floor(pos/width)*start.Height);
                x=pos%width;
            }
            double top=Math.Max(0,y);
            upper.Rect=new Rect(0,0,width,top);
            edge.Rect=new Rect(0,top,Math.Clamp(x,0,width),Math.Max(start.Height,end.Height)+1);
            original.Opacity=.45;
            double pulse=index<0?0:Motion.Pulse(word,seconds);
            if(shadow!=null) shadow.Opacity=(float)(.12+.58*pulse);
            halo.Rect=new Rect(Math.Max(0,x-1.7*start.Height),Math.Max(0,top-12),start.Height*2,2*start.Height);
            host.Translation=new Vector3(0,(float)(-3.2*pulse),0);
            return true;
        }
    }

    Sweep? sweep;
    internal int SweepSamples {get;private set;}
    void ResetSweep() {sweep?.Remove();sweep=null;}

    void Cascade(int previous,int selected)
    {
        if(previous<0 || selected<0 || Math.Abs(previous-selected)!=1 || Reduced || stageFont<=0 || browsing || Contrast) return;
        for(int i=Math.Max(0,selected-3);i<=Math.Min(selected+5,View.Items.Count-1);i++) {
            if(View.Items[i] is not StackPanel {IsLoaded:true} row) continue;
            var v=ElementCompositionPreview.GetElementVisual(row);
            ElementCompositionPreview.SetIsTranslationEnabled(row,true);
            var a=v.Compositor.CreateVector3KeyFrameAnimation();
            float dy=(float)(Math.Sign(selected-previous)*Math.Min(26,row.ActualHeight*.22));
            a.InsertExpressionKeyFrame(0,"this.StartingValue");
            a.InsertKeyFrame(.23f,new Vector3(0,dy,0));
            a.InsertKeyFrame(.82f,new Vector3(0,-dy*.04f,0));
            a.InsertKeyFrame(1,Vector3.Zero);
            a.Duration=TimeSpan.FromMilliseconds(315+Math.Abs(i-selected)*41);
            v.StartAnimation("Translation",a);
        }
    }
}
