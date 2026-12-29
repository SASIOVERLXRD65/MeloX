using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace MeloX;

// In-process synthetic test only. No path lookup or forwarding.
internal sealed class PairFixture : IAsyncDisposable
{
    readonly TcpListener listener=new(IPAddress.Loopback,0);
    readonly CancellationTokenSource stop=new();
    readonly byte[] data;
    readonly Task loop;
    int calls;
    public int Requests=>Volatile.Read(ref calls);
    public Uri Address(string scenario)=>new($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/{scenario}.wav");
    public TaskCompletionSource Stalled {get;}=new(TaskCreationOptions.RunContinuationsAsynchronously);

    public PairFixture(byte[] tone)
    {
        data=tone;
        listener.Start();
        loop=Task.Run(Serve);
    }
    async Task Serve()
    {
        var token=stop.Token;
        while(!token.IsCancellationRequested) {
            using var socket=await listener.AcceptTcpClientAsync(token);
            try {
                using var net=socket.GetStream();
                using var reader=new StreamReader(net);
                var request=await reader.ReadLineAsync(token);
                if(request==null || !request.StartsWith("GET /")) continue;
                int start=-1,end=-1;
                bool matched=false;
                while(await reader.ReadLineAsync(token) is {Length:>0} line) {
                    if(line.StartsWith("If-Match: \"v1\"",StringComparison.OrdinalIgnoreCase)) matched=true;
                    if(!line.StartsWith("Range: bytes=",StringComparison.OrdinalIgnoreCase)) continue;
                    var parts=line[13..].Split('-');
                    if(parts.Length!=2 || !int.TryParse(parts[0],out start) || !int.TryParse(parts[1],out end)) break;
                }
                Interlocked.Increment(ref calls);
                if(start<0 || start>end || start>=data.Length || end-start>=131072 || (start>0 && !matched)) continue;
                end=Math.Min(end,data.Length-1);
                int size=end-start+1;
                var scenario=request.Split(' ')[1];
                if(scenario=="/slow.wav" || (start>0 && scenario=="/hang.wav")) {
                    Stalled.TrySetResult();
                    await Task.Delay(1000,token);
                    continue;
                }
                string code=scenario switch {
                    "/redirect.wav"=>"302 Found\r\nLocation: /good.wav",
                    "/denied.wav"=>"403 Forbidden",
                    "/expired.wav" when start>0=>"412 Precondition Failed",
                    "/ignore.wav"=>"200 OK",
                    _=>"206 Partial Content"
                };
                string tag=scenario=="/changed.wav" && start>0?"v2":"v1";
                int left=scenario=="/wrong.wav"?start+1:start;
                string header=$"HTTP/1.1 {code}\r\nConnection: close\r\nContent-Type: audio/wav\r\nETag: \"{tag}\"\r\nContent-Length: {size}\r\nContent-Range: bytes {left}-{end}/{data.Length}\r\n\r\n";
                await net.WriteAsync(Encoding.ASCII.GetBytes(header),token);
                if(scenario=="/short.wav" && start>0) size/=2;
                await net.WriteAsync(data.AsMemory(start,size),token);
            } catch(IOException) {}
        }
    }

    public async ValueTask DisposeAsync()
    {
        stop.Cancel();
        try {await loop;} catch(OperationCanceledException) {}
        finally {listener.Stop();stop.Dispose();}
    }
}
