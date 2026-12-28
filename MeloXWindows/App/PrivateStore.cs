using System;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace MeloX;

sealed class PrivateStore(string folder)
{
    public byte[]? Read(string name)
    {
        var path=Path.Combine(folder,name);
        if(!File.Exists(path)) return null;
        if(new FileInfo(path).Length>4*1024*1024) throw new InvalidDataException();
        return ProtectedData.Unprotect(File.ReadAllBytes(path),null,DataProtectionScope.CurrentUser);
    }

    public void Save(string name,byte[] bytes)
    {
        Directory.CreateDirectory(folder);
        var path=Path.Combine(folder,name);
        string temp=path+"."+Guid.NewGuid().ToString("N");
        try {
            File.WriteAllBytes(temp,ProtectedData.Protect(bytes,null,DataProtectionScope.CurrentUser));
            File.Move(temp,path,true);
        } finally { File.Delete(temp); }
    }

    public void Delete(string name)=>File.Delete(Path.Combine(folder,name));
}
