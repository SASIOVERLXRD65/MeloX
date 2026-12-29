using System;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Threading;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using MeloX.Audio;

namespace MeloX;

sealed partial class Desktop
{
    sealed record Settings(bool Enabled,Mode Mode,double Strength,double[] Eq,double Trim);
    Settings sound=new(false,Mode.Vocal,.75,new double[10],0);
    bool compareDry;
    WaveSource? wave;
    static readonly string[] presetNames=["原声","悦耳人声","全景环绕","原声黑胶","低音增强","现场音乐","深夜模式","高保真","自定义"];
    Effect CurrentEffect()=>new(Target.Preset(compareDry || !sound.Enabled?Mode.Original:sound.Mode,sound.Eq,sound.Trim),sound.Strength);

    void LoadSound()
    {
        if(Smoke) return;
        try {
            if(Store.Read("sound.v1") is {} data &&
                JsonSerializer.Deserialize<Settings>(data) is {Eq.Length:10} s && Enum.IsDefined(s.Mode) &&
                s.Strength is >=0 and <=1 && s.Trim is >=-12 and <=12 && s.Eq.All(x=>x is >=-12 and <=12))
                sound=s;
        } catch(Exception) {status.Text="音效设置无法读取，使用系统播放";}
    }

    StackPanel SoundPanel(CancellationToken token)
    {
        var panel=new StackPanel{Spacing=10};
        var enabled=new ToggleSwitch{Header="本地音效处理",IsOn=sound.Enabled,OnContent="启用",OffContent="系统播放"};
        panel.Children.Add(enabled);
        var hint=new TextBlock{TextWrapping=TextWrapping.Wrap,Opacity=.8};
        panel.Children.Add(hint);
        var mode=new ComboBox{ItemsSource=presetNames,SelectedIndex=(int)sound.Mode,HorizontalAlignment=HorizontalAlignment.Stretch};
        panel.Children.Add(mode);
        var strength=new Slider{Header="强度 (%)",Minimum=0,Maximum=100,Value=sound.Strength*100,StepFrequency=1};
        panel.Children.Add(strength);
        var dry=new ToggleSwitch{Header="临时原声对比",OnContent="原声",OffContent="按预设播放",IsOn=compareDry};
        panel.Children.Add(dry);
        var bands=new StackPanel{Spacing=3};
        panel.Children.Add(bands);
        void Apply() {
            sound=sound with {Enabled=enabled.IsOn,Mode=(Mode)Math.Max(mode.SelectedIndex,0),Strength=strength.Value/100};
            compareDry=dry.IsOn;
            if(wave!=null) wave.Effect=CurrentEffect();
            mode.IsEnabled=strength.IsEnabled=dry.IsEnabled=enabled.IsOn;
            bands.Visibility=sound.Enabled && sound.Mode==Mode.Custom?Visibility.Visible:Visibility.Collapsed;
            hint.Text=wave!=null?$"当前使用 DSP · {wave.Format}"+(compareDry || !sound.Enabled?" · 旁路":""):
                "启用后重新打开本地 PCM WAV、MP3、FLAC 或 AAC（M4A）。仅支持单声道和双声道。解码不可用时使用系统播放。";
        }
        foreach(var (index,name) in new[]{"31 Hz","63 Hz","125 Hz","250 Hz","500 Hz","1 kHz","2 kHz","4 kHz","8 kHz","16 kHz","前级"}.Select((name,index)=>(index,name))) {
            var slider=new Slider{Header=name+" (dB)",Minimum=-12,Maximum=12,StepFrequency=.5,
                Value=index==10?sound.Trim:sound.Eq[index]};
            slider.ValueChanged+=(_,e)=>{
                if(index==10) sound=sound with {Trim=e.NewValue}; else sound.Eq[index]=e.NewValue;
                Apply();
            };
            bands.Children.Add(slider);
        }
        enabled.Toggled+=(_,_)=>Apply();
        mode.SelectionChanged+=(_,_)=>Apply();
        strength.ValueChanged+=(_,_)=>Apply();
        dry.Toggled+=(_,_)=>Apply();
        Apply();
        var report=new TextBlock{TextWrapping=TextWrapping.Wrap};
        RoutePicker(panel,report,token);
        var test=ActionButton("播放两秒合成音并自检",async (sender,_)=>{
            if(active!=null && player.PlaybackSession.PlaybackState==Windows.Media.Playback.MediaPlaybackState.Playing) {
                report.Text="请先暂停当前音乐";return;
            }
            var button=(Button)sender;
            button.IsEnabled=false;
            report.Text="正在比较原声和处理输出…";
            try {
                var result=await WaveProbe.Offline().WaitAsync(TimeSpan.FromSeconds(15),token);
                token.ThrowIfCancellationRequested();
                var codecs=await CodecProbe.Report(token);
                report.Text="离线处理通过 · "+result+"\n"+codecs+"\n"+await WaveProbe.Listen(token,outputDevice);
            } catch(Exception error) {report.Text=$"自检未完成 · 0x{error.HResult:X8}";}
            finally {button.IsEnabled=true;}
        });
        panel.Children.Add(test);
        panel.Children.Add(report);
        return panel;
    }

    ContentDialog? soundDialog;
    async void SoundDialog()
    {
        if(soundDialog!=null) return;
        using var session=new CancellationTokenSource();
        var dialog=new ContentDialog{XamlRoot=root.XamlRoot,Title="本地音效",CloseButtonText="完成",
            Content=new ScrollViewer{Content=SoundPanel(session.Token),MaxHeight=Math.Max(200,root.ActualHeight-240)}};
        soundDialog=dialog;
        try {await dialog.ShowAsync();}
        catch(System.Runtime.InteropServices.COMException) {return;}
        finally {session.Cancel(); soundDialog=null;}
        compareDry=false;
        if(wave!=null) wave.Effect=CurrentEffect();
        try { Store.Save("sound.v1",JsonSerializer.SerializeToUtf8Bytes(sound)); }
        catch(Exception) {status.Text="当前音效已应用，但设置未保存";}
    }
}
