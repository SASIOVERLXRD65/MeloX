using System;
using System.IO;
using System.Runtime.InteropServices;

namespace MeloX;

sealed class Lens : IDisposable
{
    [DllImport("MeloLens.dll",ExactSpelling=true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]
    static extern IntPtr CreateLens(byte[] code,int size,int warp);
    [DllImport("MeloLens.dll",ExactSpelling=true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]
    static extern int DrawLens(IntPtr handle,byte[] input,[Out] byte[] output,int w,int h,int mode,int light);
    [DllImport("MeloLens.dll",ExactSpelling=true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]
    static extern void ReleaseLens(IntPtr handle);
    [DllImport("MeloLens.dll",ExactSpelling=true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]
    static extern int HardwareLens(IntPtr handle);

    readonly object gate=new();
    IntPtr handle;
    bool disabled;
    public string Backend {get;private set;}="idle";

    public byte[]? Render(byte[] input,int w,int h,int mode,bool light,byte[]? destination=null)
    {
        if(w is <1 or >4096 || h is <1 or >256 || input.Length!=4*w*h || (destination!=null && destination.Length!=input.Length)) throw new ArgumentException();
        lock(gate) {
            if(disabled) return null;
            try {
                if(handle==IntPtr.Zero) {
                    var code=File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"Lens.cso"));
                    handle=CreateLens(code,code.Length,0);
                    if(handle==IntPtr.Zero) {
                        handle=CreateLens(code,code.Length,1);
                        Backend="D3D11-WARP";
                    } else Backend=HardwareLens(handle) switch {
                        1=>"D3D11-hardware",0=>"D3D11-software",_=>"D3D11-unclassified"
                    };
                    if(handle==IntPtr.Zero) throw new InvalidOperationException();
                }
                var pixels=destination??new byte[input.Length];
                Marshal.ThrowExceptionForHR(DrawLens(handle,input,pixels,w,h,mode,light?1:0));
                return pixels;
            } catch(Exception e) {
                Backend=$"fallback-{e.HResult:X8}";
                Dispose();
                return null;
            }
        }
    }
    public void Dispose()
    {
        lock(gate) {
            if(handle!=IntPtr.Zero) ReleaseLens(handle);
            disabled=true;
            handle=IntPtr.Zero;
        }
    }
}
