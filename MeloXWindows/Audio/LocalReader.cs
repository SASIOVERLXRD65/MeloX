using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace MeloX.Audio;

sealed class LocalReader : SafeHandleZeroOrMinusOneIsInvalid
{
    const string Library="MeloReader";
    [DllImport(Library,CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int mx_open_file(string path,out IntPtr result,out int rate,out int channels,out int bits,out long duration);
    [DllImport(Library)] static extern void mx_close_file(IntPtr reader);
    [DllImport(Library)] static extern int mx_read_file(LocalReader reader,[Out] float[] data,int frames,out int read);
    [DllImport(Library)] static extern int mx_seek_file(LocalReader reader,long ticks);

    public LocalReader(string path,out int rate,out int channels,out int bits,out long duration):base(true)
    {
        if(!OperatingSystem.IsWindows() || !Path.IsPathFullyQualified(path) || path.StartsWith(@"\\") ||
            !char.IsAsciiLetter(path[0]) || path[1]!=':' || !File.Exists(path))
            throw new InvalidDataException("Expected a local media file");
        Marshal.ThrowExceptionForHR(mx_open_file(path,out var pointer,out rate,out channels,out bits,out duration));
        SetHandle(pointer);
    }
    protected override bool ReleaseHandle() {mx_close_file(handle);return true;}
    public int Read(float[] samples,int frames) {
        Marshal.ThrowExceptionForHR(mx_read_file(this,samples,frames,out int read));
        return read;
    }
    public void Seek(long ticks)=>Marshal.ThrowExceptionForHR(mx_seek_file(this,ticks));
}
