using System;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Hosting;
using System.Numerics;
using System.Collections.Generic;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Storage;
using Windows.Storage.Pickers;
using MeloX.Lyrics;

namespace MeloX;

sealed partial class LyricPane
{
    public ListView View { get; } = new() { Visibility = Visibility.Collapsed, IsItemClickEnabled = true,
        SelectionMode = ListViewSelectionMode.None, MaxWidth = 360 };
    readonly Dictionary<StorageFile,Timeline> tracks = new();
    Timeline? current;
    int active = -1;
    readonly List<Run> words = new();
    Word[] segments=[];
    readonly TextBlock countdown=new(){FontSize=24,HorizontalAlignment=HorizontalAlignment.Center};
    readonly SolidColorBrush highlight=new(Microsoft.UI.Colors.IndianRed);
    public bool Contrast;
    public double Offset;
    public string Focus { get; private set; }="";
    readonly SolidColorBrush pendingInk=new(Windows.UI.Color.FromArgb(163,255,255,255));
    int lit=-1,sung=-2;
    readonly SolidColorBrush syllableInk=new(Microsoft.UI.Colors.White);
    double lastTime=double.NaN;
    public bool HasText=>current!=null;
    public event Action? Changed;
    public event Action<double>? Seek;

    public LyricPane()
    {
        SetupScroll();
        View.ItemClick += (_,e) => {
            if (e.ClickedItem is StackPanel { Tag: Line line }) {ResumeFocus();Seek?.Invoke(line.Start);}
        };
    }

    public async System.Threading.Tasks.Task Attach(Window owner, StorageFile song, Func<bool> stillCurrent)
    {
        var picker = new FileOpenPicker();
        WinRT.Interop.InitializeWithWindow.Initialize(picker,WinRT.Interop.WindowNative.GetWindowHandle(owner));
        picker.FileTypeFilter.Add(".lrc");
        picker.FileTypeFilter.Add(".yrc");
        picker.FileTypeFilter.Add(".ttml");
        var file = await picker.PickSingleFileAsync();
        if (file == null) return;
        if ((await file.GetBasicPropertiesAsync()).Size > 1024*1024) throw new FormatException();
        string text = await FileIO.ReadTextAsync(file);
        var timeline = await System.Threading.Tasks.Task.Run(() => file.FileType.Equals(".ttml",StringComparison.OrdinalIgnoreCase)?Timeline.Ttml(text):new Timeline(text,text));
        if (timeline.Lines.Count is 0 or > 4000) throw new FormatException();
        tracks[song]=timeline;
        if (stillCurrent()) Show(song);
    }

    public void Show(StorageFile song)=>Display(tracks.GetValueOrDefault(song));
    public void Display(Timeline? source,Timeline? translation=null,Timeline? roman=null,string?[]? translations=null,string?[]? romanization=null)
    {
        ResetSweep();
        follow.Reset();
        previousFrame=0;
        pressed=browsing=false;
        View.Items.Clear();
        words.Clear();
        active=lit=-1;
        lastTime=double.NaN;
        Focus=countdown.Text="";
        current=source?.Lines.Count is >0 and <=4000 ? source:null;
        View.Visibility=current==null?Visibility.Collapsed:Visibility.Visible;
        if(current==null) { ResizeInsets(); Changed?.Invoke(); return; }
        translations??=Annotation.Attach(current,translation);
        romanization??=Annotation.Attach(current,roman);
        foreach(var line in current.Lines) {
            var row=new StackPanel{Tag=line,Opacity=.6,Padding=new Thickness(8,14,26,14),Spacing=4};
            var primary=Label(line.Text);
            if(line.Right) primary.TextAlignment=TextAlignment.Right;
            row.Children.Add(Primary(primary,View.Items.Count));
            if(line.Backing is {} bg) row.Children.Add(new TextBlock{Tag=bg,Text=bg.Text,FontSize=20,
                TextAlignment=line.Right?TextAlignment.Right:TextAlignment.Left,Opacity=.45,TextWrapping=TextWrapping.Wrap});
            foreach(var extra in new[]{line.Translation??translations[View.Items.Count],line.Roman??romanization[View.Items.Count]})
                if(!string.IsNullOrWhiteSpace(extra))
                    row.Children.Add(new TextBlock{Text=extra,TextAlignment=line.Right?TextAlignment.Right:TextAlignment.Left,FontSize=15,Opacity=.75,TextWrapping=TextWrapping.Wrap});
            View.Items.Add(row);
        }
        ResizeInsets();
        Changed?.Invoke();
    }

    TextBlock Label(string text) {
        var block=new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap};
        StyleLine(block);
        return block;
    }

    void Emphasize(StackPanel row,bool focus)
    {
        var visual=ElementCompositionPreview.GetElementVisual(row);
        float scale=focus && !Reduced ? 1.055f:1;
        row.Opacity=focus?1:.6;
        if(Reduced) {visual.StopAnimation("Scale"); visual.Scale=Vector3.One;return;}
        var spring=visual.Compositor.CreateSpringVector3Animation();
        spring.Period=TimeSpan.FromMilliseconds(300);
        spring.DampingRatio=.85f;
        spring.FinalValue=new Vector3(scale,scale,1);
        visual.StartAnimation("Scale",spring);
    }

    public void Update(double seconds)
    {
        if(current==null || seconds+Offset==lastTime) return;
        lastTime=seconds+=Offset;
        int index=current.At(seconds);
        int remaining=Motion.Countdown(current,seconds);
        string counter=remaining==0?"":remaining.ToString();
        if(countdown.Text!=counter) countdown.Text=counter;
        if(index!=active) {
            ResetSweep();
            if(active>=0) {
                var old=(StackPanel)View.Items[active];
                Emphasize(old,false);
                old.Children.RemoveAt(0);
                var previous=Label(current.Lines[active].Text);
                if(current.Lines[active].Right) previous.TextAlignment=TextAlignment.Right;
                old.Children.Insert(0,Primary(previous,active));
                if(old.Children.Count>1 && old.Children[1] is TextBlock {Tag:Line} backing) backing.Opacity=.45;
            }
            int prior=active;
            active=index;
            Cascade(prior,index);
            DepthNear(prior);
            DepthNear(index);
            words.Clear();
            lit=-1;
            sung=-2;
            Focus="";
            if(index<0) return;
            var row=(StackPanel)View.Items[index];
            Emphasize(row,true);
            var line=current.Lines[index];
            Focus=line.Text;
            segments=Motion.Segments(line);
            if(segments.Length>0) {
                var text=Label("");
                if(line.Right) text.TextAlignment=TextAlignment.Right;
                foreach(var word in segments) {
                    var run=new Run{Text=word.Text};
                    text.Inlines.Add(run);
                    words.Add(run);
                }
                row.Children.RemoveAt(0);
                row.Children.Insert(0,Primary(text,index));
            }
            RequestFocus();
        }
        if(active>=0 && !browsing && scroller!=null && scroller.ViewportHeight>0 &&
           View.ContainerFromIndex(active) is FrameworkElement item && item.ActualHeight>scroller.ViewportHeight)
            RequestFocus();
        if(active<0) return;
        var focused=(StackPanel)View.Items[active];
        if(focused.Children.Count>1 && focused.Children[1] is TextBlock {Tag:Line bg} backingText)
            backingText.Opacity=seconds>=bg.Start && seconds<bg.Start+bg.Duration?1:.45;
        if(words.Count==0) return;
        if(stageFont>0 && !Contrast && !Reduced) {
            var layer=(Grid)focused.Children[0];
            var primary=(TextBlock)layer.Children[0];
            if(sweep==null) {
                foreach(var run in words) {run.ClearValue(TextElement.ForegroundProperty);run.ClearValue(TextElement.FontWeightProperty);}
                sweep=new Sweep(layer,primary,segments,words.ToArray());
            }
            try {if(sweep.Draw(seconds)) SweepSamples++;return;}
            catch(Exception) {ResetSweep();}
        } else ResetSweep();
        var (through,next)=Motion.Progress(segments,seconds);
        if(next!=lit || through!=sung) {
            if(lit>=0) {
                words[lit].ClearValue(TextElement.ForegroundProperty);
                words[lit].ClearValue(TextElement.FontWeightProperty);
            }
            lit=next;
            sung=through;
            if(stageFont>0 && !Contrast) {
                for(int i=0;i<words.Count;i++) words[i].Foreground=i<=sung?stageInk:pendingInk;
            } else if(lit>=0 && !Contrast) words[lit].Foreground=highlight;
            if(lit>=0) words[lit].FontWeight=Microsoft.UI.Text.FontWeights.Bold;
        }
        if(stageFont>0 && !Contrast && lit>=0) {
            var part=segments[lit];
            double opacity=Reduced?1:Motion.Opacity(part,seconds);
            byte alpha=(byte)Math.Round(255*opacity);
            if(syllableInk.Color.A!=alpha) syllableInk.Color=Windows.UI.Color.FromArgb(alpha,255,255,255);
            if(words[lit].Foreground!=syllableInk) words[lit].Foreground=syllableInk;
        }
        var target=(StackPanel)View.Items[active];
        double pulse=Reduced || lit<0 ? 0:Motion.Pulse(segments[lit],seconds);
        target.Children[0].Translation=new Vector3(0,(float)(-4*pulse),0);
    }
}
