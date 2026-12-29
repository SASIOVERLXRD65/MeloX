using System;
using System.Linq;
using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Windows.Media.Playback;

namespace MeloX;

sealed partial class Desktop
{
    readonly Grid sideQueue=new(){RowSpacing=12};
    readonly ScrollViewer sideScroll=new(){VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
    readonly ItemsRepeater sideRows=new();
    readonly TextBlock sideCount=Label("",14);
    readonly TextBlock sideEmpty=Label("播放歌曲后，队列会显示在这里",16);
    int[] sideOrder=[];
    bool sidePending,followSide;
    const double SideRowHeight=68;
    void SetupSideQueue(Grid host)
    {
        // The existing selector owns the queue. Both views project its entries.
        queue.Visibility=Visibility.Collapsed;
        host.Children.Add(sideQueue);
        sideQueue.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        sideQueue.RowDefinitions.Add(new RowDefinition());
        var heading=queueHeading=new StackPanel{Orientation=Orientation.Horizontal,Spacing=16};
        heading.Children.Add(Label("播放队列",30,true));
        sideCount.Opacity=.7;
        heading.Children.Add(sideCount);
        var top=new StackPanel{Spacing=8};top.Children.Add(heading);SetupDj();top.Children.Add(djPanel);sideQueue.Children.Add(top);
        sideRows.ItemTemplate=(DataTemplate)Microsoft.UI.Xaml.Markup.XamlReader.Load(
            "<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'><Grid Height='68'/></DataTemplate>");
        sideRows.ElementPrepared+=(_,args)=>{
            var host=(Grid)args.Element;
            host.Children.Clear();
            if(args.Index<0 || args.Index>=sideOrder.Length) return;
            int index=sideOrder[args.Index];
            if(index<queue.Items.Count && queue.Items[index] is Entry item)
                BuildQueueRow(host,index,item,true);
        };
        sideRows.ElementClearing+=(_,args)=>{
            var row=(Grid)args.Element;
            row.Tag=null;row.Children.Clear();
        };
        sideScroll.Content=sideRows;
        Grid.SetRow(sideScroll,1);
        sideQueue.Children.Add(sideScroll);
        Grid.SetRow(sideEmpty,1);
        sideEmpty.HorizontalAlignment=HorizontalAlignment.Center;
        sideQueue.Children.Add(sideEmpty);
        queue.Items.VectorChanged+=(_,_)=>RefreshSideQueue();
        queue.SelectionChanged+=(_,_)=>RefreshSideQueue(true);
        RefreshSideQueue();
    }

    void RefreshSideQueue(bool follow=false)
    {
        followSide|=follow;
        if(sidePending || stopped || sideQueue.Visibility!=Visibility.Visible) return;
        sidePending=true;
        DispatcherQueue.TryEnqueue(()=>{
            sidePending=false;
            if(stopped || sideQueue.Visibility!=Visibility.Visible) return;
            sideOrder=Order();
            RenderDj();
            int at=Array.IndexOf(sideOrder,queue.SelectedIndex);
            sideCount.Text=at<0?$"{sideOrder.Length} 首":$"第 {at+1} 首  /  共 {sideOrder.Length} 首";
            sideEmpty.Visibility=sideOrder.Length==0?Visibility.Visible:Visibility.Collapsed;
            sideRows.ItemsSource=sideOrder.Cast<object>().ToArray();
            if(!followSide) return;
            followSide=false;
            var order=sideOrder;
            DispatcherQueue.TryEnqueue(()=>{
                if(stopped || order!=sideOrder || sideQueue.Visibility!=Visibility.Visible ||
                   home.Visibility==Visibility.Visible || full || mini) return;
                sideScroll.UpdateLayout();
                double top=at*SideRowHeight;
                if(at<0 || top<sideScroll.VerticalOffset || top+SideRowHeight>sideScroll.VerticalOffset+sideScroll.ViewportHeight)
                    sideScroll.ChangeView(null,Math.Max(0,top-(sideScroll.ViewportHeight-SideRowHeight)/2),null,true);
            });
        });
    }

    FrameworkElement QueuePulse(Entry entry)
    {
        var mark=new StackPanel{Orientation=Orientation.Horizontal,Spacing=2,
            VerticalAlignment=VerticalAlignment.Center,Height=18};
        for(int i=0;i<3;i++) mark.Children.Add(new Border{Width=3,Height=16,CornerRadius=new CornerRadius(2),
            Background=Paint(0xff4161)});
        bool? running=null;
        void Update() {
            bool animate=!stopped && !QuietMotion() && active!=null && ReferenceEquals(entry,currentTrack) &&
                media.IsValueCreated && player.PlaybackSession.PlaybackState==MediaPlaybackState.Playing;
            if(running==animate) return;
            running=animate;
            for(int i=0;i<3;i++) {
                var v=ElementCompositionPreview.GetElementVisual(mark.Children[i]);
                v.CenterPoint=new Vector3(1.5f,8,0);
                v.StopAnimation("Scale.Y");
                float height=i==1?.9f:.45f;
                v.Scale=new Vector3(1,height,1);
                if(!animate) continue;
                var pulse=v.Compositor.CreateScalarKeyFrameAnimation();
                pulse.InsertKeyFrame(0,height);
                pulse.InsertKeyFrame(.5f,i==1?.25f:1f);
                pulse.InsertKeyFrame(1,height);
                pulse.Duration=TimeSpan.FromMilliseconds(490+i*87);
                pulse.IterationBehavior=Microsoft.UI.Composition.AnimationIterationBehavior.Forever;
                v.StartAnimation("Scale.Y",pulse);
            }
        }
        mark.Loaded+=(_,_)=>{transport.Changed+=Update;Update();};
        mark.Unloaded+=(_,_)=>{transport.Changed-=Update;running=null;};
        return mark;
    }
}
