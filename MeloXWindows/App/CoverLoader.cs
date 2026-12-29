using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using MeloX.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Streams;

namespace MeloX;

sealed partial class Desktop
{
    // UI-thread only. Never persist artwork or pass account credentials to the CDN.
    static readonly SemaphoreSlim coverSlots=new(4);
    static readonly Dictionary<(string,int),BitmapImage> decoded=new();
    static readonly Queue<(string,int)> coverOrder=new();
    static long decodedBytes;

    static async Task<BitmapImage> DecodeCover(string url,int pixels,CancellationToken ct)
    {
        var uri=Netease.CheckedCover(url);
        var key=(uri.AbsoluteUri,pixels);
        if(decoded.TryGetValue(key,out var found)) return found;
        await coverSlots.WaitAsync(ct);
        try {
            if(decoded.TryGetValue(key,out found)) return found;
            byte[] data;
            for(int attempt=0;;attempt++) {
                using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(4500);
                try {data=await covers.GetByteArrayAsync(uri,timeout.Token);break;}
                catch(Exception e) when(attempt==0 && !ct.IsCancellationRequested &&
                    (e is OperationCanceledException || e is HttpRequestException h &&
                    (h.StatusCode==null || (int)h.StatusCode>=500))) {
                    await Task.Delay(330,ct);
                }
            }
            using var stream=new InMemoryRandomAccessStream();
            using var writer=new DataWriter(stream);
            writer.WriteBytes(data);
            await writer.StoreAsync();
            writer.DetachStream();
            stream.Seek(0);
            ct.ThrowIfCancellationRequested();
            var bitmap=new BitmapImage{DecodePixelWidth=pixels};
            await bitmap.SetSourceAsync(stream);
            ct.ThrowIfCancellationRequested();
            if(bitmap.PixelWidth<=0 || bitmap.PixelHeight<=0) throw new InvalidOperationException();
            if(decoded.TryAdd(key,bitmap)) {
                coverOrder.Enqueue(key);
                decodedBytes+=4L*bitmap.PixelHeight*bitmap.PixelWidth;
                while(decoded.Count>64 || decodedBytes>24*1024*1024) {
                    var oldest=coverOrder.Dequeue();
                    var removed=decoded[oldest];
                    decoded.Remove(oldest);
                    decodedBytes-=4L*removed.PixelHeight*removed.PixelWidth;
                }
            }
            return bitmap;
        } finally {coverSlots.Release();}
    }

    static Image CoverImage(Item item,int pixels,TextBlock? hint=null)
    {
        var image=new Image{Stretch=Stretch.UniformToFill};
        if(item.Cover is not string url) return image;
        CancellationTokenSource? job=null;
        async void Begin()
        {
            if(!image.IsLoaded || image.Source!=null || job!=null) return;
            var pending=job=new CancellationTokenSource(TimeSpan.FromSeconds(14));
            try {
                var bitmap=await DecodeCover(url,pixels,pending.Token).WaitAsync(pending.Token);
                pending.Token.ThrowIfCancellationRequested();
                if(job!=pending) return;
                image.Source=bitmap;
                image.Tag=url;
                if(hint!=null) hint.Visibility=Visibility.Collapsed;
            } catch(Exception) {
                if(job==pending && hint!=null) hint.Text="封面不可用";
            } finally {pending.Dispose();}
        }
        image.EffectiveViewportChanged+=(_,e)=>{
            var bounds=e.EffectiveViewport;
            if(bounds.Right>=-160 && bounds.Bottom>=-160 && bounds.Left<=image.ActualWidth+160 &&
                bounds.Top<=image.ActualHeight+160) Begin();
        };
        image.Loaded+=(_,_)=> {
            if(image.XamlRoot==null || !image.IsLoaded) return;
            var pos=image.TransformToVisual(null).TransformPoint(default);
            if(pos.X<image.XamlRoot.Size.Width+160 && pos.Y<image.XamlRoot.Size.Height+160 &&
               pos.X+image.ActualWidth>=-160 && pos.Y+image.ActualHeight>=-160) Begin();
        };
        image.Unloaded+=(_,_)=>{
            var old=job;
            job=null;
            try {old?.Cancel();} catch(ObjectDisposedException) {}
        };
        return image;
    }
}
