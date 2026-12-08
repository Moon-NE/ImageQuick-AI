using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace ImageQuick;
internal static class Bmp
{
    // BITMAPV5HEADER declares the alpha mask explicitly, including on older WIC readers.
    internal static void Encode(Stream s,BitmapSource image,ColorContext? profile){
        image=Pixels.Convert(image,PixelFormats.Bgra32);int w=image.PixelWidth,h=image.PixelHeight,length=checked(w*h*4);
        byte[] icc=[];if(profile!=null){using var stream=profile.OpenProfileStream();using var copy=new MemoryStream();stream.CopyTo(copy);icc=copy.ToArray();}
        using var b=new BinaryWriter(s,System.Text.Encoding.ASCII,true);
        b.Write((ushort)0x4d42);b.Write(checked(138+length+icc.Length));b.Write(0);b.Write(138);
        b.Write(124);b.Write(w);b.Write(-h);b.Write((ushort)1);b.Write((ushort)32);b.Write(3);b.Write(length);
        b.Write((int)(image.DpiX/0.0254));b.Write((int)(image.DpiY/0.0254));b.Write(0);b.Write(0);
        b.Write(0x00ff0000u);b.Write(0x0000ff00u);b.Write(0x000000ffu);b.Write(0xff000000u);
        b.Write(icc.Length==0?0x73524742u:0x4d424544u);b.Write(new byte[48]);b.Write(4);
        b.Write(icc.Length==0?0:124+length);b.Write(icc.Length);b.Write(0);
        b.Write(Pixels.Read(image,Pixels.All(image)));b.Write(icc);
    }
}

