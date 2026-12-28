using System;

namespace MeloX;

// Single-owner scratch space. Input is premultiplied BGRA at ~3 DIP per pixel.
// A separable tent includes the halo outside the bar, so glyphs just above or
// below its boundary cannot turn into a repeated sharp line at a clamped edge.
internal sealed class GlassFilter
{
    const int Radius=6, Sum=(Radius+1)*(Radius+1);
    int[] horizontal=[];
    public byte[] Input {get;private set;}=[];
    public byte[] Output {get;private set;}=[];
    public int Resizes {get;private set;}

    public byte[] Filter(byte[] source,int w,int h,int x,int y,int width,int height,bool light)
    {
        if(w<1 || h<1 || w>4096 || h>4096 || source.Length!=w*h*4 ||
            width is <1 or >4096 || height is <1 or >256)
            throw new ArgumentOutOfRangeException();
        int size=4*width*height;
        int length=4*width*(height+Radius*2);
        if(Input.Length!=size || horizontal.Length!=length) {
            Input=new byte[size];
            Output=new byte[size];
            horizontal=new int[length];
            Resizes++;
        }
        int background=light?250:31;
        for(int j=0;j<height+Radius*2;j++) {
            int row=Math.Clamp(y+j-Radius,0,h-1)*w;
            for(int i=0;i<width;i++) {
                int b=0,g=0,r=0;
                for(int k=-Radius;k<=Radius;k++) {
                    int p=4*(row+Math.Clamp(x+i+k,0,w-1));
                    int weight=Radius+1-Math.Abs(k);
                    int fill=((255-source[p+3])*background+127)/255;
                    b+=(source[p]+fill)*weight;
                    g+=(source[p+1]+fill)*weight;
                    r+=(source[p+2]+fill)*weight;
                }
                int q=4*(j*width+i);
                horizontal[q]=b;
                horizontal[q+1]=g;
                horizontal[q+2]=r;
            }
        }
        for(int p=0;p<size;p+=4) {
            for(int c=0;c<3;c++) {
                int value=0;
                for(int k=0;k<=2*Radius;k++)
                    value+=horizontal[p+c+k*width*4]*(Radius+1-Math.Abs(k-Radius));
                Input[p+c]=(byte)Math.Min(255,(value+Sum*Sum/2)/(Sum*Sum));
            }
            Input[p+3]=255;
        }
        return Input;
    }
}
