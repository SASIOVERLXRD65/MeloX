using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;

namespace MeloX;

sealed partial class Desktop
{
    // Only touches the synthetic stage in the hosted UI test. Inspect the seek
    // request before the media session, which may have no output endpoint.
    async Task<string> CheckSecondSongTap()
    {
        if(!Smoke || active!=null || currentTrack!=null || pair!=null)
            throw new InvalidOperationException("Lyric tap test isolation");
        var a=(Entry)queue.Items[0];
        var b=(Entry)queue.Items[1];
        var map=transport.LyricTarget;
        double? requested=null;
        try {
            pair=new(a,b,new(60000000,50000000),"","");
            currentTrack=b;
            if(map(2)!=7 || map(.25)!=6 || transport.TrackTime(7)!=2)
                throw new Exception("Pair lyric clock");
            bool Hosted()=>Environment.GetEnvironmentVariable("RUNNER_ENVIRONMENT")=="github-hosted" &&
                Environment.GetEnvironmentVariable("GITHUB_ACTIONS")=="true" &&
                GetForegroundWindow()==WinRT.Interop.WindowNative.GetWindowHandle(this);
            if(!Hosted()) return " lyricMap=ok click=unavailable";
            transport.LyricTarget=value=>(requested=map(value)).Value;
            var row=(FrameworkElement)lyrics.View.Items[2];
            var point=row.TransformToVisual(root).TransformPoint(new Windows.Foundation.Point(
                row.ActualWidth*.4,row.ActualHeight*.5));
            var origin=new System.Drawing.Point();
            if(row.ActualHeight<10 || point.X<root.ActualWidth/2 || point.X>=root.ActualWidth ||
               point.Y<0 || point.Y>=root.ActualHeight || !ClientToScreen(GetForegroundWindow(),ref origin))
                throw new Exception("Lyric not in visible right pane");
            double scale=root.XamlRoot.RasterizationScale;
            if(!SetCursorPos(origin.X+(int)(point.X*scale),origin.Y+(int)(point.Y*scale)))
                return " lyricMap=ok click=unavailable";
            await Task.Delay(100);
            if(!Hosted()) return " lyricMap=ok click=noForeground";
            mouse_event(2,0,0,0,0);
            mouse_event(4,0,0,0,0);
            await Task.Delay(300);
            if(requested!=7) throw new Exception($"Lyric tap expected 7s got {requested}");
            return " lyricMap=ok clickB=2->7s";
        } finally {
            transport.LyricTarget=map;
            currentTrack=null;
            pair=null;
        }
    }
}
