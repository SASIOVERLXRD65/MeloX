using System.Net;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace MeloX.Services;

public sealed class Permit
{
    internal Uri Source {get;}
    public string Name {get;}
    public string Quality {get;}
    internal long Size {get;}
    internal string? Checksum {get;}
    Permit(Uri uri,string name,string level,long size,string? checksum)
        =>(Source,Name,Quality,Size,Checksum)=(uri,name,level,size,checksum);

    public static Permit Parse(JsonNode reply,long owner,long id,string requested)
    {
        var row=reply["data"];
        if(owner<=0 || id<=0 || reply["code"]?.GetValue<int>()!=200 || row is not JsonObject ||
           row["id"]?.GetValue<long>()!=id || row["freeTrialInfo"]!=null ||
           row["code"] is {} code && code.GetValue<int>()!=200 ||
           row["type"]?.ToString().ToLowerInvariant() is not ("mp3" or "flac" or "m4a" or "aac" or "wav"))
            throw new ServiceError("未获下载授权或格式不支持");
        var uri=Netease.MediaUri(row["url"]?.ToString());
        var level=row["level"]?.ToString()??requested;
        if(!Netease.Levels.Contains(level)) throw new ServiceError("无法确认下载音质");
        return new(uri,$"{owner}-{id}-{level}.{row["type"]!.ToString().ToLowerInvariant()}",level,
            row["size"]?.GetValue<long>()??0,row["md5"]?.ToString());
    }
}

public static class Downloads
{
    const long Max=1024L*1024*1024;
    static readonly HttpClient Client=new(new HttpClientHandler {UseCookies=false,AllowAutoRedirect=false});
    public static async Task<string> Fetch(Permit permit,string directory,CancellationToken ct)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(15));
        using var response=await Client.GetAsync(permit.Source,HttpCompletionOption.ResponseHeadersRead,timeout.Token);
        return await Install(permit,response,directory,timeout.Token);
    }

    static bool ValidHeader(string name, ReadOnlySpan<byte> data) => Path.GetExtension(name) switch {
        ".wav"=>data.StartsWith("RIFF"u8) && data[8..].StartsWith("WAVE"u8),
        ".flac"=>data.StartsWith("fLaC"u8),
        ".m4a"=>data[4..].StartsWith("ftyp"u8),
        ".mp3" or ".aac"=>data.StartsWith("ID3"u8) || data[0]==255 && (data[1]&224)==224,
        _=>false
    };

    internal static async Task<string> Install(Permit permit,HttpResponseMessage response,string directory,CancellationToken ct)
    {
        long? length=response.Content.Headers.ContentLength;
        if(response.StatusCode!=HttpStatusCode.OK || length is <=0 or >Max || permit.Size is <0 or >Max ||
           (permit.Size==0 && length==null) || response.Content.Headers.ContentType?.MediaType?.StartsWith("text/")==true)
            throw new ServiceError("下载响应无效");
        Directory.CreateDirectory(directory);
        var target=Path.Combine(directory,permit.Name);
        var temp=target+"."+Guid.NewGuid().ToString("N")+".part";
        try {
            await using var src=await response.Content.ReadAsStreamAsync(ct);
            using var checksum=IncrementalHash.CreateHash(HashAlgorithmName.MD5);
            long total=0;
            byte[] block=new byte[65536];
            await using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true)) {
                int n;
                while((n=await src.ReadAsync(block,ct))>0) {
                    total+=n;
                    if(total>Max || permit.Size>0 && total>permit.Size) throw new ServiceError("下载大小异常");
                    checksum.AppendData(block,0,n);
                    await output.WriteAsync(block.AsMemory(0,n),ct);
                }
            }
            if(total==0 || length.HasValue && total!=length || permit.Size>0 && total!=permit.Size ||
               !string.IsNullOrEmpty(permit.Checksum) && !string.Equals(Convert.ToHexString(checksum.GetHashAndReset()),permit.Checksum,StringComparison.OrdinalIgnoreCase))
                throw new ServiceError("下载校验失败，原文件已保留");
            byte[] header=new byte[12];
            using(var check=File.OpenRead(temp)) check.ReadExactly(header);
            if(!ValidHeader(permit.Name,header)) throw new ServiceError("文件内容与音频格式不符");
            ct.ThrowIfCancellationRequested();
            File.Move(temp,target,true);
            return target;
        } finally { File.Delete(temp); }
    }
}
