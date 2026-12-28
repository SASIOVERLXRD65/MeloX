using System;
using System.IO;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.Graphics.Imaging;

namespace MeloX;

sealed partial class Desktop
{
    async Task<string> LensChecks()
    {
        const int w=440,h=54;
        var tile=new byte[4*w*h];
        for(int y=0;y<h;y++) for(int x=0;x<w;x++) {
            int p=4*(y*w+x);
            tile[p]=tile[p+1]=tile[p+2]=(byte)(((x/9+y/9)%2)*255);
            tile[p+3]=255;
        }
        var folder=await StorageFolder.GetFolderFromPathAsync(Directory.CreateDirectory("visual-check").FullName);
        async Task<byte[]> Run(int mode,string name) {
            var data=await Task.Run(()=>lens.Render(tile,w,h,mode,false));
            if(data==null) throw new InvalidOperationException(lens.Backend);
            var file=await folder.CreateFileAsync("lens-"+name+".png",CreationCollisionOption.ReplaceExisting);
            using var stream=await file.OpenAsync(FileAccessMode.ReadWrite);
            var encoder=await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId,stream);
            encoder.SetPixelData(BitmapPixelFormat.Bgra8,BitmapAlphaMode.Ignore,w,h,96,96,data);
            await encoder.FlushAsync();
            return data;
        }
        var raw=await Run(0,"grid");
        var bend=await Run(1,"bend");
        var split=await Run(2,"dispersion");
        await Run(3,"final");
        int moved=0,colored=0;
        for(int y=0;y<h;y++) for(int x=0;x<w;x++) {
            int p=4*(y*w+x);
            if(Math.Abs(raw[p]-tile[p])>1) throw new InvalidDataException("Grid alignment");
            if(y>=18 && y<36 && x>32 && x<w-32) {
                if(Math.Abs(bend[p]-raw[p])>1) throw new InvalidDataException("Center shifted");
            }
            if(y>=9 && y<h-9) continue;
            if(Math.Abs(bend[p]-raw[p])>20) moved++;
            if(Math.Abs(split[p]-split[p+2])>12) colored++;
        }
        if(moved<100 || colored<100) throw new InvalidDataException($"Lens moved={moved} split={colored}");
        Glint(1,100,true);
        Glint(1,350,false);
        await Task.Delay(65);
        Glint(1,135,false);
        ResetGlint(2);
        if(glassPointer!=1 || glintX!=135) throw new InvalidOperationException("Glint tracking");
        ResetGlint(1);
        if(glassPointer!=null || glint.Opacity!=0) throw new InvalidOperationException("Glint cancellation");
        return $" backend={lens.Backend} center=stable moved={moved} split={colored} drag-reverse-cancel=ok";
    }
}
