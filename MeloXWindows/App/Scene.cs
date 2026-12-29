using System;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace MeloX;

sealed partial class Desktop
{
    const int SceneWidth=160,SceneHeight=100;
    byte[]? sky,original;
    WriteableBitmap? fallbackArt;
    int sceneId,glassId,paintedPills;
    readonly ImageBrush skyBrush=new(){Stretch=Stretch.Fill};
    (int id,int w,int h,bool lens,bool glass)? painted;

    static WriteableBitmap Pixels(byte[] bytes,int w,int h)
    {
        var image=new WriteableBitmap(w,h);
        bytes.AsBuffer().CopyTo(image.PixelBuffer);
        image.Invalidate();
        return image;
    }

    // Original fallback illustration: moon over ridges, reflected in water.
    static byte[] Moon(int size)
    {
        var bytes=new byte[size*size*4];
        for(int j=0;j<size;j++) for(int i=0;i<size;i++) {
            double x=(double)i/size,y=(double)j/size;
            double glow=Math.Exp(-10*((x-.61)*(x-.61)+(y-.41)*(y-.41)));
            double haze=Math.Sin(x*9+y*6)*.04;
            double r=15+148*glow+48*y,g=34+108*glow+62*y,b=94+93*glow+53*y;
            if((x-.61)*(x-.61)+(y-.39)*(y-.39)<.011) (r,g,b)=(255,241,209);
            if(y<.38 && (i*373+j*697+i*j*19)%1591==1) (r,g,b)=(201,229,255);
            for(int k=0;k<5;k++) {
                double ridge=.46+.054*k+.055*Math.Sin(8*x+2*k)+.022*Math.Cos(19*x-k)+.014*Math.Sin(38*x+7*k)+haze;
                if(y>ridge) (r,g,b)=(93-19*k,104-16*k,168-22*k);
            }
            if(y>.74) {
                double ripple=Math.Sin(y*650+Math.Sin(x*55+y*100))*.04;
                double path=Math.Exp(-Math.Pow((x-.61+ripple)/(.03+y*.04),2));
                double shine=path*(.6+.4*Math.Sin(y*372));
                r=22+199*shine;g=52+149*shine;b=101+85*shine;
            }
            int p=4*(j*size+i);
            bytes[p]=(byte)b;bytes[p+1]=(byte)g;bytes[p+2]=(byte)r;bytes[p+3]=255;
        }
        return bytes;
    }

    internal static ImageSource PlaceholderCover()=>Pixels(Moon(96),96,96);

    void DefaultScene()
    {
        if(original==null) {
            original=Moon(448);
            fallbackArt=Pixels(original,448,448);
        }
        artwork.Source=fallbackArt;
        if(sky==null || !usingFallback) SetScene(original,448,448,true);
    }

    bool usingFallback;
    async Task ReadPalette(IRandomAccessStream file,CancellationToken token)
    {
        file.Seek(0);
        var decoder=await BitmapDecoder.CreateAsync(file);
        var pixels=await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8,BitmapAlphaMode.Premultiplied,
            new BitmapTransform{ScaledWidth=24,ScaledHeight=24},ExifOrientationMode.IgnoreExifOrientation,
            ColorManagementMode.DoNotColorManage);
        token.ThrowIfCancellationRequested();
        SetScene(pixels.DetachPixelData(),24,24,false);
    }

    void SetScene(byte[] pixels,int w,int h,bool fallback)
    {
        // Four area means make a low-frequency color field without retaining the cover.
        if(w<2 || h<2 || pixels.Length!=4*w*h) return;
        var means=new double[4,3];
        var counts=new int[4];
        for(int y=0;y<h;y+=Math.Max(1,h/32)) for(int x=0;x<w;x+=Math.Max(1,w/32)) {
            int n=(x>=w/2?1:0)+(y>=h/2?2:0);
            for(int k=0;k<3;k++) means[n,k]+=pixels[(y*w+x)*4+k];
            counts[n]++;
        }
        for(int n=0;n<4;n++) for(int k=0;k<3;k++) means[n,k]/=Math.Max(1,counts[n]);
        double mean=0;
        for(int channel=0;channel<3;channel++) mean+=(means[0,channel]+means[1,channel]+means[2,channel]+means[3,channel])/12;
        var frame=new byte[4*SceneWidth*SceneHeight];
        for(int j=0;j<SceneHeight;j++) for(int i=0;i<SceneWidth;i++) {
            double x=i/(double)SceneWidth,y=j/(double)SceneHeight;
            double t=Math.Clamp(x+.15*Math.Sin(y*6+x*3),0,1);
            double v=Math.Clamp(y+.13*Math.Cos(x*6),0,1);
            // Soft reflected cover light under the artwork and along the two glass controls.
            double halo=Math.Exp(-8*(x-.25)*(x-.25)-5*(y-.32)*(y-.32));
            double shade=.57-.23*x-.13*y+.18*halo+.12*Math.Cos(x*6-y*2);
            int p=(j*SceneWidth+i)*4;
            for(int k=0;k<3;k++) {
                double high=means[0,k]*(1-t)+means[1,k]*t;
                double low=means[2,k]*(1-t)+means[3,k]*t;
                double color=high*(1-v)+low*v;
                frame[p+k]=(byte)Math.Clamp(7+shade*(color+.36*(color-mean)),6,125);
            }
            frame[p+3]=255;
        }
        sky=frame;
        usingFallback=fallback;
        skyBrush.ImageSource=Pixels(frame,SceneWidth,SceneHeight);
        backdrop.Background=contrastMode?null:skyBrush;
        if(!contrastMode && darkMode) compact.Background=skyBrush;
        if(full && !QuietMotion()) Reveal(backdrop);
        sceneId++;
        RefreshCapsules();
    }

    async void RefreshCapsules()
    {
        if(!full || stopped || sky==null) return;
        int id=++glassId;
        var frame=sky;
        try {
            await Task.Delay(55);
            if(id!=glassId || !full || stopped || chrome.ActualWidth<1 || chrome.ActualHeight<1) return;
            var stamp=(sceneId,(int)chrome.ActualWidth,(int)chrome.ActualHeight,optics,glassOn&&!contrastMode);
            if(painted==stamp) return;
            foreach(var host in new[]{levelGlass,panelGlass}) {
                host.Background=Paint(0x1A1E2B);
                if(!glassOn || contrastMode) continue;
                var point=host.TransformToVisual(chrome).TransformPoint(default);
                int width=(int)host.ActualWidth,height=(int)host.ActualHeight;
                if(width<1 || height<1) return;
                double sx=SceneWidth/chrome.ActualWidth,sy=SceneHeight/chrome.ActualHeight;
                var crop=new byte[4*width*height];
                for(int j=0;j<height;j++) for(int i=0;i<width;i++) {
                    int u=Math.Clamp((int)((point.X+i)*sx),0,SceneWidth-1);
                    int v=Math.Clamp((int)((point.Y+j)*sy),0,SceneHeight-1);
                    int src=4*(v*SceneWidth+u),dst=4*(j*width+i);
                    for(int k=0;k<3;k++) crop[dst+k]=(byte)Math.Min(255,frame[src+k]+(height-j)*1.35);
                    crop[dst+3]=255;
                }
                var result=optics?await Task.Run(()=>lens.Render(crop,width,height,3,false)):null;
                if(id!=glassId || !full || stopped) return;
                if(result!=null) paintedPills++;
                host.Background=new ImageBrush{ImageSource=Pixels(result??crop,width,height),Stretch=Stretch.Fill};
            }
            painted=stamp;
        } catch(Exception) {
            if(id==glassId) levelGlass.Background=panelGlass.Background=Paint(0x1A1E2B);
        }
    }
}
