using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace ImageQuick;
internal sealed class PngInfo
{
    internal sealed record Chunk(string Type,byte[] Data);
    internal readonly List<Chunk> Kept=[];
    internal bool Animated;internal int ColorType=-1,Depth;internal bool Gray=>ColorType is 0 or 4;
    internal long Bytes=>Kept.Sum(c=>(long)c.Data.Length);
    static readonly byte[] Signature=[137,80,78,71,13,10,26,10];
    static readonly HashSet<string> Keep=["tEXt","iTXt","zTXt","iCCP","sRGB","gAMA","cHRM","pHYs","eXIf","cICP","mDCV","cLLI"];
    static readonly uint[] Table=Enumerable.Range(0,256).Select(i=>{uint x=(uint)i;for(int j=0;j<8;j++)x=(x&1)==1?0xedb88320^(x>>1):x>>1;return x;}).ToArray();
    static uint Crc(uint crc,ReadOnlySpan<byte> b){foreach(byte n in b)crc=Table[(crc^n)&255]^(crc>>8);return crc;}
    internal static void WriteChunk(Stream s,string type,byte[] data){
        Span<byte> num=stackalloc byte[4];BinaryPrimitives.WriteInt32BigEndian(num,data.Length);s.Write(num);
        var tag=Encoding.ASCII.GetBytes(type);s.Write(tag);s.Write(data);
        BinaryPrimitives.WriteUInt32BigEndian(num,~Crc(Crc(uint.MaxValue,tag),data));s.Write(num);
    }
    internal static PngInfo Read(Stream input,Stream? output=null,PngInfo? restore=null){
        var info=new PngInfo();var sig=new byte[8];input.ReadExactly(sig);
        if(!sig.SequenceEqual(Signature))throw new InvalidDataException("PNG 文件头无效。");
        output?.Write(sig);var header=new byte[8];var buf=new byte[65536];var end=new byte[4];bool first=true,hasData=false;long retained=0;
        while(true){
            input.ReadExactly(header);int len=BinaryPrimitives.ReadInt32BigEndian(header);string type=Encoding.ASCII.GetString(header,4,4);
            if(len<0||len>input.Length-input.Position-4 || first && (type!="IHDR"||len!=13))throw new InvalidDataException("PNG 数据块长度或顺序无效。");
            first=false;if(type=="acTL")info.Animated=true;
            bool keep=Keep.Contains(type);
            if(keep && (retained+=len)>128L<<20)throw new InvalidDataException("PNG 元数据超过 128 MiB，已停止处理。");
            byte[]? data=keep?new byte[len]:null;
            bool emit=output!=null && !(restore!=null && keep);
            if(emit)output!.Write(header);
            uint crc=Crc(uint.MaxValue,header.AsSpan(4));int pos=0;
            while(pos<len){int n=Math.Min(buf.Length,len-pos);input.ReadExactly(buf.AsSpan(0,n));crc=Crc(crc,buf.AsSpan(0,n));if(emit)output!.Write(buf,0,n);if(keep)Buffer.BlockCopy(buf,0,data!,pos,n);pos+=n;}
            input.ReadExactly(end);if(BinaryPrimitives.ReadUInt32BigEndian(end)!=~crc)throw new InvalidDataException("PNG CRC 校验失败 "+type);
            if(emit)output!.Write(end);
            if(keep)info.Kept.Add(new(type,data!));
            if(type=="IHDR" && output!=null && restore!=null)foreach(var c in restore.Kept)WriteChunk(output,c.Type,c.Data);
            if(type=="IHDR"){info.Depth=buf[8];info.ColorType=buf[9];}
            if(type=="IDAT")hasData=true;
            if(type=="IEND"){if(!hasData||len!=0)throw new InvalidDataException("PNG 未完整编码。");break;}
        }
        return info;
    }
    internal bool Same(PngInfo? other)=>other!=null && Kept.Count==other.Kept.Count && Kept.Zip(other.Kept).All(pair=>pair.First.Type==pair.Second.Type && pair.First.Data.AsSpan().SequenceEqual(pair.Second.Data));
}

