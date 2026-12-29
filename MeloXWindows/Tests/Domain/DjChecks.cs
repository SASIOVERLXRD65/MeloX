using System;
using System.IO;
using MeloX;
using MeloX.Audio;

static class DjChecks
{
    public static void Run()
    {
        var cache=new DjCache();
        var dir=Directory.CreateTempSubdirectory();
        try{
            string Write(int bpm,double phase,int change=0){
                var path=Path.Combine(dir.FullName,$"{bpm}-{phase}-{change}.wav");
                File.WriteAllBytes(path,DjPulse.Signal(bpm,phase,change));
                return path;
            }
            DjGrid Read(string path,bool tail=false){
                using var d=WaveDeck.Open(path);
                return cache.Get(path,d,tail,default);
            }
            foreach(int bpm in new[]{80,100,120,128,150,160}){
                var file=Write(bpm,.17);
                var g=Read(file);
                Console.WriteLine($"DJ {bpm} {g}");
                if(!g.Stable || Math.Abs(g.Bpm-bpm)>.15 || Math.Abs(g.First-.17)>.007) throw new Exception("grid");
            }
            var first=Write(120,.1);
            using(var previewDeck=WaveDeck.Open(first)){
                var preview=DjPreview.Read(previewDeck,Read(first,true),9.6,2.4,default);
                if(previewDeck.Position!=0 || preview.Beats.Length!=5 || preview.Peaks[0]<.1 || preview.Peaks[10]>.01) throw new Exception("preview");
            }
            var second=Write(120,.28);
            var left=Read(first,true);
            var plan=DjGrid.Plan(12,12,left,Read(second));
            if(plan.Kind!=MixKind.Smart || Math.Abs(plan.Start-9.6)>.006 || Math.Abs(plan.Incoming-.28)>.006 ||
               DjGrid.Plan(12,12,Read(Write(80,.1),true),Read(Write(160,.2))).Kind!=MixKind.Smart) throw new Exception("alignment");
            foreach(var g in new[]{Read(Write(0,0)),Read(Write(100,.1,150)),Read(Write(128,.2))})
                if(DjGrid.Plan(12,12,left,g).Kind!=MixKind.Fallback) throw new Exception("fallback");
            using(var mix=new OverlapDeck(WaveDeck.Open(first),WaveDeck.Open(second),plan)){
                var dry=new Effect(Target.Preset(Mode.Original),1);
                mix.Seek(TimeSpan.FromSeconds(10.6).Ticks);
                var data=mix.Samples(mix.Read(dry)).ToArray();
                if(Array.FindIndex(data,x=>Math.Abs(x)>.12)<0) throw new Exception("missing summed pulse");
                mix.Seek(0);
                while(mix.Read(dry)>0){}
                if(mix.Position!=mix.Frames) throw new Exception("EOF");
            }
            File.WriteAllBytes(first,DjPulse.Signal(150,.1));
            File.SetLastWriteTimeUtc(first,DateTime.UtcNow.AddSeconds(4));
            if(Math.Abs(Read(first,true).Bpm-150)>.1) throw new Exception("cache");
            using var deck=WaveDeck.Open(first);
            try{cache.Get(first,deck,true,new(true));throw new Exception("cancel");}catch(OperationCanceledException){}
        }finally{dir.Delete(true);}
    }
}
