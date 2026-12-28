using System;
using MeloX;

static class GlassChecks
{
    public static void Run()
    {
        var f=new GlassFilter();
        const int w=240,h=60;
        var source=new byte[4*w*h];
        var dark=f.Filter(source,w,h,-5,-2,220,18,false);
        if(dark[0]!=31 || dark[^1]!=255) throw new Exception("Dark edge fill");
        var light=f.Filter(source,w,h,45,50,220,18,true);
        if(light[0]!=250 || light[^1]!=255 || light!=dark) throw new Exception("Light edge reuse");
        for(int j=0;j<h;j++) for(int i=0;i<w;i++) {
            int p=4*(j*w+i);
            source[p]=(byte)((i%2)*255);
            source[p+1]=(byte)(i>=120?255:0);
            source[p+3]=255;
        }
        var filtered=f.Filter(source,w,h,10,12,220,18,false);
        int min=255,max=0;
        for(int i=0;i<filtered.Length;i+=4) {
            min=Math.Min(min,filtered[i]);
            max=Math.Max(max,filtered[i]);
        }
        if(max-min>6 || filtered[1]!=0 || filtered[^3]!=255) throw new Exception("Frequency separation");
        long before=GC.GetAllocatedBytesForCurrentThread();
        for(int i=0;i<32;i++) f.Filter(source,w,h,10,i,220,18,false);
        long allocated=GC.GetAllocatedBytesForCurrentThread()-before;
        if(f.Resizes!=1 || allocated!=0) throw new Exception($"Filter reuse {allocated}");
        f.Filter(source,w,h,0,0,200,18,false);
        if(f.Resizes!=2) throw new Exception("Resize");
        Console.WriteLine($"Glass filter: stripes=255->{max-min}, broad contrast=255, 32 warm calls={allocated} bytes");
    }
}
