using System;
using System.IO;
using Microsoft.UI.Xaml;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Effects;

namespace MeloX;
public partial class App:Application
{
    public App()=>InitializeComponent();
    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        foreach(bool software in new[]{false,true}) {
            try {
                using var device=new CanvasDevice(software);
                using var source=new CanvasRenderTarget(device,256,64,96);
                using var map=new CanvasRenderTarget(device,256,64,96);
                using var target=new CanvasRenderTarget(device,256,64,96);
                using(var draw=source.CreateDrawingSession()) {
                    draw.Clear(Microsoft.UI.Colors.Black);
                    for(int i=0;i<256;i+=16) draw.FillRectangle(i,0,8,64,Microsoft.UI.Colors.White);
                }
                using(var draw=map.CreateDrawingSession()) draw.Clear(Windows.UI.Color.FromArgb(255,255,128,0));
                using var blur=new GaussianBlurEffect{Source=source,BlurAmount=1,BorderMode=EffectBorderMode.Hard};
                using var shift=new DisplacementMapEffect{Source=blur,Displacement=map,Amount=8,
                    XChannelSelect=EffectChannelSelect.Red,YChannelSelect=EffectChannelSelect.Green};
                using(var draw=target.CreateDrawingSession()) {
                    draw.Clear(Microsoft.UI.Colors.Black);
                    draw.DrawImage(shift);
                }
                byte[] result=target.GetPixelBytes();
                if(result[4*38]>60 || result[4*46]<190) throw new InvalidDataException("Unexpected stripe displacement");
                File.AppendAllText("lab.result",$"Win2D offscreen shift=4px verified, ForceSoftwareRenderer={device.ForceSoftwareRenderer}\n");
                Environment.Exit(0);
            } catch(Exception e) {
                File.AppendAllText("lab.result",$"Win2D forced={software} {e.GetType().Name} {e.HResult:X8}\n");
            }
        }
        Environment.Exit(1);
    }
}
