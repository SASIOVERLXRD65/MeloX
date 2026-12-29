using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace MeloX;

sealed partial class LyricPane
{
    double stageFont;
    bool browsing;
    readonly SolidColorBrush stageInk=new(Microsoft.UI.Colors.White);

    Grid Primary(TextBlock text,int index)
    {
        var layer=new Grid{Tag=index};
        layer.Children.Add(text);
        layer.Loaded+=(_,_)=>Depth(index);
        layer.Unloaded+=(_,_)=>ClearSoft(layer);
        return layer;
    }

    static void ClearSoft(Grid layer)
    {
        layer.Children[0].Opacity=1;
        if(layer.Children.Count>1 && layer.Children[1] is Border) layer.Children.RemoveAt(1);
    }

    public void StageFont(double size)
    {
        if(stageFont==size) return;
        ResetSweep();lastTime=double.NaN;
        stageFont=size;
        for(int i=0;i<words.Count;i++) {
            if(size>0 && !Contrast) words[i].Foreground=i<=sung?stageInk:pendingInk;
            else words[i].ClearValue(Microsoft.UI.Xaml.Documents.TextElement.ForegroundProperty);
        }
        highlight.Color=size>0?Microsoft.UI.Colors.White:Microsoft.UI.Colors.IndianRed;
        for(int i=0;i<View.Items.Count;i++) {
            var row=(StackPanel)View.Items[i];
            var layer=(Grid)row.Children[0];
            ClearSoft(layer);
            StyleLine((TextBlock)layer.Children[0]);
            if(layer.IsLoaded) Depth(i);
        }
        ResizeInsets();
    }

    void StyleLine(TextBlock text)
    {
        text.FontSize=stageFont>0?stageFont:23;
        text.FontWeight=stageFont>0?Microsoft.UI.Text.FontWeights.Bold:Microsoft.UI.Text.FontWeights.Normal;
        if(stageFont>0 && !Contrast) text.Foreground=stageInk;
        else text.ClearValue(TextBlock.ForegroundProperty);
    }

    void DepthNear(int index)
    {
        if(stageFont==0 || index<0) return;
        for(int i=Math.Max(index-7,0);i<Math.Min(View.Items.Count,index+8);i++) Depth(i);
    }

    async void Depth(int index)
    {
        if(index<0 || index>=View.Items.Count) return;
        var row=(StackPanel)View.Items[index];
        var layer=(Grid)row.Children[0];
        var text=(TextBlock)layer.Children[0];
        int distance=Math.Abs(index-active);
        bool immersive=stageFont>0 && !Contrast;
        row.Opacity=index==active?1:!immersive?.6:browsing || active<0?.69:
            distance switch {1=>.64,2=>.45,3=>.32,_=>.2};
        if(!immersive || active<0 || distance<2 || distance>6 || Reduced || browsing) {
            ClearSoft(layer);
            return;
        }
        if(!layer.IsLoaded) return;
        if(layer.Children.Count>1 && layer.Children[1] is Border {Tag:int previous} && previous==distance) return;
        ClearSoft(layer);
        try {
            await System.Threading.Tasks.Task.Delay(45);
            if(!layer.IsLoaded || text.ActualWidth<2 || text.ActualHeight<2 || layer.Children.Count>1) return;
            if(index>=View.Items.Count || distance!=Math.Abs(index-active) || browsing || !ReferenceEquals(row,View.Items[index])) return;
            int scale=distance==2?2:distance==3?3:4;
            var bitmap=new RenderTargetBitmap();
            await bitmap.RenderAsync(text,Math.Max(1,(int)text.ActualWidth/scale),0);
            if(!layer.IsLoaded || layer.Children.Count>1 || Reduced || browsing || stageFont==0 ||
                Contrast || active<0 || Math.Abs(index-active)!=distance || index>=View.Items.Count ||
                !ReferenceEquals(row,View.Items[index]) ||
                !ReferenceEquals(row.Children[0],layer)) return;
            // Keep layout and semantics on the real text. The scaled raster is
            // decorative and gets discarded as soon as the line regains focus.
            var soft=new Border{Tag=distance,IsHitTestVisible=false,Background=new ImageBrush{ImageSource=bitmap,Stretch=Stretch.Fill}};
            layer.Children.Add(soft);
            text.Opacity=0;
        } catch(Exception) { /* Keep vector text if the visual was detached. */ }
    }
}
