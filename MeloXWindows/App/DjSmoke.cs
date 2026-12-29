using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Windows.Storage;

namespace MeloX;

sealed partial class Desktop
{
    async Task<string> CheckDj()
    {
        if(!Smoke || queue.Items.Count!=0) throw new InvalidOperationException("DJ isolation");
        static void Invoke(Button button)=>((IInvokeProvider)FrameworkElementAutomationPeer.CreatePeerForElement(button)).Invoke();
        async Task Add(string name,double tempo,double phase){
            var path=Path.Combine(smokeFolder,name+".wav");
            await File.WriteAllBytesAsync(path,DjPulse.Signal(tempo,phase));
            queue.Items.Add(new Entry(null,await StorageFile.GetFileFromPathAsync(path)));
        }
        async Task<string> Play(int index,string name,string expected){
            pairStarted=new(TaskCreationOptions.RunContinuationsAsynchronously);
            var before=waveStarts;
            var row=(Grid)sideRows.TryGetElement(index);
            Invoke((Button)row.Children[0]);
            var source=await pairStarted.Task.WaitAsync(TimeSpan.FromSeconds(9));
            if(waveStarts!=before+1 || !djInfo.Text.Contains(expected) || djData?.A.Bpm!=120 || djData.Left==null || djData.Right==null)
                throw new Exception("DJ route "+name+" "+djInfo.Text);
            string info=djInfo.Text;
            string view=await Snapshot(name);
            if(view.Contains("HRESULT")) throw new Exception("DJ screenshot");
            StopTrack();
            await source.Finished.WaitAsync(TimeSpan.FromSeconds(4));
            return view+" "+info;
        }
        try{
            await Add("脉冲 A",120,.1);
            await Add("脉冲 B",120,.28);
            await Add("脉冲 C",150,.1);
            Invoke(destinations["DJ 模式"]);
            await Task.Delay(500);
            if(djPanel.Visibility!=Visibility.Visible) throw new Exception("DJ panel");
            Invoke(djSwitch);
            await Task.Delay(400);
            if(!djEnabled) throw new Exception("DJ switch");
            string report=await Play(0,"dj-aligned","节拍对齐");
            AppWindow.Resize(new Windows.Graphics.SizeInt32(840,620));
            await Task.Delay(400);
            await Task.Delay(300);
            report+=await Play(1,"dj-fallback","回退");
            AppWindow.Resize(new Windows.Graphics.SizeInt32(1200,768));
            Invoke(djSwitch);
            await Task.Delay(250);
            if(djEnabled || djPending) throw new Exception("DJ disable");
            return report;
        } finally {
            pairStarted=null;StopTrack();
            editing=true;
            try{queue.Items.Clear();}finally{editing=false;}
            Page(false);
        }
    }
}
