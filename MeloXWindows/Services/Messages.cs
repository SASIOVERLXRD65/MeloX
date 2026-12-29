using System.Text.Json.Nodes;

namespace MeloX.Services;

public sealed record MailRow(long Peer,string Name,string Body,long Time,bool Mine,int Unread);
public sealed partial class Netease
{
    public static MailRow[] ParseMail(JsonNode data,long self,bool history)
    {
        var rows=new List<MailRow>();
        if(data["msgs"] is not JsonArray items) throw new ServiceError("未返回私信列表");
        static long Number(JsonNode? n)=>long.TryParse(n?.ToString(),out var v)?v:0;
        foreach(var entry in items.OfType<JsonObject>()) {
            var sender=entry["fromUser"] as JsonObject;
            var recipient=entry["toUser"] as JsonObject;
            long from=Number(sender?["userId"]);
            var contact=from>0 && from!=self?sender:recipient;
            long peer=Number(contact?["userId"]);
            if(peer<=0 || peer==self) continue;
            string raw=entry[history?"msg":"lastMsg"]?.ToString()??"";
            string? body=null;
            try {
                if(JsonNode.Parse(raw)?["msg"] is JsonValue v && v.TryGetValue<string>(out var text)) body=text;
            } catch(Exception ex) when(ex is System.Text.Json.JsonException or InvalidOperationException) {}
            rows.Add(new(peer,contact?["nickname"]?.ToString()??"网易云用户",
                string.IsNullOrWhiteSpace(body)?"[暂不支持的消息类型]":body,
                Number(entry[history?"time":"lastMsgTime"]),from==self,(int)Math.Clamp(Number(entry["newMsgCount"]),0,999)));
        }
        return rows.ToArray();
    }

    public async Task<(MailRow[] rows,bool more)> Inbox(long peer,int offset,long before,CancellationToken ct)
    {
        var self=RequireUser();
        var data=peer==0
            ?await WebCall("msg/private/users",new(){["offset"]=offset,["limit"]=50,["total"]="true"},ct)
            :await WebCall("msg/private/history",new(){["userId"]=peer,["limit"]=100,["time"]=before,["total"]="true"},ct);
        ct.ThrowIfCancellationRequested();
        var rows=ParseMail(data,self,peer!=0);
        return (peer==0?rows:rows.Where(r=>r.Peer==peer).ToArray(),
            data["more"]?.GetValue<bool>()??rows.Length==(peer==0?50:100));
    }
}
