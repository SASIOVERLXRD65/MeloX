using System.Net;
using System.Net.Http.Headers;

namespace MeloX.Audio;

// Synchronous facade for the sole PCM producer, never a UI or endpoint callback.
// Each read pins the original representation. No redirects, cookie jar or disk cache.
internal sealed class RangeAudio : Stream
{
    static readonly HttpClient client=new(new SocketsHttpHandler {
        UseCookies=false, AllowAutoRedirect=false, MaxResponseHeadersLength=32
    }) {Timeout=Timeout.InfiniteTimeSpan};
    const int Window=128*1024;
    readonly byte[] buffer=new byte[Window];
    readonly Uri uri;
    readonly CancellationTokenSource lifetime=new();
    CancellationToken preparing;
    long start=-1,length;
    int count;
    EntityTagHeaderValue? tag;
    bool disposed;
    readonly TimeSpan deadline;

    internal RangeAudio(Uri source,CancellationToken token,TimeSpan timeout,bool test=false)
    {
        if(!source.IsAbsoluteUri || source.UserInfo!="" || source.Fragment!="" ||
            !(test ? source.Scheme=="http" && source.Host=="127.0.0.1" :
                source.Scheme=="https" && source.IsDefaultPort &&
                (source.IdnHost.EndsWith(".music.126.net",StringComparison.OrdinalIgnoreCase) ||
                 source.IdnHost.EndsWith(".music.163.com",StringComparison.OrdinalIgnoreCase))))
            throw new InvalidDataException("Unsupported media origin");
        uri=source;preparing=token;deadline=timeout;
        try {Fetch(0).GetAwaiter().GetResult();} catch {Dispose();throw;}
    }

    // The selection token ends as Start replaces the old song. The new source
    // owns its own cancellation from then on.
    internal void Prepared()=>preparing=default;
    internal void Abort() {try {lifetime.Cancel();} catch(ObjectDisposedException) {}}

    async Task Fetch(long offset)
    {
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token,preparing);
        limit.CancelAfter(deadline);
        var ct=limit.Token;
        long end=offset+Window-1;
        if(length>0) end=Math.Min(end,length-1);
        using var request=new HttpRequestMessage(HttpMethod.Get,uri);
        request.Headers.Range=new RangeHeaderValue(offset,end);
        if(tag!=null) request.Headers.IfMatch.Add(tag);
        count=0;
        using var response=await client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,ct).ConfigureAwait(false);
        if(response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or
            HttpStatusCode.Gone or HttpStatusCode.PreconditionFailed)
            throw new UnauthorizedAccessException("Playback grant expired or source changed");
        var headers=response.Content.Headers;
        var range=headers.ContentRange;
        if(response.StatusCode!=HttpStatusCode.PartialContent || range?.Unit!="bytes" ||
            range.From!=offset || range.Length is not long total || total<44 || total>uint.MaxValue ||
            (length!=0 && total!=length) || range.To!=Math.Min(total-1,end) ||
            headers.ContentLength!=range.To-offset+1 || headers.ContentEncoding.Count!=0 ||
            response.Headers.ETag is not {IsWeak:false} current || current.Tag=="*" ||
            (tag!=null && !tag.Equals(current)))
            throw new InvalidDataException("Inconsistent byte range");
        int n=checked((int)headers.ContentLength.Value);
        using var body=await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await body.ReadExactlyAsync(buffer.AsMemory(0,n),ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        tag=current;length=total;start=offset;count=n;
    }

    public override int Read(Span<byte> dest)
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        lifetime.Token.ThrowIfCancellationRequested();
        preparing.ThrowIfCancellationRequested();
        if(Position<0) throw new IOException();
        if(dest.IsEmpty || Position>=length) return 0;
        if(Position<start || Position>=start+count) Fetch(Position).GetAwaiter().GetResult();
        int index=(int)(Position-start);
        int n=Math.Min(dest.Length,count-index);
        buffer.AsSpan(index,n).CopyTo(dest);
        Position+=n;
        return n;
    }

    public override int Read(byte[] data,int index,int size)=>Read(data.AsSpan(index,size));
    public override bool CanSeek=>!disposed;
    public override bool CanRead=>!disposed;
    public override bool CanWrite=>false;
    public override long Length=>length;
    public override long Position {get;set;}
    public override long Seek(long offset,SeekOrigin origin) {
        long basis=origin switch {SeekOrigin.Begin=>0,SeekOrigin.Current=>Position,SeekOrigin.End=>Length,_=>throw new ArgumentException()};
        long next=checked(basis+offset);
        if(next<0) throw new IOException();
        return Position=next;
    }
    public override void SetLength(long value)=>throw new NotSupportedException();
    public override void Write(byte[] data,int index,int size)=>throw new NotSupportedException();
    public override void Flush() {}
    protected override void Dispose(bool disposing)
    {
        if(disposing && !disposed) {
            disposed=true;
            Abort();
            lifetime.Dispose();
            Array.Clear(buffer);
        }
        base.Dispose(disposing);
    }
}

public sealed partial class WaveDeck
{
    public static WaveDeck PrepareStream(Uri authorized,CancellationToken token)=>
        FromRange(new RangeAudio(authorized,token,TimeSpan.FromSeconds(6)));
    public static WaveDeck PrepareLoopback(Uri fixture,CancellationToken token,int timeoutMs=3000)=>
        FromRange(new RangeAudio(fixture,token,TimeSpan.FromMilliseconds(timeoutMs),true));
    static WaveDeck FromRange(RangeAudio input)
    {
        try {
            var deck=new WaveDeck(input);
            input.Prepared();
            return deck;
        } catch {input.Dispose();throw;}
    }
    internal void AbortRead()=>(stream as RangeAudio)?.Abort();
}
