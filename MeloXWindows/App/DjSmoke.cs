using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Windows.Storage;
using Windows.Storage.Streams;
using Windows.Graphics.Imaging;
using Microsoft.UI.Xaml.Media.Imaging;

namespace MeloX;

sealed partial class Desktop
{
    async Task<string> CheckDj()
    {
        if(!Smoke || queue.Items.Count!=0) throw new InvalidOperationException("DJ isolation");
        static void Invoke(Button button)=>((IInvokeProvider)FrameworkElementAutomationPeer.CreatePeerForElement(button)).Invoke();
        var folder=Directory.CreateDirectory(Path.Combine(smokeFolder,"dj")).FullName;
        async Task Add(string name,double tempo,double phase){
            var path=Path.Combine(folder,name+".wav");
            using var stream=new InMemoryRandomAccessStream();
            var png=await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId,stream);
            var pixels=Moon(512);
            if(phase>.2) for(int i=0;i<pixels.Length;i+=4) (pixels[i],pixels[i+2])=(pixels[i+2],pixels[i]);
            png.SetPixelData(BitmapPixelFormat.Bgra8,BitmapAlphaMode.Ignore,512,512,96,96,pixels);
            await png.FlushAsync();
            var image=new byte[stream.Size];
            using var reader=new DataReader(stream.GetInputStreamAt(0));
            await reader.LoadAsync((uint)image.Length);reader.ReadBytes(image);
            var tag=SignalTag(name,image);
            using var wave=new MemoryStream();
            using var w=new BinaryWriter(wave);
            w.Write(DjPulse.Signal(tempo,phase));w.Write("id3 "u8);w.Write(tag.Length);w.Write(tag);
            if(tag.Length%2>0) w.Write((byte)0);
            wave.Position=4;w.Write((int)wave.Length-8);
            await File.WriteAllBytesAsync(path,wave.ToArray());

        }
        async Task<string> Play(int index,string name,string expected){
            pairStarted=new(TaskCreationOptions.RunContinuationsAsynchronously);
            var before=waveStarts;
            var row=(Grid)sideRows.TryGetElement(index);
            Invoke((Button)row.Children[0]);
            var source=await pairStarted.Task.WaitAsync(TimeSpan.FromSeconds(9));
            if(waveStarts!=before+1 || !djInfo.Text.Contains(expected) || djData?.A.Bpm!=120 || djData.Left==null || djData.Right==null)
                throw new Exception("DJ route "+name+" "+djInfo.Text);
            string info=djInfo.Text;
            var art=(Grid)((Border)djCover.Child).Child;
            var center=(Image)art.Children[1];
            for(int i=0;i<30 && center.Source==null;i++) await Task.Delay(60);
            if(center.Source is not BitmapImage {PixelWidth:>0} || centerEntry!=queue.SelectedItem)
                throw new Exception("DJ central cover");
            string view=await Snapshot(name);
            if(sideScroll.ViewportHeight<65 || turntables[0].ActualWidth<150 || body.Visibility==Visibility.Visible ||
               djWaves.Children.Count<2) throw new Exception($"DJ layout {sideScroll.ViewportHeight} {turntables[0].ActualWidth}");
            if(view.Contains("HRESULT")) throw new Exception("DJ screenshot");
            if(index==0){
                var item=active;
                var selected=queue.SelectedItem;
                var oldVolume=transport.Volume;
                djVolume.Value=.38;
                if(Math.Abs(transport.Volume-.38)>.001) throw new Exception("DJ volume");
                djVolume.Value=oldVolume;
                ExitDj();
                if(active!=item || queue.SelectedItem!=selected || !djEnabled || transport.View.Visibility!=Visibility.Visible)
                    throw new Exception("DJ exit interrupted playback");
                OpenDj();
            }
            StopTrack();
            await source.Finished.WaitAsync(TimeSpan.FromSeconds(4));
            return view+" "+info;
        }
        try{
            await Add("脉冲 A",120,.1);
            await Add("脉冲 B",120,.28);
            await Add("脉冲 C",150,.1);
            Invoke(destinations["DJ 模式"]);
            await Task.Delay(500);
            if(djPanel.Visibility!=Visibility.Visible) throw new Exception("DJ panel");
            Invoke(djSwitch);
            await Task.Delay(400);
            if(!djEnabled) throw new Exception("DJ switch");
            localSort=1;
            await LocalMusic(await StorageFolder.GetFolderFromPathAsync(folder));
            localSearch!.Text="脉冲";
            await Task.Delay(400);
            if(results.Items.Count!=3) throw new Exception("DJ filter");
            // Hold the real worker so pause while analysis is pending is deterministic.
            if(!await djWorker.WaitAsync(TimeSpan.FromSeconds(1))) throw new Exception("busy worker");
            int baseline=waveStarts;
            try {
                var row=(Grid)((ListViewItem)results.Items[0]).Content;
                Invoke((Button)row.Children[0]);
                await Task.Delay(500);
                if(!djPending || queue.Items.Count!=3 || queue.SelectedIndex!=0 ||
                   djPanel.Visibility!=Visibility.Visible) throw new Exception("DJ local row context");
                TogglePlayback();
            } finally {djWorker.Release();}
            await Task.Delay(350);
            if(djPending || waveStarts!=baseline) throw new Exception("DJ obsolete start");
            string report=await Play(0,"dj-aligned","节拍对齐");
            AppWindow.Resize(new Windows.Graphics.SizeInt32(840,620));
            await Task.Delay(600);
            report+=await Play(1,"dj-fallback","回退");
            AppWindow.Resize(new Windows.Graphics.SizeInt32(1200,768));
            Invoke(djSwitch);
            await Task.Delay(250);
            if(djEnabled || djPending || !djOpen || transport.View.Visibility!=Visibility.Collapsed) throw new Exception("DJ disable");
            var a=(Entry)queue.Items[0];
            var b=(Entry)queue.Items[1];
            var transition=new MeloX.Audio.MixPlan(MeloX.Audio.MixKind.Smart,9.6,2.4,.28,1,1,MeloX.Audio.Fade.EqualPower,1);
            SyncSleeve(DominantSleeve(a,b,transition,10.79));
            int start=sleeveChanges;
            SyncSleeve(DominantSleeve(a,b,transition,10.81));
            SyncSleeve(DominantSleeve(a,b,transition,12));
            if(centerEntry!=b || sleeveChanges!=start+1) throw new Exception("DJ dominant handoff");
            SyncSleeve(a);SyncSleeve(b);
            await Task.Delay(700);
            if(centerEntry!=b || sleevesHost.Children.Count!=1) throw new Exception("DJ stale sleeve");
            bool prior=reduced;
            reduced=true;SyncSleeve(a);reduced=prior;
            if(centerEntry!=a || sleevesHost.Children.Count!=1) throw new Exception("DJ reduced motion");
            ExitDj();
            if(djOpen || transport.View.Visibility!=Visibility.Visible || body.Visibility!=Visibility.Visible) throw new Exception("DJ return");
            return report+" sleeve-midpoint/skip/reduced";
        } finally {
            pairStarted=null;StopTrack();
            editing=true;
            try{queue.Items.Clear();}finally{editing=false;}
            Page(false);
        }
    }
}
