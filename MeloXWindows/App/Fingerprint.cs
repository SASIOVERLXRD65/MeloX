using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using Windows.Media.MediaProperties;
using Windows.Media.Capture;
using Windows.Storage.Streams;

namespace MeloX;

sealed partial class Desktop
{
    static float[] ReadSample(Stream stream)
    {
        using var reader=new BinaryReader(stream);
        if(reader.ReadUInt32()!=0x46464952) throw new FormatException();
        reader.ReadUInt32();
        if(reader.ReadUInt32()!=0x45564157) throw new FormatException();
        bool pcm=false;
        while(stream.Position+8<=stream.Length) {
            uint tag=reader.ReadUInt32();
            long size=reader.ReadUInt32(),next=stream.Position+size+(size&1);
            if(stream.Position+size>stream.Length) throw new FormatException();
            if(tag==0x20746d66 && size>=16) {
                int format=reader.ReadUInt16();
                pcm=reader.ReadUInt16()==1 && reader.ReadInt32()==8000 &&
                    reader.ReadInt32()==16000 && reader.ReadUInt16()==2 && reader.ReadUInt16()==16;
                if(format==65534 && size>=40) {
                    stream.Position+=8;
                    pcm&=new Guid(reader.ReadBytes(16))==new Guid("00000001-0000-0010-8000-00aa00389b71");
                } else pcm&=format==1;
            }
            if(tag==0x61746164 && pcm && size>=32000) {
                var samples=new float[Math.Min(48000,(int)(size/2))];
                for(int i=0;i<samples.Length;i++) samples[i]=reader.ReadInt16()/32768f;
                return samples;
            }
            stream.Position=next;
        }
        throw new FormatException();
    }

    static async Task<float[]> Listen(CancellationToken ct)
    {
        using var capture=new MediaCapture();
        await capture.InitializeAsync(new MediaCaptureInitializationSettings{StreamingCaptureMode=StreamingCaptureMode.Audio});
        ct.ThrowIfCancellationRequested();
        using var memory=new InMemoryRandomAccessStream();
        var profile=MediaEncodingProfile.CreateWav(AudioEncodingQuality.Low);
        profile.Audio=AudioEncodingProperties.CreatePcm(8000,1,16);
        await capture.StartRecordToStreamAsync(profile,memory);
        try {await Task.Delay(6100,ct);}
        finally {await capture.StopRecordAsync();}
        ct.ThrowIfCancellationRequested();
        memory.Seek(0);
        return ReadSample(memory.AsStreamForRead());
    }

    async Task<string> Fingerprint(float[] samples,CancellationToken ct)
    {
        static string Read(string name) {
            using var reader=new StreamReader(typeof(Desktop).Assembly.GetManifestResourceStream(name)!);
            return reader.ReadToEnd();
        }
        var view=new WebView2{Width=1,Height=1,Opacity=0,IsTabStop=false,IsHitTestVisible=false};
        catalog.Children.Add(view);
        CoreWebView2? core=null;
        var ready=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var result=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Loaded(CoreWebView2 sender,CoreWebView2NavigationCompletedEventArgs e)=>ready.TrySetResult(e.IsSuccess);
        void Receive(CoreWebView2 sender,CoreWebView2WebMessageReceivedEventArgs e)=>result.TrySetResult(e.TryGetWebMessageAsString());
        static void Block(CoreWebView2 sender,CoreWebView2NavigationStartingEventArgs e)=>e.Cancel=true;
        static void BlockPopup(CoreWebView2 sender,CoreWebView2NewWindowRequestedEventArgs e)=>e.Handled=true;
        bool closed=false;
        void CloseView() {
            if(closed) return;
            closed=true;
            if(core!=null) {core.NavigationStarting-=Block;core.NewWindowRequested-=BlockPopup;core.NavigationCompleted-=Loaded;core.WebMessageReceived-=Receive;}
            view.Close();
            catalog.Children.Remove(view);
        }
        using var cleanup=ct.Register(CloseView);
        try {
            var path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MeloX","Fingerprint");
            var env=await CoreWebView2Environment.CreateWithOptionsAsync(null,path,null);
            ct.ThrowIfCancellationRequested();
            var options=env.CreateCoreWebView2ControllerOptions();
            options.IsInPrivateModeEnabled=true;
            options.ProfileName="offline";
            await view.EnsureCoreWebView2Async(env,options);
            ct.ThrowIfCancellationRequested();
            core=view.CoreWebView2;
            if(!core.Profile.IsInPrivateModeEnabled) throw new InvalidOperationException();
            core.Settings.AreDevToolsEnabled=false;
            core.Settings.AreHostObjectsAllowed=false;
            core.NavigationCompleted+=Loaded;
            core.WebMessageReceived+=Receive;
            // Local Emscripten bindings use new Function for typed wrappers.
            // No external scripts, inline markup scripts, network resources or remote navigation.
            core.NavigateToString("""<!doctype html><meta http-equiv="Content-Security-Policy" content="default-src 'none'; script-src 'unsafe-eval'; base-uri 'none'; form-action 'none'"><body></body>""");
            if(!await ready.Task.WaitAsync(TimeSpan.FromSeconds(5),ct)) throw new InvalidOperationException();
            ct.ThrowIfCancellationRequested();
            core.NavigationStarting+=Block;
            core.NewWindowRequested+=BlockPopup;
            var bytes=new byte[samples.Length*4];
            System.Buffer.BlockCopy(samples,0,bytes,0,bytes.Length);
            string js="""
                (()=>{
                globalThis.require=p=>{
                    if(p.includes("logger"))return {info(){},warn(){},error(){}};
                    if(p.includes("afp.wasm"))return {WASM_BINARY:WASM_BINARY};
                    throw Error();
                };
                """+"\n"+Read("afp.wasm.js")+"\n"+Read("afp.js")+"\n"+
                "const pcm=new Float32Array(Uint8Array.from(atob('"+Convert.ToBase64String(bytes)+"'),c=>c.charCodeAt(0)).buffer);"+
                "GenerateFP(pcm).then(s=>chrome.webview.postMessage(s)).catch(()=>chrome.webview.postMessage(''));})()";
            ct.ThrowIfCancellationRequested();
            await core.ExecuteScriptAsync(js);
            return await result.Task.WaitAsync(TimeSpan.FromSeconds(10),ct);
        } finally {CloseView();}
    }
}
