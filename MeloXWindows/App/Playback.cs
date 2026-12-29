using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Text.Json;
using MeloX.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Media;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage;

namespace MeloX;

sealed partial class Desktop
{
    sealed class Entry(Item? song,StorageFile? file)
    {
        // Format hint only. Never keep a signed URL on a queue entry.
        public string? WavLevel {get;set;}
        public LocalTrack? Metadata {get;init;}
        public Item? Song {get;}=song;
        public StorageFile? File {get;}=file;
        public string DisplayName => Song?.DisplayName ?? Metadata?.Name ?? File?.DisplayName ?? "";
    }
    record Saved(Item? Song,string? Path);
    record State(int Version,Saved[] Entries,int Current,double Seconds,double Volume,string Quality,Modes? Modes=null);
    CancellationTokenSource selection=new();
    MediaPlaybackItem? active;
    bool editing,restoring,stopped;
    int waveStarts;
    double resumeAt;
    readonly ComboBox quality=new() { ItemsSource=Netease.Levels,SelectedIndex=0 };
    readonly DispatcherTimer checkpoint=new(){Interval=TimeSpan.FromSeconds(30)};
    PrivateStore Store => new(Smoke ? smokeFolder : folder);
    bool Smoke => Environment.GetCommandLineArgs().Contains("--smoke");

    MediaPlayer CreatePlayer()
    {
        var p=new MediaPlayer { AutoPlay=false, Volume=transport.Volume };
        p.PlaybackSession.PlaybackStateChanged+=(_,_)=>DispatcherQueue.TryEnqueue(()=>{
            if(!stopped) ObserveStart();
        });
        p.MediaOpened += (_,_) => {
            var source=p.Source;
            DispatcherQueue.TryEnqueue(()=>{
                if(stopped || active==null || !ReferenceEquals(source,active)) return;
                if(resumeAt>0 && p.PlaybackSession.CanSeek && resumeAt<p.PlaybackSession.NaturalDuration.TotalSeconds)
                    p.PlaybackSession.Position=TimeSpan.FromSeconds(resumeAt);
                resumeAt=0;
            });
        };
        p.PlaybackSession.PositionChanged+=(session,_)=>{
            if(pair==null) return;
            var source=p.Source;
            DispatcherQueue.TryEnqueue(()=>{
                if(!stopped && pair!=null && active!=null && ReferenceEquals(active,source))
                    PairPosition(session.Position.Ticks);
            });
        };
        p.MediaEnded += (_,_) => {
            var source=p.Source;
            DispatcherQueue.TryEnqueue(()=>{if(!stopped && active!=null && ReferenceEquals(active,source)) {if(pair!=null) PairPosition(long.MaxValue); if(active!=null) Advance(1,true);}});
        };
        p.MediaFailed += (sender,failure) => {
            var error=failure.Error;
            int? result=failure.ExtendedErrorCode?.HResult;
            var reason=result==unchecked((int)0xC00D36FA) ? "音频输出未初始化，请检查默认输出设备" :
                error switch {
                    MediaPlayerError.NetworkError=>"媒体网络错误，请检查连接并重试",
                    MediaPlayerError.DecodingError=>"媒体解码失败，请检查文件或切换音质",
                    MediaPlayerError.SourceNotSupported=>"系统不支持此音源或格式",
                    _=>"系统播放器错误"
                };
            var source=p.Source;
            DispatcherQueue.TryEnqueue(()=>{
                if(!stopped && active!=null && ReferenceEquals(active,source)) {
                    if(pair!=null && wave?.ReadFailure is {} failure) {
                        FailPlayback(failure);
                        return;
                    }
                    if(pair==null && wave!=null && queue.SelectedItem is Entry local &&
                       error==MediaPlayerError.SourceNotSupported && result!=unchecked((int)0xC00D36FA) && wave.Delivered==0) {
                        _=Start(local,resumeAt,true);
                        return;
                    }
                    FailPlayback($"{reason} · 0x{result:X8}");
                }
            });
        };
        try {
            var commands=p.CommandManager;
            commands.NextBehavior.EnablingRule=MediaCommandEnablingRule.Always;
            commands.PreviousBehavior.EnablingRule=MediaCommandEnablingRule.Always;
            commands.NextReceived+=(_,e)=>{e.Handled=true;DispatcherQueue.TryEnqueue(()=>{if(!stopped) Next(1);});};
            commands.PreviousReceived+=(_,e)=>{e.Handled=true;DispatcherQueue.TryEnqueue(()=>{if(!stopped) Next(-1);});};
        } catch(System.Runtime.InteropServices.COMException) { status.Text="系统媒体控制不可用"; }
        return p;
    }

    void ReleaseWave()
    {
        pair=null;
        wave?.Dispose();
        wave=null;
    }

    void FailPlayback(string message)
    {
        StopTrack();
        status.Text=message;
        if(djEnabled || djOpen){djError.Text=message;djError.Visibility=Visibility.Visible;}
        ToolTipService.SetToolTip(status,message);
        title.Text=miniTitle.Text="播放失败";
        artist.Text=miniLine.Text=message;
    }

    async Task CheckOpening(MediaPlaybackItem item,CancellationToken token)
    {
        try {
            await Task.Delay(TimeSpan.FromSeconds(20),token);
            if(stopped || active!=item || token.IsCancellationRequested) return;
            if(player.PlaybackSession.PlaybackState is MediaPlaybackState.Opening or MediaPlaybackState.None)
                FailPlayback("媒体打开超时，请检查网络、音源或输出设备");
        } catch(OperationCanceledException) {}
    }

    void StopTrack()
    {
        CancelTail();
        CancelPairPreparation();
        selection.Cancel();
        selection.Dispose();
        selection=new();
        active=null;currentTrack=null;recorded=null;
        if(media.IsValueCreated) {
            try { player.Pause(); player.Source=null; }
            catch(System.Runtime.InteropServices.COMException) { status.Text="系统媒体设备不可用"; }
        }
        ReleaseWave();
        lyrics.Display(null);
        artwork.Source=null;
        if(full) DefaultScene();
        transport.SetCover(null);
        SetQuality("","");
        transport.ClearProgress();
        ToolTipService.SetToolTip(status,null);
        title.Text=miniTitle.Text="MeloX";
        miniLine.Text=artist.Text="";
    }

    async Task Start(Entry entry,double position=0,bool direct=false,Pair? prepared=null,MeloX.Audio.OverlapDeck? overlap=null)
    {
        StopTrack();
        djError.Visibility=Visibility.Collapsed;
        if(Smoke && testingQueue && entry.Song!=null) {
            currentTrack=entry;
            return;
        }
        var token=selection.Token;
        try {
            if(djEnabled && prepared==null){
                if(!direct && position==0 && entry.File!=null && PairCandidate(entry)){
                    var next=PairNext(entry);
                    if(next?.File==null) next=null;
                    var result=await PrepareDj(entry,next,token);
                    if(token.IsCancellationRequested || stopped || !ReferenceEquals(queue.SelectedItem,entry)){
                        result?.Deck?.Dispose();return;
                    }
                    if(result?.Deck!=null){
                        if(djEnabled && next!=null && ReferenceEquals(next,PairNext(entry))){
                            overlap=result.Deck;
                            prepared=new(entry,next,result.Timeline,"","",djInfo.Text,true);
                        }else{
                            result.Deck.Dispose();
                            djInfo.Text="队列已变化 · 普通播放";
                        }
                    }
                }else{
                    ClearDjView();
                    djInfo.Text=entry.File==null?"在线音源 · 普通播放":"恢复进度或不支持的格式 · 普通播放";
                }
            }
            status.Text="正在加载…";
            string description="",badge="";
            MediaSource source;
            if(overlap!=null && prepared!=null) {
                if(entry.File!=null) lyrics.Show(entry.File);
                wave=new WaveSource(overlap,CurrentEffect());
                overlap=null;
                source=MediaSource.CreateFromMediaStreamSource(wave.Source);
                pair=prepared;
                badge=prepared.FirstBadge;
                description="双曲连播 · "+prepared.Detail;
            } else if(entry.File is {} file) {
                lyrics.Show(file);
                if(sound.Enabled && !direct && file.FileType.ToLowerInvariant() is ".wav" or ".flac" or ".mp3" or ".m4a" or ".aac") {
                    var path=file.Path;
                    MeloX.Audio.WaveDeck? input=null;
                    try {
                        input=await Task.Run(()=>MeloX.Audio.WaveDeck.Open(path),token);
                        token.ThrowIfCancellationRequested();
                        wave=new WaveSource(input,CurrentEffect());
                        input=null;
                        source=MediaSource.CreateFromMediaStreamSource(wave.Source);
                        description=" · DSP "+wave.Format;
                    } catch(Exception) when(!token.IsCancellationRequested) {
                        ReleaseWave();
                        description=" · DSP 不可用，使用系统播放";
                        source=MediaSource.CreateFromStorageFile(file);
                    } finally {input?.Dispose();}
                } else {
                    if(direct) description=" · 已回退至系统播放";
                    source=MediaSource.CreateFromStorageFile(file);
                }
            } else if(Smoke && ReferenceEquals(entry,probeEntry) && probeUri!=null) {
                source=MediaSource.CreateFromUri(probeUri);
            } else {
                string level=(string)quality.SelectedItem;
                var stream=await api.Stream(entry.Song!.Id,level,token);
                token.ThrowIfCancellationRequested();
                entry.WavLevel=stream.uri.AbsolutePath.EndsWith(".wav",StringComparison.OrdinalIgnoreCase)?level:null;
                if(full && immersiveQueue) DrawQueue();
                description=stream.description;
                badge=stream.badge;
                source=MediaSource.CreateFromUri(stream.uri);
            }
            if(stopped || token.IsCancellationRequested) {source.Dispose();return;}
            var item=new MediaPlaybackItem(source);
            var props=item.GetDisplayProperties();
            props.Type=MediaPlaybackType.Music;
            props.MusicProperties.Title=entry.Song?.Name??entry.DisplayName;
            props.MusicProperties.Artist=entry.Song?.Artist??entry.Metadata?.Artist??"";
            item.ApplyDisplayProperties(props);
            transport.Reset();
            resumeAt=position;
            active=item;currentTrack=entry;
            player.Source=item;
            if(wave!=null) waveStarts++;
            player.Play();
            if(pair!=null && wave!=null) {
                if(full && immersiveQueue) DrawQueue();
                if(Smoke) pairStarted?.TrySetResult(wave);
            }
            _=CheckOpening(item,token);
            if(!ReferenceEquals(entry,probeEntry)) PresentTrack(entry);
            status.Text=entry.Metadata is {} tags?tags.Name+" · "+tags.Artist:entry.DisplayName;
            SetQuality(badge,description.Trim(' ','·'));
        } catch(Exception ex) {
            if(!token.IsCancellationRequested && !stopped) {
                FailPlayback(ex switch {
                    ServiceError=>ex.Message,
                    OperationCanceledException=>"播放请求超时，请重试",
                    System.Net.Http.HttpRequestException=>"无法连接网易云，请检查网络",
                    FileNotFoundException=>"本地文件已移走，请重新选择",
                    _=>$"媒体打开失败 · 0x{ex.HResult:X8}"
                });
            }
        } finally {overlap?.Dispose();}
    }

    async void TogglePlayback()
    {
        if(djPending){
            StopTrack();
            status.Text=djInfo.Text="分析已暂停 · 按播放重新准备";
            ClearDjView();
            return;
        }
        CancelPairPreparation();
        if(queue.SelectedItem is not Entry entry) {
            if(queue.Items.Count>0) queue.SelectedIndex=0;
            return;
        }
        if(active==null) {await Start(entry,resumeAt);return;}
        if(player.PlaybackSession.NaturalDuration>TimeSpan.Zero &&
           player.PlaybackSession.Position>=player.PlaybackSession.NaturalDuration) {
            await Start(entry);
            return;
        }
        if(player.PlaybackSession.PlaybackState==MediaPlaybackState.Playing) player.Pause();
        else player.Play();
    }

    void EditQueue(int delta,bool remove=false)
    {
        int index=queue.SelectedIndex;
        if(index<0 || (!remove && (index+delta<0 || index+delta>=queue.Items.Count))) return;
        editing=true;
        try {
            var current=queue.Items[index];
            queue.Items.RemoveAt(index);
            if(!remove) {
                queue.Items.Insert(index+delta,current);
                queue.SelectedIndex=index+delta;
            } else {
                StopTrack();
                resumeAt=0;
                queue.SelectedIndex=Math.Min(index,queue.Items.Count-1);
                status.Text=queue.SelectedIndex<0 ? "队列为空" : "按播放继续";
            }
        } finally { editing=false; }
        ValidatePair();
    }

    void SaveState()
    {
        if((Smoke && !verifyingState) || restoring) return;
        try {
            var entries=queue.Items.Cast<Entry>().Select(e=>new Saved(e.Song,e.File?.Path)).ToArray();
            double time=active==null ? resumeAt : TrackSeconds(player.PlaybackSession.Position.TotalSeconds);
            var state=new State(1,entries,queue.SelectedIndex,time,transport.Volume,(string)quality.SelectedItem,SnapshotModes());
            Store.Save("queue.v1",JsonSerializer.SerializeToUtf8Bytes(state));
        } catch(Exception) { status.Text="无法保存播放状态"; }
    }

    async Task RestoreState()
    {
        restoring=true;
        var token=selection.Token;
        try {
            var data=Store.Read("queue.v1");
            if(data==null) return;
            var state=JsonSerializer.Deserialize<State>(data);
            if(state is not {Version:1} || state.Entries.Length>50000) throw new InvalidDataException();
            var recovered=new System.Collections.Generic.List<Entry>();
            var available=new System.Collections.Generic.Dictionary<int,Entry>();
            int selected=-1;
            for(int i=0;i<state.Entries.Length;i++) {
                if(stopped || token.IsCancellationRequested || queue.Items.Count>0) return;
                var saved=state.Entries[i];
                StorageFile? file=null;
                if(saved.Path!=null) {
                    if(string.IsNullOrEmpty(saved.Path) || saved.Path.StartsWith(@"\\") || !Path.IsPathFullyQualified(saved.Path)) continue;
                    try { file=await StorageFile.GetFileFromPathAsync(saved.Path); }
                    catch(Exception) {continue;}
                }
                if(i==state.Current) selected=recovered.Count;
                LocalTrack? tags=null;
                if(file!=null && saved.Song==null) {try {tags=await ReadTags(file);} catch(Exception) {}}
                available[i]=new Entry(saved.Song,file){Metadata=tags};
                recovered.Add(available[i]);
            }
            if(stopped || token.IsCancellationRequested || queue.Items.Count>0) return;
            foreach(var entry in recovered) queue.Items.Add(entry);
            RestoreModes(state.Modes,available);
            if(Netease.Levels.Contains(state.Quality)) quality.SelectedItem=state.Quality;
            transport.Volume=Math.Clamp(state.Volume,0,1);
            editing=true;
            try { queue.SelectedIndex=selected; } finally { editing=false; }
            if(selected>=0) {
                resumeAt=Math.Max(0,state.Seconds);
                status.Text=$"已恢复 · {recovered[selected].DisplayName}，按播放继续";
            }
        } catch(Exception) { status.Text="播放记录无法读取"; }
        finally {restoring=false;}
    }

    void Shutdown()
    {
        if(stopped) return;
        stopped=true;
        sectionRequest.Cancel();
        if(outputWatcher?.Status is Windows.Devices.Enumeration.DeviceWatcherStatus.Started or Windows.Devices.Enumeration.DeviceWatcherStatus.EnumerationCompleted) outputWatcher.Stop();
        lens.Dispose();
        checkpoint.Stop();
        SaveState();
        selection.Cancel();
        browse.Cancel();
        login.Cancel();
        downloading?.Cancel();
        api.Dispose();
        transport.Stop();
        ReleaseWave();
        if(media.IsValueCreated) player.Dispose();
    }
}
