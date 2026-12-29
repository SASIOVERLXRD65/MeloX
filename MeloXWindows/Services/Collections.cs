using System.Text.Json.Nodes;

namespace MeloX.Services;

public sealed partial class Netease
{
    public static readonly string[] Categories=["推荐","排行榜","精品","全部","华语","欧美","流行","摇滚","民谣","电子","轻音乐","影视原声","ACG"];
    public static readonly string[] Regions=["全部","华语","欧美","韩国","日本"];

    public async Task<Item[]> Releases(string region,CancellationToken ct)
    {
        int area=region switch {"全部"=>0,"华语"=>7,"欧美"=>96,"韩国"=>16,"日本"=>8,_=>throw new ArgumentException()};
        var root=await Request(new Uri(Site,$"api/v1/discovery/new/songs?areaId={area}&total=true"),null,ct);
        Check(root);
        return Parse(root["data"],Kind.Song).Take(100).ToArray();
    }

    public async Task<Item[]> Podcasts(CancellationToken ct)
    {
        var root=await Request(new Uri(Site,"api/djradio/recommend/v1"),null,ct);
        Check(root);
        return Parse(root["djRadios"],Kind.Podcast).DistinctBy(x=>x.Id).ToArray();
    }

    public async Task<Item[]> CloudPage(int offset,CancellationToken ct)
    {
        RequireUser();
        var rows=(await Call("v1/cloud/get",new(){["limit"]=100,["offset"]=offset},ct))["data"] as JsonArray;
        return rows?.OfType<JsonObject>().SelectMany(x=>Parse(new JsonArray(x["simpleSong"]?.DeepClone()),Kind.Song)).ToArray()??[];
    }

    public static long[]? OrderedFavorites(JsonNode? playlist)
    {
        if(playlist?["trackIds"] is not JsonArray ids) return null;
        var order=ids.OfType<JsonObject>().Select(x=>x["id"]?.GetValue<long>()??0).Where(id=>id>0).Distinct().ToArray();
        int count=playlist["trackCount"]?.GetValue<int>()??-1;
        return order.Length<count || (order.Length==0 && count!=0)?null:order;
    }

    public async Task<long[]> FavoriteOrder(CancellationToken ct)
    {
        var owner=RequireUser();
        // LibraryStore / NeteaseAPI.likedSongIDs: ordered track IDs, not metadata order.
        try {
            var favorites=(await MyPlaylists(ct)).FirstOrDefault(x=>x.SystemList && x.Creator==owner);
            if(favorites!=null) {
                var detail=await Call("v6/playlist/detail",new(){["id"]=favorites.Id,["n"]=0,["s"]=0},ct);
                if(OrderedFavorites(detail["playlist"]) is {} ordered) return ordered;
            }
        } catch(HttpRequestException) when(!ct.IsCancellationRequested) {}
          catch(ServiceError error) when(!error.SecurityCheck && !ct.IsCancellationRequested) {}
        ct.ThrowIfCancellationRequested();
        var root=await Call("song/like/get",new(){["uid"]=owner},ct);
        if(root["ids"] is not JsonArray ids) throw new ServiceError("未取得收藏列表");
        return ids.Select(i=>i?.GetValue<long>()??0).Where(i=>i>0).Distinct().ToArray();
    }

    public async Task<(Item list,long[] ids)> PlaylistIndex(Item item,CancellationToken ct)
    {
        var detail=(await Call("v6/playlist/detail",new(){["id"]=item.Id,["n"]=100,["s"]=8},ct))["playlist"];
        if(detail==null) throw new ServiceError("无法读取歌单");
        var list=Parse(new JsonArray(detail.DeepClone()),Kind.Playlist).SingleOrDefault()??item;
        var rows=detail["trackIds"] as JsonArray;
        if(rows==null || rows.Count==0) rows=detail["tracks"] as JsonArray;
        var ids=rows?.OfType<JsonObject>().Select(i=>i["id"]?.GetValue<long>()??0).Where(i=>i>0).ToArray()??[];
        return (list,ids);
    }
}

// Fetch once per 100 IDs, in service order even when metadata is reordered or incomplete.
public sealed class SongCollection(long[] ids,Func<long[],CancellationToken,Task<Item[]>> fetch)
{
    readonly Dictionary<long,Item> details=new();
    int loaded;
    public bool OldestFirst {get;private set;}
    public void SetOrder(bool oldestFirst)
    {
        if(oldestFirst==OldestFirst) return;
        ids=ids.Reverse().ToArray();
        OldestFirst=oldestFirst;
        loaded=0;
    }
    public int Count=>ids.Length;
    public int Loaded=>loaded;
    public bool Complete=>loaded==Count;
    public Item[] Matches(string query,ISet<long>? membership=null)
    {
        string term=query.Trim();
        return ids.Take(loaded).Where(id=>details.ContainsKey(id) && membership?.Contains(id)!=false)
            .Select(id=>details[id]).Where(song=>song.DisplayName.Contains(term,StringComparison.OrdinalIgnoreCase)).ToArray();
    }

    public async Task Ensure(int count,CancellationToken ct,Action? progress=null)
    {
        while(loaded<Math.Min(count,Count)) {
            ct.ThrowIfCancellationRequested();
            var batch=ids.Skip(loaded).Take(100).ToArray();
            var missing=batch.Where(id=>!details.ContainsKey(id)).ToArray();
            var songs=missing.Length==0?Array.Empty<Item>():await fetch(missing,ct);
            ct.ThrowIfCancellationRequested();
            foreach(var song in songs) if(song.Kind==Kind.Song) details[song.Id]=song;
            loaded+=batch.Length;
            progress?.Invoke();
        }
    }

    public static Item[] PlayOrder(Item[] source,bool shuffle)
    {
        var copy=source.ToArray();
        if(shuffle) Random.Shared.Shuffle(copy);
        return copy;
    }
}
