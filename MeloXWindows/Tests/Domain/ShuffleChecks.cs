using System;
using System.Linq;
using MeloX.Audio;

static class ShuffleChecks
{
    public static void Run()
    {
        var rng=new Random(135);
        var history=Enumerable.Repeat("2",600).ToArray();
        int similar=0,different=0,balanced=0;
        int First(Preferences options,int a,int b) {
            var songs=new[]{1,a,b}.Select(x=>new SongKey(x.ToString(),(x%2+1).ToString())).ToArray();
            return SmartShuffle.Order(songs,[0,1,2],1,options,history,rng)[1];
        }
        for(int i=0;i<300;i++) {
            if(First(new(Strategy.Custom,1),2,3)!=1 || First(new(Strategy.Custom,0),2,3)!=2 ||
                First(new(),2,4)!=2) throw new Exception("Frequency or recent history");
            if(First(new(Strategy.Custom,.5,1),3,4)==1) similar++;
            if(First(new(Strategy.Custom,.5,0),3,4)==2) different++;
            if(First(new(),3,4)==2) balanced++;
        }
        if(Math.Min(similar,Math.Min(different,balanced))<=225) throw new Exception("Affinity");
        foreach(var strategy in Enum.GetValues<Strategy>())
        foreach(int size in Enumerable.Range(0,41).Append(1366)) {
            var songs=Enumerable.Range(0,size).Select(i=>new SongKey((i%4).ToString())).ToArray();
            var order=Enumerable.Range(0,size).Reverse().ToArray();
            foreach(int keep in new[]{0,Math.Min(size,size/2+1),Math.Min(size,size/2+2)}) {
                var result=SmartShuffle.Order(songs,order,keep,new(strategy),history,rng);
                if(!result.Take(keep).SequenceEqual(order.Take(keep)) ||
                    !result.Order().SequenceEqual(Enumerable.Range(0,size))) throw new Exception("Position lost");
                if(keep>0 && SmartShuffle.Upcoming(result,result[keep-1],true).Length!=size-1)
                    throw new Exception("Wrap");
            }
        }
        Console.WriteLine($"Shuffle 1366 positions; 300 trials similar={similar} different={different} balanced={balanced}");
    }
}
