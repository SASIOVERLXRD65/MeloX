using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

namespace MeloX;

// Original rounded geometry in a 40-unit square. Direction -1 / 0 / 1.
// The button owns the hit target and accessibility name, never the paths.
sealed class TransportMark
{
    public readonly Grid View;
    readonly SolidColorBrush ink=new(Microsoft.UI.Colors.White);
    readonly Grid triangle=new(),bars=new();
    public System.Func<bool>? Quiet;
    bool pause;
    public bool Pause {
        get=>pause;
        set {
            bool animate=value!=pause && View.IsLoaded && Quiet?.Invoke()==false;
            pause=value;
            triangle.Visibility=value?Visibility.Collapsed:Visibility.Visible;
            bars.Visibility=value?Visibility.Visible:Visibility.Collapsed;
            var visual=Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(View);
            if(!animate) {visual.StopAnimation("Scale");visual.Scale=System.Numerics.Vector3.One;return;}
            visual.CenterPoint=new System.Numerics.Vector3((float)View.Width/2,(float)View.Height/2,0);
            var pop=visual.Compositor.CreateVector3KeyFrameAnimation();
            pop.InsertKeyFrame(0,new System.Numerics.Vector3(.8f,.8f,1));
            pop.InsertKeyFrame(.65f,new System.Numerics.Vector3(1.055f,1.055f,1));
            pop.InsertKeyFrame(1,System.Numerics.Vector3.One);
            pop.Duration=System.TimeSpan.FromMilliseconds(180);
            visual.StartAnimation("Scale",pop);
        }
    }
    public void Tone(bool dark)=>ink.Color=dark?Microsoft.UI.Colors.White:Microsoft.UI.Colors.Black;

    public TransportMark(int direction,double size)
    {
        View=new Grid{Width=size,Height=size,IsHitTestVisible=false};
        var canvas=new Grid{Width=40,Height=40};
        View.Children.Add(new Viewbox{Child=canvas});
        canvas.Children.Add(triangle);
        if(direction==0) {
            Add(6,29,35,false);
            canvas.Children.Add(bars);
            foreach(int x in new[]{6,23})
                bars.Children.Add(new Rectangle{Width=11,Height=34,RadiusX=3.5,RadiusY=3.5,Fill=ink,
                    HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(x,0,0,0)});
            Pause=false;
        } else {
            Add(.6,20,27,direction<0);
            Add(19.4,20,27,direction<0);
        }
    }

    void Add(double x,double width,double height,bool mirror)
    {
        Point P(double u,double v)=>new(mirror?40-x-u*width:x+u*width,20+(v-.5)*height);
        var f=new PathFigure{Segments=new PathSegmentCollection(),StartPoint=P(0,.125),IsClosed=true,IsFilled=true};
        void Line(double a,double b)=>f.Segments.Add(new LineSegment{Point=P(a,b)});
        void Curve(double a,double b,double c,double d,double e,double g)=>
            f.Segments.Add(new BezierSegment{Point1=P(a,b),Point2=P(c,d),Point3=P(e,g)});
        Curve(0,.015,.092,-.022,.20,.038);
        Line(.933,.419);
        Curve(1.027,.466,1.027,.534,.933,.581);
        Line(.20,.962);
        Curve(.092,1.022,0,.985,0,.875);
        var geometry=new PathGeometry{Figures=new PathFigureCollection()};
        geometry.Figures.Add(f);
        triangle.Children.Add(new Path{Data=geometry,Fill=ink,Stretch=Stretch.None});
    }
}
