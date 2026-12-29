using Windows.Storage.Streams;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage;
using Windows.Storage.FileProperties;
using Windows.Storage.Pickers;

namespace MeloX;

sealed partial class Desktop
{
    sealed record LocalTrack(StorageFile File,string Name,string Artist,string Album,TimeSpan Length)
    {
        public string Duration=>Length.TotalSeconds<1?"":$"{(int)Length.TotalMinutes}:{Length.Seconds:00}";
        public Entry Entry()=>new(null,File){Metadata=this};
    }
    static readonly string[] formats=[".wav",".flac",".mp3",".m4a",".aac"];
    readonly Dictionary<string,LocalTrack> localTracks=new(StringComparer.OrdinalIgnoreCase);
    readonly SemaphoreSlim thumbnails=new(4);
    bool localReady;
    int localSort;
    const string localIndex="local-library.v1";
    static async Task<InMemoryRandomAccessStream?> Embedded(StorageFile file)
    {
        try {
            var bytes=await Task.Run(()=>{
                using var input=new FileStream(file.Path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
                return MeloX.Audio.EmbeddedArt.Read(input);
            });
            if(bytes==null) return null;
            var memory=new InMemoryRandomAccessStream();
            using(var writer=new DataWriter(memory)) {
                writer.WriteBytes(bytes);
                await writer.StoreAsync();
                writer.DetachStream();
            }
            memory.Seek(0);
            return memory;
        } catch(Exception) {return null;}
    }

    static async Task<LocalTrack> ReadTags(StorageFile file)
    {
        var tags=await file.Properties.GetMusicPropertiesAsync();
        return new(file,string.IsNullOrWhiteSpace(tags.Title)?file.DisplayName:tags.Title,
            string.IsNullOrWhiteSpace(tags.Artist)?"未知艺人":tags.Artist,
            string.IsNullOrWhiteSpace(tags.Album)?"未知专辑":tags.Album,tags.Duration);
    }

    Border LocalArt(StorageFile file,int side)
    {
        var face=new Grid{Width=side,Height=side,Background=Paint(0x878792,54),CornerRadius=new CornerRadius(8)};
        face.Children.Add(Symbol("\uE8D6",16));
        var image=new Image{Stretch=Stretch.UniformToFill};
        face.Children.Add(image);
        CancellationTokenSource? loading=null;
        image.Unloaded+=(_,_)=>{loading?.Cancel();loading=null;image.Source=null;};
        image.Loaded+=async (_,_)=>{
            if(loading!=null || image.Source!=null) return;
            using var job=loading=new CancellationTokenSource();
            try {
                await thumbnails.WaitAsync(job.Token);
                try {
                    using var embedded=await Embedded(file);
                    if(job.IsCancellationRequested) return;
                    if(embedded!=null) {
                        var art=new BitmapImage{DecodePixelWidth=Math.Clamp(side*2,144,768)};
                        await art.SetSourceAsync(embedded);
                        if(!job.IsCancellationRequested) image.Source=art;
                        return;
                    }
                    using var thumb=await file.GetThumbnailAsync(ThumbnailMode.MusicView,(uint)Math.Clamp(side*2,144,768),ThumbnailOptions.UseCurrentScale);
                    if(thumb?.Type!=ThumbnailType.Image || job.IsCancellationRequested) return;
                    var bmp=new BitmapImage{DecodePixelWidth=144};
                    await bmp.SetSourceAsync(thumb);
                    if(!job.IsCancellationRequested) image.Source=bmp;
                } finally {thumbnails.Release();}
            } catch(Exception) {}
            finally {if(loading==job) loading=null;}
        };
        return new Border{Child=face,CornerRadius=new CornerRadius(8)};
    }

    void SaveLocal()
    {
        try {
            var bytes=JsonSerializer.SerializeToUtf8Bytes(localTracks.Keys.ToArray());
            if(bytes.Length>3900000) throw new IOException();
            Store.Save(localIndex,bytes);
        } catch(Exception) {notice.Text+=" · 本次曲库未能保存";}
    }

    static async IAsyncEnumerable<StorageFile> FolderSongs(StorageFolder start,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        var folders=new Stack<StorageFolder>();
        folders.Push(start);
        while(folders.TryPop(out var folder)) {
            for(uint offset=0;;offset+=100) {
                ct.ThrowIfCancellationRequested();
                var batch=await folder.GetItemsAsync(offset,100);
                foreach(var item in batch) {
                    ct.ThrowIfCancellationRequested();
                    if(item is StorageFolder child && !File.GetAttributes(child.Path).HasFlag(System.IO.FileAttributes.ReparsePoint)) folders.Push(child);
                    if(item is StorageFile file && formats.Contains(file.FileType,StringComparer.OrdinalIgnoreCase)) yield return file;
                }
                if(batch.Count<100) break;
            }
        }
    }

    TextBox? localSearch;
    async Task LocalMusic(StorageFolder? testFolder=null)
    {
        var search=localSearch=LibraryPage("本地音乐","搜索歌曲、艺人或专辑");
        var ct=browse.Token;
        int page=0,skipped=0;
        bool loading=false;
        LocalTrack[] matches=[];
        Button files=null!,folderButton=null!,all=null!,prev=null!,next=null!,sort=null!;
        files=ActionButton("添加文件",async (_,_)=>await Import(false));
        folderButton=ActionButton("导入文件夹",async (_,_)=>await Import(true));
        sort=Dots("排序",("导入顺序",()=>Sort(0)),("歌曲名称",()=>Sort(1)),("艺人",()=>Sort(2)),("专辑",()=>Sort(3)),("时长",()=>Sort(4)));
        sort.Width=60;
        all=ActionButton("播放全部",(_,_)=>{
            if(matches.Length==0) return;
            if(djEnabled){StartSet(0);return;}
            editing=true;
            try {
                queue.Items.Clear();
                foreach(var track in matches) queue.Items.Add(track.Entry());
            } finally {editing=false;}
            queue.SelectedIndex=0;
        });
        prev=ActionButton("上一页",(_,_)=>{page--;Render();});
        next=ActionButton("下一页",(_,_)=>{page++;Render();});
        foreach(var b in new[]{files,folderButton,all,sort,prev,next}) {
            b.Padding=new Thickness(10,6,10,6);
            b.CornerRadius=new CornerRadius(17);
            actions.Children.Add(b);
        }
        files.Background=Paint(0xd00b19);
        files.Foreground=Paint(0xffffff);
        void StartSet(int index){
            if(index<0 || index>=matches.Length) return;
            ReplaceEntries(matches.Select(t=>t.Entry()).ToArray(),false,index);
            OpenDj();
            Highlight("DJ 模式");
        }
        void Sort(int mode) {localSort=mode;page=0;Render();}
        void Render() {
            if(ct.IsCancellationRequested || loading) return;
            string term=search.Text.Trim();
            var filtered=localTracks.Values.Where(t=>term.Length==0 ||
                (t.Name+" "+t.Artist+" "+t.Album).Contains(term,StringComparison.CurrentCultureIgnoreCase));
            matches=(localSort switch {
                1=>filtered.OrderBy(t=>t.Name),2=>filtered.OrderBy(t=>t.Artist),
                3=>filtered.OrderBy(t=>t.Album),4=>filtered.OrderBy(t=>t.Length),_=>filtered
            }).ToArray();
            sort.Content=new[]{"排序","歌名","艺人","专辑","时长"}[localSort];
            page=Math.Clamp(page,0,Math.Max(0,(matches.Length-1)/100));
            prev.Visibility=next.Visibility=matches.Length>100?Visibility.Visible:Visibility.Collapsed;
            prev.IsEnabled=page>0;
            next.IsEnabled=(page+1)*100<matches.Length;
            all.IsEnabled=matches.Length>0;
            notice.Text=(localTracks.Count==0?"添加音乐文件或文件夹，原文件保留在原处":matches.Length==0?"没有匹配的音乐":
                $"{matches.Length} 首歌曲"+(matches.Length>100?$"   ·   第 {page+1} 页":""))+(skipped>0?$"   ·   {skipped} 个文件无法读取":"");
            results.Items.Clear();
            foreach(var track in matches.Skip(page*100).Take(100)) {
                void Play() {
                    if(djEnabled){StartSet(Array.IndexOf(matches,track));return;}
                    queue.Items.Add(track.Entry());queue.SelectedIndex=queue.Items.Count-1;
                }
                void Remove() {localTracks.Remove(track.File.Path);Render();SaveLocal();}
                var menu=Dots("歌曲选项",("加入播放队列",()=>queue.Items.Add(track.Entry())),("从曲库移除（保留文件）",Remove));
                results.Items.Add(MusicRow(LocalArt(track.File,54),track.Name,track.Artist+"   ·   "+track.Album,track.Duration,Play,menu));
            }
        }
        search.TextChanged+=(_,_)=>{page=0;Render();};
        async Task Add(StorageFile file) {
            ct.ThrowIfCancellationRequested();
            if(!formats.Contains(file.FileType,StringComparer.OrdinalIgnoreCase)) return;
            if(localTracks.ContainsKey(file.Path)) return;
            if(string.IsNullOrEmpty(file.Path) || file.Path.StartsWith(@"\\")) {skipped++;return;}
            try {
                var track=await ReadTags(file);
                ct.ThrowIfCancellationRequested();
                localTracks[file.Path]=track;
                notice.Text=$"正在读取本地音乐  ·  {localTracks.Count} 首";
            } catch(Exception) when(!ct.IsCancellationRequested) {skipped++;}
        }
        async Task Import(bool directory,bool restore=false) {
            if(loading || ct.IsCancellationRequested) return;
            loading=true;
            files.IsEnabled=folderButton.IsEnabled=all.IsEnabled=sort.IsEnabled=false;
            prev.IsEnabled=next.IsEnabled=false;
            results.Items.Clear();
            skipped=0;
            notice.Text="正在读取本地音乐…";
            string issue="";
            try {
                if(restore) {
                    var data=Store.Read(localIndex);
                    if(data!=null) foreach(var path in JsonSerializer.Deserialize<string[]>(data)??[]) {
                        ct.ThrowIfCancellationRequested();
                        if(!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\")) continue;
                        try {await Add(await StorageFile.GetFileFromPathAsync(path));}
                        catch(Exception) when(!ct.IsCancellationRequested) {skipped++;}
                    }
                    localReady=true;
                } else if(directory) {
                    var folder=testFolder;
                    if(folder==null) {
                        var picker=new FolderPicker();
                        WinRT.Interop.InitializeWithWindow.Initialize(picker,WinRT.Interop.WindowNative.GetWindowHandle(this));
                        picker.FileTypeFilter.Add("*");
                        folder=await picker.PickSingleFolderAsync();
                    }
                    if(folder!=null) await foreach(var file in FolderSongs(folder,ct)) await Add(file);
                } else {
                    var picker=new FileOpenPicker();
                    WinRT.Interop.InitializeWithWindow.Initialize(picker,WinRT.Interop.WindowNative.GetWindowHandle(this));
                    foreach(var ext in formats) picker.FileTypeFilter.Add(ext);
                    foreach(var file in await picker.PickMultipleFilesAsync()) await Add(file);
                }
            } catch(Exception) {issue="部分音乐未能读取，请检查访问权限";}
            finally {
                loading=false;
                if(!ct.IsCancellationRequested) {
                    files.IsEnabled=folderButton.IsEnabled=sort.IsEnabled=true;
                    page=0;
                    Render();
                    if(issue!="") notice.Text+=" · "+issue;
                    if(!restore) SaveLocal();
                }
            }
        }
        if(!localReady) await Import(false,true); else Render();
        if(testFolder!=null && Smoke) await Import(true);
    }
}
