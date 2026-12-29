using MeloX.Audio;
using System.Linq;
using System;
using System.IO;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using Microsoft.UI.Xaml.Media.Imaging;
using MeloX.Lyrics;
using Windows.Devices.Enumeration;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using System.Threading;
using MeloX.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MeloX;

sealed partial class Desktop
{
    readonly string smokeFolder=Path.Combine(Path.GetTempPath(),"MeloX-"+Guid.NewGuid().ToString("N"));
    bool verifyingState;

    async Task<string> InspectSignal(StorageFile file)
    {
        string info;
        try {
            var endpoints=await DeviceInformation.FindAllAsync(DeviceClass.AudioRender);
            info=$"AudioRender endpoints={endpoints.Count}";
        } catch(Exception e) { info=$"Endpoint query HRESULT={e.HResult:X8}"; }
        try {
            var temp=await StorageFolder.GetFolderFromPathAsync(smokeFolder);
            var output=await temp.CreateFileAsync("resampled.wav");
            var profile=MediaEncodingProfile.CreateWav(AudioEncodingQuality.Low);
            profile.Audio=AudioEncodingProperties.CreatePcm(16000,1,16);
            var transcoder=new MediaTranscoder { AlwaysReencode=true };
            var prepare=await transcoder.PrepareFileTranscodeAsync(file,output,profile);
            if(!prepare.CanTranscode) return info+"; transcoder: "+prepare.FailureReason;
            await prepare.TranscodeAsync();
            ulong size=(await output.GetBasicPropertiesAsync()).Size;
            info+=$"; resampled wave bytes={size}";
        } catch(Exception e) { info+=$"; transcoder HRESULT={e.HResult:X8}"; }
        return info;
    }

    async Task<string> Snapshot(string name,UIElement? surface=null,bool live=false)
    {
        try {
            if(!live) await Task.Delay(360);
            var image=new RenderTargetBitmap();
            if(live) await image.RenderAsync(root,900,0); else await image.RenderAsync(surface??root);
            var buffer=await image.GetPixelsAsync();
            using var reader=DataReader.FromBuffer(buffer);
            var pixels=new byte[buffer.Length];
            reader.ReadBytes(pixels);
            var directory=Directory.CreateDirectory("visual-check");
            var folder=await StorageFolder.GetFolderFromPathAsync(directory.FullName);
            var output=await folder.CreateFileAsync(name+".png",CreationCollisionOption.ReplaceExisting);
            using var stream=await output.OpenAsync(FileAccessMode.ReadWrite);
            var encoder=await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId,stream);
            encoder.SetPixelData(BitmapPixelFormat.Bgra8,BitmapAlphaMode.Premultiplied,
                (uint)image.PixelWidth,(uint)image.PixelHeight,96,96,pixels);
            await encoder.FlushAsync();
            return $" {name}={image.PixelWidth}x{image.PixelHeight}";
        } catch(Exception e) {return $" {name} HRESULT={e.HResult:X8}";}
    }

    async Task<string> CheckLongLyrics()
    {
        string[] lines={"晨光落在窗沿","树梢还留着一滴雨","远处的车铃响起","沿着河岸走一走",
            "石桥映在水面","风从街角吹过来","纸船慢慢离岸","天边的云渐渐散开"};
        var yrc=new System.Text.StringBuilder();
        for(int i=0;i<48;i++) yrc.AppendLine($"[{i*1000},1000]{lines[i%lines.Length]}");
        lyrics.Display(new Timeline(yrc.ToString(),""),new Timeline("","[00:24.00]Morning light on the windowsill"));
        lyrics.Update(24.4);
        await Task.Delay(750);
        double? forward=lyrics.FocusError();
        string image=await Snapshot("focus");
        stagePlay.Pause=true;
        SwitchPanel(true);
        await Task.Delay(90);
        SwitchPanel(false);
        await Task.Delay(80);
        SwitchPanel(true);
        await Task.Delay(550);
        if(!immersiveQueue || lyrics.View.IsHitTestVisible || !nextPanel.IsHitTestVisible || upNext.Children.Count<2)
            throw new InvalidOperationException("Queue panel");
        if(queueRows.TryGetElement(1) is not Grid {Children.Count:2}) throw new InvalidOperationException("Queue row missing");
        image+=await Snapshot("stage-queue");
        if(displayedUpcoming.Length!=4 || displayedUpcoming[0]!=2 || displayedUpcoming.Contains(queue.SelectedIndex))
            throw new Exception("Upcoming includes history");
        static void InvokeMode(Button button) =>
            ((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)Microsoft.UI.Xaml.Automation.Peers.FrameworkElementAutomationPeer.CreatePeerForElement(button)).Invoke();
        InvokeMode(shuffleButton!);
        await Task.Delay(260);
        if(shuffled==null || Order()[0]!=0 || Order()[1]!=1 || Upcoming().Length!=4)
            throw new Exception("Shuffle lost prefix");
        var target=shuffleButton!;
        var pad=(ShufflePad)target.Tag;
        target.ContextFlyout.ShowAt(target);
        await Task.Delay(300);
        InvokeMode(pad.Choices[2]);
        await Task.Delay(320);
        if(pad.Plane.ActualWidth<210) throw new Exception("Shuffle pad unavailable");
        pad.SetPoint(20+(pad.Plane.ActualWidth-40)*.75,57.5);
        if((await Snapshot("shuffle-pad",pad.Panel)).Contains("HRESULT")) throw new Exception("Shuffle screenshot");
        InvokeMode(pad.Apply);
        await Task.Delay(350);
        if(preferences!=new Preferences(Strategy.Custom,.75,.25) || queue.SelectedIndex!=1 ||
            Order()[0]!=0 || Order()[1]!=1 || Upcoming().Distinct().Count()!=4)
            throw new Exception("Shuffle preferences or prefix");
        var toMove=(Entry)queue.Items[Upcoming()[^1]];
        MoveUpcoming(toMove,0);
        if(!ReferenceEquals(queue.Items[Upcoming()[0]],toMove)) throw new Exception("Play next");
        await Task.Delay(220);
        InvokeMode(loopButton!);
        await Task.Delay(220);
        if(repeat!=Repeat.All || Upcoming().Length!=5) throw new Exception("Loop all");
        InvokeMode(loopButton!);
        await Task.Delay(220);
        if(repeat!=Repeat.One) throw new Exception("Loop one");
        InvokeMode(continuationButton!);
        await Task.Delay(240);
        if(autoplay || !tailHint.Text.Contains("登录")) throw new Exception("Guest autoplay gate");
        image+=await Snapshot("queue-modes");
        repeat=Repeat.Off;
        autoplay=false;
        Randomize(false);
        var playing=queue.SelectedItem;
        var moved=(Entry)queue.Items[3];
        ChangeQueueRow(moved,-1,false);
        if(!ReferenceEquals(queue.Items[2],moved) || !ReferenceEquals(queue.SelectedItem,playing))
            throw new InvalidOperationException("Queue move changed track");
        ChangeQueueRow(moved,0,true);
        if(queue.Items.Contains(moved) || !ReferenceEquals(queue.SelectedItem,playing) || media.IsValueCreated)
            throw new InvalidOperationException("Queue removal changed track");
        for(int i=0;i<1361;i++) queue.Items.Add(new Entry(new Item(300+i,$"窗前练习 {i+1:00}",Kind.Song,"原创测试"),null));
        DrawQueue();
        await Task.Delay(350);
        nextPanel.ChangeView(null,nextPanel.ScrollableHeight,null,true);
        await Task.Delay(450);
        if(nextPanel.VerticalOffset<1000 || queueRows.TryGetElement(displayedUpcoming.Length-1)==null || queueRows.TryGetElement(0)!=null ||
           !ReferenceEquals(queue.SelectedItem,playing)) throw new InvalidOperationException("Queue virtualization 1366");
        image+=await Snapshot("queue-end");
        SwitchPanel(false);
        await Task.Delay(550);
        if(immersiveQueue || !lyrics.View.IsHitTestVisible || nextPanel.IsHitTestVisible) throw new InvalidOperationException("Lyric panel");
        image+=await Snapshot("stage-return");
        stagePlay.Pause=false;
        lyrics.Browse();
        lyrics.Update(25.1);
        await Task.Delay(100);
        double? held=lyrics.FocusError();
        lyrics.Reduced=true;
        lyrics.ResumeFocus();
        lyrics.Update(9.25);
        await Task.Delay(400);
        double? reverse=lyrics.FocusError();
        lyrics.Reduced=false;
        if(lyrics.Focus!=lines[1]) throw new InvalidOperationException("Backward seek focus lost");
        static string Format(double? value)=>value?.ToString("F1")??"unmeasured";
        return $"{image}; focus offsets DIP forward={Format(forward)} held={Format(held)} reverse={Format(reverse)}";
    }

    async Task<string> CheckPlayerViews()
    {
        status.Text=title.Text=miniTitle.Text="沿岸夜色";
        miniLine.Text="MeloX · 合成信号";
        string[] names={"晨光落在窗沿","沿岸夜色","风从街角吹过来","远处的车铃","水面上的石桥","纸船慢慢离岸"};
        editing=true;
        queue.Items.Clear();
        for(int i=0;i<names.Length;i++)
            queue.Items.Add(new Entry(new Item(100+i,names[i],Kind.Song,"MeloX · 自写测试",Milliseconds:120000+i*6000),null));
        queue.SelectedIndex=1;
        editing=false;
        ShowHome();
        DefaultScene();
        transport.SetCover(artwork.Source);
        await Task.Delay(150);
        if(transport.Artwork.Source!=artwork.Source || transport.Artwork.ActualWidth<30 ||
           Math.Abs(transport.Artwork.ActualWidth-transport.Artwork.ActualHeight)>1) throw new Exception("Square cover binding");
        transport.PreviewMark(true);
        await Task.Delay(450);
        string strip=await Snapshot("strip-pause");
        transport.PreviewMark(false);
        artist.Text="MeloX · 440 Hz";
        SetQuality("无损","请求 jymaster · 返回 lossless · 894 kbps");
        if(artist.Text.Contains("kbps") || status.Text.Contains("jymaster") || (string)qualityPill.Content!="无损") throw new Exception("Quality badge");
        var timeline=new Timeline("[0,1500](0,500)窗(500,1000)前\n[1500,2000](1500,900)落(2400,1100)雨\n[3500,2000](3500,2000)天晴","");
        lyrics.Display(timeline,new Timeline("","[00:01.50]Rain falls"),new Timeline("","[00:01.50]luò yǔ"));
        lyrics.Update(2.7);
        if(lyrics.Focus!="落雨") throw new InvalidOperationException("Lyric focus");
        int callbacks=0;
        void Frame(object? sender,object args)=>callbacks++;
        Microsoft.UI.Xaml.Media.CompositionTarget.Rendering+=Frame;
        var elapsedStage=System.Diagnostics.Stopwatch.StartNew();
        Full(true);
        if(!full || now.Visibility!=Visibility.Visible || !lyrics.HasText) throw new InvalidOperationException("Immersive layout");
        await Task.Delay(750);
        Microsoft.UI.Xaml.Media.CompositionTarget.Rendering-=Frame;
        var details=strip+$" presenter callbacks={callbacks} elapsedMs={elapsedStage.ElapsedMilliseconds} "+await Snapshot("immersive");
        if(original==null || sky==null) throw new InvalidOperationException("Missing fallback art");
        using(var generated=new InMemoryRandomAccessStream()) {
            var encoder=await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId,generated);
            encoder.SetPixelData(BitmapPixelFormat.Bgra8,BitmapAlphaMode.Ignore,448,448,96,96,original);
            await encoder.FlushAsync();
            await ReadPalette(generated,CancellationToken.None);
        }
        await Task.Delay(500);
        int count=paintedPills;
        RefreshCapsules();
        await Task.Delay(200);
        details+=$" pills={paintedPills} reused={paintedPills==count} scene={sceneId} art={cover.ActualWidth:F1}";
        stageVolume.Value=.61;
        if(Math.Abs(transport.Volume-.61)>.001) throw new InvalidOperationException("Stage volume link");
        stageVolume.Value=.25;
        lyrics.Update(.2);
        if(lyrics.Focus!="窗前") throw new InvalidOperationException("Lyric seek");
        details+=await CheckLongLyrics();
        details+=await StageChecks();
        if(paintedPills<1 || usingFallback) throw new InvalidOperationException("Scene palette or shader missing");
        Full(false);
        if(home.Visibility!=Visibility.Visible || queue.SelectedIndex!=1) throw new InvalidOperationException("Restore home and queue");
        lyrics.Display(null);
        editing=true;
        queue.Items.Clear();
        editing=false;
        Mini(true);
        if(mini) {
            details+=await Snapshot("compact");
            miniPlay.Pause=true;
            details+=await Snapshot("compact-pause");
            miniPlay.Pause=false;
            if(controls.ActualWidth>root.ActualWidth || controls.ActualHeight>root.ActualHeight)
                throw new InvalidOperationException("Compact controls clipped");
            Mini(false);
        } else details+=" compact unsupported";
        if(full || mini || body.Visibility!=Visibility.Visible) throw new InvalidOperationException("Presenter restore");
        return "; timed text, seek and presenter restore passed;"+details;
    }

    async Task<string> CheckMotion()
    {
        var card=(FrameworkElement)heroes.Children[0];
        var visual=Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(card);
        ScaleTo(card,1.012f,1.012f,160,true);
        ScrubMotion(true,true);
        await Task.Delay(75);
        var done=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var batch=visual.Compositor.CreateScopedBatch(Microsoft.UI.Composition.CompositionBatchTypes.Animation);
        batch.Completed+=(_,_)=>done.TrySetResult(true);
        ScaleTo(card,1,1,160,true);
        ScrubMotion(false,false);
        batch.End();
        bool completed=await Task.WhenAny(done.Task,Task.Delay(2200))==done.Task;
        reduced=true;
        ScrubMotion(true,true);
        var rail=Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(transport.Track);
        if(Math.Abs(rail.Scale.Y-3.99f)>.001) throw new InvalidOperationException("Pressed track scale");
        ScrubMotion(false,false);
        if(rail.Scale.Y!=1) throw new InvalidOperationException("Track release");
        reduced=false;
        return $" reversalBatch={completed} reducedTrack=3.99->1";
    }

    async Task<string> CheckGlassCache()
    {
        async Task Settle() {
            for(int i=0;i<80 && refreshingGlass;i++) await Task.Delay(25);
            if(refreshingGlass || applied==null || transport.View.Background==null)
                throw new InvalidOperationException($"No glass frame reads={glassReads} applied={glassUpdates}");
        }
        await Settle();
        int reads=glassReads, swaps=glassBitmaps, allocations=filter.Resizes;
        var source=readback;
        int oldBytes=4*(int)home.ActualWidth*(int)home.ActualHeight;
        for(int i=0;i<20;i++) { RefreshGlass(); await Settle(); }
        await Settle();
        if(glassReads!=reads) throw new InvalidOperationException("Redundant stationary read");
        // An actual visual invalidation at the same size must reuse data buffers.
        InvalidateArt();
        await Settle();
        if(glassBitmaps!=swaps || filter.Resizes!=allocations || !ReferenceEquals(source,readback) ||
            glassReads!=reads+1 || source.Length>oldBytes/5) throw new InvalidOperationException("Glass reuse");
        return $" cacheHits=20 sameSizeReuse=True readbackBytes={source.Length}/{oldBytes} lensBytes={filter.Input.Length}";
    }

    async Task SmokeCheck()
    {
        try {
            ShowShelf(new[]{
                new Item(1,"清晨 · 窗前的光",Kind.Playlist,Plays:2570000),new Item(2,"慢慢走过小城",Kind.Playlist,Plays:270000,Tracks:151),
                new Item(3,"雨后的街角",Kind.Playlist),new Item(4,"沿岸夜色",Kind.Playlist),new Item(5,"远山",Kind.Playlist)});
            AddStrip(trending,"近期云村热播",recommendations);
            ShowHome();
            await Task.Delay(850);
            RefreshGlass();
            string captures=$"scale={root.XamlRoot.RasterizationScale} "+await Snapshot("home");
            if(heroes.ActualWidth<400 || transport.View.ActualWidth<400) throw new InvalidOperationException("Missing home layout");
            AppWindow.Resize(new Windows.Graphics.SizeInt32(840,620));
            captures+=await Snapshot("home-small");
            var avatarPeer=Microsoft.UI.Xaml.Automation.Peers.FrameworkElementAutomationPeer.CreatePeerForElement(homeAvatar);
            ((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)avatarPeer).Invoke();
            await Task.Delay(180);
            if(actions.Children.Count!=3) throw new InvalidOperationException("Login choices");
            captures+=await Snapshot("login-options");
            int beforeWeb=catalog.Children.Count;
            await StartWebLogin(offline:true);
            captures+=await Snapshot("private-login-empty");
            if(!notice.Text.Contains("尚未取得会话") || api.User!=null) throw new Exception("Empty private profile accepted");
            AccountAction();
            if(catalog.Children.Count!=beforeWeb) throw new Exception("Private login cancel");
            captures+=" private-web-empty-cancel=ok";
            AccountAction(true);
            captures+=await Snapshot("sms-login");
            var form=(Microsoft.UI.Xaml.Controls.StackPanel)actions.Children[0];
            if(form.ActualHeight<90 || form.ActualWidth<260) throw new InvalidOperationException("SMS form layout");
            var field=(Microsoft.UI.Xaml.Controls.PasswordBox)form.Children[1];
            field.Password="000000";
            ShowHome();
            if(signingIn || field.Password.Length!=0) throw new InvalidOperationException("SMS cancel");
            await Task.Delay(500);
            captures+=await CheckGlassCache();
            captures+=" backdrop="+(transport.View.Background!=null);
            captures+=await CheckMotion();
            try { captures+=await LensChecks(); }
            catch(Exception error) { captures+=" optics-check-failed "+error.ToString(); }
            await Task.Delay(300);
            optics=false;
            glassGeneration++;
            RefreshGlass();
            captures+=await Snapshot("home-legacy");
            optics=true;
            glassGeneration++;
            glassOn=false;
            ApplySurface();
            captures+=await Snapshot("home-opaque");
            if(transport.View.Background!=null) throw new InvalidOperationException("Opaque retained backdrop");
            glassOn=true;
            ApplySurface();
            home.ChangeView(null,105,null,true);
            captures+=await Snapshot("home-scroll");
            captures+=$" scrollY={home.VerticalOffset} sampled={transport.View.Background!=null}";
            home.ChangeView(null,0,null,true);
            root.RequestedTheme=ElementTheme.Light;
            captures+=await Snapshot("home-light");
            glassOn=false;
            ApplySurface();
            captures+=await Snapshot("home-light-opaque");
            glassOn=true;
            ApplySurface();
            SearchLanding();
            await Task.Delay(350);
            captures+=await Snapshot("search-light");
            Filter(3);
            query.Text="清晨";
            captures+=await Snapshot("search-input");
            Filter(0);
            query.Text="";
            root.RequestedTheme=ElementTheme.Dark;
            captures+=await Snapshot("search");
            if(results.Items.Count<7 || query.ActualWidth<60) throw new InvalidOperationException("Search landing missing");
            AppWindow.Resize(new Windows.Graphics.SizeInt32(1200,768));
            ShowHome();
            await Task.Delay(600);
            captures+=await Snapshot("home-restored");
            var favorites=new[]{new Item(9,"晨间练习",Kind.Song,"合成测试",Milliseconds:124000),
                new Item(10,"风声",Kind.Song,"合成测试",Milliseconds:93000)};
            await SelectSection("音乐",favorites);
            captures+=await Snapshot("music");
            await SelectSection("播客",[new Item(71,"合成电台",Kind.Podcast)]);
            captures+=await Snapshot("podcasts");
            await SelectSection("云盘");
            captures+=await Snapshot("cloud-guest");
            await SelectSection("音乐");
            if(sectionBody.Visibility!=Visibility.Visible || sectionBody.Children.Count<4) throw new Exception("Feed restore");
            await SelectSection("推荐");
            DiscoverPage("排行榜",recommendations);
            captures+=await Snapshot("charts");
            await Messages();
            captures+=await Snapshot("messages-guest");
            ShowHome();
            await Task.Delay(400);
            var wavePeer=Microsoft.UI.Xaml.Automation.Peers.FrameworkElementAutomationPeer.CreatePeerForElement(recognitionButton);
            ((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)wavePeer).Invoke();
            await Task.Delay(200);
            if(!notice.Text.Contains("听歌识曲") || actions.Children.Count!=2) throw new Exception("Recognition entry");
            captures+=await Snapshot("recognition");
            using(var sample=new MemoryStream()) {
                using var writer=new BinaryWriter(sample,System.Text.Encoding.UTF8,true);
                writer.Write("RIFF"u8);
                writer.Write(96036);
                writer.Write("WAVEfmt "u8);
                writer.Write(16);
                writer.Write((short)1);
                writer.Write((short)1);
                writer.Write(8000);
                writer.Write(16000);
                writer.Write((short)2);
                writer.Write((short)16);
                writer.Write("data"u8);
                writer.Write(96000);
                for(int i=0;i<48000;i++) writer.Write((short)(9800*Math.Sin(i*(double)i*.00002)));
                writer.Flush();
                sample.Position=0;
                var signal=ReadSample(sample);
                if(signal.Length!=48000) throw new Exception("Recognition sample count");
                var fingerprint=await Fingerprint(signal,browse.Token);
                if(Convert.FromBase64String(fingerprint).Length<16) throw new Exception("Fingerprint empty");
                captures+=" offline-fingerprint=ok";
            }
            DiscoverPage("推荐",recommendations);
            await Task.Delay(400);
            captures+=await Snapshot("discovery");
            AppWindow.Resize(new Windows.Graphics.SizeInt32(840,620));
            captures+=await Snapshot("discovery-small");
            if(((StackPanel)home.Content).ActualWidth<350) throw new Exception("Discovery layout");
            liked=new(){9,10};
            await OpenCollection(fixture:new SongCollection([9,10],(_,_)=>Task.FromResult(favorites)));
            captures+=await Snapshot("library-small");
            if(libraryFilter!.ActualWidth<300) throw new Exception("Pinned search width");
            AppWindow.Resize(new Windows.Graphics.SizeInt32(1200,768));
            captures+=await Snapshot("library");
            await OrderFavorites(true);
            if(visible[0].Id!=10) throw new Exception("Oldest first");
            await OrderFavorites(false);
            if(visible[0].Id!=9) throw new Exception("Latest first");
            libraryFilter!.Text="晨间";
            captures+=await Snapshot("library-search");
            if(FilteredSongs().Length!=1 || results.Items.Count!=1 || results.Items[0] is not Microsoft.UI.Xaml.Controls.ListViewItem {Tag:long id} || id!=9)
                throw new InvalidOperationException($"Library filter count={results.Items.Count}");
            var savedFilter=libraryFilter;
            Full(true);
            await Task.Delay(110);
            Full(false);
            await Task.Delay(400);
            if(libraryFilter!=savedFilter || libraryFilter.Text!="晨间" || results.Items.Count!=1)
                throw new InvalidOperationException("Library lost during F11 reversal");
            captures+=" library-reverse=ok";
            libraryFilter.Text="";
            await Task.Delay(400);
            if(results.Items.Count!=2) throw new InvalidOperationException("Library clear");
            liked.Remove(9);
            RenderResults();
            if(results.Items.Count!=1) throw new InvalidOperationException("Library removal");
            liked=null;
            await OpenCollection(new Item(70,"日落练习",Kind.Playlist),new SongCollection(
                Enumerable.Range(1,205).Select(i=>(long)i).ToArray(),
                (ids,_)=>Task.FromResult(ids.Select(i=>new Item(i,$"合成练习 {i}",Kind.Song,"自写测试",Milliseconds:130000)).Reverse().ToArray())));
            await ShowSongs(200);
            if(visible.Length!=5 || visible[0].Id!=201) throw new Exception("Playlist pagination");
            captures+=await Snapshot("playlist-detail");
            captures+=await LibrarySmoke();
            captures+=await QueueContextChecks();
            Page(true);
            if(catalog.Visibility!=Visibility.Visible || quality.SelectedIndex!=0 || api.User!=null)
                throw new InvalidOperationException("Unexpected startup state");
            Page(false);
            var path=Path.GetFullPath("signal.wav");
            if(!File.Exists(path)) throw new FileNotFoundException("Missing synthetic test signal");
            var file=await StorageFile.GetFileFromPathAsync(path);
            queue.Items.Add(new Entry(null,file));
            queue.Items.Add(new Entry(null,file));
            editing=true;
            queue.SelectedIndex=0;
            editing=false;
            EditQueue(1);
            if(queue.SelectedIndex!=1) throw new InvalidOperationException("Queue move");
            transport.Volume=.25;
            preferences=new(Strategy.Custom,.21,.84);
            repeat=Repeat.All;
            Randomize(true);
            verifyingState=true;
            SaveState();
            verifyingState=false;
            var encrypted=File.ReadAllBytes(Path.Combine(smokeFolder,"queue.v1"));
            if(System.Text.Encoding.UTF8.GetString(encrypted).Contains("signal.wav")) throw new InvalidDataException("Plain queue");
            queue.Items.Clear();
            transport.Volume=.5;
            preferences=new();
            repeat=Repeat.Off;
            shuffled=null;
            await RestoreState();
            if(queue.Items.Count!=2 || queue.SelectedIndex!=1 || transport.Volume!=.25 || media.IsValueCreated)
                throw new InvalidOperationException("Queue restore");
            if(shuffled?.Count!=2 || repeat!=Repeat.All || preferences!=new Preferences(Strategy.Custom,.21,.84))
                throw new Exception("Queue coordinates restore");
            repeat=Repeat.Off;shuffled=null;preferences=new();
            EditQueue(0,true);
            if(queue.Items.Count!=1) throw new InvalidOperationException("Queue delete");
            string result=captures+" loaded; catalog; DPAPI queue restore, reorder, removal and volume passed";
            result+=await CheckPlayerViews();
            if(media.IsValueCreated) throw new InvalidOperationException("Render probe created audio");
            if(Environment.GetCommandLineArgs().Length>0 && Array.Exists(Environment.GetCommandLineArgs(),s=>s=="--signal")) {

                result+=await VolumeCheck();
                SoundDialog();
                await Task.Delay(500);
                if(soundDialog?.Content is not ScrollViewer {Content:StackPanel controlsPanel})
                    throw new InvalidOperationException("No local effect controls");
                ((ToggleSwitch)controlsPanel.Children[0]).IsOn=true;
                ((ComboBox)controlsPanel.Children[2]).SelectedIndex=(int)MeloX.Audio.Mode.Bass;
                ((Slider)controlsPanel.Children[3]).Value=60;
                var compare=(ToggleSwitch)controlsPanel.Children[4];
                compare.IsOn=true;
                if(!CurrentEffect().Target.Bypass) throw new InvalidOperationException("Comparison bypass");
                compare.IsOn=false;
                if(CurrentEffect().Strength!=.6 || CurrentEffect().Target.Bass<=0 || CurrentEffect().Target.Bypass)
                    throw new InvalidOperationException("No local bass preset");
                result+=await Snapshot("effects",controlsPanel);
                var probe=(Button)controlsPanel.Children[controlsPanel.Children.Count-2];
                var diagnostic=(TextBlock)controlsPanel.Children[controlsPanel.Children.Count-1];
                ((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)
                    Microsoft.UI.Xaml.Automation.Peers.FrameworkElementAutomationPeer.CreatePeerForElement(probe)).Invoke();
                for(int i=0;i<300 && !diagnostic.Text.StartsWith("离线处理通过") && !diagnostic.Text.StartsWith("自检未完成");i++)
                    await Task.Delay(100);
                if(!diagnostic.Text.Contains("双路交叉淡化 144000"))
                    throw new InvalidOperationException("Overlap self-test failed: "+diagnostic.Text.Split('\n')[0]);
                result+="; "+diagnostic.Text.Split('\n')[0];
                soundDialog.Hide();
                await Task.Delay(400);
                result+="; "+await CheckLocalCodecs();
                result+="; "+await CheckStream();
                result+="; "+await CheckQueuePair();
                result+="; "+await CheckDj();
                queue.Items.Add(new Entry(null,file));
                result+="; "+await InspectSignal(file);
                int priorStarts=waveStarts;
                TogglePlayback();
                for(int wait=0;wait<100 && waveStarts==priorStarts;wait++) await Task.Delay(50);
                if(queue.SelectedIndex!=0 || !media.IsValueCreated || waveStarts!=priorStarts+1)
                    throw new InvalidOperationException("Play did not start the queued signal");
                result+="; DSP MediaPlayer source selected";
                double elapsed=0;
                for(int i=0;i<60;i++) {
                    await Task.Delay(100);
                    if(active==null) break;
                    elapsed=Math.Max(elapsed,player.PlaybackSession.Position.TotalSeconds);
                    if(elapsed>.65) break;
                }
                File.WriteAllText("media.result",elapsed>.65 ? $"System media clock advanced {elapsed:F3}s" :
                    "No verified clock advance: "+status.Text);
            }
            if(Array.Exists(Environment.GetCommandLineArgs(),s=>s=="--metadata")) {
                using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(10));
                try {
                    Page(true);
                    visible=await api.Search("钢琴",Kind.Album,timeout.Token);
                    RenderResults();
                    result+=$"; online album rows={results.Items.Count}";
                } catch(Exception e) {result+="; metadata unavailable: "+e.GetType().Name;}
            }
            if(Array.Exists(Environment.GetCommandLineArgs(),s=>s=="--public-playlists") && api.User==null) {
                StopTrack();
                status.Text="MeloX · 暂未播放";
                trending.Children.Clear();
                moreHome.Children.Clear();
                using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(19));
                try {
                    var playlists=await api.Discover(timeout.Token);
                    ShowShelf(playlists);
                    ShowHome();
                    int CountArtwork() {
                        var sources=new System.Collections.Generic.HashSet<string>();
                        foreach(Button button in shelf.Children) {
                            var tile=(Grid)((StackPanel)button.Content).Children[0];
                            if(tile.Children[1] is Image {Source:BitmapImage bmp} && bmp.PixelWidth>0 && bmp.PixelHeight>0)
                                sources.Add((string)((Image)tile.Children[1]).Tag);
                        }
                        return sources.Count;
                    }
                    for(int i=0;i<74 && CountArtwork()<5;i++) await Task.Delay(200,timeout.Token);
                    result+=$" public playlists={playlists.Length} decoded={CountArtwork()}";
                    if(CountArtwork()>=2) result+=await Snapshot("public-home");
                } catch(Exception e) {result+=" public unavailable="+e.GetType().Name;}
            }
            File.WriteAllText("smoke.ok",result);
        } catch(Exception error) {
            File.WriteAllText("smoke.error",error.ToString());
            Environment.ExitCode=4;
        } finally {
            if(Directory.Exists(smokeFolder)) Directory.Delete(smokeFolder,true);
        }
    }
}
