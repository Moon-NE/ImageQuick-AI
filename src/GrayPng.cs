using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Windows;
using System.Windows.Media.Imaging;

namespace ImageQuick;
internal static class GrayPng
{
    // Preserve the source PNG grayscale color model, including its grayscale ICC profile.
    internal static void MakeGray(byte[] data,bool high){
        int n=data.Length/(high?8:4);for(int i=0;i<n;i++){
            int b=Effects.Read(data,i,0,high),g=Effects.Read(data,i,1,high),r=Effects.Read(data,i,2,high);
            if(r==g&&g==b)continue;int y=(int)Math.Round(.2126*r+.7152*g+.0722*b);
            for(int c=0;c<3;c++)Effects.Blend(data,i,c,high,y,1);
        }
    }
    internal static void Encode(Stream output,PngInfo metadata,BitmapSource img){
        int w=img.PixelWidth,h=img.PixelHeight;bool high=Pixels.Bpp(img)==8,alpha=metadata.ColorType==4;
        int depth=high?16:8;
        if(!high&&!alpha && metadata.Depth is 1 or 2 or 4){
            int max=(1<<metadata.Depth)-1;bool exact=true;
            for(int y=0;y<h&&exact;y++){var row=Pixels.Read(img,new(0,y,w,1));for(int x=0;x<w;x++)if(row[x*4]*max%255!=0){exact=false;break;}}
            if(exact)depth=metadata.Depth;
        }
        output.Write(new byte[]{137,80,78,71,13,10,26,10});byte[] header=new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header,w);BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4),h);header[8]=(byte)depth;header[9]=(byte)metadata.ColorType;
        PngInfo.WriteChunk(output,"IHDR",header);foreach(var c in metadata.Kept)PngInfo.WriteChunk(output,c.Type,c.Data);
        using var encoded=new MemoryStream();
        using(var z=new ZLibStream(encoded,CompressionLevel.Optimal,true)){
            int bytes=high?8:4;var raw=new byte[checked(w*bytes)];var row=new byte[checked(1+(w*depth*(alpha?2:1)+7)/8)];
            for(int y=0;y<h;y++){img.CopyPixels(new Int32Rect(0,y,w,1),raw,raw.Length,0);Array.Clear(row);int pos=1;
                for(int x=0;x<w;x++){
                    int val=Effects.Read(raw,x,0,high);
                    if(depth<8){int bit=x*depth;row[1+bit/8]|=(byte)((val*((1<<depth)-1)/255)<<(8-depth-bit%8));continue;}
                    if(high){BinaryPrimitives.WriteUInt16BigEndian(row.AsSpan(pos),(ushort)val);pos+=2;if(alpha){row[pos++]=raw[x*8+7];row[pos++]=raw[x*8+6];}}
                    else{row[pos++]=(byte)val;if(alpha)row[pos++]=raw[x*4+3];}
                }z.Write(row);
            }
        }PngInfo.WriteChunk(output,"IDAT",encoded.ToArray());PngInfo.WriteChunk(output,"IEND",[]);
    }
}

