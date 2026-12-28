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
    bool pause;
    public bool Pause {
        get=>pause;
        set {
            pause=value;
            triangle.Visibility=value?Visibility.Collapsed:Visibility.Visible;
            bars.Visibility=value?Visibility.Visible:Visibility.Collapsed;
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
            Add(1,19.7,25,direction<0);
            Add(19.3,19.7,25,direction<0);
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
