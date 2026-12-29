using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MeloX;

sealed partial class Desktop
{
    async Task Messages(long peer=0,int offset=0,long before=0)
    {
        Page(true);
        var ct=browse.Token;
        searchBar.Visibility=Visibility.Collapsed;
        visible=[];
        openedList=null;
        results.Items.Clear();
        actions.Children.Clear();
        ct.Register(()=>{results.Items.Clear();actions.Children.Clear();notice.Text="";});
        if(api.User==null) {
            notice.Text="登录网易云音乐后查看私信";
            actions.Children.Add(ActionButton("登录",(_,_)=>AccountAction()));
            return;
        }
        if(peer!=0) actions.Children.Add(ActionButton("返回私信",async (_,_)=>await Messages(offset:offset)));
        else if(offset>0) actions.Children.Add(ActionButton("上一页",async (_,_)=>await Messages(offset:offset-50)));
        actions.Children.Add(ActionButton("刷新",async (_,_)=>await Messages(peer,offset,before)));
        notice.Text="正在读取私信…";
        try {
            var (rows,more)=await api.Inbox(peer,offset,before,ct);
            ct.ThrowIfCancellationRequested();
            notice.Text=rows.Length==0?"暂无私信":peer==0?"私信  ·  只读":rows[0].Name+"  ·  只读";
            foreach(var row in rows) {
                string time=row.Time is >0 and <253402300800000?DateTimeOffset.FromUnixTimeMilliseconds(row.Time).ToLocalTime().ToString("MM-dd HH:mm"):"";
                var panel=new StackPanel{Spacing=5,Margin=new Thickness(6,8,6,8)};
                panel.Children.Add(Label((peer!=0 && row.Mine?"我":row.Name)+"   "+time+(row.Unread>0?$"   {row.Unread} 未读":""),15,true));
                var body=Label(row.Body,14);
                body.TextWrapping=TextWrapping.Wrap;
                body.MaxLines=peer==0?2:0;
                panel.Children.Add(body);
                if(peer==0) results.Items.Add(Bare(panel,"查看会话",async ()=>await Messages(row.Peer,offset)));
                else results.Items.Add(panel);
            }
            if(!more || rows.Length==0) return;
            long oldest=rows.Min(r=>r.Time);
            if(peer==0) actions.Children.Add(ActionButton("下一页",async (_,_)=>await Messages(offset:offset+50)));
            else if(oldest>0 && (before==0 || oldest<before))
                actions.Children.Add(ActionButton("更早消息",async (_,_)=>await Messages(peer,offset,oldest)));
        } catch(Exception) {if(!ct.IsCancellationRequested) notice.Text="无法读取私信，请检查登录状态和网络后重试";}
    }
}
