using System;
using System.IO;
using System.Text;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace MeloXSetup;

[ComImport,Guid("000214F9-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IShellLinkW
{
    void GetPath([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder path,int capacity,IntPtr data,uint flags);
    void GetIDList(out IntPtr id);
    void SetIDList(IntPtr id);
    void GetDescription(IntPtr text,int size);
    void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string text);
    void GetWorkingDirectory(IntPtr path,int size);
    void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string path);
    void GetArguments(IntPtr text,int size);
    void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string text);
    void GetHotkey(out short hotkey);
    void SetHotkey(short hotkey);
    void GetShowCmd(out int cmd);
    void SetShowCmd(int cmd);
    void GetIconLocation(IntPtr path,int size,out int icon);
    void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path,int icon);
    void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path,uint reserved);
    void Resolve(IntPtr hwnd,uint flags);
    void SetPath([MarshalAs(UnmanagedType.LPWStr)] string path);
}

static class Shortcut
{
    static IShellLinkW Create()=>(IShellLinkW)Activator.CreateInstance(Type.GetTypeFromCLSID(
        new Guid("00021401-0000-0000-C000-000000000046"),true));
    static string Target(string file) {
        var shell=Create();
        try {
            ((IPersistFile)shell).Load(file,0);
            var path=new StringBuilder(32768);
            shell.GetPath(path,path.Capacity,IntPtr.Zero,4);
            return path.ToString();
        } finally {Marshal.FinalReleaseComObject(shell);}
    }

    public static void Save(string file,string exe,string previous) {
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        if(File.Exists(file) && !String.Equals(Target(file),previous,StringComparison.OrdinalIgnoreCase))
            throw new IOException("开始菜单已有同名快捷方式，未覆盖");
        if(exe==null) {File.Delete(file);return;}
        var shell=Create();
        try {
            shell.SetPath(exe);
            shell.SetWorkingDirectory(Path.GetDirectoryName(exe));
            shell.SetIconLocation(Path.Combine(Path.GetDirectoryName(exe),"mark.ico"),0);
            ((IPersistFile)shell).Save(file,true);
            if(!String.Equals(Target(file),exe,StringComparison.OrdinalIgnoreCase))
                throw new IOException("快捷方式目标不一致");
        } finally {Marshal.FinalReleaseComObject(shell);}
    }
}
