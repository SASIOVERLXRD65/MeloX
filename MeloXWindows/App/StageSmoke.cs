using System;
using System.Diagnostics;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using MeloX.Lyrics;

namespace MeloX;

sealed partial class Desktop
{
    async Task<string> StageChecks()
    {
        if(!Smoke) throw new InvalidOperationException();
        static void Press(FrameworkElement b)=>((IInvokeProvider)FrameworkElementAutomationPeer.CreatePeerForElement(b)).Invoke();
        Press(selectLyrics);
        await Task.Delay(620);
        if(!centered || nextPanel.IsHitTestVisible || lyrics.View.IsHitTestVisible || Math.Abs(cover.ActualWidth-cover.ActualHeight)>.5)
            throw new Exception("Centered controls");
        var report=await Snapshot("centered");
        var center=cover.TransformToVisual(body).TransformPoint(new Windows.Foundation.Point(cover.ActualWidth/2,cover.ActualHeight/2)).X;
        var centeringError=Math.Abs(center-body.ActualWidth/2);
        report+=$" centerError={centeringError:F2}";
        Press(selectQueue);
        await Task.Delay(510);
        if(centered || !immersiveQueue) throw new Exception("Queue after centered");
        Press(selectQueue);
        await Task.Delay(480);
        if(!centered) throw new Exception("Close queue");
        Press(selectLyrics);
        await Task.Delay(480);
        if(centered || !lyrics.View.IsHitTestVisible) throw new Exception("Lyrics reopen");
        var sample=Timeline.Ttml("""
        <tt xmlns:ttm="http://www.w3.org/ns/ttml#metadata"><body><div>
        <p begin="0s" end="1s" ttm:agent="left">水波推开薄雾</p>
        <p begin="1s" end="2s" ttm:agent="left">清晨的小路</p>
        <p begin="2s" end="4s" ttm:agent="left"><span begin="2s" end="2.4s">一束</span><span begin="2.4s" end="3.4s">光</span><span begin="3.4s" end="4s">越过山坡</span><span ttm:role="x-bg"><span begin="2.5s" end="3.7s">啊——</span></span><span ttm:role="x-translation">Light crosses the hill</span><span ttm:role="x-roman">yī shù guāng yuè guò shān pō</span></p>
        <p begin="4s" end="6s" ttm:agent="right"><span begin="4s" end="4.6s">风</span><span begin="4.6s" end="5.5s">带走</span><span begin="5.5s" end="6s">回声</span></p>
        <p begin="6s" end="7s">河岸慢慢苏醒</p><p begin="7s" end="8s">天晴了</p><p begin="8s" end="9s">我看见远山</p>
        </div></body></tt>
        """);
        lyrics.Display(sample);
        lyrics.Update(2);
        await Task.Delay(450);
        int initial=lyrics.SweepSamples;
        var clock=Stopwatch.StartNew();
        void OnFrame(object? sender,object args)=>lyrics.Update(2+clock.Elapsed.TotalSeconds);
        CompositionTarget.Rendering+=OnFrame;
        int count=0;
        try {
            while(clock.Elapsed.TotalSeconds<4 && count<130) {
                long stamp=clock.ElapsedMilliseconds;
                string frame=await Snapshot($"motion-{stamp:D5}",root,true);
                if(frame.Contains("HRESULT")) break;
                count++;
                await Task.Delay(25);
            }
        } finally {CompositionTarget.Rendering-=OnFrame;}
        if(lyrics.SweepSamples-initial<2) throw new Exception("No measured glyph sweep");
        lyrics.Update(2.85);
        await Task.Delay(650);
        lyrics.Update(2.86);
        if(lyrics.Focus!="一束光越过山坡") throw new Exception("TTML reverse");
        report+=await Snapshot("duet");
        report+=await CheckSecondSongTap();
        if(centeringError>4) throw new Exception($"Cover center delta={centeringError:F1} body={body.ActualWidth:F0} actual={center:F0}");
        return report+$" liveFrames={count} sweepSamples={lyrics.SweepSamples-initial}";
    }
}
