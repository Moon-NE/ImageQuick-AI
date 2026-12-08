using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Runtime.InteropServices;

namespace ImageQuick;
internal static class WebP
{
    [DllImport("libwebp",CallingConvention=CallingConvention.Cdecl)]static extern IntPtr WebPDecodeBGRA(byte[] data,nuint len,out int w,out int h);
    [DllImport("libwebp",CallingConvention=CallingConvention.Cdecl)]static extern nuint WebPEncodeBGRA(byte[] pixels,int w,int h,int stride,float quality,out IntPtr output);
    [DllImport("libwebp",CallingConvention=CallingConvention.Cdecl)]static extern void WebPFree(IntPtr p);
    internal static BitmapSource Decode(Stream s){using var data=new MemoryStream();s.CopyTo(data);var bytes=data.GetBuffer();var p=WebPDecodeBGRA(bytes,(nuint)data.Length,out int w,out int h);if(p==IntPtr.Zero)throw new InvalidDataException("WebP 解码失败。");
        try{var raw=new byte[checked(w*h*4)];Marshal.Copy(p,raw,0,raw.Length);return Pixels.From(raw,w,h,PixelFormats.Bgra32);}finally{WebPFree(p);}}
    internal static void Encode(Stream s,BitmapSource src,int quality,WebInfo? info){src=Pixels.Convert(src,PixelFormats.Bgra32);var bytes=Pixels.Read(src,Pixels.All(src));info??=new WebInfo();bool alpha=false;for(int i=3;i<bytes.Length;i+=4)if(bytes[i]<255){alpha=true;break;}
        if(info.Lossless){var encoded=WebLossless.Encode(bytes,src.PixelWidth,src.PixelHeight,quality);info.AddMetadata(s,encoded,src.PixelWidth,src.PixelHeight,alpha);return;}
        var length=WebPEncodeBGRA(bytes,src.PixelWidth,src.PixelHeight,src.PixelWidth*4,quality,out var p);
        if(length==0)throw new IOException("WebP 编码失败。");try{var data=new byte[checked((int)length)];Marshal.Copy(p,data,0,data.Length);info.AddMetadata(s,data,src.PixelWidth,src.PixelHeight,alpha);}finally{WebPFree(p);}}
}
internal static class Codec
{
    internal static string Format(string path)=>Path.GetExtension(path).TrimStart('.').ToLowerInvariant() switch {"jpeg"=>"jpg","tiff"=>"tif",var s=>s};
    internal static string Digest(string path){using var f=File.OpenRead(path);return Convert.ToHexString(SHA256.HashData(f));}
    internal static Picture Read(string path){
        using var s=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        string hash=Convert.ToHexString(SHA256.HashData(s));s.Position=0;Span<byte> signature=stackalloc byte[12];s.ReadExactly(signature);s.Position=0;
        string fmt=signature.StartsWith(new byte[]{137,80,78,71})?"png":signature[0]==255&&signature[1]==216?"jpg":
            signature.StartsWith("BM"u8)?"bmp":signature.StartsWith("RIFF"u8)&&signature[8..].SequenceEqual("WEBP"u8)?"webp":
            signature.StartsWith("II"u8)||signature.StartsWith("MM"u8)?"tif":throw new InvalidDataException("无法识别图片格式。");
        if(fmt=="webp"){var web=WebInfo.Read(s);var image=WebP.Decode(s);return new(image,fmt,hash,null,null,null,web.Animated?2:1,32,web);}
        PngInfo? png=null;if(fmt=="png"){png=PngInfo.Read(s);s.Position=0;}
        var d=BitmapDecoder.Create(s,BitmapCreateOptions.PreservePixelFormat|BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.OnLoad);
        var frame=d.Frames[0];int bits=frame.Format.BitsPerPixel;
        BitmapMetadata? meta=null;try{if(frame.Metadata is BitmapMetadata m)meta=m.Clone();}catch(NotSupportedException){}
        var high=bits>32 || frame.Format==PixelFormats.Gray16;
        bool cmyk=frame.Format.ToString().Contains("Cmyk",StringComparison.OrdinalIgnoreCase);
        bool hdr=frame.Format.ToString().Contains("Float",StringComparison.OrdinalIgnoreCase);
        var colors=frame.ColorContexts;
        BitmapSource view=frame;
        if(cmyk){var target=new ColorContext(PixelFormats.Bgra32);view=new ColorConvertedBitmap(frame,colors?.FirstOrDefault()??new ColorContext(frame.Format),target,PixelFormats.Bgra32);colors=new([target]);}
        var img=Pixels.Materialize(Pixels.Convert(view,high&&!cmyk?PixelFormats.Rgba64:PixelFormats.Bgra32));
        string? orientation=fmt=="jpg"?"/app1/ifd/{ushort=274}":fmt=="tif"?"/ifd/{ushort=274}":null;
        if(orientation!=null&&meta?.GetQuery(orientation) is ushort turn&&turn is >=2 and <=8){
            img=turn switch{2=>Pixels.Turn(img,0,true),3=>Pixels.Turn(img,2),4=>Pixels.Turn(img,0,false,true),
                5=>Pixels.Turn(img,3,true),6=>Pixels.Turn(img,1),7=>Pixels.Turn(img,1,true),_=>Pixels.Turn(img,3)};
            meta.SetQuery(orientation,(ushort)1);
        }
        meta?.Freeze();
        return new(img,fmt,hash,png,meta,colors,Math.Max(d.Frames.Count,png?.Animated==true?2:1),bits,null,cmyk||hdr);
    }
    internal static BitmapSource Thumbnail(string path,int size){
        using var s=File.OpenRead(path);
        if(Format(path)=="webp"){var img=WebP.Decode(s);double k=Math.Min(1,(double)size/Math.Max(img.PixelWidth,img.PixelHeight));return Pixels.Materialize(new TransformedBitmap(img,new ScaleTransform(k,k)));}
        var im=new BitmapImage();im.BeginInit();im.CacheOption=BitmapCacheOption.OnLoad;im.CreateOptions=BitmapCreateOptions.IgnoreColorProfile;
        im.DecodePixelWidth=size;im.StreamSource=s;im.EndInit();im.Freeze();return Pixels.Materialize(Pixels.Convert(im,PixelFormats.Bgra32));
    }
    internal static string Save(Picture info,BitmapSource current,string target,string? expected,bool backup,int quality){
        string fmt=Format(target),dir=Path.GetDirectoryName(Path.GetFullPath(target))!;
        string tmp=Path.Combine(dir,".imagequick-"+Guid.NewGuid().ToString("N")+"."+fmt);
        bool existed=File.Exists(target);
        if(info.Frames>1 && expected==info.Hash && existed)throw new IOException("多帧文件请另存为新文件，避免覆盖其他帧。");
        if(!existed && expected!=null)throw new IOException("原文件已被移动或删除，请另存为。");
        if(existed && expected==null)throw new IOException("目标文件已出现，请重新确认。");
        try{
            using(var s=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                if(fmt=="webp")WebP.Encode(s,current,quality,info.Web);
                else if(fmt=="png" && info.Png?.Gray==true)GrayPng.Encode(s,info.Png,current);
                else if(fmt=="bmp")Bmp.Encode(s,current,info.Colors?.FirstOrDefault());
                else{
                    BitmapEncoder enc=fmt switch {"png"=>new PngBitmapEncoder(),"jpg"=>new JpegBitmapEncoder{QualityLevel=quality},"tif"=>new TiffBitmapEncoder{Compression=TiffCompressOption.Zip},"bmp"=>new BmpBitmapEncoder(),_=>throw new NotSupportedException(fmt)};
                    BitmapMetadata? meta=(fmt==info.Format && fmt is "jpg" or "tif")?info.Metadata:null;
                    if(fmt=="jpg"&&current.Format!=PixelFormats.Bgr24)current=Pixels.Convert(current,PixelFormats.Bgr24);
                    enc.Frames.Add(BitmapFrame.Create(current,null,meta,fmt=="bmp"?null:info.Colors));
                    if(fmt=="png"&&info.Png!=null){using var raw=new MemoryStream();enc.Save(raw);raw.Position=0;PngInfo.Read(raw,s,info.Png);}
                    else enc.Save(s);
                }
                s.Flush(true);
            }
            var check=Read(tmp);
            if(check.Image.PixelWidth!=current.PixelWidth||check.Image.PixelHeight!=current.PixelHeight)throw new IOException("编码尺寸校验失败。");
            if(fmt=="webp"&&info.Web!=null&&(!info.Web.Same(check.Web)||info.Web.Lossless&&!EqualPixels(current,check.Image)))throw new IOException("WebP 元数据或无损像素校验失败。");
            if(fmt=="png"){
                if(info.Png!=null&&!info.Png.Same(check.Png))throw new IOException("PNG 元数据校验失败。");
                if(!EqualPixels(current,check.Image))throw new IOException("PNG 无损像素校验失败。");
            }
            if(existed){
                if(!File.Exists(target)||Digest(target)!=expected)throw new IOException("目标已由其他程序修改，请另存为或重新打开。");
                string? bak=backup?target+"."+DateTime.Now.ToString("yyyyMMdd-HHmmss-fffffff")+".bak":null;
                File.Replace(tmp,target,bak,true);
            }else File.Move(tmp,target);
            return check.Hash;
        }finally{if(File.Exists(tmp))File.Delete(tmp);}
    }
    internal static string Duplicate(string source,string target,string hash,string? expected,bool backup){
        string tmp=Path.Combine(Path.GetDirectoryName(target)!,".imagequick-"+Guid.NewGuid().ToString("N")+".tmp");
        try{using(var input=File.OpenRead(source))using(var output=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){input.CopyTo(output);output.Flush(true);}
            if(Digest(tmp)!=hash)throw new IOException("源文件已被其他程序修改。");
            if(expected==null)File.Move(tmp,target);
            else{if(Digest(target)!=expected)throw new IOException("目标文件已改变。");File.Replace(tmp,target,backup?target+"."+Guid.NewGuid().ToString("N")+".bak":null,true);}
            return hash;
        }finally{if(File.Exists(tmp))File.Delete(tmp);}
    }
    internal static bool EqualPixels(BitmapSource a,BitmapSource b){
        if(a.PixelWidth!=b.PixelWidth||a.PixelHeight!=b.PixelHeight)return false;
        b=Pixels.Convert(b,a.Format);
        for(int y=0;y<a.PixelHeight;y+=64){var r=new Int32Rect(0,y,a.PixelWidth,Math.Min(64,a.PixelHeight-y));if(!Pixels.Read(a,r).AsSpan().SequenceEqual(Pixels.Read(b,r)))return false;}
        return true;
    }
}

