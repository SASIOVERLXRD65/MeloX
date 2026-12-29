using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using MeloX.Services;

namespace MeloX;

sealed partial class Desktop
{
    Button WebChoice()=>ActionButton("应用内网页登录",async (_,_)=>await StartWebLogin());

    async Task StartWebLogin(bool offline=false)
    {
        AccountAction();
        if(!signingIn || stopped || api.User!=null) return;
        var ct=login.Token;
        actions.Children.Clear();
        notice.Margin=new Thickness(4);
        notice.Text="music.163.com · 在下方登录后，点击确认允许 MeloX 核验并加密保存本次会话。";
        WebView2? view=null;
        bool checking=false;
        Button confirm=null!;
        confirm=ActionButton("确认登录 MeloX",async (_,_)=>await ConfirmWebLogin());
        confirm.IsEnabled=false;
        var controls=new StackPanel {Orientation=Orientation.Horizontal,Spacing=8,HorizontalAlignment=HorizontalAlignment.Center};
        Grid.SetRow(controls,2);
        catalog.Children.Add(controls);
        ct.Register(()=>catalog.Children.Remove(controls));
        controls.Children.Add(confirm);
        controls.Children.Add(ActionButton("取消",(_,_)=>AccountAction()));
        try {
            view=new WebView2();
            Grid.SetRow(view,3);
            catalog.Children.Add(view);
            ct.Register(()=>{
                try { view.Close(); }
                finally { catalog.Children.Remove(view); }
            });
            var path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MeloX","LoginWeb");
            var env=await CoreWebView2Environment.CreateWithOptionsAsync(null,path,null);
            if(ct.IsCancellationRequested) return;
            var options=env.CreateCoreWebView2ControllerOptions();
            options.IsInPrivateModeEnabled=true;
            options.ProfileName="login"+Guid.NewGuid().ToString("N");
            await view.EnsureCoreWebView2Async(env,options);
            if(ct.IsCancellationRequested) return;
            var core=view.CoreWebView2;
            if(!core.Profile.IsInPrivateModeEnabled) throw new InvalidOperationException();
            core.Settings.IsPasswordAutosaveEnabled=false;
            core.Settings.IsGeneralAutofillEnabled=false;
            core.Settings.AreDevToolsEnabled=false;
            core.Settings.AreDefaultContextMenusEnabled=false;
            core.Settings.IsWebMessageEnabled=false;
            static void BlockWindow(CoreWebView2 sender,CoreWebView2NewWindowRequestedEventArgs e)=>e.Handled=true;
            static void BlockDownload(CoreWebView2 sender,CoreWebView2DownloadStartingEventArgs e)=>e.Cancel=true;
            static void BlockPermission(CoreWebView2 sender,CoreWebView2PermissionRequestedEventArgs e)=>e.State=CoreWebView2PermissionState.Deny;
            void Starting(CoreWebView2 sender,CoreWebView2NavigationStartingEventArgs e) {
                if(ct.IsCancellationRequested || !Netease.IsLoginOrigin(e.Uri)) {e.Cancel=true;return;}
                confirm.IsEnabled=false;
            }
            void Completed(CoreWebView2 sender,CoreWebView2NavigationCompletedEventArgs e) {
                if(ct.IsCancellationRequested) return;
                confirm.IsEnabled=!checking && e.IsSuccess && Netease.IsLoginOrigin(sender.Source);
                if(!checking && !confirm.IsEnabled) notice.Text="官网未能加载，请取消后重试或改用扫码。";
            }
            core.NewWindowRequested+=BlockWindow;
            core.DownloadStarting+=BlockDownload;
            core.PermissionRequested+=BlockPermission;
            core.NavigationStarting+=Starting;
            core.NavigationCompleted+=Completed;
            // Registrations unwind in reverse order, before Close detaches the controller.
            ct.Register(()=>{
                core.NavigationCompleted-=Completed;
                core.NavigationStarting-=Starting;
                core.PermissionRequested-=BlockPermission;
                core.DownloadStarting-=BlockDownload;
                core.NewWindowRequested-=BlockWindow;
            });

            if(offline) {
                var expired=core.CookieManager.CreateCookie("MUSIC_U","expired-fixture","music.163.com","/");
                expired.Expires=DateTimeOffset.UtcNow.AddHours(-1).ToUnixTimeSeconds();
                core.CookieManager.AddOrUpdateCookie(expired);
                await ConfirmWebLogin();
                return;
            }
            core.Navigate("https://music.163.com/#/login");
        } catch(Exception) {
            if(!ct.IsCancellationRequested) {
                AccountAction();
                notice.Text="无法启动独立登录页，请检查 Microsoft Edge WebView2 Runtime 或改用扫码。";
            }
            if(offline) throw;
        }

        async Task ConfirmWebLogin()
        {
            if(ct.IsCancellationRequested || checking || view==null) return;
            confirm.IsEnabled=false;
            checking=true;
            try {
                var core=view.CoreWebView2;
                if(!offline && !Netease.IsLoginOrigin(core.Source)) throw new ServiceError("请返回网易云登录页");
                var cookies=await core.CookieManager.GetCookiesAsync("https://music.163.com/api/w/nuser/account/get");
                ct.ThrowIfCancellationRequested();
                if(offline && cookies.Count!=0) throw new InvalidOperationException();
                CoreWebView2Cookie? Read(string name)=>cookies.Where(c=>c.Name==name && c.Path=="/" &&
                    c.Domain is "music.163.com" or ".music.163.com" or ".163.com" &&
                    (c.IsSession || c.Expires>DateTimeOffset.UtcNow.ToUnixTimeSeconds())).SingleOrDefault();
                using var pending=new PendingAccount();
                notice.Text="正在向网易云核验账号…";
                var session=Read("MUSIC_U");
                var csrf=Read("__csrf");
                await pending.Client.ConfirmWeb(session?.Value,csrf?.Value,ct,session?.Domain,csrf?.Domain);
                ct.ThrowIfCancellationRequested();
                CompleteLogin(pending);
            } catch(Exception ex) {
                if(ct.IsCancellationRequested) return;
                notice.Text=ex is ServiceError ? ex.Message : "无法核验会话，请检查网络或取消后重试。";
                checking=false;
                confirm.IsEnabled=true;
            }
        }
    }
}
