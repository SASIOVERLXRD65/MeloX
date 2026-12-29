using System;
using System.Linq;
using System.Threading;
using MeloX.Audio;
static class MixChecks
{
    public static void Run()
    {
        static void Check(bool value) {if(!value) throw new Exception("AutoMix contract");}
        for(int step=0;step<=100;step++) {
            var t=step/100d;
            var (a,b)=MixPlanner.Gains(t,Fade.EqualPower);
            Check(Math.Abs(a*a+b*b-1)<1e-12);
            foreach(var ratio in new[]{.92,1,1.08}) {
                var content=MixPlanner.Content(16,1,ratio,t);
                Check(Math.Abs(t-MixPlanner.Progress(content,16,1,ratio))<.000003);
            }
        }
        Check(MixPlanner.Eq(0,true)==(-12,-2.5,-1) && MixPlanner.Eq(1,false)==(-12,-3.5,-1.5));
        Check(MixPlanner.Plan(new(Fallback:Fallback.Stop),60,60,null,null)==null);
        Check(MixPlanner.Plan(new(),60,60,null,null) is {Kind:MixKind.Fallback,Start:44,Duration:8});
        Check(MixPlanner.Plan(new(Fallback:Fallback.Short),60,60,null,null) is {Kind:MixKind.Fallback,Start:49,Duration:3});
        Check(MixPlanner.Plan(new(Fixed:true,FixedSeconds:8),60,4,null,null) is {Kind:MixKind.Fixed,Start:57,Duration:3});
        var beats=Enumerable.Range(0,120).Select(i=>.5*i).ToArray();
        var frames=Enumerable.Repeat(new Spectrum(.5,-12,.3,.4,.3,.2),3000).ToArray();
        var outgoing=new MixAnalysis(120,.8,beats,beats.Where((_,i)=>i%4==0).ToArray(),0,frames);
        var incoming=outgoing with {Bpm=61};
        Check(MixPlanner.Plan(new(),60,60,outgoing,incoming with {Confidence=.2}) is {Kind:MixKind.Fallback});
        var plan=MixPlanner.Plan(new(),60,60,outgoing,incoming);
        Check(plan is {Kind:MixKind.Smart,Confidence:.8} && Math.Abs(plan.EndRate-122d/120)<1e-9 &&
            Math.Abs(plan.StartRate-120d/122)<1e-9 && beats.Contains(plan.Start) && beats.Contains(plan.Incoming));
        Check(MixPlanner.Plan(new(),60,60,outgoing,incoming with {Bpm=85}) is {StartRate:1,EndRate:1});
        try {MixPlanner.Plan(new(),60,60,outgoing,incoming,new CancellationToken(true));throw new Exception("Mix cancellation");}
        catch(OperationCanceledException) {}
        Console.WriteLine($"Transition plan: {plan!.Start:F3} / {plan.Incoming:F3} / {plan.Duration:F3}s, tempo integration and fallback passed");
    }
}
