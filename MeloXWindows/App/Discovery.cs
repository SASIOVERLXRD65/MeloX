using System;
using System.Collections.Generic;
using System.Linq;
using MeloX.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace MeloX;

sealed partial class Desktop
{
    readonly StackPanel trending=new(),moreHome=new();

    static ScrollViewer Horizontal(UIElement child)=>new(){Content=child,HorizontalScrollMode=ScrollMode.Enabled,
        HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollMode=ScrollMode.Disabled,
        VerticalScrollBarVisibility=ScrollBarVisibility.Disabled};

    ScrollViewer Segments(string[] names,string current,Action<string> choose)
    {
        var bar=new StackPanel{Orientation=Orientation.Horizontal,Spacing=7,Margin=new Thickness(0,16,0,18)};
        foreach(var name in names) {
            var button=ActionButton(name,(_,_)=>choose(name));
            button.CornerRadius=new CornerRadius(20);
            button.Padding=new Thickness(15,6,15,6);
            if(name==current) { button.Background=Paint(0xE42A40); button.Foreground=Paint(0xffffff); }
            Feedback(button,1.04f,.92f);
            bar.Children.Add(button);
        }
        var scroll=Horizontal(bar);
        scroll.Loaded+=(_,_)=>{
            int index=Array.IndexOf(names,current);
            if(index>0) bar.Children[index].StartBringIntoView(new BringIntoViewOptions{AnimationDesired=!reduced,HorizontalAlignmentRatio=.5});
        };
        return scroll;
    }

    static void PlaylistArt(Grid host,Item item,int pixels)
    {
        var hint=Label(item.Cover==null?"暂无封面":"封面待载入",pixels<200?10:13);
        hint.HorizontalAlignment=HorizontalAlignment.Center;
        hint.Foreground=Paint(0xffffff,195);
        host.Children.Add(hint);
        host.Children.Add(CoverImage(item,pixels,hint));
    }

    static Border Thumb(Item item,double side)=>new(){Width=side,Height=side,CornerRadius=new CornerRadius(7),
        Background=Paint(0x888890,45),Child=CoverImage(item,120)};

    Button Tile(Item item,double width,bool banner=false,string badgeText="今日推荐")
    {
        var face=new Grid{Height=banner?230:width,CornerRadius=new CornerRadius(14),Background=Wash(palette[(int)(item.Id%6)],0x27232C)};
        PlaylistArt(face,item,banner?960:400);
        string plays=item.Plays>=10000?$"{item.Plays/10000d:0.#}万":item.Plays.ToString();
        var caption=new StackPanel{Spacing=5,Padding=new Thickness(14),VerticalAlignment=VerticalAlignment.Bottom};
        if(banner) {
            var fade=Wash(0,0);
            fade.StartPoint=new Windows.Foundation.Point(.5,.1);
            fade.EndPoint=new Windows.Foundation.Point(.5,1);
            fade.GradientStops[0].Color=Ink(0,0);
            fade.GradientStops[1].Color=Ink(0,225);
            face.Children.Add(new Border{Background=fade});
            caption.Children.Add(Label(badgeText,13));
            caption.Children.Add(Label(item.Name,23,true));
        }
        if(item.Plays>0) {
            var tag=Label("▶ "+plays,12,true);
            var badge=new Border{Child=tag,Background=Paint(0,140),Padding=new Thickness(7,3,7,3),
                CornerRadius=new CornerRadius(12),HorizontalAlignment=HorizontalAlignment.Right,
                VerticalAlignment=VerticalAlignment.Top,Margin=new Thickness(9)};
            if(banner) {badge.Margin=new Thickness(0);badge.HorizontalAlignment=HorizontalAlignment.Left;caption.Children.Add(badge);}
            else face.Children.Add(badge);
            tag.Foreground=Paint(0xffffff);
        }
        foreach(var label in caption.Children.OfType<TextBlock>()) label.Foreground=Paint(0xffffff);
        face.Children.Add(caption);
        var card=new StackPanel{Spacing=6,Width=width};
        card.Children.Add(face);
        if(!banner) {
            card.Children.Add(Label(item.Name,14,true));
            if(item.Tracks>0 || item.Artist!="") {
                var detail=Label(item.Tracks>0?$"{item.Tracks} 首歌曲":item.Artist,12);
                detail.Opacity=.62;
                card.Children.Add(detail);
            }
        }
        var button=Bare(card,item.Name,()=>{
            if(item.Kind!=Kind.Song) OpenDetail(item);
            else PlaySong(item);
        });
        Feedback(button,1.012f,.97f);
        return button;
    }

    void PlaySong(Item song)
    {
        var entry=queue.Items.Cast<Entry>().FirstOrDefault(e=>e.Song?.Id==song.Id && e.Song.Kind==song.Kind);
        if(entry==null) {
            entry=new Entry(song,null);
            queue.Items.Add(entry);
        }
        if(ReferenceEquals(entry,queue.SelectedItem)) {if(active==null) _=Start(entry);return;}
        queue.SelectedItem=entry;
    }

    void AddStrip(StackPanel host,string title,IEnumerable<Item> songs)
    {
        var heading=Label(title,21,true);
        heading.Margin=new Thickness(0,28,0,14);
        host.Children.Add(heading);
        var strip=new StackPanel{Orientation=Orientation.Horizontal,Spacing=16};
        foreach(var item in songs.Take(16)) strip.Children.Add(Tile(item,148));
        if(strip.Children.Count==0) strip.Children.Add(Label("暂无内容",14));
        host.Children.Add(Horizontal(strip));
    }

    async void DiscoverPage(string category,Item[]? fixture=null)
    {
        Page(true);
        var ct=browse.Token;
        Highlight("新发现");
        browser.Visibility=Visibility.Collapsed;
        home.Visibility=Visibility.Visible;
        var page=new StackPanel{Margin=new Thickness(26,22,26,120)};
        home.Content=page;
        home.ChangeView(null,0,null,true);
        page.Children.Add(Heading(Label("发现",40,true)));
        Reveal(home);
        page.Children.Add(Segments(Netease.Categories,category,c=>DiscoverPage(c)));
        var info=Label("正在加载…",15);
        page.Children.Add(info);
        try {
            var items=fixture??discoveryCache.GetValueOrDefault(category)??await api.Browse(category,ct);
            if(fixture==null && !ct.IsCancellationRequested && items.Length>0) discoveryCache[category]=items;
            if(ct.IsCancellationRequested) return;
            if(items.Length==0) {info.Text="暂无歌单";return;}
            page.Children.Remove(info);
            var banner=Tile(items[0],double.NaN,true,category switch {
                "推荐"=>"今日推荐","排行榜"=>"热门榜单","精品"=>"编辑精选",_=>category+"歌单"
            });
            var bannerFace=(Grid)((StackPanel)banner.Content).Children[0];
            page.SizeChanged+=(_,_)=>bannerFace.Height=Math.Clamp(page.ActualWidth*.41,210,340);
            banner.HorizontalAlignment=HorizontalAlignment.Stretch;
            page.Children.Add(banner);
            if(items.Length==1) return;
            var heading=Label(category switch {
                "推荐"=>"更多推荐","排行榜"=>"全部榜单","精品"=>"更多精品","全部"=>"热门歌单",_=>category+"歌单"
            },22,true);
            heading.Margin=new Thickness(0,26,0,14);
            var count=Label($"{items.Length} 个歌单",13);
            count.Opacity=.65;
            count.HorizontalAlignment=HorizontalAlignment.Right;
            count.Margin=heading.Margin;
            var section=new Grid();
            section.Children.Add(heading);
            section.Children.Add(count);
            page.Children.Add(section);
            var rows=new StackPanel{Spacing=18};
            page.Children.Add(rows);
            var cards=items.Skip(1).Select(x=>Tile(x,150)).ToArray();
            int columns=0;
            void ArrangeCards() {
                double available=page.ActualWidth;
                if(available<100 || ct.IsCancellationRequested) return;
                int n=Math.Max(1,(int)((available+16)/180));
                double width=Math.Floor((available-(n-1)*16)/n);
                if(columns!=n) {
                    foreach(StackPanel row in rows.Children) row.Children.Clear();
                    rows.Children.Clear();
                    columns=n;
                    foreach(var group in cards.Chunk(n)) {
                        var row=new StackPanel{Orientation=Orientation.Horizontal,Spacing=16};
                        foreach(var card in group) row.Children.Add(card);
                        rows.Children.Add(row);
                    }
                }
                foreach(var card in cards) {
                    var stack=(StackPanel)card.Content;
                    stack.Width=((Grid)stack.Children[0]).Height=width;
                }
            }
            page.SizeChanged+=(_,_)=>ArrangeCards();
            ArrangeCards();
        } catch(Exception ex) {
            if(ct.IsCancellationRequested) return;
            info.Text=Message(ex);
            page.Children.Add(ActionButton("重试",(_,_)=>DiscoverPage(category)));
        }
    }
}
