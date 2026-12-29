using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;
using MeloX.Services;

namespace MeloX;

sealed partial class Desktop
{
    // ID3v2.3 around the original two-tone MP3. Nothing is read from the user's library.
    static byte[] SignalTag(string title,byte[] artwork)
    {
        using var body=new MemoryStream();
        void Field(string key,byte[] bytes) {
            body.Write(Encoding.ASCII.GetBytes(key));
            body.Write(BitConverter.GetBytes(System.Net.IPAddress.HostToNetworkOrder(bytes.Length)));
            body.Write([0,0]);
            body.Write(bytes);
        }
        void Text(string key,string value)=>Field(key,[1,255,254,..Encoding.Unicode.GetBytes(value)]);
        Text("TIT2",title);
        Text("TPE1","MeloX Studio");
        Text("TALB","湖边手记");
        Field("APIC",[0,..Encoding.ASCII.GetBytes("image/png"),0,3,0,..artwork]);
        int size=(int)body.Length;
        return [73,68,51,3,0,0,(byte)(size>>21),(byte)((size>>14)&127),(byte)((size>>7)&127),(byte)(size&127),..body.ToArray()];
    }
    static byte[] TaggedTone(string title,byte[] artwork)
    {
        var source=File.ReadAllBytes(MeloX.Audio.CodecProbe.Fixture("mp3"));
        int start=source.AsSpan(0,3).SequenceEqual("ID3"u8)?10+(source[6]<<21)+(source[7]<<14)+(source[8]<<7)+source[9]:0;
        return [..SignalTag(title,artwork),..source.AsSpan(start)];
    }

    async Task<string> LibrarySmoke()
    {
        if(!Smoke) throw new InvalidOperationException();
        var lists=Enumerable.Range(1,34).Select(i=>new Item(i,"湖畔练习 · "+i,Kind.Playlist,Tracks:7*i)).ToArray();
        MyLists(lists,PlaceholderCover());
        if(results.Items.Count!=34) throw new Exception("Playlist count");
        var report=await Snapshot("my-lists");
        AppWindow.Resize(new Windows.Graphics.SizeInt32(840,620));
        report+=await Snapshot("my-lists-small");
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1200,768));
        await LocalMusic();
        report+=await Snapshot("local-empty");
        var path=Directory.CreateDirectory(Path.Combine(smokeFolder,"signals")).FullName;
        using var stream=new InMemoryRandomAccessStream();
        var png=await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId,stream);
        png.SetPixelData(BitmapPixelFormat.Bgra8,BitmapAlphaMode.Ignore,192,192,96,96,Moon(192));
        await png.FlushAsync();
        stream.Seek(0);
        var bytes=new byte[stream.Size];
        using(var reader=new DataReader(stream.GetInputStreamAt(0))) {
            await reader.LoadAsync((uint)bytes.Length);
            reader.ReadBytes(bytes);
        }
        int n=0;
        foreach(var name in new[]{"晨光落在窗沿","沿岸夜色","小城灯火","午后的云","风的回声"})
            File.WriteAllBytes(Path.Combine(path,$"signal{++n}.mp3"),TaggedTone(name,bytes));
        var folder=await StorageFolder.GetFolderFromPathAsync(path);
        await LocalMusic(folder);
        if(localTracks.Count!=5 || localTracks.Values.Any(t=>t.Album!="湖边手记" || t.Artist!="MeloX Studio" || t.Length.TotalSeconds<1))
            throw new Exception($"Local property mismatch count={localTracks.Count}");
        await Task.Delay(500);
        report+=await Snapshot("local-library");
        var grid=(Grid)((ListViewItem)results.Items[0]).Content;
        var face=(Grid)((Button)grid.Children[0]).Content;
        var art=(Grid)((Border)face.Children[0]).Child;
        if(((Image)art.Children[1]).Source is not BitmapImage {PixelWidth:>0}) throw new Exception("Missing embedded cover");
        localSearch!.Text="午后";
        for(int i=0;i<30 && results.Items.Count!=1;i++) await Task.Delay(40);
        if(results.Items.Count!=1) throw new Exception("Local search");
        report+=await Snapshot("local-search");
        localTracks.Clear();
        localReady=false;
        await LocalMusic();
        if(localTracks.Count!=5) throw new Exception("Local encrypted index");
        return report+" tagged-mp3=5";
    }
}
