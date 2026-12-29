using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Windows.Media.Core;
using Windows.Media.Playback;
using MeloX.Audio;

namespace MeloX;

sealed partial class Desktop
{
    // Only a reference to this exact ephemeral entry can select the synthetic source.
    Entry? probeEntry;
    Uri? probeUri;
    async Task<string> CheckStream()
    {
        if(!Smoke) throw new InvalidOperationException();
        byte[] data=File.ReadAllBytes(CodecProbe.Fixture("mp3"));
        using var listener=new TcpListener(IPAddress.Loopback,0);
        listener.Start();
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(12));
        var ct=deadline.Token;
        int requests=0;
        async Task Serve()
        {
            while(!ct.IsCancellationRequested) {
                using var peer=await listener.AcceptTcpClientAsync(ct);
                try {
                    using var net=peer.GetStream();
                    using var reader=new StreamReader(net);
                    var first=await reader.ReadLineAsync(ct);
                    if(first is not ("GET /tone.mp3 HTTP/1.1" or "HEAD /tone.mp3 HTTP/1.1" or "GET /tone.mp3 HTTP/1.0")) continue;
                    int from=0,to=data.Length-1;
                    bool range=false;
                    while(await reader.ReadLineAsync(ct) is {Length:>0} line) {
                        if(!line.StartsWith("Range: bytes=",StringComparison.OrdinalIgnoreCase)) continue;
                        var split=line[13..].Split('-');
                        if(split.Length!=2 || !int.TryParse(split[0],out from)) continue;
                        if(int.TryParse(split[1],out int end)) to=Math.Min(end,to);
                        range=true;
                    }
                    if(from<0 || from>to) continue;
                    string header=range?$"206 Partial Content\r\nContent-Range: bytes {from}-{to}/{data.Length}":"200 OK";
                    var response=$"HTTP/1.1 {header}\r\nAccept-Ranges: bytes\r\nContent-Type: audio/mpeg\r\nContent-Length: {to-from+1}\r\nConnection: close\r\n\r\n";
                    await net.WriteAsync(System.Text.Encoding.ASCII.GetBytes(response),ct);
                    if(first.StartsWith("GET")) {
                        await net.WriteAsync(data.AsMemory(from,to-from+1),ct);
                        Interlocked.Increment(ref requests);
                    }
                } catch(IOException) {}
            }
        }
        var worker=Task.Run(Serve);
        try {
            probeUri=new Uri($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/tone.mp3");
            using var check=MediaSource.CreateFromUri(probeUri);
            await check.OpenAsync().AsTask(ct);
            if(!check.IsOpen || requests==0) throw new InvalidDataException("Loopback track missing");
            probeEntry=new Entry(new MeloX.Services.Item(1,"合成音频",MeloX.Services.Kind.Song),null);
            queue.Items.Add(probeEntry);
            queue.SelectedItem=probeEntry;
            if(active==null) throw new InvalidOperationException("Queue did not select URI");
            bool paused=false;
            for(int i=0;i<40 && active!=null;i++) {
                await Task.Delay(100,ct);
                if(player.PlaybackSession.PlaybackState==MediaPlaybackState.Playing && player.PlaybackSession.Position.TotalSeconds>.1) {
                    TogglePlayback();
                    await Task.Delay(100,ct);
                    paused=player.PlaybackSession.PlaybackState==MediaPlaybackState.Paused;
                    if(paused) TogglePlayback();
                    break;
                }
            }
            return $"loopback MP3 opened duration={check.Duration?.TotalSeconds:F2}s GET={requests} pauseObserved={paused} active={active!=null}";
        } finally {
            deadline.Cancel();
            StopTrack();
            queue.Items.Clear();
            probeEntry=null;
            probeUri=null;
            try { await worker; } catch(OperationCanceledException) {}
        }
    }
}
