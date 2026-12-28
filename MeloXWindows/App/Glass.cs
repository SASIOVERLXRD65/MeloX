using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Streams;
using System.Runtime.InteropServices.WindowsRuntime;

namespace MeloX;

sealed partial class Desktop
{
    readonly Lens lens=new();
    bool optics=true;
    // Sample only the home viewport (never the desktop, QR or player), up to 1 pixel per DIP.
    // One pending refresh at most. Unchanged pages do no readbacks.
    bool refreshingGlass,glassDirty;
    int glassGeneration;
    bool CanSample => homeReady && !stopped && glassOn && !contrastMode && !full && !mini
        && home.Visibility==Visibility.Visible && home.ActualWidth>20 && transport.View.ActualWidth>20;

    async void RefreshGlass()
    {
        if(!CanSample) {
            glassGeneration++;
            transport.SetBackdrop(null);
            return;
        }
        glassDirty=true;
        if(refreshingGlass) return;
        refreshingGlass=true;
        try {
            while(glassDirty && CanSample) {
                await Task.Delay(55);
                if(!CanSample) break;
                glassDirty=false;
                int generation=glassGeneration;
                var bar=transport.View;
                var origin=bar.TransformToVisual(home).TransformPoint(default);
                var capture=new RenderTargetBitmap();
                bool useLens=optics;
                bool light=!darkMode;
                int requested=Math.Min(1920,(int)home.ActualWidth);
                await capture.RenderAsync(home,useLens?requested:requested/4,0);
                int w=capture.PixelWidth,h=capture.PixelHeight;
                if(!CanSample || generation!=glassGeneration || w<1 || h<1) continue;
                double sx=w/home.ActualWidth, sy=h/home.ActualHeight;
                int x=(int)Math.Round(origin.X*sx),y=(int)Math.Round(origin.Y*sy);
                int width=Math.Max(1,(int)Math.Round(bar.ActualWidth*sx));
                int height=Math.Max(1,(int)Math.Round(bar.ActualHeight*sy));
                var source=(await capture.GetPixelsAsync()).ToArray();
                var pixels=await Task.Run(()=>{
                    if(useLens) {
                        var crop=new byte[width*height*4];
                        for(int j=0;j<height;j++) for(int i=0;i<width;i++) {
                            int src=4*(Math.Clamp(y+j,0,h-1)*w+Math.Clamp(x+i,0,w-1));
                            int dst=4*(j*width+i);
                            // Composite premultiplied home pixels over the window theme.
                            int background=(255-source[src+3])*(light?250:31)/255;
                            for(int k=0;k<3;k++) crop[dst+k]=(byte)Math.Min(255,source[src+k]+background);
                            crop[dst+3]=255;
                        }
                        if(lens.Render(crop,width,height,3,light) is {} rendered) return rendered;
                    }
                    return Blur(source,w,h,x,y,width,height);
                });
                if(!CanSample || generation!=glassGeneration) continue;
                var result=new WriteableBitmap(width,height);
                using(var stream=result.PixelBuffer.AsStream()) stream.Write(pixels);
                result.Invalidate();
                transport.SetBackdrop(new ImageBrush{ImageSource=result,Stretch=Stretch.Fill});
            }
        } catch(Exception) {
            // A detached visual or unsupported readback leaves the native acrylic in place.
            transport.SetBackdrop(null);
        } finally { refreshingGlass=false; }
    }

    static byte[] Blur(byte[] src,int w,int h,int left,int top,int width,int height)
    {
        var output=new byte[width*height*4];
        for(int row=0;row<height;row++)
        for(int col=0;col<width;col++) {
            // Bend sample coordinates inward only at the rim of the capsule.
            // This approximates edge displacement, not physical refraction.
            double radius=height*.5;
            double dx=col+.5-Math.Clamp(col+.5,radius,Math.Max(radius,width-radius));
            double dy=row+.5-radius;
            double edge=Math.Clamp((Math.Sqrt(dx*dx+dy*dy)/radius-.6)/.4,0,1);
            int u=col-(int)Math.Round(dx*.31*edge*edge);
            int v=row-(int)Math.Round(dy*.31*edge*edge);
            int b=0,g=0,r=0,a=0;
            for(int j=-4;j<=4;j++) {
                int offset=Math.Clamp(top+v+j,0,h-1)*w;
                for(int i=-4;i<=4;i++) {
                    int k=4*(offset+Math.Clamp(left+u+i,0,w-1));
                    int weight=(5-Math.Abs(i))*(5-Math.Abs(j));
                    b+=src[k]*weight;g+=src[k+1]*weight;r+=src[k+2]*weight;a+=src[k+3]*weight;
                }
            }
            int p=(row*width+col)*4;
            output[p]=(byte)(b/625);output[p+1]=(byte)(g/625);
            output[p+2]=(byte)(r/625);output[p+3]=(byte)(a/625);
        }
        return output;
    }
}
