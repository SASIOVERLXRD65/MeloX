using MeloX.Mood;
using System.Diagnostics;
var data=File.ReadAllBytes(args[1]);
float[] patches=new float[3*6144];
Buffer.BlockCopy(data,0,patches,0,data.Length);
await using var missing=await LocalModel.OpenAsync(args[0]+".absent");
if(missing.Available) throw new Exception("missing");
await using var model=await LocalModel.OpenAsync(args[0]);
if(!model.Available || model.Enabled || await model.PredictAsync(1,patches,default)!=null)
    throw new Exception("availability");
model.Enabled=true;
var timer=Stopwatch.StartNew();
var scores=await model.PredictAsync(1,patches,default) ?? throw new Exception("model");
Console.WriteLine($"CPU three windows {timer.Elapsed.TotalMilliseconds:F1} ms");
double[] expected=[.008615,6.54e-7,3.644e-5,5.414e-5,3.401e-6,2.487e-13,3.878e-7];
for(int i=0;i<7;i++)
    if(Math.Abs(scores[i]-expected[i])>=Math.Max(2e-7,.04*expected[i])) throw new Exception("reference");
try {
    await model.PredictAsync(2,patches,new CancellationToken(true));
    throw new Exception("cancellation");
} catch(OperationCanceledException) {}
patches[0]=float.NaN;
if(await model.PredictAsync(1,patches,default)==null) throw new Exception("cache");
await model.ClearAsync();
if(await model.PredictAsync(1,patches,default)!=null) throw new Exception("invalidation");
Console.WriteLine("Model, seven scores, cancellation, cache, missing and default disabled passed");
