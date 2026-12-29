using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Devices.Enumeration;

namespace MeloX;

sealed partial class Desktop
{
    DeviceInformation? outputDevice;
    DeviceWatcher? outputWatcher;
    string RouteStatus()=>outputDevice==null?"跟随 Windows 默认设备":"当前设备 · "+outputDevice.Name;

    void WatchOutput()
    {
        if(outputWatcher!=null) return;
        var watcher=DeviceInformation.CreateWatcher(DeviceClass.AudioRender);
        watcher.Added+=(_,_)=>{};
        watcher.Updated+=(_,change)=>{
            if(change.Properties.TryGetValue("System.Devices.InterfaceEnabled",out var enabled) && enabled is false)
                OutputLost(change.Id);
        };
        watcher.Removed+=(_,change)=>OutputLost(change.Id);
        watcher.Start();
        outputWatcher=watcher;
    }

    void OutputLost(string id)=>DispatcherQueue.TryEnqueue(()=>{
        if(stopped || outputDevice?.Id!=id) return;
        // Do not surprise the listener by continuing on speakers.
        try {
            if(media.IsValueCreated) {player.Pause();player.AudioDevice=null;}
            outputDevice=null;
            status.Text="输出设备已断开，已暂停。按播放使用默认设备";
        } catch(Exception) {FailPlayback("设备已断开，请重新选择音频输出");}
    });

    async Task<DeviceInformation[]> Outputs(CancellationToken ct)
    {
        var devices=await DeviceInformation.FindAllAsync(DeviceClass.AudioRender);
        ct.ThrowIfCancellationRequested();
        return devices.Where(d=>d.IsEnabled).ToArray();
    }

    void RoutePicker(StackPanel panel,TextBlock report,CancellationToken ct)
    {
        var route=ActionButton(RouteStatus(),async (sender,_)=>{
            var button=(Button)sender;
            button.IsEnabled=false;
            try {
                var list=await Outputs(ct);
                var menu=new MenuFlyout();
                void Add(DeviceInformation? device) {
                    var item=new MenuFlyoutItem{Text=device?.Name??"跟随 Windows 默认设备"};
                    item.Click+=(_,_)=>{
                        if(ct.IsCancellationRequested || stopped) return;
                        try {
                            if(device!=null) WatchOutput();
                            player.AudioDevice=device;
                            outputDevice=device;
                            button.Content=RouteStatus();
                            report.Text="已切换本次运行的输出设备，可播放合成音检查";
                        } catch(Exception) {report.Text="无法切换，请检查设备后重试";}
                    };
                    menu.Items.Add(item);
                }
                Add(null);
                foreach(var device in list) Add(device);
                report.Text=list.Length==0?"未检测到可用输出设备":$"检测到 {list.Length} 个输出设备";
                menu.ShowAt(button);
            } catch(OperationCanceledException) {}
            catch(Exception) {report.Text="无法查询系统音频输出";}
            finally {button.IsEnabled=true;}
        });
        panel.Children.Add(Label("音频输出 · 仅此应用",14,true));
        panel.Children.Add(route);
    }
}
