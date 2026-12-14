using System.Buffers.Binary;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace ImageQuick;
internal sealed class WebInfo
{
    internal readonly List<(string Tag,byte[] Data)> Metadata=[];
    internal bool Lossless,Animated;
    internal long Bytes => Metadata.Sum(c => (long)c.Data.Length);
    internal static WebInfo Read(Stream s){
        var info=new WebInfo();using var r=new BinaryReader(s,Encoding.ASCII,true);
        string Tag()=>Encoding.ASCII.GetString(r.ReadBytes(4));
        if(Tag()!="RIFF")throw new InvalidDataException("WebP RIFF");var len=r.ReadUInt32();
        if(Tag()!="WEBP"||len+8L>s.Length)throw new InvalidDataException("WebP length");
        while(s.Position+8<=len+8L){
            string tag=Tag();uint count=r.ReadUInt32();long end=s.Position+count+(count&1);
            if(end>len+8L)throw new InvalidDataException("WebP chunk");
            if(tag=="VP8L")info.Lossless=true;if(tag=="ANIM")info.Animated=true;
            if(tag is "ICCP" or "EXIF" or "XMP "){if(count>128L<<20)throw new InvalidDataException("WebP metadata size");info.Metadata.Add((tag,r.ReadBytes(checked((int)count))));}
            s.Position=end;
        }s.Position=0;return info;
    }
    internal bool Same(WebInfo? other)=>other!=null&&Metadata.Count==other.Metadata.Count&&Metadata.Zip(other.Metadata).All(x=>x.First.Tag==x.Second.Tag&&x.First.Data.AsSpan().SequenceEqual(x.Second.Data));
    internal void AddMetadata(Stream output,byte[] encoded,int w,int h,bool alpha){
        if(Metadata.Count==0){output.Write(encoded);return;}
        using var mem=new MemoryStream();using var wr=new BinaryWriter(mem,Encoding.ASCII,true);
        void Tag(string t)=>wr.Write(Encoding.ASCII.GetBytes(t));
        void Chunk(string tag,byte[] b){Tag(tag);wr.Write(b.Length);wr.Write(b);if((b.Length&1)!=0)wr.Write((byte)0);}
        Tag("RIFF");wr.Write(0);Tag("WEBP");byte flags=(byte)(alpha?16:0);
        foreach(var c in Metadata)flags|=c.Tag switch{"ICCP"=>32,"EXIF"=>8,"XMP "=>4,_=>(byte)0};
        byte[] header=new byte[10];header[0]=flags;for(int i=0;i<3;i++){header[4+i]=(byte)((w-1)>>(8*i));header[7+i]=(byte)((h-1)>>(8*i));}Chunk("VP8X",header);
        foreach(var c in Metadata.Where(x=>x.Tag=="ICCP"))Chunk(c.Tag,c.Data);
        int pos=12;while(pos+8<=encoded.Length){
            int n=BinaryPrimitives.ReadInt32LittleEndian(encoded.AsSpan(pos+4));int len=checked(8+n+(n&1));
            if(Encoding.ASCII.GetString(encoded,pos,4)!="VP8X")wr.Write(encoded,pos,len);pos+=len;
        }
        foreach(var c in Metadata.Where(x=>x.Tag!="ICCP"))Chunk(c.Tag,c.Data);
        wr.Flush();mem.Position=4;wr.Write(checked((uint)mem.Length-8));wr.Flush();mem.Position=0;mem.CopyTo(output);
    }
}
internal static class WebLossless
{
    // Version-checked x64 libwebp 1.6 ABI. The remaining native fields are reserved here.
    const int Abi=0x0210;
    [StructLayout(LayoutKind.Explicit,Size=128)]struct Config{
        [FieldOffset(0)]internal int Lossless;[FieldOffset(96)]internal int Exact;
    }
    [StructLayout(LayoutKind.Explicit,Size=512)]struct PictureNative{
        [FieldOffset(0)]internal int UseArgb;[FieldOffset(8)]internal int Width;[FieldOffset(12)]internal int Height;
        [FieldOffset(96)]internal IntPtr Writer;[FieldOffset(104)]internal IntPtr Custom;
    }
    [StructLayout(LayoutKind.Sequential)]struct MemoryWriter{internal IntPtr Data;internal nuint Length;internal nuint Capacity;internal ulong Padding;}
    [DllImport("libwebp")]static extern int WebPConfigInitInternal(out Config c,int preset,float quality,int abi);
    [DllImport("libwebp")]static extern int WebPPictureInitInternal(out PictureNative pic,int abi);
    [DllImport("libwebp")]static extern int WebPPictureImportBGRA(ref PictureNative pic,byte[] data,int stride);
    [DllImport("libwebp")]static extern int WebPEncode(ref Config c,ref PictureNative pic);
    [DllImport("libwebp")]static extern void WebPPictureFree(ref PictureNative pic);
    [DllImport("libwebp")]static extern void WebPMemoryWriterInit(IntPtr writer);
    [DllImport("libwebp")]static extern void WebPMemoryWriterClear(IntPtr writer);
    internal static byte[] Encode(byte[] data,int w,int h,int quality){
        if(WebPConfigInitInternal(out var c,0,quality,Abi)==0||WebPPictureInitInternal(out var p,Abi)==0)throw new IOException("WebP ABI");
        c.Lossless=c.Exact=p.UseArgb=1;p.Width=w;p.Height=h;
        IntPtr writer=Marshal.AllocHGlobal(Marshal.SizeOf<MemoryWriter>());WebPMemoryWriterInit(writer);
        var lib=NativeLibrary.Load(Path.Combine(AppContext.BaseDirectory,"libwebp.dll"));
        try{p.Writer=NativeLibrary.GetExport(lib,"WebPMemoryWrite");p.Custom=writer;
            if(WebPPictureImportBGRA(ref p,data,checked(w*4))==0||WebPEncode(ref c,ref p)==0)throw new IOException("WebP lossless encode failed");
            var native=Marshal.PtrToStructure<MemoryWriter>(writer);var result=new byte[checked((int)native.Length)];Marshal.Copy(native.Data,result,0,result.Length);return result;
        }finally{WebPPictureFree(ref p);WebPMemoryWriterClear(writer);Marshal.FreeHGlobal(writer);NativeLibrary.Free(lib);}
    }
}

