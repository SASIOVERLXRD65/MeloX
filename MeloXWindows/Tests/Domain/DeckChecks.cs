using System;
using System.IO;
using MeloX.Audio;

static class DeckChecks
{
    static void Check(bool ok) {if(!ok) throw new Exception("WaveDeck contract");}
    public static void Run()
    {
        var dry=new Effect(Target.Preset(Mode.Original),1);
        var wet=new Effect(Target.Preset(Mode.Bass),1);
        string path=Path.GetTempFileName();
        try {
            foreach(int rate in new[]{8000,44100,48000,96000,192000})
            foreach(int channels in new[]{1,2})
            foreach(int bits in new[]{16,24}) {
                int frames=rate+14, stride=channels*bits/8;
                using(var w=new BinaryWriter(File.Create(path))) {
                    w.Write("RIFF"u8); w.Write(48+frames*stride); w.Write("WAVEJUNK"u8);
                    w.Write(3); w.Write(0); w.Write("fmt "u8); w.Write(16); w.Write((short)1);
                    w.Write((short)channels);w.Write(rate);w.Write(rate*stride);w.Write((short)stride);w.Write((short)bits);
                    w.Write("data"u8);w.Write(frames*stride);
                    for(int i=0;i<frames*channels;i++) {
                        if(bits==24) w.Write((byte)1);
                        w.Write((short)(i%30000-15000));
                    }
                }
                using(var deck=WaveDeck.Open(path)) {
                    Check(deck.Frames==frames && deck.Channels==channels && deck.Rate==rate);
                    int n;
                    while((n=deck.Read(dry))>0)
                        for(int i=0;i<n*channels;i++) {
                            float expected=((deck.Position-n)*channels+i)%30000-15000;
                            Check(deck.Samples(n)[i]==expected/32768f+(bits==24?1/8388608f:0));
                        }
                    Check(deck.Position==frames && deck.Read(dry)==0);
                    Check(deck.Seek(long.MaxValue)==deck.Ticks(frames) && deck.Read(wet)==0);
                    Check(deck.Seek(-1)==0);
                    var first=deck.Samples(deck.Read(wet)).ToArray();
                    for(int i=0;i<30;i++) {
                        n=deck.Read(wet);
                        foreach(var value in deck.Samples(n)) Check(float.IsFinite(value) && Math.Abs(value)<=1);
                    }
                    deck.Seek(0);
                    Check(deck.Samples(deck.Read(wet)).SequenceEqual(first));
                    deck.Seek(0);
                    Check(!deck.Samples(deck.Read(dry)).SequenceEqual(first));
                    long middle=deck.Ticks(rate/3);
                    Check(deck.Seek(middle)==middle && deck.Position==rate/3);
                    deck.Read(dry);
                    long before=GC.GetAllocatedBytesForCurrentThread();
                    for(int i=0;i<15;i++) deck.Read(dry);
                    Check(GC.GetAllocatedBytesForCurrentThread()==before);
                }
                using(var file=File.OpenWrite(path)) file.SetLength(file.Length-1);
                try {using var bad=WaveDeck.Open(path); throw new Exception("truncated audio accepted");}
                catch(InvalidDataException) {}
            }
        } finally {File.Delete(path);}
        Console.WriteLine("WaveDeck: 20 formats, bit-exact dry, wet reset, seek/EOF, truncated data, zero steady read allocations");
    }
}
