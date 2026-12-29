using System.Text.Json.Nodes;
using System.Security.Cryptography;
using System.Text;
using System.Numerics;

namespace MeloX.Services;

public sealed partial class Netease
{
    public async Task<string[]> Lyrics(long id,CancellationToken ct)
    {
        var data=await Call("song/lyric/v1",new(){["id"]=id,["cp"]=false,["tv"]=0,["lv"]=0,
            ["rv"]=0,["kv"]=0,["yv"]=0,["ytv"]=0,["yrv"]=0},ct);
        return new[]{"yrc","lrc","ytlrc","tlyric","yromalrc","romalrc"}
            .Select(k=>data[k]?["lyric"]?.ToString()??"").ToArray();
    }

    long RequireUser()=>User?.Id??throw new ServiceError("请先登录");

    // Match the existing Apple client's WEAPI envelope for playlists and messages.
    async Task<JsonNode> WebCall(string route,JsonObject fields,CancellationToken ct)
    {
        RequireUser();
        var uri=new Uri(Site,"weapi/"+route);
        fields["csrf_token"]=jar.GetCookies(uri)["__csrf"]?.Value??"";
        string secret=RandomNumberGenerator.GetString("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789",16);
        static string Encode(string text,string key) {
            using var aes=Aes.Create();
            aes.Key=Encoding.ASCII.GetBytes(key);
            return Convert.ToBase64String(aes.EncryptCbc(Encoding.UTF8.GetBytes(text),"0102030405060708"u8,PaddingMode.PKCS7));
        }
        string data=Encode(Encode(fields.ToJsonString(),"0CoJUm6Qyw8W8jud"),secret);
        using var rsa=RSA.Create();
        rsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String("MIGfMA0GCSqGSIb3DQEBAQUAA4GNADCBiQKBgQDgtQn2JZ34ZC28NWYpAUd98iZ37BUrX/aKzmFbt7clFSs6sXqHauqKWqdtLkF2KexO40H1YTX8z2lSgBBOAxLsvaklV8k4cBFK9snQXE9/DDaFt6Rr7iVZMldczhC0JNgTz+SHXT6CBHuX3e9SdB1Ua44oncaTWz7OBGLbCiK45wIDAQAB"),out _);
        var pub=rsa.ExportParameters(false);
        var message=new BigInteger(Encoding.ASCII.GetBytes(secret),isUnsigned:true);
        var cipher=BigInteger.ModPow(message,new BigInteger(pub.Exponent!,true,true),new BigInteger(pub.Modulus!,true,true));
        string key=Convert.ToHexString(cipher.ToByteArray(true,true)).PadLeft(pub.Modulus!.Length*2,'0').ToLowerInvariant();
        var reply=await Request(uri,new(){{"params",data},{"encSecKey",key}},ct);
        if(Number(reply["code"]) is 301 or 401) webExpired=true;
        Check(reply);
        return reply;
    }

    public async Task<Item[]> Similar(long seed,CancellationToken ct)
    {
        if(!CanRecommend) throw new ServiceError("自动续播需要有效的官网会话");
        var data=await WebCall("v1/discovery/simiSong",new(){["songid"]=seed,["offset"]=0,["limit"]=50},ct);
        return Parse(data["songs"],Kind.Song);
    }

    public static Item[] NewRecommendations(Item[] candidates,IEnumerable<long> played)
    {
        var ids=played.ToHashSet();
        return candidates.Where(s=>s.Kind==Kind.Song && s.Id>0 && ids.Add(s.Id)).Take(25).ToArray();
    }

    public async Task<long> CreatePlaylist(string name,bool hidden,CancellationToken ct)
    {
        if(name.Trim().Length is 0 or >40) throw new ServiceError("歌单名应为 1 到 40 个字符");
        var reply=await WebCall("playlist/create",new(){["name"]=name.Trim(),["privacy"]=hidden?"10":"0",["type"]="NORMAL"},ct);
        long id=reply["playlist"]?["id"]?.GetValue<long>()??0;
        return id>0?id:throw new ServiceError("请刷新核对创建结果");
    }

    void Own(Item playlist)
    {
        if(playlist.Creator!=RequireUser() || playlist.Kind!=Kind.Playlist || playlist.Id<=0)
            throw new ServiceError("仅可编辑自己创建的歌单");
    }

    public async Task DeletePlaylist(Item playlist,CancellationToken ct)
    {
        Own(playlist);
        if(playlist.SystemList) throw new ServiceError("系统收藏歌单不可删除");
        await WebCall("playlist/remove",new(){["ids"]=$"[{playlist.Id}]"},ct);
    }

    public async Task ChangeTrack(Item playlist,Item song,bool add,CancellationToken ct)
    {
        Own(playlist);
        if(song.Kind!=Kind.Song || song.Id<=0) throw new ServiceError("无效曲目");
        await Call("v1/playlist/manipulate/tracks",new(){["op"]=add?"add":"del",["pid"]=playlist.Id,
            ["trackIds"]=System.Text.Json.JsonSerializer.Serialize(new[]{song.Id.ToString()}),["imme"]="true"},ct);
    }

    public async Task<Item[]> PlaylistPage(long id,int offset,CancellationToken ct)
    {
        var list=(await Call("v6/playlist/detail",new(){["id"]=id,["n"]=100,["s"]=8},ct))["playlist"];
        if(list?["trackIds"] is not JsonArray ids || ids.Count==0)
            return offset==0?Parse(list?["tracks"],Kind.Song):[];
        var page=ids.Skip(offset).Take(100).Select(x=>x?["id"]?.GetValue<long>()??0).Where(x=>x>0).ToArray();
        var songs=(await Songs(page,ct)).DistinctBy(x=>x.Id).ToDictionary(x=>x.Id);
        return page.Where(songs.ContainsKey).Select(x=>songs[x]).ToArray();
    }

    public async Task<Permit> AuthorizeDownload(Item song,string level,CancellationToken ct)
    {
        long owner=RequireUser();
        if(song.Kind!=Kind.Song || song.Id<=0 || !Levels.Contains(level)) throw new ServiceError("无效下载请求");
        var fields=new JsonObject {["id"]=song.Id,["level"]=level};
        if(level=="sky") fields["immerseType"]="c51";
        var reply=await Call("song/enhance/download/url/v1",fields,ct);
        return Permit.Parse(reply,owner,song.Id,level);
    }
}
