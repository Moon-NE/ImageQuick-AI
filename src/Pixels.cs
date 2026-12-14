using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ImageQuick;
internal static class Pixels
{
    internal static T Frozen<T>(T source) where T:Freezable {source.Freeze();return source;}
    internal static BitmapSource Convert(BitmapSource src,PixelFormat fmt)=>src.Format==fmt?src:Frozen(new FormatConvertedBitmap(src,fmt,null,0));
    internal static int Bpp(BitmapSource src)=>(src.Format.BitsPerPixel+7)/8;
    internal static Int32Rect All(BitmapSource s)=>new(0,0,s.PixelWidth,s.PixelHeight);
    internal static byte[] Read(BitmapSource s,Int32Rect r){int stride=checked(r.Width*Bpp(s));var bytes=new byte[checked(stride*r.Height)];s.CopyPixels(r,bytes,stride,0);return bytes;}
    internal static BitmapSource From(byte[] data,int w,int h,PixelFormat fmt,double dx=96,double dy=96)=>Frozen(BitmapSource.Create(w,h,dx,dy,fmt,null,data,checked(w*((fmt.BitsPerPixel+7)/8))));
    internal static BitmapSource Write(BitmapSource src,Int32Rect r,byte[] patch){
        var copy=new WriteableBitmap(src);copy.WritePixels(r,patch,r.Width*Bpp(src),0);return Frozen(copy);
    }
    internal static BitmapSource Materialize(BitmapSource input){
        var bitmap=new WriteableBitmap(input.PixelWidth,input.PixelHeight,input.DpiX,input.DpiY,input.Format,input.Palette);
        bitmap.Lock();try{var r=All(input);input.CopyPixels(r,bitmap.BackBuffer,checked(bitmap.BackBufferStride*r.Height),bitmap.BackBufferStride);bitmap.AddDirtyRect(r);}
        finally{bitmap.Unlock();}return Frozen(bitmap);
    }
    internal static BitmapSource Crop(BitmapSource src,Int32Rect r){
        if(r==All(src))return src;
        var bytes=Read(src,r);return From(bytes,r.Width,r.Height,src.Format,src.DpiX,src.DpiY);
    }
    internal static BitmapSource Turn(BitmapSource src,int turns,bool flipX=false,bool flipY=false){
        turns=(turns%4+4)%4;int w=src.PixelWidth,h=src.PixelHeight,b=Bpp(src);
        int ow=turns%2==0?w:h,oh=turns%2==0?h:w;
        var input=Read(src,All(src));var output=new byte[input.Length];
        Parallel.For(0,h,y=>{for(int x=0;x<w;x++){
            int a=flipX?w-1-x:x,c=flipY?h-1-y:y;
            var (xx,yy)=turns switch {1=>(h-1-c,a),2=>(w-1-a,h-1-c),3=>(c,w-1-a),_=>(a,c)};
            Buffer.BlockCopy(input,(y*w+x)*b,output,(yy*ow+xx)*b,b);
        }});return From(output,ow,oh,src.Format,src.DpiX,src.DpiY);
    }
    internal static BitmapSource Straighten(BitmapSource src,double angle,CancellationToken ct=default){
        ct.ThrowIfCancellationRequested();
        if(Math.Abs(angle)<.001)return src;
        var w=src.PixelWidth;var h=src.PixelHeight;var b=Bpp(src);var input=Read(src,All(src));var dst=new byte[input.Length];
        double a=angle*Math.PI/180,cs=Math.Cos(a),sn=Math.Sin(a),cx=(w-1)*.5,cy=(h-1)*.5;
        // Scale just enough to keep all four corners inside the original image.
        double zoom=Math.Max(Math.Abs(cs)+Math.Abs(sn)*h/w,Math.Abs(cs)+Math.Abs(sn)*w/h);
        Parallel.For(0,h,new ParallelOptions{CancellationToken=ct},y=>{for(int x=0;x<w;x++){
            double fx=Math.Clamp(cx+((x-cx)*cs+(y-cy)*sn)/zoom,0,w-1),fy=Math.Clamp(cy+(-(x-cx)*sn+(y-cy)*cs)/zoom,0,h-1);
            int x0=(int)fx,y0=(int)fy,x1=Math.Min(x0+1,w-1),y1=Math.Min(y0+1,h-1);double u=fx-x0,v=fy-y0;
            for(int k=0;k<b;k+=b/4){
                int Get(int xx,int yy){int pos=(yy*w+xx)*b+k;return b==4?input[pos]:BitConverter.ToUInt16(input,pos);}
                int n=(int)Math.Round((Get(x0,y0)*(1-u)+Get(x1,y0)*u)*(1-v)+(Get(x0,y1)*(1-u)+Get(x1,y1)*u)*v);
                int pos=(y*w+x)*b+k;dst[pos]=(byte)n;if(b==8)dst[pos+1]=(byte)(n>>8);
            }
        }});return From(dst,w,h,src.Format,src.DpiX,src.DpiY);
    }
}
internal sealed record Picture(BitmapSource Image,string Format,string Hash,long FileLength,PngInfo? Png, BitmapMetadata? Metadata,System.Collections.ObjectModel.ReadOnlyCollection<ColorContext>? Colors,int Frames,int SourceBits,WebInfo? Web=null,bool ConvertedColor=false)
{
    internal long Bytes=>(long)Image.PixelWidth*Image.PixelHeight*Pixels.Bpp(Image)+(Png?.Bytes??0)+(Web?.Bytes??0);
}
internal sealed class Document(Picture original,long budget)
{
    sealed record Step(int BeforeId,int AfterId,Int32Rect Rect,byte[]? Before,byte[]? After,BitmapSource? Old,BitmapSource? New,long Cost);
    readonly List<Step> steps=[];
    int pos,id,saved,serial;long used;
    internal Picture Original {get;}=original;
    internal BitmapSource Current {get;private set;}=original.Image;
    internal bool Dirty=>saved!=id;
    internal bool CanUndo=>pos>0;
    internal bool CanRedo=>pos<steps.Count;
    internal string DiskHash { get; private set; } = original.Hash;
    internal long FileLength { get; private set; } = original.FileLength;
    internal void MarkSaved(Picture written)
    {
        saved = id;
        DiskHash = written.Hash;
        FileLength = written.FileLength;
    }
    void Push(Step step,BitmapSource next){
        while(steps.Count>pos){used-=steps[^1].Cost;steps.RemoveAt(steps.Count-1);}
        steps.Add(step);used+=step.Cost;pos++;id=step.AfterId;Current=next;
        while(used>budget && steps.Count>1){used-=steps[0].Cost;steps.RemoveAt(0);pos--;}
    }
    internal void Patch(Int32Rect r,byte[] bytes){
        if(Original.Png?.Gray==true)GrayPng.MakeGray(bytes,Pixels.Bpp(Current)==8);
        var old=Pixels.Read(Current,r);if(old.AsSpan().SequenceEqual(bytes))return;
        Push(new(id,++serial,r,old,bytes,null,null,old.LongLength+bytes.LongLength),Pixels.Write(Current,r,bytes));
    }
    internal void Replace(BitmapSource next){
        if(ReferenceEquals(Current,next))return;
        Push(new(id,++serial,default,null,null,Current,next,(long)Current.PixelWidth*Current.PixelHeight*Pixels.Bpp(Current)+(long)next.PixelWidth*next.PixelHeight*Pixels.Bpp(next)),next);
    }
    internal void Restore(){if(id==0)return;var s=Original.Image;Push(new(id,0,default,null,null,Current,s,(long)Current.PixelWidth*Current.PixelHeight*Pixels.Bpp(Current)+Original.Bytes),s);}
    internal void Undo(){if(pos==0)return;var s=steps[--pos];Current=s.Old??Pixels.Write(Current,s.Rect,s.Before!);id=s.BeforeId;}
    internal void Redo(){if(pos==steps.Count)return;var s=steps[pos++];Current=s.New??Pixels.Write(Current,s.Rect,s.After!);id=s.AfterId;}
}

