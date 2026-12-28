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
