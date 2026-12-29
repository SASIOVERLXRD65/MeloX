using System.Text.Json.Nodes;

namespace MeloX.Services;

public sealed partial class Netease
{
    static readonly HttpClient matcher=new(new HttpClientHandler{UseCookies=false,AllowAutoRedirect=false}) {
        Timeout=TimeSpan.FromSeconds(12),MaxResponseContentBufferSize=1024*1024
    };

    public static Item[] Candidates(JsonNode root)
    {
        Check(root);
        if(root["data"]?["result"] is not JsonArray results) return [];
        var songs=new JsonArray(results.OfType<JsonObject>().Select(o=>o["song"]?.DeepClone()).ToArray());
        return Parse(songs,Kind.Song).DistinctBy(s=>s.Id).ToArray();
    }

    public static async Task<Item[]> Match(string fingerprint,int seconds,CancellationToken ct)
    {
        if(seconds is <1 or >15 || fingerprint.Length is <4 or >8192 ||
           !Convert.TryFromBase64String(fingerprint,new byte[8192],out _))
            throw new ServiceError("未取得有效音频指纹");
        var uri="https://interface.music.163.com/api/music/audio/match?sessionId=0123456789abcdef"+
            $"&algorithmCode=shazam_v2&duration={seconds}&rawdata={Uri.EscapeDataString(fingerprint)}&times=1&decrypt=1";
        using var response=await matcher.GetAsync(uri,ct);
        if(!response.IsSuccessStatusCode) throw new ServiceError("识曲服务未接受请求");
        return Candidates(JsonNode.Parse(await response.Content.ReadAsByteArrayAsync(ct))!);
    }
}
