using System.Buffers.Binary;
using System.Text;

namespace MeloX.Audio;

// Read only bounded artwork blocks. Never decode a track or follow linked URLs.
public static class EmbeddedArt
{
    const int Max=8*1024*1024;
    static int Big(ReadOnlySpan<byte> b)=>BinaryPrimitives.ReadInt32BigEndian(b);
    static int Sync(ReadOnlySpan<byte> b)=>b[0]<<21 | b[1]<<14 | b[2]<<7 | b[3];
    static byte[]? Picture(ReadOnlySpan<byte> bytes) =>
        bytes.Length is >8 and <=Max && (
        (bytes[0]==255 && bytes[1]==216 && bytes[2]==255) ||
        (bytes[0]==137 && bytes[1..4].SequenceEqual("PNG"u8)))?bytes.ToArray():null;

    public static byte[]? Read(Stream file)
    {
        if(!file.CanSeek || file.Length<10) return null;
        Span<byte> h=stackalloc byte[10];
        file.ReadExactly(h);
        if(h[..4].SequenceEqual("RIFF"u8) && file.Length>=12) {
            long end=Math.Min(file.Length,8L+BinaryPrimitives.ReadUInt32LittleEndian(h[4..]));
            file.Position=8;
            file.ReadExactly(h[..4]);
            if(!h[..4].SequenceEqual("WAVE"u8)) return null;
            for(int i=0;i<1024 && file.Position+8<=end;i++){
                file.ReadExactly(h[..8]);
                uint length=BinaryPrimitives.ReadUInt32LittleEndian(h[4..]);
                if(file.Position+length>end) return null;
                if((h[..4].SequenceEqual("id3 "u8) || h[..4].SequenceEqual("ID3 "u8)) && length is >=10 and <=Max){
                    var tag=new byte[length];file.ReadExactly(tag);
                    if(!tag.AsSpan(0,3).SequenceEqual("ID3"u8)) return null;
                    using var block=new MemoryStream(tag,false);
                    return Read(block);
                }
                file.Position+=length+(length&1);
            }
            return null;
        }
        if(h[..3].SequenceEqual("ID3"u8) && h[3] is 3 or 4) {
            int version=h[3];
            long end=Math.Min(file.Length,10L+Sync(h[6..]));
            if((h[5]&64)!=0) {
                file.ReadExactly(h[..4]);
                file.Position=14L+(version==4?Sync(h)-4:Big(h));
            }
            for(int i=0;i<1024 && file.Position+10<=end;i++) {
                file.ReadExactly(h);
                int length=version==4?Sync(h[4..]):Big(h[4..]);
                if(length<=0 || file.Position+length>end) break;
                if(h[..4].SequenceEqual("APIC"u8) && length<=Max) {
                    byte[] frame=new byte[length];
                    file.ReadExactly(frame);
                    int mime=Array.IndexOf(frame,(byte)0,1);
                    if(mime<1 || mime+2>=length) continue;
                    int width=frame[0] is 1 or 2?2:1;
                    for(int j=mime+2;j+width<=length;j+=width)
                        if(frame[j]==0 && (width==1 || frame[j+1]==0)) {
                            if(Picture(frame.AsSpan(j+width)) is {} image) return image;
                            break;
                        }
                } else file.Position+=length;
            }
        } else if(h[..4].SequenceEqual("fLaC"u8)) {
            file.Position=4;
            for(int i=0;i<512 && file.Position+4<=file.Length;i++) {
                file.ReadExactly(h[..4]);
                int length=Big(h)&0xffffff;
                if(file.Position+length>file.Length) break;
                if((h[0]&127)==6 && length is >=32 and <=Max) {
                    byte[] block=new byte[length];
                    file.ReadExactly(block);
                    int offset=4;
                    for(int j=0;j<2;j++) {
                        if(offset>length-4) return null;
                        int skip=Big(block.AsSpan(offset));
                        if(skip<0 || skip>length-offset-4) return null;
                        offset+=4+skip;
                    }
                    if(offset+20>length) return null;
                    int count=Big(block.AsSpan(offset+16));
                    if(count>0 && count<=length-offset-20) return Picture(block.AsSpan(offset+20,count));
                } else file.Position+=length;
                if(h[0]>=128) break;
            }
        } else if(h[4..8].SequenceEqual("ftyp"u8)) {
            file.Position=0;
            return Atom(file,file.Length,0);
        }
        return null;
    }

    static byte[]? Atom(Stream file,long end,int depth)
    {
        Span<byte> header=stackalloc byte[8];
        for(int i=0;i<512 && file.Position+8<=end;i++) {
            file.ReadExactly(header);
            long size=BinaryPrimitives.ReadUInt32BigEndian(header);
            if(size<8 || size>end-file.Position+8) return null;
            var next=file.Position+size-8;
            var name=Encoding.ASCII.GetString(header[4..]);
            if(depth==5 && name=="data" && size is >16 and <=Max) {
                file.Position+=8;
                var bytes=new byte[size-16];
                file.ReadExactly(bytes);
                return Picture(bytes);
            }
            if(depth<5 && name==PathNames[depth]) {
                if(name=="meta") file.Position+=4;
                if(Atom(file,next,depth+1) is {} image) return image;
            }
            file.Position=next;
        }
        return null;
    }
    static readonly string[] PathNames=["moov","udta","meta","ilst","covr"];
}
