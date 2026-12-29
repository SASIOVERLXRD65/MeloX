using MeloX.Services;
using System.Text.Json.Nodes;

var candidatesForQueue=Enumerable.Range(1,50).Select(n=>new Item(n,"自写",Kind.Song)).ToArray();
var recommended=Netease.NewRecommendations(candidatesForQueue.Concat(candidatesForQueue).ToArray(),new long[]{1,3,5});
if(recommended.Length!=25 || recommended[0].Id!=2 || recommended[2].Id!=6 || recommended.Select(i=>i.Id).Distinct().Count()!=25)
    throw new Exception("Autoplay repeat");
var candidates=Netease.Candidates(JsonNode.Parse("""{"code":200,"data":{"result":[{"song":{"id":6,"name":"合成"}},{"song":{"id":6,"name":"合成"}},{}]}}""")!);
if(candidates.Length!=1 || candidates[0].Id!=6 || Netease.Candidates(JsonNode.Parse("""{"code":200,"data":{}}""")!).Length!=0) throw new Exception("Candidates");
try {await Netease.Match("",6,default);throw new Exception("Invalid fingerprint accepted");} catch(ServiceError) {}
var mail=Netease.ParseMail(JsonNode.Parse("""{"msgs":[{"fromUser":{"userId":1},"toUser":{"userId":5,"nickname":"合成"},"lastMsg":{"msg":"练习"},"newMsgCount":2}]}""")!,1,false).Single();
if(mail.Peer!=5 || !mail.Mine || mail.Body!="练习" || mail.Unread!=2) throw new Exception("Conversation");
var history=Netease.ParseMail(JsonNode.Parse("""{"msgs":[{"fromUser":{"userId":5},"msg":"{\"msg\":\"合成消息\"}","time":6},{"fromUser":{"userId":5},"msg":"{"}]}""")!,1,true);
if(history.Length!=2 || history[0].Body!="合成消息" || history[1].Body.Contains('{')) throw new Exception("History");
if(Netease.Categories.Distinct().Count()!=13) throw new Exception("Discovery");
var pages=new SongCollection(Enumerable.Range(1,247).Select(x=>(long)x).ToArray(),(ids,ct)=>
    Task.FromResult(ids.Reverse().Where(id=>id!=4).Select(id=>new Item(id,"歌曲"+id,Kind.Song,"合成")).ToArray()));
await pages.Ensure(1,default);
if(pages.Loaded!=100 || pages.Matches("")[3].Id!=5) throw new Exception("Order");
try {await pages.Ensure(247,new CancellationToken(true)); throw new Exception("Cancellation");} catch(OperationCanceledException) {}
await pages.Ensure(247,default);
var allSongs=pages.Matches("");
if(allSongs.Length!=246 || pages.Matches("曲245").Single().Id!=245 ||
    !SongCollection.PlayOrder(allSongs,true).OrderBy(s=>s.Id).SequenceEqual(allSongs)) throw new Exception("Full search");
Console.WriteLine("Collection order, unavailable rows, paging, cancellation, full search and shuffle passed");
var ordered=Netease.OrderedFavorites(JsonNode.Parse("""{"trackCount":3,"trackIds":[{"id":82},{"id":2},{"id":901}]}"""));
if(ordered==null || !ordered.SequenceEqual(new long[]{82,2,901}) ||
    Netease.OrderedFavorites(JsonNode.Parse("""{"trackCount":2,"trackIds":[{"id":2}]}"""))!=null) throw new Exception("Incomplete favorite order");
pages.SetOrder(true);
await pages.Ensure(100,default);
if(pages.Matches("")[0].Id!=247 || pages.Matches("")[99].Id!=148) throw new Exception("Oldest");
pages.SetOrder(false);
await pages.Ensure(247,default);
if(!pages.Matches("").SequenceEqual(allSongs)) throw new Exception("Restore natural order");
if(Netease.StreamBadge(JsonNode.Parse("""{"data":[{"id":7,"level":"lossless","br":894000}]}""")!,7)!="无损" ||
    Netease.StreamBadge(JsonNode.Parse("""{"data":[{"id":7,"level":"unknown"}]}""")!,7)!="") throw new Exception("Actual quality");
var metadata=Netease.Parse(JsonNode.Parse("""[{"id":4,"name":"fixture","dt":124000,"al":{"picUrl":"http://p1.music.126.net/a.jpg"}},{"id":5,"name":"denied","picUrl":"https://p1.music.126.net.invalid/private","trackCount":50,"playCount":12345}]"""),Kind.Song);
if(metadata[0].Duration!="2:04" || metadata[0].Cover!="https://p1.music.126.net/a.jpg" ||
    metadata[1] is not {Cover:null,Tracks:50,Plays:12345}) throw new Exception("Catalog metadata");
using var api=new Netease();
if(args.Contains("--public-playlists")) {
    foreach(var group in new[]{await api.Releases("全部",default),await api.Podcasts(default)}) {
        if(group.Length==0 || group[0].Cover==null || group[0].Artist=="") throw new Exception("Home feed");
        Console.WriteLine($"Public home {group[0].Kind} count {group.Length}");
    }
    foreach(string category in new[]{"推荐","排行榜"}) {
        var playlists=await api.Browse(category,default);
        int covers=playlists.Where(p=>p.Cover!=null && p.Name.Trim()!="").Select(p=>p.Cover).Distinct().Count();
        Console.WriteLine($"{category} public playlists {playlists.Length}, distinct cover URLs {covers}");
        if(covers<2 || api.User!=null) throw new Exception("Anonymous metadata");
    }
    return;
}
if(args.Contains("--qr-probe")){
    var key=await api.BeginLogin(default);
    Console.WriteLine("QR created");
    await Task.Delay(1000);
    Console.WriteLine($"Anonymous QR status {await api.Poll(key,default)}");
    return;
}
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
foreach(var (response,expected) in new[]{
    ("""{"code":200,"data":[{"id":7,"code":200,"url":"https://mock.music.126.net/test.mp3"}]}""","ok"),
    ("""{"code":200,"data":[{"id":7,"code":401}]}""","登录"),
    ("""{"code":200,"data":[{"id":7,"code":403}]}""","未授权"),
    ("""{"code":200,"data":[{"id":7,"code":200,"url":null}]}""","未提供"),
    ("""{"code":200,"data":[{"id":7,"code":200,"freeTrialInfo":{}}]}""","试听"),("timeout","超时")}) {
    using var client=new Netease(_=>new StreamReply(response));
    try {
        var stream=await client.Stream(7,"standard",default);
        if(expected!="ok" || stream.uri.Host!="mock.music.126.net") throw new Exception("Stream gate");
    } catch(ServiceError e) when(e.Message.Contains(expected)) {}
}
foreach(var domain in new[]{"music.163.com",".music.163.com",".163.com"}) {
    var jar=new System.Net.CookieContainer();
    using var client=new Netease(c=>new LoginFixture(jar=c,"",false,7));
    await client.ConfirmWeb("fixture",null,default,domain);
    bool shared=jar.GetCookies(new Uri("https://interface.music.163.com/"))["MUSIC_U"]!=null;
    if(!client.CanRecommend || shared!=client.MusicSessionAvailable || shared!=domain.StartsWith('.') || jar.GetCookies(new Uri("https://other.163.com/")).Count!=0) throw new Exception("Session scope");
}
Console.WriteLine("Stream grant, rejection, trial, timeout and music domain scope passed");
var selected=JsonNode.Parse("""{"data":[{"id":7,"level":"standard","br":128000}]}""");
if(Netease.StreamDescription(selected,7,"lossless")!="请求 lossless · 返回 standard · 128 kbps")
    throw new Exception("Quality disclosure");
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

if(!Netease.IsLoginOrigin("https://music.163.com/#/login") ||
    new[]{"http://music.163.com","https://music.163.com.attacker.test","https://music.163.com:8443","https://evil@music.163.com","file:///tmp"}.Any(Netease.IsLoginOrigin))
    throw new Exception("Web origin");
foreach(var (value,identity,cancel,ok) in new[]{("",7,false,false),("bad;cookie",7,false,false),
    ("fixture",0,false,false),("fixture",7,true,false),("fixture",7,false,true)}) {
    using var web=new Netease(jar=>new LoginFixture(jar,"",false,identity));
    try {
        await web.ConfirmWeb(value,"csrf",new CancellationToken(cancel));
        if(!ok) throw new Exception("Web accepted");
        using var resumed=new Netease(jar=>new LoginFixture(jar,"",false,identity));
        await resumed.Restore(web.Export(),default);
        if(resumed.User?.Id!=7) throw new Exception("Web restore");
    } catch(ServiceError) when(!ok && !cancel) {}
      catch(OperationCanceledException) when(cancel) {}
    if((web.User!=null)!=ok) throw new Exception("Web identity");
}
Console.WriteLine("Private web origin, missing session, rejection, cancellation, verification and restore passed");

const string safety="https://qa-yyy.igame.163.com/anquanhuanjingfengxian";
foreach(var url in new[]{safety,safety+"?private",safety+"/..",safety.Replace("https","http"),safety.Replace(".com",".com.invalid"),safety.Replace(".com",".com@invalid")})
foreach(int status in new[]{200,400,403}) {
    var denial=System.Text.Json.JsonSerializer.Serialize(new {code=8821,hitType=60001,redirectUrl=url,message="private"});
    using var attempt=new Netease(jar=>new LoginFixture(jar,denial,true,7,status));
    try { await attempt.Poll("fixture",default); throw new Exception("challenge accepted"); }
    catch(ServiceError error) when(error.SecurityCheck && error.Message.Contains("行为验证") && !error.ToString().Contains("private")
        && error.VerificationPage?.AbsoluteUri==(url==safety?safety:null)) {}
    try {attempt.Export();throw new Exception("unverified export");} catch(ServiceError){}
}
foreach(int status in new[]{302,400,401,403,429}) {
    using var refused=new Netease(jar=>new LoginFixture(jar,"private",false,0,status));
    try { await refused.Poll("fixture",default); throw new Exception("accepted denial"); }
    catch(ServiceError error) when(!error.SecurityCheck && error.VerificationPage==null &&
        !error.ToString().Contains("private") && !error.Message.Contains("过期")) {}
}
byte[] session;
foreach(var reply in new[]{"""{"code":8821,"redirectUrl":"private"}""","""{"code":200,"data":{"code":"8821","message":"private"}}"""}) {
    using var qr=new Netease(jar=>new LoginFixture(jar,reply,true,7));
    try {await qr.Poll("fixture",default);throw new Exception("Accepted challenge");}
    catch(ServiceError ex) when(ex.Message.Contains("8821") && !ex.Message.Contains("private")){}
    try {await qr.Poll("fixture",new CancellationToken(true));throw new Exception("Accepted cancellation");}
    catch(OperationCanceledException){}
    if(qr.User!=null) throw new Exception("Stale user");
}
foreach(var success in new[]{true,false}) {
    using var sms=new Netease(jar=>new LoginFixture(jar,success?"""{"code":200}""":"""{"code":8821}""",true,7));
    await sms.SendSms("10000000000",default);
    try {await sms.LoginSms("10000000000","000000",default);}
    catch(ServiceError ex) when(!success && ex.Message.Contains("8821")){}
    if((sms.User?.Id==7)!=success) throw new Exception("SMS verification");
    if(success) {
        using var restored=new Netease(jar=>new LoginFixture(jar,"",false,7));
        await restored.Restore(sms.Export(),default);
        if(restored.User?.Id!=7) throw new Exception("SMS restore");
    }
}
Console.WriteLine("QR 8821, cancellation, SMS challenge, confirm and restore passed");
using(var flow=new Netease(jar=>new SequenceFixture(jar))) {
    foreach(var states in new[]{new[]{800},new[]{801,802,803}}) {
        var key=await flow.BeginLogin(default);
        foreach(var state in states)
            if(await flow.Poll(key,default)!=state || (flow.User!=null)!=(state==803))
                throw new Exception("Login transition");
    }
    if(flow.User?.Name!="测试") throw new Exception("Profile");
    session=flow.Export();
}
#if DPAPI_TEST
if(args.Length==2 && args[0] is "--save" or "--restore") {
    var store=new MeloX.PrivateStore(args[1]);
    if(args[0]=="--save") {
        store.Save("fixture.bin",session);
        if(File.ReadAllBytes(Path.Combine(args[1],"fixture.bin")).SequenceEqual(session)) throw new Exception("Plain session");
        Console.WriteLine("Protected synthetic session saved");
        return;
    }
    session=store.Read("fixture.bin")??throw new Exception("Missing protected session");
    store.Delete("fixture.bin");
    Console.WriteLine("Second process read protected synthetic session");
}
#endif
using(var again=new Netease(jar=>new SequenceFixture(jar,true))) {
    await again.Restore(session,default);
    if(again.User!=new Account(7,"测试","https://p1.music.126.net/avatar.jpg")) throw new Exception("Restored profile");
}
Console.WriteLine("QR expiry, refresh, confirmation, transient profile failure and restored profile passed");

sealed class SequenceFixture(System.Net.CookieContainer jar,bool restore=false):HttpMessageHandler
{
    int keys,polls,profiles;
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
    {
        var uri=request.RequestUri;
        var form=request.Content==null?"":await request.Content.ReadAsStringAsync(ct);
        string reply;
        if(uri.AbsolutePath=="/api/login/qrcode/unikey" && form=="type=3")
            reply=$"{{\"code\":200,\"unikey\":\"test{++keys}\"}}";
        else if(uri.AbsolutePath=="/api/login/qrcode/client/login" && form==$"key=test{keys}&type=3") {
            int state=new[]{800,801,802,803}[polls++];
            if(state==803) jar.SetCookies(uri,"MUSIC_U=fixture; Domain=.music.163.com; Path=/; Secure; HttpOnly");
            reply=$"{{\"code\":{state}}}";
        } else if(uri.AbsolutePath=="/api/w/nuser/account/get" && jar.GetCookies(uri)["MUSIC_U"]?.Value=="fixture") {
            if(!restore && profiles++==0) throw new HttpRequestException();
            reply="""{"code":200,"account":{"id":7},"profile":{"nickname":"测试","avatarUrl":"http://p1.music.126.net/avatar.jpg"}}""";
        } else throw new Exception("Unexpected QR request");
        return new HttpResponseMessage(System.Net.HttpStatusCode.OK){Content=new StringContent(reply)};
    }
}

sealed class LoginFixture(System.Net.CookieContainer jar,string response,bool cookie,long id,int status=200):HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
    {
        var uri=request.RequestUri;
        string reply;
        if(uri.AbsolutePath.EndsWith("/unikey")) reply="""{"code":200,"data":{"unikey":"fixture"}}""";
        else if(uri.AbsolutePath=="/api/sms/captcha/sent") reply="""{"code":200,"data":true}""";
        else if(uri.AbsolutePath.EndsWith("/login") || uri.AbsolutePath=="/api/w/login/cellphone") {
            if(cookie) jar.SetCookies(uri,"MUSIC_U=local-fixture; Path=/; Secure; HttpOnly");
            reply=response;
        } else if(uri.AbsolutePath.EndsWith("/account/get")) reply=$"{{\"code\":200,\"account\":{{\"id\":{id}}}}}";
        else throw new Exception("Unexpected route");
        return Task.FromResult(new HttpResponseMessage((System.Net.HttpStatusCode)status){Content=new StringContent(reply)});
    }
}

sealed class StreamReply(string body):HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
    {
        if(request.RequestUri?.AbsolutePath!="/eapi/song/enhance/player/url/v1") throw new Exception("Wrong route");
        if(body=="timeout") throw new TaskCanceledException();
        return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK){Content=new StringContent(body)});
    }
}
