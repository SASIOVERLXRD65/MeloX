using System;
using System.IO;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Linq;
using Microsoft.Win32;

namespace MeloXSetup;

static class Package
{
    const string Key=@"Software\Microsoft\Windows\CurrentVersion\Uninstall\MeloX.Windows.Dev";
    static readonly string Local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    static readonly string Programs=Environment.GetFolderPath(Environment.SpecialFolder.Programs);
    static readonly string Support=Path.Combine(Local,"MeloX Setup");
    static readonly string Link=Path.Combine(Programs,"MeloX (测试版).lnk");
    public static string Default=>Path.Combine(Local,"Programs","MeloX");
    public static string Installed=>Read("InstallLocation");
    public static string Version=>Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>().InformationalVersion;
    static string Read(string name) {
        using var key=Registry.CurrentUser.OpenSubKey(Key);
        return key?.GetValue(name) as string;
    }
    static string Digest(string path) {
        using var stream=File.OpenRead(path);
        using var sha=SHA256.Create();
        return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","");
    }
    static void CheckPath(string path) {
        for(var d=new DirectoryInfo(path);d!=null;d=d.Parent)
            if(d.Exists && (d.Attributes&FileAttributes.ReparsePoint)!=0)
                throw new IOException("请选择不含链接的本地目录");
    }
    static string Child(string root,string name) {
        var full=Path.GetFullPath(Path.Combine(root,name));
        if(!full.StartsWith(root+"\\",StringComparison.OrdinalIgnoreCase) || name.Contains(":") ||
           Path.IsPathRooted(name)) throw new InvalidDataException();
        CheckPath(Path.GetDirectoryName(full));
        return full;
    }
    static bool Same(string a,string b)=>String.Equals(a,b,StringComparison.OrdinalIgnoreCase);
    static void LinkTo(string exe,string previous) {
        Directory.CreateDirectory(Programs);
        dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        dynamic link=shell.CreateShortcut(Link);
        if(File.Exists(Link) && !Same((string)link.TargetPath,previous))
            throw new IOException("开始菜单已有同名快捷方式，未覆盖");
        if(exe==null) {if(File.Exists(Link)) File.Delete(Link);return;}
        link.TargetPath=exe;
        link.WorkingDirectory=Path.GetDirectoryName(exe);
        link.IconLocation=Path.Combine(link.WorkingDirectory,"mark.ico");
        link.Save();
    }
    static void Prune(string path,string hash) {
        if(String.IsNullOrEmpty(path) || String.IsNullOrEmpty(hash)) return;
        string manifest=Child(path,".melox-owned");
        if(!File.Exists(manifest) || Digest(manifest)!=hash) throw new IOException("安装清单不匹配，已保留原文件");
        var files=File.ReadAllLines(manifest);
        var parents=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(string line in files) {
            var file=Child(path,line.Substring(65));
            if(!File.Exists(file)) continue;
            if((File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0 || Digest(file)!=line.Substring(0,64)) continue;
            File.Delete(file);
            for(string dir=Path.GetDirectoryName(file);!Same(dir,path);dir=Path.GetDirectoryName(dir)) parents.Add(dir);
        }
        File.Delete(manifest);
        foreach(string dir in parents.OrderByDescending(d=>d.Length))
            if(Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
        if(!Directory.EnumerateFileSystemEntries(path).Any()) Directory.Delete(path);
    }
    public static string Apply(string chosen,bool remove,Action<int> progress) {
        string old=Installed,oldHash=Read("Inventory");
        string oldExe=old==null?null:Path.Combine(old,"MeloX.exe");
        if(old!=null) {
            CheckPath(old);
            Guid id;
            if(!Guid.TryParseExact(Path.GetFileName(old),"N",out id) ||
               Digest(Child(old,".melox-owned"))!=oldHash) throw new IOException("原安装清单损坏，未修改文件");
            foreach(var proc in Process.GetProcessesByName("MeloX")) {
                using(proc) if(Same(proc.MainModule.FileName,oldExe)) throw new IOException("请退出正在运行的 MeloX 后重试");
            }
        }
        progress(5);
        if(remove) {
            if(old==null) throw new IOException("未找到当前用户的安装");
            progress(30);
            Prune(old,oldHash);
            try {LinkTo(null,oldExe);} catch(Exception) {}
            Registry.CurrentUser.DeleteSubKey(Key,false);
            return null;
        }
        var root=Path.GetFullPath(chosen).TrimEnd('\\');
        if(root.Length<4 || root.StartsWith(@"\\") || !Path.IsPathRooted(chosen) ||
           (root+"\\").StartsWith(Path.Combine(Local,"MeloX")+"\\",StringComparison.OrdinalIgnoreCase))
            throw new IOException("请选择本地程序目录，不能安装到资料目录");
        CheckPath(root);
        CheckPath(Support);
        string dest=Path.Combine(root,Guid.NewGuid().ToString("N"));
        string exe=Child(dest,"MeloX.exe");
        var owned=new List<string>();
        var created=new List<string>();
        bool linked=false,committed=false;
        using var original=Registry.CurrentUser.OpenSubKey(Key);
        var values=original?.GetValueNames().ToDictionary(n=>n,n=>original.GetValue(n));
        try {
            Directory.CreateDirectory(dest);
            using var package=Assembly.GetExecutingAssembly().GetManifestResourceStream("package.zip");
            using var zip=new ZipArchive(package,ZipArchiveMode.Read);
            long done=0,total=zip.Entries.Sum(e=>e.Length);
            int last=5;
            foreach(var entry in zip.Entries) {
                if(entry.Name.Length==0) continue;
                string name=entry.FullName.Replace('/','\\');
                string file=Child(dest,name);
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                using(var output=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                    created.Add(file);
                    using var source=entry.Open();
                    source.CopyTo(output);
                }
                owned.Add(Digest(file)+" "+name);
                done+=entry.Length;
                int percent=5+(int)(85*done/total);
                if(last!=percent) progress(last=percent);
            }
            if(!File.Exists(exe) || !File.Exists(Child(dest,"Lens.cso"))) throw new InvalidDataException();
            string manifest=Child(dest,".melox-owned");
            File.WriteAllLines(manifest,owned);
            created.Add(manifest);
            Directory.CreateDirectory(Support);
            string stub=Path.Combine(dest,"Remove.exe");
            string remover=Path.Combine(Support,"Remove-"+Digest(stub)+".exe");
            if(!File.Exists(remover)) File.Copy(stub,remover);
            if(Digest(remover)!=Digest(stub)) throw new IOException("卸载组件校验失败");
            progress(94);
            LinkTo(exe,oldExe);
            linked=true;
            using(var key=Registry.CurrentUser.CreateSubKey(Key)) {
                key.SetValue("DisplayName","MeloX (Windows 开发测试版)");
                key.SetValue("DisplayVersion",Version);
                key.SetValue("InstallLocation",dest);
                key.SetValue("DisplayIcon",Path.Combine(dest,"mark.ico"));
                key.SetValue("UninstallString","\""+remover+"\"");
                key.SetValue("NoModify",1);
                key.SetValue("NoRepair",1);
                key.SetValue("Inventory",Digest(manifest));
            }
            committed=true;
        } finally {
            if(!committed) {
                if(linked) {
                    if(values==null) Registry.CurrentUser.DeleteSubKey(Key,false);
                    else {using var key=Registry.CurrentUser.CreateSubKey(Key);foreach(var pair in values) key.SetValue(pair.Key,pair.Value);}
                    LinkTo(oldExe,exe);
                }
                foreach(var file in created) File.Delete(file);
            }
        }
        try {Prune(old,oldHash);} catch(IOException) { /* Leave locked or changed files alone. */ }
        return exe;
    }
}
