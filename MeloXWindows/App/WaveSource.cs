using System;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Threading.Tasks;
using MeloX.Audio;
using Windows.Media.Core;
using Windows.Media.MediaProperties;

namespace MeloX;

// MF owns presentation, device buffering, pause, volume and SMTC. Event handlers
// only defer requests. The sole producer serializes seeks with disk reads and DSP.
sealed class WaveSource : IDisposable
{
    readonly IPcmDeck deck;
    readonly BlockingCollection<Work> requests=new(16);
    readonly record struct Work(MediaStreamSourceStartingRequest? Start,MediaStreamSourceStartingRequestDeferral? StartDone,
        MediaStreamSourceSampleRequest? Sample,MediaStreamSourceSampleRequestDeferral? SampleDone)
    {
        public void Complete() {
            try { StartDone?.Complete(); SampleDone?.Complete(); }
            catch(COMException) { } // Source closed while a request was pending.
        }
    }
    public readonly MediaStreamSource Source;
    public readonly Task Finished;
    public volatile Effect Effect;
    public volatile string? ReadFailure;
    int closed;
    long delivered;
    public long Delivered=>Interlocked.Read(ref delivered);
    public string Format=>$"{deck.Rate} Hz · {deck.Channels} 声道 · {deck.Bits} 位 PCM";

    public WaveSource(IPcmDeck input,Effect effect)
    {
        deck=input;
        Effect=effect;
        var encoding=AudioEncodingProperties.CreatePcm((uint)deck.Rate,(uint)deck.Channels,32);
        encoding.Subtype=MediaEncodingSubtypes.Float;
        Source=new MediaStreamSource(new AudioStreamDescriptor(encoding)) {
            CanSeek=true,Duration=TimeSpan.FromTicks(deck.Ticks(deck.Frames)),
            BufferTime=TimeSpan.FromMilliseconds(80)
        };
        Source.Starting+=Starting;
        Source.SampleRequested+=Requested;
        Finished=Task.Factory.StartNew(Produce,CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default);
    }

    void Starting(MediaStreamSource sender,MediaStreamSourceStartingEventArgs args)
    {
        var request=args.Request;
        Submit(new Work(request,request.GetDeferral(),null,null));
    }
    void Requested(MediaStreamSource sender,MediaStreamSourceSampleRequestedEventArgs args)
    {
        var request=args.Request;
        Submit(new Work(null,null,request,request.GetDeferral()));
    }
    void Submit(Work work)
    {
        try { if(requests.TryAdd(work)) return; }
        catch(InvalidOperationException) { }
        work.Complete();
        Fail();
    }
    void Fail()
    {
        if(Volatile.Read(ref closed)==0) {
            try { Source.NotifyError(MediaStreamSourceErrorStatus.Other); }
            catch(Exception) { }
        }
    }

    void Produce()
    {
        using(deck) {
            foreach(var work in requests.GetConsumingEnumerable()) {
                try {
                    if(Volatile.Read(ref closed)!=0 || ReadFailure!=null) continue;
                    if(work.Start is {} start) {
                        if(start.StartPosition is {} time)
                            start.SetActualStartPosition(TimeSpan.FromTicks(deck.Seek(time.Ticks)));
                        continue;
                    }
                    long first=deck.Ticks(deck.Position);
                    int frames=deck.Read(Effect);
                    if(frames==0) {work.Sample!.Sample=null;continue;}
                    // A distinct immutable packet belongs to MF until it releases the sample.
                    // Never alias the reusable PCM workspace or touch device callbacks.
                    var packet=MemoryMarshal.AsBytes(deck.Samples(frames)).ToArray();
                    var sample=MediaStreamSample.CreateFromBuffer(packet.AsBuffer(),TimeSpan.FromTicks(first));
                    sample.Duration=TimeSpan.FromTicks(deck.Ticks(deck.Position)-first);
                    if(Volatile.Read(ref closed)==0) {
                        work.Sample!.Sample=sample;
                        Interlocked.Add(ref delivered,frames);
                    }
                } catch(Exception ex) {
                    if(Volatile.Read(ref closed)==0) {
                        ReadFailure=ex switch {
                            UnauthorizedAccessException=>"播放授权过期或音源已变化，请重新播放",
                            OperationCanceledException=>"读取音频超时，请重新播放",
                            _=>"双曲音源读取中断，请检查网络或文件"
                        };
                        Fail();
                    }
                }
                finally { work.Complete(); }
            }
        }
    }

    public void Dispose()
    {
        if(Interlocked.Exchange(ref closed,1)!=0) return;
        requests.CompleteAdding();
        if(deck is OverlapDeck pair) pair.AbortReads();
        Source.Starting-=Starting;
        Source.SampleRequested-=Requested;
    }
}
