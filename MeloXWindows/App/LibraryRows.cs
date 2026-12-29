using System;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using MeloX.Services;

namespace MeloX;

sealed partial class Desktop
{
    TextBox LibraryPage(string title,string placeholder)
    {
        Page(true);
        Highlight(title);
        searchBar.Visibility=Visibility.Collapsed;
        actions.Children.Clear();
        results.Items.Clear();
        openedList=null;
        visible=[];
        var search=new TextBox{PlaceholderText=placeholder,CornerRadius=new CornerRadius(22),
            Background=Paint(0x87878e,46),BorderBrush=Paint(0x999999,65),Padding=new Thickness(40,9,15,9)};
        var icon=Symbol("\uE721",16);
        icon.Margin=new Thickness(15,0,0,0);
        icon.HorizontalAlignment=HorizontalAlignment.Left;
        icon.IsHitTestVisible=false;
        var field=new Grid();
        field.Children.Add(search);
        field.Children.Add(icon);
        var header=new StackPanel{Spacing=15,Margin=new Thickness(8,14,10,0)};
        header.Children.Add(Heading(Label(title,32,true)));
        header.Children.Add(field);
        catalog.Children.Add(header);
        browse.Token.Register(()=>catalog.Children.Remove(header));
        return search;
    }

    ListViewItem MusicRow(UIElement cover,string name,string subtitle,string? time,Action open,Button? more=null)
    {
        var row=new Grid{ColumnSpacing=14,Padding=new Thickness(0,9,0,9),BorderBrush=Paint(0x888890,44),BorderThickness=new Thickness(0,0,0,1)};
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        var face=new Grid{ColumnSpacing=14};
        face.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        face.ColumnDefinitions.Add(new ColumnDefinition());
        face.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        face.Children.Add(cover);
        var labels=new StackPanel{Spacing=3,VerticalAlignment=VerticalAlignment.Center};
        labels.Children.Add(Label(name,16,true));
        var detail=Label(subtitle,13);
        detail.Opacity=.64;
        labels.Children.Add(detail);
        Grid.SetColumn(labels,1);
        face.Children.Add(labels);
        if(time!=null) {
            var clock=Label(time,13);
            clock.Opacity=.72;
            Grid.SetColumn(clock,2);
            face.Children.Add(clock);
        }
        var play=Bare(face,name,open);
        Feedback(play,1,.985f);
        play.HorizontalAlignment=HorizontalAlignment.Stretch;
        row.Children.Add(play);
        if(more!=null) {
            Grid.SetColumn(more,1);
            row.Children.Add(more);
        }
        return new ListViewItem{Content=row,HorizontalContentAlignment=HorizontalAlignment.Stretch};
    }

    static Button Dots(string title,params (string name,Action run)[] options)
    {
        var menu=new MenuFlyout();
        foreach(var option in options) {
            var command=new MenuFlyoutItem{Text=option.name};
            command.Click+=(_,_)=>option.run();
            menu.Items.Add(command);
        }
        var button=Bare(Label("•••",14,true),title,()=>{});
        button.Width=36;
        button.HorizontalContentAlignment=HorizontalAlignment.Center;
        button.Flyout=menu;
        return button;
    }

    ListViewItem PlaylistRow(Item item,bool manage=false,ImageSource? fixture=null)
    {
        var art=Thumb(item,64);
        if(fixture!=null && Smoke) ((Image)art.Child).Source=fixture;
        else if(item.Cover==null) art.Child=Symbol("\uE8FD",21);
        void Open()=>OpenDetail(item);
        bool own=item.Creator==api.User?.Id;
        var more=manage && own && !item.SystemList
            ?Dots("歌单选项",("打开歌单",Open),("删除歌单…",()=>DeleteList(item))):null;
        var kind=manage?(item.SystemList?"喜欢的音乐":own?"我创建的":"我收藏的")+"  ·  ":"";
        var row=MusicRow(art,item.Name,kind+item.Tracks+" 首歌曲",null,Open,more);
        row.Tag=item.Id;
        return row;
    }

    async void MyLists(Item[]? fixture=null,ImageSource? cover=null)
    {
        var search=LibraryPage("我的歌单","搜索歌单");
        var ct=browse.Token;
        notice.Text="正在读取歌单…";
        if(api.User==null && fixture==null) {
            notice.Text="登录网易云后查看创建和收藏的歌单";
            actions.Children.Add(ActionButton("登录",(_,_)=>AccountAction()));
            return;
        }
        actions.Children.Add(ActionButton("刷新",(_,_)=>MyLists()));
        actions.Children.Add(ActionButton("新建歌单",(_,_)=>CreateList()));
        try {
            var data=fixture??await api.MyPlaylists(ct);
            ct.ThrowIfCancellationRequested();
            void Render() {
                if(ct.IsCancellationRequested) return;
                results.Items.Clear();
                var query=search.Text.Trim();
                foreach(var item in data.Where(i=>i.Name.Contains(query,StringComparison.OrdinalIgnoreCase)))
                    results.Items.Add(PlaylistRow(item,true,cover));
                notice.Text=data.Length==0?"还没有歌单":results.Items.Count==0?"没有匹配的歌单":$"{results.Items.Count} 张歌单";
            }
            search.TextChanged+=(_,_)=>Render();
            Render();
        } catch(Exception ex) {if(!ct.IsCancellationRequested) notice.Text=Message(ex);}
    }
}
