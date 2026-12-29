using System;
using MeloX.Audio;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.System;

namespace MeloX;

sealed partial class Desktop
{
    // MeloX/Features/Player/NowPlaying/ShufflePreferencesSheet.swift @ 8b75caf0
    sealed class ShufflePad
    {
        internal readonly StackPanel Panel=new(){Width=286,Spacing=10,RequestedTheme=ElementTheme.Dark,Background=Paint(0x151519)};
        internal readonly Button[] Choices=new Button[3];
        internal readonly Button Apply;
        internal readonly Canvas Plane=new(){Height=190,Background=Paint(0,0)};
        readonly Border dot=new(){Width=40,Height=40,CornerRadius=new(20),Background=Paint(0xff375f,54),
            Child=new Border{Width=22,Height=22,CornerRadius=new(11),Background=Paint(0xff375f),BorderBrush=Paint(0xffffff),BorderThickness=new(3)}};
        readonly Button field;
        readonly TextBlock values=Label("",12);
        readonly StackPanel custom=new(){Spacing=5};
        Preferences draft=new();

        internal ShufflePad(Action<Preferences> apply)
        {
            Panel.Children.Add(Label("智能随机",20,true));
            var strip=new Grid{Background=Paint(0xffffff,19),CornerRadius=new(18),Padding=new(3)};
            Panel.Children.Add(strip);
            for(int i=0;i<3;i++){
                var mode=(Strategy)i;
                var title=new[]{"纯随机","均衡","自定义"}[i];
                var text=Label(title,14,true);
                text.HorizontalAlignment=HorizontalAlignment.Center;
                var b=Choices[i]=Bare(text,title,()=>Reset(draft with{Strategy=mode}));
                b.Height=31;b.CornerRadius=new(16);
                strip.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
                Grid.SetColumn(b,i);strip.Children.Add(b);
            }
            void Caption(string title){
                var text=Label(title,12);text.HorizontalAlignment=HorizontalAlignment.Center;
                custom.Children.Add(text);
            }
            Caption("风格跳跃");
            var area=new Grid{Background=Wash(0x382329,0x24232a),CornerRadius=new(18)};
            foreach(bool horizontal in new[]{true,false}){
                var line=new Line{Stroke=Paint(0xffffff,65),StrokeThickness=1,StrokeDashArray=new DoubleCollection{4,5}};
                area.Children.Add(line);
                area.SizeChanged+=(_,_)=>{
                    line.X1=horizontal?10:area.ActualWidth/2;line.X2=horizontal?area.ActualWidth-10:line.X1;
                    line.Y1=horizontal?95:10;line.Y2=horizontal?95:180;
                };
                var text=Label(horizontal?"少听":"常听",12);
                text.HorizontalAlignment=horizontal?HorizontalAlignment.Left:HorizontalAlignment.Right;
                text.Margin=new Thickness(12,0,12,32);area.Children.Add(text);
            }
            Plane.Children.Add(dot);area.Children.Add(Plane);
            Plane.SizeChanged+=(_,_)=>Draw();
            field=Bare(area,"随机偏好",()=>{});
            field.HorizontalAlignment=HorizontalAlignment.Stretch;
            custom.Children.Add(field);
            Caption("风格相似");
            custom.Children.Add(values);
            Panel.Children.Add(custom);
            Plane.ManipulationMode=ManipulationModes.None;
            void Update(PointerRoutedEventArgs e){
                var p=e.GetCurrentPoint(Plane).Position;
                SetPoint(p.X,p.Y);e.Handled=true;
            }
            uint? pointer=null;
            Plane.PointerPressed+=(_,e)=>{
                if(pointer!=null || !e.GetCurrentPoint(Plane).Properties.IsLeftButtonPressed || !Plane.CapturePointer(e.Pointer))return;
                field.Focus(FocusState.Pointer);pointer=e.Pointer.PointerId;Update(e);
            };
            Plane.PointerMoved+=(_,e)=>{if(pointer==e.Pointer.PointerId)Update(e);};
            Plane.PointerReleased+=(_,e)=>{if(pointer==e.Pointer.PointerId){Update(e);pointer=null;Plane.ReleasePointerCapture(e.Pointer);}};
            Plane.PointerCaptureLost+=(_,e)=>{if(pointer==e.Pointer.PointerId)pointer=null;};
            field.PreviewKeyDown+=(_,e)=>{
                var dx=e.Key switch{VirtualKey.Left=>-1,VirtualKey.Right=>1,_=>0};
                var dy=e.Key switch{VirtualKey.Up=>-1,VirtualKey.Down=>1,_=>0};
                if(dx!=0||dy!=0){Set(draft.Frequency+dx*.05,draft.Similarity+dy*.05);e.Handled=true;}
            };
            var label=Label("应用并随机播放",14,true);label.HorizontalAlignment=HorizontalAlignment.Center;
            Apply=Bare(label,"应用并随机播放",()=>apply(draft));
            Apply.Background=Paint(0xd91642);Apply.CornerRadius=new(19);Apply.Height=38;
            Apply.HorizontalAlignment=HorizontalAlignment.Stretch;
            Panel.Children.Add(Apply);
        }

        internal void SetPoint(double x,double y)=>Set((x-20)/Math.Max(1,Plane.ActualWidth-40),(y-20)/150);
        void Set(double x,double y)=>Reset(new(Strategy.Custom,Math.Clamp(x,0,1),Math.Clamp(y,0,1)));
        internal void Reset(Preferences p)
        {
            draft=p;
            for(int i=0;i<3;i++) Choices[i].Background=Paint(0xffffff,i==(int)p.Strategy?(byte)48:(byte)0);
            custom.Visibility=p.Strategy==Strategy.Custom?Visibility.Visible:Visibility.Collapsed;
            values.Text=$"常听偏好  {p.Frequency:P0}     风格相似  {p.Similarity:P0}";
            AutomationProperties.SetName(field,values.Text+"，使用方向键调整");
            Draw();
        }
        void Draw(){
            Canvas.SetLeft(dot,Math.Max(0,Plane.ActualWidth-40)*draft.Frequency);
            Canvas.SetTop(dot,150*draft.Similarity);
        }
    }

    void BindShuffle(Button button,Action<bool> suppress)
    {
        var menu=new Flyout();
        var pad=new ShufflePad(p=>{menu.Hide();preferences=p;Randomize(true);});
        menu.Content=pad.Panel;button.ContextFlyout=menu;
        menu.FlyoutPresenterStyle=new Style(typeof(FlyoutPresenter)){Setters={
            new Setter(Control.BackgroundProperty,Paint(0x151519)),new Setter(Control.CornerRadiusProperty,new CornerRadius(22))}};
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(480)};
        menu.Opening+=(_,_)=>{timer.Stop();pad.Reset(preferences);};
        timer.Tick+=(_,_)=>{timer.Stop();if(button.IsLoaded&&button.IsPressed){suppress(true);menu.ShowAt(button);}};
        button.AddHandler(UIElement.PointerPressedEvent,new PointerEventHandler((_,e)=>{
            suppress(false);if(e.GetCurrentPoint(button).Properties.IsLeftButtonPressed)timer.Start();
        }),true);
        foreach(var evt in new[]{UIElement.PointerReleasedEvent,UIElement.PointerCanceledEvent,UIElement.PointerCaptureLostEvent})
            button.AddHandler(evt,new PointerEventHandler((_,_)=>timer.Stop()),true);
        button.Unloaded+=(_,_)=>timer.Stop();
        button.PreviewKeyDown+=(_,_)=>suppress(false);
        button.Tag=pad;
    }
}
