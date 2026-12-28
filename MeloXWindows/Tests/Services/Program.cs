using MeloX.Services;
using System.Text.Json.Nodes;

using var api=new Netease();
if(args.Contains("--live")){
    foreach(var name in new[]{"search","discover","qr"}) {
        try {
            if(name=="qr") Console.WriteLine($"QR key available: {(await api.BeginLogin(default)).Length>0}");
            else {
                var list=name=="search"?await api.Search("钢琴",Kind.Song,default):await api.Discover(default);
                Console.WriteLine($"{name} count {list.Length}");
                if(name=="discover" && list.Length>0) Console.WriteLine($"playlist count {(await api.Open(list[0],default)).Length}");
            }
        } catch(Exception e) {
            Console.WriteLine($"{name}: {e.GetType().Name}, status {(e as HttpRequestException)?.StatusCode} {(e as ServiceError)?.Message}");
            Environment.ExitCode=1;
        }
    }
    return;
}
foreach(string sample in new[]{"{}","{\"data\":[{\"id\":1,\"code\":403}]}",
    """{"data":[{"id":1,"code":200,"url":"https://example.org/file"}]}""",
    """{"data":[{"id":1,"code":200,"url":"https://a.music.126.net/file","freeTrialInfo":{}}]}""",
    """{"data":[{"id":2,"code":200,"url":"https://a.music.126.net/file"}]}"""}) {
    try { Netease.ReadStream(JsonNode.Parse(sample),1); throw new Exception("permission gate"); } catch(ServiceError) {}
}
var parsed=Netease.Parse(JsonNode.Parse("""[{"id":4,"name":"合成","ar":[{"name":"测试"}]}]"""),Kind.Song);
if(parsed.Single().DisplayName!="合成 · 测试") throw new Exception("metadata");
try {await api.Like(1,true,default);throw new Exception("signed out");} catch(ServiceError){}
Console.WriteLine("Metadata parsing and denial paths passed");
var album=Netease.Parse(JsonNode.Parse("""[{"id":3,"name":"A","tags":[],"tags":null},null]"""),Kind.Album);
if(album.Single().Id!=3) throw new Exception("Duplicate metadata field");

var song=new Item(42,"合成",Kind.Song);
var playlist=new Item(2,"未登录",Kind.Playlist);
foreach(Func<Task> operation in new Func<Task>[] {
    ()=>api.CreatePlaylist("测试",true,default),()=>api.DeletePlaylist(playlist,default),
    ()=>api.ChangeTrack(playlist,song,true,default),()=>api.AuthorizeDownload(song,"standard",default)}) {
    try { await operation(); throw new Exception("Guest write"); } catch(ServiceError) {}
}
var contract=JsonNode.Parse("""{"code":200,"data":{"id":42,"type":"wav","level":"standard","size":46,"url":"https://a.music.126.net/synthetic"}}""");
foreach(var (name,value) in new (string,JsonNode)[]{("id",43L),("freeTrialInfo",new JsonObject()),("code",403),
    ("url","https://invalid.example/audio"),("type","../wav"),("level","unknown")}) {
    var bad=contract.DeepClone();
    bad["data"][name]=value;
    try { Permit.Parse(bad,5,42,"standard");throw new Exception("Invalid permit"); } catch(ServiceError) {}
}
var permit=Permit.Parse(contract,5,42,"standard");
var dir=Directory.CreateTempSubdirectory("melox-test-");
try {
    byte[] wave=Convert.FromHexString("524946462600000057415645666D74201000000001000100803E0000007D00000200100064617461020000000000");
    async Task<string> Put(byte[] bytes,CancellationToken ct=default) {
        using var response=new HttpResponseMessage(System.Net.HttpStatusCode.OK){Content=new ByteArrayContent(bytes)};
        return await Downloads.Install(permit,response,dir.FullName,ct);
    }
    var path=await Put(wave);
    foreach(var corrupt in new[]{wave[..20],new byte[46]}) {
        try {await Put(corrupt);throw new Exception("Bad media");} catch(ServiceError){}
    }
    try {await Put(wave,new CancellationToken(true));throw new Exception("Cancellation");} catch(OperationCanceledException){}
    if(dir.GetFiles().Length!=1 || !File.ReadAllBytes(path).SequenceEqual(wave)) throw new Exception("Non-atomic install");
} finally {dir.Delete(true);}
Console.WriteLine("Playlist guest guards, permission, cancellation, corrupt media and atomic replacement passed");

foreach(var (response,expected,cookie,id) in new (string,int,bool,long)[]{
    ("{\"code\":800}",800,false,0),("{\"code\":801}",801,false,0),
    ("""{"code":200,"data":{"code":"802"}}""",802,false,0),
    ("{\"code\":803}",803,true,7),("{\"code\":200}",803,true,7),
    ("{\"code\":803}",-1,false,0),("{\"code\":803}",-1,true,0),
    ("{\"code\":405}",-1,false,0)}) {
    using var login=new Netease(jar=>new LoginFixture(jar,response,cookie,id));
    try {
        var key=await login.BeginLogin(default);
        if(await login.Poll(key,default)!=expected) throw new Exception("QR phase");
        if(expected==803) {
            using var restored=new Netease(jar=>new LoginFixture(jar,response,false,id));
            await restored.Restore(login.Export(),default);
            if(restored.User?.Id!=7) throw new Exception("Session restore");
        }
    } catch(ServiceError) when(expected==-1) {}
    if((login.User!=null)!=(expected==803)) throw new Exception("Unverified account");
}
Console.WriteLine("QR 800-803, nested response, missing session, rejected account, export and restore passed");

sealed class LoginFixture(System.Net.CookieContainer jar,string response,bool cookie,long id):HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
    {
        var uri=request.RequestUri;
        string reply;
        if(uri.AbsolutePath.EndsWith("/unikey")) reply="""{"code":200,"data":{"unikey":"fixture"}}""";
        else if(uri.AbsolutePath.EndsWith("/login")) {
            if(cookie) jar.SetCookies(uri,"MUSIC_U=local-fixture; Path=/; Secure; HttpOnly");
            reply=response;
        } else if(uri.AbsolutePath.EndsWith("/account/get")) reply=$"{{\"code\":200,\"account\":{{\"id\":{id}}}}}";
        else throw new Exception("Unexpected route");
        return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK){Content=new StringContent(reply)});
    }
}
