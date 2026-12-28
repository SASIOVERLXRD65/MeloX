using System.Linq;
using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Brush=System.Windows.Media.Brush;
using Forms=System.Windows.Forms;

namespace MeloXSetup;
sealed class Installer:Window
{
#if REMOVE
    readonly bool remove=true;
#else
    readonly bool remove=false;
#endif
    readonly TextBlock headline=Text("",28,0xffffff), summary=Text("",14,0xbabac0), location=Text("",12,0xcdcdd2);
    readonly Button confirm=ButtonFor("安装","confirm",true),cancel=ButtonFor("取消","cancel",false);
    readonly Button browse=ButtonFor("更改位置","browse",false);
    readonly Border progress=new Border{Width=0,Height=5,CornerRadius=new CornerRadius(3),Background=Ink(0xff405d),HorizontalAlignment=HorizontalAlignment.Left};
    readonly Border track=new Border{Height=5,CornerRadius=new CornerRadius(3),Background=Ink(0x36363c)};
    bool busy,done;
    string chosen,exe;
    static Brush Ink(uint c)=>new SolidColorBrush(Color.FromRgb((byte)(c>>16),(byte)(c>>8),(byte)c));
    static TextBlock Text(string s,double size,uint color)=>new TextBlock{Text=s,FontSize=size,Foreground=Ink(color),
        TextWrapping=TextWrapping.Wrap,TextAlignment=TextAlignment.Center,HorizontalAlignment=HorizontalAlignment.Stretch};
    static Button ButtonFor(string name,string id,bool main) {
        var b=new Button{Content=name,Foreground=Brushes.White,Background=Ink(main?0xd61939u:0x39393fu),FontSize=14,
            Padding=new Thickness(18,9,18,9),MinWidth=86,Margin=new Thickness(5,0,5,0)};
        AutomationProperties.SetAutomationId(b,id);
        b.Template=(ControlTemplate)XamlReader.Parse("""
            <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" TargetType="Button">
              <Border Background="{TemplateBinding Background}" CornerRadius="20" Padding="{TemplateBinding Padding}">
                <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/>
              </Border>
              <ControlTemplate.Triggers>
                <Trigger Property="IsMouseOver" Value="True"><Setter Property="Opacity" Value=".86"/></Trigger>
                <Trigger Property="IsPressed" Value="True"><Setter Property="Opacity" Value=".63"/></Trigger>
              </ControlTemplate.Triggers>
            </ControlTemplate>
            """);
        return b;
    }
    Installer() {
        Title=remove?"移除 MeloX":"MeloX 安装";
        WindowStyle=WindowStyle.None;AllowsTransparency=true;ResizeMode=ResizeMode.NoResize;
        Background=Brushes.Transparent;Width=532;Height=458;WindowStartupLocation=WindowStartupLocation.CenterScreen;
        FontFamily=new FontFamily("Microsoft YaHei UI");
        var body=new Grid();
        Content=new Border{Background=new LinearGradientBrush(Color.FromRgb(48,40,49),Color.FromRgb(23,23,27),70),
            BorderBrush=Ink(0x554e59),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(24),Child=body};
        body.MouseLeftButtonDown+=(_,e)=>{if(e.LeftButton==MouseButtonState.Pressed) DragMove();};
        var face=new StackPanel{Margin=new Thickness(35,34,35,0)};
        body.Children.Add(face);
        var logo=new System.Windows.Shapes.Path{Data=Geometry.Parse("M18,15 L50,9 Q53,8 53,12 L53,43 C53,54 36,56 36,47 Q36,41 47,40 L47,20 L24,24 L24,49 C24,60 7,63 7,53 Q7,47 18,46 Z"),
            Stretch=Stretch.Uniform,Width=47,Height=47,Fill=Brushes.White};
        face.Children.Add(new Border{Width=80,Height=80,CornerRadius=new CornerRadius(21),Child=logo,
            Background=new LinearGradientBrush(Color.FromRgb(255,106,82),Color.FromRgb(205,1,64),70)});
        headline.Margin=new Thickness(0,20,0,9);headline.FontWeight=FontWeights.SemiBold;
        face.Children.Add(headline); face.Children.Add(summary);
        location.Margin=new Thickness(0,19,0,9);location.MaxHeight=44;location.TextTrimming=TextTrimming.CharacterEllipsis;
        face.Children.Add(location);
        browse.HorizontalAlignment=HorizontalAlignment.Center;browse.FontSize=12;browse.Padding=new Thickness(14,6,14,6);
        face.Children.Add(browse);
        track.Child=progress;track.Margin=new Thickness(28,23,28,0);track.Visibility=Visibility.Hidden;
        face.Children.Add(track);
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center,
            VerticalAlignment=VerticalAlignment.Bottom,Margin=new Thickness(0,0,0,32)};
        buttons.Children.Add(cancel);buttons.Children.Add(confirm);body.Children.Add(buttons);
        var installed=Package.Installed;
        chosen=installed==null?Package.Default:System.IO.Path.GetDirectoryName(installed);
        string action=remove?"卸载":installed==null?"安装":"更新";
        confirm.Content=action;
        headline.Text=action+" MeloX";
        summary.Text=remove?"仅移除程序文件，保留音乐库、下载和个人设置。":"Windows x64  ·  "+Package.Version+"  ·  未签名开发版\n仅为当前用户"+action+"，保留音乐库和个人设置。";
        location.Text=chosen;
        if(remove || installed!=null) browse.Visibility=Visibility.Collapsed;
        browse.Click+=(_,_)=>{
            using var picker=new Forms.FolderBrowserDialog{Description="选择安装位置，将新建 MeloX 子目录"};
            if(picker.ShowDialog()==Forms.DialogResult.OK) location.Text=chosen=System.IO.Path.Combine(picker.SelectedPath,"MeloX");
        };
        cancel.Click+=(_,_)=>{
            if(done && exe!=null) {
                try {Process.Start(new ProcessStartInfo(exe){WorkingDirectory=System.IO.Path.GetDirectoryName(exe)});}
                catch(Exception) {summary.Text="请从开始菜单打开 MeloX";return;}
            }
            Close();
        };
        confirm.Click+=Apply;
        Closing+=(_,e)=>e.Cancel=busy;
        PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape && !busy) Close();};
        ContentRendered+=(_,_)=>Proof("start");
    }
    void Proof(string stage) {
        if(Environment.GetEnvironmentVariable("GITHUB_ACTIONS")!="true" || !Environment.GetCommandLineArgs().Contains("--review")) return;
        try {
            UpdateLayout();
            var img=new RenderTargetBitmap(532,458,96,96,PixelFormats.Pbgra32);
            img.Render((Visual)Content);
            var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(img));
            Directory.CreateDirectory("setup-views");
            using var file=File.Create("setup-views/"+(remove?"remove":Package.Version)+"-"+stage+".png");
            png.Save(file);
        } catch(IOException) {}
    }
    async void Apply(object sender,RoutedEventArgs args) {
        if(done){Close();return;}
        if(busy) return;
        busy=true;
        confirm.IsEnabled=cancel.IsEnabled=false;
        browse.Visibility=Visibility.Collapsed;
        track.Visibility=Visibility.Visible;
        headline.Text=remove?"正在卸载":"正在准备 MeloX";
        bool saved=false;
        try {
            exe=await Task.Run(()=>Package.Apply(chosen,remove,p=>Dispatcher.Invoke(()=>{
                progress.Width=track.ActualWidth*p/100;
                summary.Text=(remove?"移除程序文件":"解压并校验程序文件")+"   "+p+"%";
                if(!saved && p>=30){Proof("progress");saved=true;}
            })));
            progress.Width=track.ActualWidth;
            headline.Text=remove?"卸载完成":"MeloX 已就绪";
            summary.Text=remove?"个人设置和音乐库已保留。":"可以从开始菜单打开 MeloX。";
            cancel.Content="打开 MeloX";
            if(remove) cancel.Visibility=Visibility.Collapsed;
            AutomationProperties.SetAutomationId(confirm,"finish");
            confirm.Content="完成";
            done=true;
            Proof("done");
        } catch(Exception e) {
            headline.Text=remove?"卸载未完成":"安装未完成";
            summary.Text=e.Message;
            if(!remove && Package.Installed==null) browse.Visibility=Visibility.Visible;
            AutomationProperties.SetAutomationId(confirm,"retry");
            Proof("error");
        } finally {
            busy=false;confirm.IsEnabled=cancel.IsEnabled=true;
        }
    }
    [STAThread] static int Main() {
        using var mutex=new Mutex(true,@"Local\MeloX.Windows.Dev.Setup",out bool acquired);
        if(!acquired) return 2;
        return new Application().Run(new Installer());
    }
}
