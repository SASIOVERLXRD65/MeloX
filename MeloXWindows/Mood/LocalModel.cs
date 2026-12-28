using System.Security.Cryptography;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace MeloX.Mood;

// Background analysis only. The per-session cache stores scores, never PCM or file paths.
public sealed class LocalModel : IAsyncDisposable
{
    const string Digest="3397FCC5FB9BC71FF325D399BF31ABA7F1C3EDEC0FBBA427BF62CBD0A7D2BDA4";
    public const string Version="yamnet-v1-141fba1c-melox-1";
    readonly SemaphoreSlim gate=new(1,1);
    readonly Dictionary<(long,string),float[]> cache=new();
    InferenceSession? session;
    public bool Available => session!=null;
    public bool Enabled { get; set; }

    LocalModel() {}

    public static Task<LocalModel> OpenAsync(string path,CancellationToken token=default) => Task.Run(() => {
        var model=new LocalModel();
        try {
            if (new FileInfo(path).Length > 16*1024*1024) return model;
            byte[] data=File.ReadAllBytes(path);
            if (Convert.ToHexString(SHA256.HashData(data))!=Digest) return model;
            token.ThrowIfCancellationRequested();
            using var options=new SessionOptions { IntraOpNumThreads=1, InterOpNumThreads=1 };
            model.session=new InferenceSession(data,options);
            if(token.IsCancellationRequested) {
                model.session.Dispose();
                token.ThrowIfCancellationRequested();
            }
        } catch(Exception ex) when (ex is IOException or UnauthorizedAccessException or
            OnnxRuntimeException or TypeInitializationException or DllNotFoundException or OutOfMemoryException) {
            model.session=null;
        }
        return model;
    },token);

    public async Task<float[]?> PredictAsync(long? song,ReadOnlyMemory<float> patches,CancellationToken token)
    {
        if(!Enabled || !Available || patches.Length!=3*6144) return null;
        await gate.WaitAsync(token).ConfigureAwait(false);
        try {
            if(session==null || !Enabled) return null;
            var key=(song.GetValueOrDefault(),Version);
            if(song.HasValue && cache.TryGetValue(key,out var hit)) return (float[])hit.Clone();
            var scores=await Task.Run(() => {
                var result=new float[21];
                for(int i=0;i<3;i++) {
                    token.ThrowIfCancellationRequested();
                    var data=patches.Slice(i*6144,6144).ToArray();
                    if(!data.All(float.IsFinite)) return null;
                    var tensor=new DenseTensor<float>(data,new[]{1,1,96,64});
                    var input=NamedOnnxValue.CreateFromTensor("logMel",tensor);
                    using var output=session.Run(new[]{input});
                    var row=output.Single().AsEnumerable<float>().ToArray();
                    if(row.Length!=7 || !row.All(v=>v>=0 && v<=1)) return null;
                    row.CopyTo(result,i*7);
                }
                return result;
            },token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if(scores==null || !Enabled) return null;
            if(song.HasValue) {
                if(cache.Count>=256) cache.Remove(cache.Keys.First());
                cache[key]=(float[])scores.Clone();
            }
            return scores;
        } catch(Exception ex) when (ex is OnnxRuntimeException or OutOfMemoryException) {
            return null;
        } finally { gate.Release(); }
    }

    public async Task ClearAsync()
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try { cache.Clear(); } finally { gate.Release(); }
    }

    public async ValueTask DisposeAsync()
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try { cache.Clear(); session?.Dispose(); session=null; } finally { gate.Release(); }
    }
}
