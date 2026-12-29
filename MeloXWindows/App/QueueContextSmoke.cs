using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Net.Http;
using MeloX.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;

namespace MeloX;

sealed partial class Desktop
{
    // Scoped to the installed --smoke process. No service host or audio URL is contacted.
    sealed class QueueReply : HttpMessageHandler
    {
        public bool expired;
        public bool unavailable;
        public int calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            string body;
            switch(request.RequestUri!.AbsolutePath) {
                case "/api/w/nuser/account/get":body="""{"code":200,"account":{"id":88}}""";break;
                case "/weapi/v1/discovery/simiSong":
                    calls++;
                    body=expired?"""{"code":301}""":unavailable?"""{"code":503}""":
                        """{"code":200,"songs":[{"id":3,"name":"重复"},{"id":7001,"name":"云上"},{"id":7001,"name":"云上"},{"id":7002,"name":"天光"}]}""";
                    break;
                default:throw new InvalidOperationException("Unexpected fixture request");
            }
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK){Content=new StringContent(body)});
        }
    }

    async Task<string> QueueContextChecks()
    {
        if(!Smoke) throw new InvalidOperationException();
        var previous=api;
        var oldLiked=liked;
        var fixture=new QueueReply();
        using var account=new Netease(_=>fixture);
        using var restored=new Netease(_=>fixture);
        testingQueue=true;
        static Item Song(long id)=>new(id,$"山谷练习 {id:0000}",Kind.Song,"月下合奏",Milliseconds:121000+id);
        static void Verify(bool ok,string where) {if(!ok) throw new Exception("Queue context: "+where);}
        async Task Press(Button button) {
            ((IInvokeProvider)FrameworkElementAutomationPeer.CreatePeerForElement(button)).Invoke();
            await Task.Delay(220);
        }
        Task Row(int number)=>Press((Button)((Grid)((ListViewItem)results.Items[number]).Content).Children[0]);
        Task Action(string label)=>Press(actions.Children.OfType<Button>().First(b=>b.Content as string==label));
        long Selected()=>(queue.SelectedItem as Entry)?.Song?.Id??-1;
        var ids=Enumerable.Range(1,1366).Select(n=>(long)n).ToArray();
        var source=new SongCollection(ids,(batch,_)=>Task.FromResult(batch.Reverse().Select(Song).ToArray()));
        string log="";
        try {
            Page(false);
            Highlight("播放队列");
            foreach(var track in localTracks.Values) queue.Items.Add(track.Entry());
            await Task.Delay(600);
            log+=await Snapshot("sidebar-art");
            Verify(sideRows.TryGetElement(0) is Grid {Children.Count:2},"local row");
            liked=ids.Where(n=>n%3==0).ToHashSet();
            await OpenCollection(new Item(6000,"山谷练习",Kind.Playlist),source);
            await ShowSongs(100);
            await Row(2);
            Verify(queue.Items.Count==1366 && queue.SelectedIndex==102 && Selected()==103 &&
                currentTrack==queue.SelectedItem && Upcoming().Length==1263,"page two click");
            Next(1);Next(1);Next(-1);
            Verify(Selected()==104 && currentTrack==queue.SelectedItem,"rapid next previous");
            await Action("播放全部");
            Verify(Selected()==1 && queue.Items.Count==1366,"all");
            await Action("随机播放");
            Verify(shuffled!=null && Order().Distinct().Count()==1366,"shuffle");
            await Row(4);
            Verify(Selected()==105 && Order()[0]==104 && Upcoming().Length==1365,"pinned shuffle");
            Next(1);Next(-1);
            Verify(Selected()==105,"shuffle previous");
            Randomize(false);
            Page(false);
            Highlight("播放队列");
            await Task.Delay(500);
            log+=await Snapshot("sidebar-queue");
            Verify(sideRows.TryGetElement(104) is Grid {Children.Count:2} && sideRows.TryGetElement(1365)==null && sideScroll.VerticalOffset>5000,"reveal current");
            sideScroll.ChangeView(null,sideScroll.ScrollableHeight,null,true);
            await Task.Delay(500);
            Verify(sideRows.TryGetElement(1365)!=null && sideRows.TryGetElement(0)==null,"virtualized end");
            log+=await Snapshot("sidebar-end");
            sideScroll.ChangeView(null,0,null,true);
            queue.SelectedIndex=1;
            AppWindow.Resize(new Windows.Graphics.SizeInt32(840,620));
            await Task.Delay(450);
            log+=await Snapshot("sidebar-small");
            Verify(sideRows.TryGetElement(1) is Grid {ActualWidth:>260},"narrow");
            AppWindow.Resize(new Windows.Graphics.SizeInt32(1200,768));
            var bad=new SongCollection(ids,(batch,_)=>batch[0]>100?
                Task.FromException<Item[]>(new ServiceError("模拟分页失败")):Task.FromResult(batch.Select(Song).ToArray()));
            await OpenCollection(new Item(6001,"分页测试",Kind.Playlist),bad);
            await Row(0);
            Verify(Selected()==2 && queue.Items.Count==1366 && notice.Text=="模拟分页失败","failure preserves queue");
            var late=new TaskCompletionSource<Item[]>(TaskCreationOptions.RunContinuationsAsynchronously);
            int requests=0;
            await OpenCollection(new Item(6002,"竞态测试",Kind.Playlist),new SongCollection(ids[..150],
                (batch,_)=>++requests==2?late.Task:Task.FromResult(batch.Select(Song).ToArray())));
            await Row(0);await Row(4);
            late.SetResult(ids[100..150].Select(Song).ToArray());
            await Task.Delay(150);
            Verify(Selected()==5 && queue.Items.Count==150,"late click ignored");
            liked=ids.ToHashSet();
            await OpenCollection(fixture:new SongCollection(ids,(batch,_)=>Task.FromResult(batch.Select(Song).ToArray())));
            await OrderFavorites(false);
            await Row(2);
            Verify(queue.Items.Count==1366 && Selected()==3,"favorites");
            Load(_=>Task.FromResult(ids[..3].Select(Song).ToArray()),"每日推荐");
            await Row(1);
            Verify(queue.Items.Count==3 && Selected()==2 && Upcoming().Length==1,"daily");
            Load(_=>Task.FromResult(new[]{Song(8)}),"搜索结果",single:true);
            await Row(0);await Row(0);
            Verify(queue.Items.Count==4 && Selected()==8,"search dedup");
            ToggleContinuation();
            Verify(!autoplay && tailHint.Text.Contains("登录"),"guest");
            await account.ConfirmWeb("synthetic",null,default);
            await restored.Restore(account.Export(),default);
            api=restored;AccountChanged();
            Verify(api.CanRecommend && !api.MusicSessionAvailable && tailHint.Text=="","restored web scope");
            ToggleContinuation();
            fixture.unavailable=true;
            Next(1);
            await Task.Delay(200);
            Verify(autoplay && Selected()==8 && tailHint.Text.Contains("暂不可用"),"service failure");
            fixture.unavailable=false;
            Next(1);
            await Task.Delay(220);
            Verify(Selected()==7001 && queue.Items.Count==6 && fixture.calls==2,"tail append");
            Next(1);
            fixture.expired=true;
            Next(1);
            await Task.Delay(220);
            Verify(!api.CanRecommend && Selected()==7002 && tailHint.Text.Contains("失效"),"expired");
            api=previous;AccountChanged();
            Verify(tailHint.Text=="" && !api.CanRecommend,"signed out");
            return log+" queue-context=1366 all/shuffle/search/race/guest/restore/retry/expiry passed";
        } finally {
            api=previous;testingQueue=false;
            StopTrack();liked=oldLiked;
            autoplay=false;shuffled=null;starts.Clear();
            queue.Items.Clear();
            Page(true);
        }
    }
}
