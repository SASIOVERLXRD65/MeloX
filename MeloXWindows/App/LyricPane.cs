using System;
using System.Collections.Generic;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Storage;
using Windows.Storage.Pickers;
using MeloX.Lyrics;

namespace MeloX;

sealed class LyricPane
{
    public ListView View { get; } = new() { Visibility = Visibility.Collapsed, IsItemClickEnabled = true,
        SelectionMode = ListViewSelectionMode.None, MaxWidth = 360 };
    readonly Dictionary<StorageFile,Timeline> tracks = new();
    Timeline? current;
    int active = -1;
    readonly List<TextBlock> words = new();
    public event Action<double>? Seek;

    public LyricPane()
    {
        View.ItemClick += (_,e) => {
            if (e.ClickedItem is StackPanel { Tag: Line line }) Seek?.Invoke(line.Start);
        };
    }

    public async System.Threading.Tasks.Task Attach(Window owner, StorageFile song, Func<bool> stillCurrent)
    {
        var picker = new FileOpenPicker();
        WinRT.Interop.InitializeWithWindow.Initialize(picker,WinRT.Interop.WindowNative.GetWindowHandle(owner));
        picker.FileTypeFilter.Add(".lrc");
        picker.FileTypeFilter.Add(".yrc");
        var file = await picker.PickSingleFileAsync();
        if (file == null) return;
        if ((await file.GetBasicPropertiesAsync()).Size > 1024*1024) throw new FormatException();
        string text = await FileIO.ReadTextAsync(file);
        var timeline = await System.Threading.Tasks.Task.Run(() => new Timeline(text,text));
        if (timeline.Lines.Count is 0 or > 4000) throw new FormatException();
        tracks[song]=timeline;
        if (stillCurrent()) Show(song);
    }

    public void Show(StorageFile song)
    {
        View.Items.Clear();
        words.Clear();
        active = -1;
        current = tracks.GetValueOrDefault(song);
        View.Visibility = current == null ? Visibility.Collapsed : Visibility.Visible;
        if (current == null) return;
        foreach (var line in current.Lines) {
            var row = new StackPanel { Tag = line, Opacity = .62, Padding = new Thickness(4,10,4,10) };
            row.Children.Add(Label(line.Text));
            View.Items.Add(row);
        }
    }

    static TextBlock Label(string text) => new() { Text=text, FontSize=21, TextWrapping=TextWrapping.Wrap };

    public void Update(double seconds)
    {
        if (current == null) return;
        int index=current.At(seconds);
        if (index!=active) {
            if (active>=0) {
                var old=(StackPanel)View.Items[active];
                old.Opacity=.62;
                old.Children.Clear();
                old.Children.Add(Label(current.Lines[active].Text));
            }
            active=index;
            words.Clear();
            if (index<0) return;
            var row=(StackPanel)View.Items[index];
            row.Opacity=1;
            var line=current.Lines[index];
            if (line.Words.Length>0) {
                row.Children.Clear();
                var text=Label("");
                foreach(var word in line.Words) {
                    var run=new Microsoft.UI.Xaml.Documents.Run { Text=word.Text };
                    text.Inlines.Add(run);
                }
                words.Add(text);
                row.Children.Add(text);
            }
            View.ScrollIntoView(row);
        }
        if (words.Count==0) return;
        var syllables=current.Lines[active].Words;
        for(int i=0;i<syllables.Length;i++) {
            var word=syllables[i];
            bool hot=seconds>=word.Start && seconds<word.Start+word.Duration;
            words[0].Inlines[i].FontWeight=hot ? Microsoft.UI.Text.FontWeights.Bold : Microsoft.UI.Text.FontWeights.Normal;
        }
    }
}
