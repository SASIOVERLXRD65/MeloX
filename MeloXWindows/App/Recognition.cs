using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using MeloX.Services;

namespace MeloX;

sealed partial class Desktop
{
    void Recognition()
    {
        Page(true);
        Highlight("");
        var page=browse.Token;
        searchBar.Visibility=Visibility.Collapsed;
        actions.Children.Clear();
        visible=[];
        openedList=null;
        results.Items.Clear();
        notice.Text="听歌识曲  ·  使用麦克风采集约 6 秒，仅提交音频指纹至网易云";
        var start=ActionButton("开始识曲",(_,_)=>{});
        var cancel=ActionButton("取消",(_,_)=>{});
        cancel.Visibility=Visibility.Collapsed;
        actions.Children.Add(start);
        actions.Children.Add(cancel);
        CancellationTokenSource? current=null;
        cancel.Click+=(_,_)=>current?.Cancel();
        start.Click+=async (_,_)=>{
            if(current!=null || page.IsCancellationRequested) return;
            using var request=CancellationTokenSource.CreateLinkedTokenSource(page);
            current=request;
            var ct=request.Token;
            start.IsEnabled=false;
            string failure="无法打开麦克风，请检查录音设备及 Windows 麦克风权限";
            try {
                if(!await Confirm("听歌识曲","将采集约 6 秒环境声音，在本机计算音频指纹并提交给网易云。不会上传原始录音，请仅识别有权使用的音频。","允许本次采集")) return;
                ct.ThrowIfCancellationRequested();
                cancel.Visibility=Visibility.Visible;
                visible=[];
                results.Items.Clear();
                notice.Text="正在监听约 6 秒…";
                var samples=await Listen(ct);
                ct.ThrowIfCancellationRequested();
                notice.Text="正在本地生成指纹…";
                failure="无法生成音频指纹，请检查 WebView2 运行时";
                var fp=await Fingerprint(samples,ct);
                ct.ThrowIfCancellationRequested();
                failure="识曲服务不可用，请检查网络后重试";
                notice.Text="正在查询网易云…";
                var songs=await Netease.Match(fp,(int)Math.Round(samples.Length/8000d),ct);
                ct.ThrowIfCancellationRequested();
                visible=songs;
                RenderResults();
                notice.Text=songs.Length==0?"没有匹配结果，请换一段声音再试":$"识曲结果  ·  {songs.Length} 首";
            } catch(Exception ex) {
                if(!page.IsCancellationRequested) notice.Text=ct.IsCancellationRequested?"已取消识曲":
                    ex is FormatException?"未取得足够的单声道采样":failure;
            } finally {
                current=null;
                if(!page.IsCancellationRequested) {start.IsEnabled=true;cancel.Visibility=Visibility.Collapsed;}
            }
        };
    }
}
