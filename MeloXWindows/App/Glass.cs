using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using System.Runtime.InteropServices.WindowsRuntime;

namespace MeloX;

sealed partial class Desktop
{
    readonly Lens lens=new();
    readonly GlassFilter filter=new();
    readonly RenderTargetBitmap viewport=new();
    readonly ImageBrush backdropBrush=new(){Stretch=Stretch.Fill};
    WriteableBitmap? glassBitmap;
    byte[] readback=[];
    bool optics=true,refreshingGlass,glassDirty;
    int glassGeneration,glassRevision,glassReads,glassUpdates,glassBitmaps;
    double albumOffset;
    readonly record struct GlassKey(int W,int H,int X,int Y,int Width,int Height,
        int Scroll,int Album,bool Light,bool Lens,int Revision);
    GlassKey? applied;
    bool CanSample => homeReady && !stopped && glassOn && !contrastMode && !full && !mini
        && home.Visibility==Visibility.Visible && home.ActualWidth>20 && home.ActualHeight>20
        && transport.View.ActualWidth>20 && transport.View.ActualHeight>0;

    GlassKey Geometry()
    {
        var bar=transport.View;
        var origin=bar.TransformToVisual(home).TransformPoint(default);
        // Bound both readback dimensions, even on portrait or ultra-wide monitors.
        double scale=Math.Min(1.0/3,960/Math.Max(home.ActualWidth,home.ActualHeight));
        int Px(double dip)=>(int)Math.Round(dip*scale);
        return new(Px(home.ActualWidth),Px(home.ActualHeight),Px(origin.X),Px(origin.Y),
            Px(bar.ActualWidth),Px(bar.ActualHeight),Px(home.VerticalOffset),Px(albumOffset),
            !darkMode,optics,glassRevision);
    }

    void InvalidateArt()
    {
        glassRevision++;
        RefreshGlass();
    }

    // No timer while idle. One capture/filter chain plus one coalesced request.
    async void RefreshGlass()
    {
        if(!CanSample) {
            glassGeneration++;
            applied=null;
            glassDirty=false;
            transport.SetBackdrop(null);
            return;
        }
        glassDirty=true;
        if(refreshingGlass) return;
        refreshingGlass=true;
        try {
            while(glassDirty && CanSample) {
                await Task.Delay(24);
                if(!CanSample) break;
                glassDirty=false;
                int generation=glassGeneration;
                var key=Geometry();
                if(applied==key || key.Width<1 || key.Height<1 || key.W<1 || key.H<1) continue;
                await viewport.RenderAsync(home,key.W,key.H);
                if(!CanSample || generation!=glassGeneration) continue;
                var buffer=await viewport.GetPixelsAsync();
                int w=viewport.PixelWidth,h=viewport.PixelHeight;
                if(!CanSample || generation!=glassGeneration || w<1 || h<1) continue;
                if(readback.Length!=buffer.Length) readback=new byte[buffer.Length];
                buffer.CopyTo(readback);
                glassReads++;
                var pixels=await Task.Run(()=>{
                    var input=filter.Filter(readback,w,h,key.X,key.Y,key.Width,key.Height,key.Light);
                    return key.Lens ? lens.Render(input,key.Width,key.Height,3,key.Light,filter.Output)??input : input;
                });
                if(!CanSample || generation!=glassGeneration) continue;
                var current=Geometry();
                // Continuous scrolling may display a recent sample. Never revive a
                // different page, palette, disabled effect or obsolete geometry.
                if((key with {Scroll=current.Scroll,Album=current.Album})!=current) {
                    glassDirty=true;
                    continue;
                }
                if(glassBitmap==null || glassBitmap.PixelWidth!=key.Width || glassBitmap.PixelHeight!=key.Height) {
                    glassBitmap=new WriteableBitmap(key.Width,key.Height);
                    backdropBrush.ImageSource=glassBitmap;
                    glassBitmaps++;
                }
                pixels.AsBuffer().CopyTo(glassBitmap.PixelBuffer);
                glassBitmap.Invalidate();
                transport.SetBackdrop(backdropBrush);
                glassUpdates++;
                applied=key;
            }
        } catch(Exception) {
            applied=null;
            transport.SetBackdrop(null);
        } finally { refreshingGlass=false; }
    }
}
