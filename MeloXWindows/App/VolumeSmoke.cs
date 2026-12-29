using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;

namespace MeloX;

sealed partial class Desktop
{
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x,int y);
    [DllImport("user32.dll")] static extern void mouse_event(uint flags,uint x,uint y,uint data,UIntPtr info);
    [DllImport("user32.dll")] static extern void keybd_event(byte key,byte scan,uint flags,UIntPtr info);

    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr handle,ref System.Drawing.Point point);

    async Task<string> VolumeCheck()
    {
        if(!Smoke || Environment.GetEnvironmentVariable("RUNNER_ENVIRONMENT")!="github-hosted" ||
           Environment.GetEnvironmentVariable("GITHUB_ACTIONS")!="true") return "";
        double previous=transport.Volume;
        Full(true);
        try {
            await Task.Delay(750);
            if(Math.Abs(player.Volume-previous)>.005) throw new Exception($"Initial volume {player.Volume:F3} vs {previous:F3}");
            var peer=FrameworkElementAutomationPeer.CreatePeerForElement(stageVolume);
            ((IRangeValueProvider)peer).SetValue(.35);
            await Task.Delay(120);
            if(Math.Abs(player.Volume-.35)>.005) throw new Exception($"Volume mismatch slider={stageVolume.Value:F3} transport={transport.Volume:F3} player={player.Volume:F3}");
            bool Ours()=>GetForegroundWindow()==WinRT.Interop.WindowNative.GetWindowHandle(this);
            if(!Ours()) return " volumeAPI=ok noForeground";
            var origin=new System.Drawing.Point();
            if(!ClientToScreen(GetForegroundWindow(),ref origin)) return " volumeAPI=ok noOrigin";
            var scale=stageVolume.XamlRoot.RasterizationScale;
            var pos=stageVolume.TransformToVisual(root).TransformPoint(new Windows.Foundation.Point(0,0));
            int y=origin.Y+(int)((pos.Y+stageVolume.ActualHeight/2)*scale);
            void Cursor(double f) {
                SetCursorPos(origin.X+(int)((pos.X+8+(stageVolume.ActualWidth-16)*f)*scale),y);
                mouse_event(1,0,0,0,0);
            }
            Cursor(.35);
            await Task.Delay(100);
            if(!Ours()) return " volumeAPI=ok noForeground";
            mouse_event(2,0,0,0,0);
            try {
                for(int step=1;step<=6 && Ours();step++) {Cursor(.35+step*.04);await Task.Delay(35);}
            } finally {mouse_event(4,0,0,0,0);}
            await Task.Delay(150);
            double dragged=player.Volume;
            if(Ours() && stageVolume.Focus(FocusState.Keyboard)) {
                keybd_event(0x27,0,1,0);
                keybd_event(0x27,0,3,0);
            }
            await Task.Delay(180);
            return $" volumeAPI=ok drag={dragged:F3} key={player.Volume:F3}";
        } finally {
            stageVolume.Value=previous;
            Full(false);
            await Task.Delay(300);
        }
    }
}
