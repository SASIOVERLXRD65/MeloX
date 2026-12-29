using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MeloX.Services;

public enum Kind { Song=1, Album=10, Artist=100, Playlist=1000, Podcast=1009 }
public record Item(long Id, string Name, Kind Kind, string Artist="",long Creator=0,string? Cover=null,long Milliseconds=0,long Plays=0,long Tracks=0,bool SystemList=false,long ArtistId=0,long AlbumId=0)
{
    public string Duration=>Milliseconds>0?$"{Milliseconds/60000}:{Milliseconds/1000%60:00}":"";
    public string DisplayName => Artist.Length==0 ? Name : $"{Name} · {Artist}";
}
public record Account(long Id,string Name,string? Avatar=null);
public sealed class ServiceError(string message):Exception(message)
{
    public bool SecurityCheck { get; internal init; }
    public Uri? VerificationPage { get; internal init; }
}

public sealed partial class Netease : IDisposable
{
    static readonly Uri Site=new("https://music.163.com/");
    static readonly Uri Api=new("https://interface.music.163.com/");
    readonly CookieContainer jar=new();
    readonly HttpClient client;
    public Account? User {get;private set;}
    volatile bool webExpired;
    // Similar songs use the web origin, not the playback API subdomain.
    public bool CanRecommend=>User!=null && !webExpired && jar.GetCookies(new Uri(Site,"weapi/v1/discovery/simiSong"))["MUSIC_U"] is {Expired:false,Value.Length:>0};
    public bool MusicSessionAvailable=>User!=null && jar.GetCookies(Api)["MUSIC_U"] is {Expired:false};
    public static readonly string[] Levels=["standard","exhigh","lossless","hires","jyeffect","sky","jymaster"];

    public Netease():this(null) {}
    internal Netease(Func<CookieContainer,HttpMessageHandler>? fixture)
    {
        client=new HttpClient(fixture?.Invoke(jar)??new HttpClientHandler { CookieContainer=jar,AllowAutoRedirect=false,
            AutomaticDecompression=DecompressionMethods.All }) { Timeout=TimeSpan.FromSeconds(15), MaxResponseContentBufferSize=8*1024*1024 };
        client.DefaultRequestHeaders.Referrer=Site;
        client.DefaultRequestHeaders.Add("x-os","web");
        client.DefaultRequestHeaders.UserAgent.ParseAdd("MeloX/1.0 (Windows NT 10.0; Win64; x64)");
    }

    async Task<JsonNode> Request(Uri uri,Dictionary<string,string>? fields,CancellationToken ct)
    {
        using var request=new HttpRequestMessage(fields==null?HttpMethod.Get:HttpMethod.Post,uri);
        if(fields!=null) request.Content=new FormUrlEncodedContent(fields);
        using var response=await client.SendAsync(request,ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if(uri.Host==Site.Host && User!=null && uri.AbsolutePath.StartsWith("/weapi/") &&
           response.StatusCode==HttpStatusCode.Unauthorized) webExpired=true;
        if(uri.Host==Site.Host && (int)response.StatusCode is >=300 and <500) {
            if(response.StatusCode==HttpStatusCode.TooManyRequests)
                throw new ServiceError("网易云限制了请求频率，请稍后重试");
            if(response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized) {
                try {
                    if(JsonNode.Parse(await response.Content.ReadAsByteArrayAsync(ct)) is JsonObject denied)
                        CheckChallenge(denied);
                } catch(JsonException) { }
            }
            throw new ServiceError($"网易云拒绝了请求（HTTP {(int)response.StatusCode}），请稍后重试");
        }
        response.EnsureSuccessStatusCode();
        var root=JsonNode.Parse(await response.Content.ReadAsByteArrayAsync(ct)) ?? throw new ServiceError("网易云响应为空");
        if(uri.Host==Site.Host && root is JsonObject login) CheckChallenge(login);
        return root;
    }

    // Only launch this literal. Never relay service parameters or arbitrary redirects.
    const string SafetyPage="https://qa-yyy.igame.163.com/anquanhuanjingfengxian";
    static void CheckChallenge(JsonObject root)
    {
        var data=root["data"] as JsonObject;
        var body=Number(root["code"])==8821 ? root : data;
        if(body==null || Number(body["code"])!=8821) return;
        bool allowed=(body["redirectUrl"]??root["redirectUrl"]??data?["redirectUrl"])?.ToString()==SafetyPage;
        bool required=Number(body["hitType"]??root["hitType"])==60001 ||
            body["message"]?.ToString()=="需要行为验证码验证";
        var reason=required ? "网易云要求行为验证（8821）" : "网易云安全检查未通过（8821）";
        throw new ServiceError(reason+(allowed
            ? "。请查看官方安全页，按提示处理后返回重试。网页不会自动登录 MeloX。"
            : "。请在网易云官方 App 检查账号安全，稍后重试。")) {
            SecurityCheck=true,
            VerificationPage=allowed ? new Uri(SafetyPage) : null
        };
    }

    static ServiceError LoginFailure(int code,string stage) => code switch {
        -462 or 8810 or 10004 => new($"网易云拒绝本次{stage}（{code}），请在官方 App 检查账号状态。"),
        _ => new($"网易云{stage}失败（{code}），请核对后稍后重试")
    };

    string? sentPhone;
    public async Task SendSms(string phone,CancellationToken ct)
    {
        if(phone.Length!=11 || !phone.StartsWith('1') || !phone.All(char.IsAsciiDigit))
            throw new ServiceError("请输入 11 位中国大陆手机号");
        var root=await Request(new Uri(Site,"api/sms/captcha/sent"),
            new(){{"ctcode","86"},{"secrete","music_middleuser_pclogin"},{"cellphone",phone}},ct);
        ct.ThrowIfCancellationRequested();
        int code=Number(root["code"]);
        if(code!=200 || root["data"]?.ToString()=="false") throw LoginFailure(code,"发送短信");
        sentPhone=phone;
    }

    public async Task LoginSms(string phone,string captcha,CancellationToken ct)
    {
        if(sentPhone!=phone) throw new ServiceError("请先为当前号码发送验证码");
        if(captcha.Length is <4 or >8 || !captcha.All(char.IsAsciiDigit))
            throw new ServiceError("请检查短信验证码");
        var root=await Request(new Uri(Site,"api/w/login/cellphone"),
            new(){{"type","1"},{"https","true"},{"phone",phone},{"countrycode","86"},{"captcha",captcha},{"remember","true"}},ct);
        ct.ThrowIfCancellationRequested();
        int code=Number(root["code"]);
        if(code!=200) throw LoginFailure(code,"短信登录");
        await Verify(ct);
    }

    public async Task<string> BeginLogin(CancellationToken ct)
    {
        var root=await Request(new Uri(Site,"api/login/qrcode/unikey"),new(){{"type","3"}},ct);
        if(Number(root["code"])!=200) throw LoginFailure(Number(root["code"]),"创建二维码");
        return (root["unikey"]??root["data"]?["unikey"])?.GetValue<string>() is {Length:>0} key
            ? key : throw new ServiceError("未取得二维码");
    }

    public async Task<int> Poll(string key,CancellationToken ct)
    {
        var reply=await Request(new Uri(Site,"api/login/qrcode/client/login"),new(){{"key",key},{"type","3"}},ct);
        ct.ThrowIfCancellationRequested();
        int code=Number(reply["code"]);
        if(code==200 && reply["data"] is JsonObject body && body["code"]!=null)
            code=Number(body["code"]);
        if(code is 800 or 801 or 802) return code;
        // Some responses finish the HTTP transaction without a distinct QR
        // status. Only accept a scoped session and an independent account check.
        if(code is 803 or 200) {
            // Authorization may consume the QR key. Retry the profile request, never that key.
            for(int attempt=0;;attempt++) {
                try { await Verify(ct); break; }
                catch(Exception e) when(attempt<2 && !ct.IsCancellationRequested &&
                    e is HttpRequestException or TaskCanceledException) {
                    await Task.Delay(300*(attempt+1),ct);
                }
                catch(Exception e) when(!ct.IsCancellationRequested && e is HttpRequestException or TaskCanceledException) {
                    throw new ServiceError("已收到授权响应，但账号核验连接失败，请刷新二维码");
                }
            }
            return 803;
        }
        throw LoginFailure(code,"扫码登录");
    }

    static int Number(JsonNode? value)=>int.TryParse(value?.ToString(),out var number)?number:-1;

    public static bool IsLoginOrigin(string url) =>
        Uri.TryCreate(url,UriKind.Absolute,out var u) && u.Scheme=="https" && u.IsDefaultPort &&
        u.IdnHost=="music.163.com" && u.UserInfo.Length==0;

    public async Task ConfirmWeb(string? session,string? csrf,CancellationToken ct,string? sessionDomain=null,string? csrfDomain=null)
    {
        ct.ThrowIfCancellationRequested();
        if(string.IsNullOrWhiteSpace(session)) throw new ServiceError("尚未取得会话，请先在本页登录网易云");
        void Add(string name,string value,string? domain) {
            if(value.Length>4000 || value.Any(c=>c<'!' || c>'~' || c is ';' or ',' or '"'))
                throw new ServiceError("网页会话无效，请重新登录");
            var cookie=new Cookie(name,value,"/"){Secure=true,HttpOnly=true};
            // Keep host-only cookies host-only. Narrow parent cookies to the music subdomain.
            if(domain is ".music.163.com" or ".163.com") cookie.Domain=".music.163.com";
            jar.Add(Site,cookie);
        }
        Add("MUSIC_U",session,sessionDomain);
        if(!string.IsNullOrEmpty(csrf)) Add("__csrf",csrf,csrfDomain);
        await Verify(ct);
    }

    async Task Verify(CancellationToken ct)
    {
        var uri=new Uri(Site,"api/w/nuser/account/get");
        if(string.IsNullOrWhiteSpace(jar.GetCookies(uri)["MUSIC_U"]?.Value))
            throw new ServiceError("未收到有效登录会话，请重新登录");
        var root=await Request(uri,null,ct);
        ct.ThrowIfCancellationRequested();
        if(Number(root["code"])!=200 || !long.TryParse(root["account"]?["id"]?.ToString(),out long id) || id<=0)
            throw new ServiceError("账号核验未通过，请重新登录");
        string? avatar=null;
        if(root["profile"]?["avatarUrl"]?.ToString() is {Length:>0} address) {
            try { avatar=CheckedCover(address).AbsoluteUri; } catch(ServiceError) {}
        }
        webExpired=false;
        User=new(id,root["profile"]?["nickname"]?.ToString()??"网易云账号",avatar);
    }

    public byte[] Export()
    {
        if(User==null) throw new ServiceError("尚未验证账号");
        return JsonSerializer.SerializeToUtf8Bytes(jar.GetCookies(new Uri(Site,"api/w/nuser/account/get")).Cast<Cookie>()
            .Where(c=>c.Name is "MUSIC_U" or "__csrf" && !c.Expired)
            .Select(c=>new SessionCookie(c.Name,c.Value,c.Domain,c.Path,c.Expires)).ToArray());
    }
    record SessionCookie(string Name,string Value,string Domain,string Path,DateTime Expires);
    public async Task Restore(byte[] bytes,CancellationToken ct)
    {
        foreach(var c in JsonSerializer.Deserialize<SessionCookie[]>(bytes)??[]) {
            if(c.Name is not ("MUSIC_U" or "__csrf") || c.Domain.TrimStart('.') is not ("music.163.com" or "163.com")) continue;
            var cookie=new Cookie(c.Name,c.Value,c.Path) {Secure=true,HttpOnly=true,Expires=c.Expires};
            if(c.Domain.StartsWith('.')) cookie.Domain=c.Domain;
            jar.Add(Site,cookie);
        }
        await Verify(ct);
    }

    static void Check(JsonNode root)
    {
        int code=root["code"]?.GetValue<int>()??0;
        if(code!=200) throw new ServiceError(code is 301 or 401 ? "请重新登录" : $"网易云返回错误 {code}");
    }

    // Same request format as NeteaseDirectClient.eapi. Never forward the jar to a media URL.
    async Task<JsonNode> Call(string route,JsonObject fields,CancellationToken ct)
    {
        var uri=new Uri(Api,"eapi/"+route);
        var now=DateTimeOffset.UtcNow;
        var header=new JsonObject {["os"]="pc",["osver"]=Environment.OSVersion.Version.ToString(),
            ["buildver"]=now.ToUnixTimeSeconds().ToString(),["requestId"]=$"{now.ToUnixTimeMilliseconds()}_{RandomNumberGenerator.GetInt32(1000,10000)}"};
        if(User!=null) foreach(Cookie cookie in jar.GetCookies(uri))
            if(cookie.Name is "MUSIC_U" or "__csrf") header[cookie.Name]=cookie.Value;
        fields["header"]=header;
        fields["e_r"]=false;
        string path="/api/"+route,json=fields.ToJsonString();
        string digest=Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes($"nobody{path}use{json}md5forencrypt"))).ToLowerInvariant();
        using var aes=Aes.Create();
        aes.Key=Encoding.ASCII.GetBytes("e82ckenh8dichen8");
        var body=aes.EncryptEcb(Encoding.UTF8.GetBytes($"{path}-36cd479b6b5-{json}-36cd479b6b5-{digest}"),PaddingMode.PKCS7);
        var root=await Request(uri,new(){{"params",Convert.ToHexString(body)}},ct);
        Check(root);
        return root;
    }

    public static Item[] Parse(JsonNode? list,Kind kind)
    {
        if(list is not JsonArray rows) return [];
        var result=new List<Item>();
        // Some album rows repeat metadata keys. JsonElement can read the
        // fields we need without materializing a duplicate-key dictionary.
        using var doc=JsonDocument.Parse(rows.ToJsonString());
        foreach(var row in doc.RootElement.EnumerateArray()) {
            if(row.ValueKind!=JsonValueKind.Object) continue;
            var item=row.TryGetProperty("mainSong",out var song)?song:row;
            if(item.ValueKind!=JsonValueKind.Object || !item.TryGetProperty("id",out var value)
               || value.ValueKind!=JsonValueKind.Number || !value.TryGetInt64(out var id) || id<=0
               || !item.TryGetProperty("name",out var name) || name.ValueKind!=JsonValueKind.String
               || name.GetString() is not {Length:>0} title) continue;
            string artists="";
            if((item.TryGetProperty("artists",out var ar) || item.TryGetProperty("ar",out ar))
                && ar.ValueKind==JsonValueKind.Array)
                artists=string.Join(" / ",ar.EnumerateArray().Where(x=>x.ValueKind==JsonValueKind.Object &&
                    x.TryGetProperty("name",out _)).Select(x=>x.GetProperty("name").ToString()));
            if(kind==Kind.Podcast && item.TryGetProperty("dj",out var dj) && dj.ValueKind==JsonValueKind.Object &&
                dj.TryGetProperty("nickname",out var host)) artists=host.ToString();
            long owner=0;
            if(kind==Kind.Playlist && item.TryGetProperty("userId",out var creator) && creator.ValueKind==JsonValueKind.Number) creator.TryGetInt64(out owner);
            static long Count(JsonElement e,string key)=>e.TryGetProperty(key,out var v) &&
                v.ValueKind==JsonValueKind.Number && v.TryGetInt64(out var n) && n>0?n:0;
            var album=item;
            if(item.TryGetProperty("al",out var al) || item.TryGetProperty("album",out al))
                if(al.ValueKind==JsonValueKind.Object) album=al;
            string? cover=null;
            if(album.TryGetProperty("picUrl",out var pic) || album.TryGetProperty("coverImgUrl",out pic)) {
                try { cover=MediaUri(pic.ToString()).AbsoluteUri; } catch(ServiceError) {}
            }
            result.Add(new(id,title,kind,artists,owner,cover,Math.Max(Count(item,"dt"),Count(item,"duration")),
                Math.Max(Count(item,"playCount"),Count(item,"playcount")),Count(item,"trackCount"),Count(item,"specialType")==5,
                ar.ValueKind==JsonValueKind.Array && ar.GetArrayLength()>0 && ar[0].ValueKind==JsonValueKind.Object?Count(ar[0],"id"):0,
                al.ValueKind==JsonValueKind.Object?Count(al,"id"):0));
        }
        return result.ToArray();
    }

    public async Task<Item[]> Search(string text,Kind kind,CancellationToken ct,int offset=0)
    {
        var root=await Call("search/get",new(){["s"]=text,["type"]=(int)kind,["limit"]=30,["offset"]=offset},ct);
        string key=kind switch {Kind.Song=>"songs",Kind.Album=>"albums",Kind.Artist=>"artists",Kind.Playlist=>"playlists",_=>"djRadios"};
        return Parse(root["result"]?[key],kind);
    }
    async Task<Item[]> PublicPlaylists(string path,string key,CancellationToken ct)
    {
        var data=await Request(new Uri(Site,path),null,ct);
        Check(data);
        return Parse(data[key],Kind.Playlist);
    }

    public async Task<Item[]> Discover(CancellationToken ct)
    {
        if(User==null) return await PublicPlaylists("api/personalized/playlist?limit=12","result",ct);
        return Parse((await Call("personalized/playlist",new(){["limit"]=30,["total"]=true,["n"]=1000},ct))["result"],Kind.Playlist);
    }

    public async Task<Item[]> Browse(string category,CancellationToken ct)
    {
        if(category=="推荐") return await Discover(ct);
        if(category=="排行榜" && User==null) return await PublicPlaylists("api/toplist","list",ct);
        if(category=="排行榜") return Parse((await Call("toplist",new(),ct))["list"],Kind.Playlist);
        if(category=="播客") return await Podcasts(ct);
        if(category=="云盘") return await CloudPage(0,ct);
        bool premium=category=="精品";
        var fields=new JsonObject {["cat"]=premium?"全部":category,["limit"]=50,["total"]=true};
        if(premium) fields["lasttime"]=0;
        else { fields["order"]="hot"; fields["offset"]=0; }
        return Parse((await Call(premium?"playlist/highquality/list":"playlist/list",fields,ct))["playlists"],Kind.Playlist);
    }

    public async Task<Item[]> Trending(CancellationToken ct)
    {
        var blocks=(await Call("homepage/block/page",new(){["refresh"]=false},ct))["data"]?["blocks"] as JsonArray;
        var block=blocks?.OfType<JsonObject>().FirstOrDefault(x=>
            x["uiElement"]?["subTitle"]?["title"]?.ToString().Contains("近期云村热播")==true);
        if(block?["creatives"] is not JsonArray groups) return [];
        var songs=new JsonArray();
        foreach(var group in groups.OfType<JsonObject>())
            if(group["resources"] is JsonArray rows)
                foreach(var row in rows.OfType<JsonObject>())
                    if(row["resourceExtInfo"]?["songData"] is JsonObject song) songs.Add(song.DeepClone());
        return Parse(songs,Kind.Song).DistinctBy(x=>x.Id).ToArray();
    }

    public async Task<Item[]> Open(Item item,CancellationToken ct)
    {
        var id=item.Id;
        JsonNode? songs=item.Kind switch {
            Kind.Playlist => (await Call("v6/playlist/detail",new(){["id"]=id,["n"]=100,["s"]=8},ct))["playlist"]?["tracks"],
            Kind.Album => (await Call($"v1/album/{id}",new(),ct))["songs"],
            Kind.Artist => (await Call($"v1/artist/{id}",new(),ct))["hotSongs"],
            Kind.Podcast => (await Call("dj/program/byradio",new(){["radioId"]=id,["limit"]=50,["offset"]=0,["asc"]=false},ct))["programs"],
            _ => null
        };
        return Parse(songs,Kind.Song);
    }

    public async Task<Item[]> MyPlaylists(CancellationToken ct)
    {
        var id=User?.Id??throw new ServiceError("请先扫码登录");
        var data=await Call("user/playlist",new(){["uid"]=id,["limit"]=2000,["offset"]=0,["includeVideo"]=true},ct);
        var lists=Parse(data["playlist"],Kind.Playlist);
        if(lists.Length>0 && lists[0].Creator==id && !lists.Any(x=>x.SystemList && x.Creator==id))
            lists[0]=lists[0] with {SystemList=true};
        return lists;
    }

    public async Task<Item[]> Daily(CancellationToken ct)
    {
        if(User==null) throw new ServiceError("请先扫码登录");
        return Parse((await Call("v3/discovery/recommend/songs",new(),ct))["data"]?["dailySongs"],Kind.Song);
    }

    public async Task<HashSet<long>> Favorites(CancellationToken ct)
    {
        return (await FavoriteOrder(ct)).ToHashSet();
    }

    public async Task<Item[]> Songs(IEnumerable<long> ids,CancellationToken ct)
    {
        var batch=ids.Take(100).Select(id=>new {id}).ToArray();
        if(batch.Length==0) return [];
        return Parse((await Call("v3/song/detail",new(){["c"]=JsonSerializer.Serialize(batch)},ct))["songs"],Kind.Song);
    }

    public async Task Like(long id,bool value,CancellationToken ct)
    {
        if(User==null) throw new ServiceError("请先扫码登录");
        await Call("radio/like",new(){["alg"]="itembased",["trackId"]=id,["like"]=value,["time"]="3"},ct);
    }

    public async Task<(Uri uri,string description,string badge)> Stream(long id,string level,CancellationToken ct)
    {
        if(!Levels.Contains(level) || id<=0) throw new ArgumentException();
        var fields=new JsonObject {["ids"]=$"[{id}]",["level"]=level,["encodeType"]="flac"};
        if(level=="sky") fields["immerseType"]="c51";
        JsonNode root;
        try { root=await Call("song/enhance/player/url/v1",fields,ct); }
        catch(HttpRequestException error) when(error.StatusCode!=null) {
            throw new ServiceError($"网易云播放请求失败（HTTP {(int)error.StatusCode}）");
        }
        catch(OperationCanceledException) when(!ct.IsCancellationRequested) {
            throw new ServiceError("请求播放地址超时，请检查网络后重试");
        }
        Uri url;
        try {url=ReadStream(root,id);}
        catch(ServiceError error) when(User!=null && !MusicSessionAvailable && !error.Message.Contains("试听")) {
            throw new ServiceError(error.Message+" · 官网已登录，音乐接口无可用会话");
        }
        catch(ServiceError error) when(User==null && !error.Message.Contains("试听")) {
            throw new ServiceError(error.Message+" · 未登录，可点头像登录");
        }
        return (url,StreamDescription(root,id,level),StreamBadge(root,id));
    }

    public static string QualityLabel(string? level)=>level switch {
        "standard"=>"标准","exhigh"=>"极高","lossless"=>"无损","hires"=>"高解析",
        "jyeffect"=>"高清环绕声","sky"=>"沉浸环绕声","jymaster"=>"超清母带",_=>""
    };

    internal static string StreamBadge(JsonNode root,long id)=>
        QualityLabel((root["data"] as JsonArray)?.FirstOrDefault(r=>r?["id"]?.GetValue<long>()==id)?["level"]?.ToString());

    internal static string StreamDescription(JsonNode root,long id,string requested)
    {
        var row=(root["data"] as JsonArray)?.FirstOrDefault(r=>r?["id"]?.GetValue<long>()==id);
        var level=row?["level"]?.ToString();
        var rate=Number(row?["br"]);
        string actual=level!=null && Levels.Contains(level)?level:"未标注";
        return $"请求 {requested} · 返回 {actual}"+(rate>0?$" · {rate/1000} kbps":"");
    }

    public static Uri ReadStream(JsonNode root,long id)
    {
        var row=(root["data"] as JsonArray)?.FirstOrDefault(r=>r?["id"]?.GetValue<long>()==id);
        if(row==null) throw new ServiceError("网易云未返回本曲的播放信息");
        int code=Number(row["code"]);
        if(code is 301 or 401) throw new ServiceError("请点头像重新登录网易云");
        if(row["freeTrialInfo"]!=null) throw new ServiceError("仅提供试听，未获得完整播放权限");
        if(code==404) throw new ServiceError("网易云未找到可用音源（404）");
        if(code!=200) throw new ServiceError($"网易云未授权播放（{code}），请检查账号、地区或音质");
        if(string.IsNullOrWhiteSpace(row["url"]?.ToString())) throw new ServiceError("网易云未提供播放地址，请检查权限或音质");
        return MediaUri(row["url"]?.ToString());
    }

    public static Uri CheckedCover(string address)=>MediaUri(address);

    internal static Uri MediaUri(string? address)
    {
        if(Uri.TryCreate(address,UriKind.Absolute,out var uri) &&
           uri.Scheme is "https" or "http" && uri.UserInfo=="" && uri.IsDefaultPort &&
           (uri.Host.EndsWith(".music.126.net",StringComparison.OrdinalIgnoreCase) ||
            uri.Host.EndsWith(".music.163.com",StringComparison.OrdinalIgnoreCase)))
            return new UriBuilder(uri){Scheme="https",Port=-1}.Uri;
        throw new ServiceError("此音质不可播放，请检查版权、会员权限或音质选择");
    }

    public void Dispose()=>client.Dispose();
}
