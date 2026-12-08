using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace ImageQuick;
internal static class Quality
{
    internal static void Run(string root,string samples,List<string> log,Backend backend=Backend.CPU){
        using var ai=new Inference();var opt=new Options{Backend=backend};string dir=Path.Combine(root,"quality");Directory.CreateDirectory(dir);
        var anime=Codec.Read(Path.Combine(samples,"platform.png")).Image;var photo=Codec.Read(Path.Combine(samples,"astronaut.png")).Image;
        var flat=new byte[512*512*4];for(int i=0;i<flat.Length;i+=4){flat[i]=175;flat[i+1]=134;flat[i+2]=90;flat[i+3]=255;}
        var cases=new[]{("illustration-bricks",anime,.78,.43,.015),("rail-lines",anime,.76,.65,.032),("large-wall",anime,.77,.33,.080),("edge",anime,.998,.58,.025),("portrait-cloth",photo,.44,.76,.03),("flat",Pixels.From(flat,512,512,PixelFormats.Bgra32),.5,.5,.04)};
        foreach(var (name,src,fx,fy,fr) in cases){
            int w=src.PixelWidth,h=src.PixelHeight;var mask=new Mask(w,h);var center=new Point(w*fx,h*fy);mask.Line(center,center,h*fr,false);
            var bytes=Pixels.Read(src,Pixels.All(src));var clean=(byte[])bytes.Clone();for(int i=0;i<mask.Data.Length;i++)if(mask.Data[i]>0){bytes[i*4]=64;bytes[i*4+1]=28;bytes[i*4+2]=231;}
            var before=Pixels.From(bytes,w,h,PixelFormats.Bgra32);var patch=AiEdits.Erase(before,mask,3,2,ai,opt,default).GetAwaiter().GetResult()!;
            var after=Pixels.Write(before,patch.Area,patch.Data);var output=Pixels.Read(after,Pixels.All(after));
            int n=0,outside=0;double a=0,b=0;var effective=mask.Weights(patch.Area,3,2);
            for(int i=0;i<mask.Data.Length;i++){
                int x=i%w,y=i/w;if(mask.Data[i]>0){n+=3;for(int c=0;c<3;c++){a+=Math.Abs(clean[4*i+c]-bytes[4*i+c]);b+=Math.Abs(clean[4*i+c]-output[4*i+c]);}}
                bool active=x>=patch.Area.X&&x<patch.Area.X+patch.Area.Width&&y>=patch.Area.Y&&y<patch.Area.Y+patch.Area.Height&&effective[(y-patch.Area.Y)*patch.Area.Width+x-patch.Area.X]>0;
                if(!active&&!bytes.AsSpan(i*4,4).SequenceEqual(output.AsSpan(i*4,4)))outside++;
            }
            var r=Mask.Pad(mask.Bounds(),(int)(fr*h)+35,w,h);var panel=new byte[r.Width*3*r.Height*4];int col=0;
            foreach(var image in new[]{before,after,src}){var tile=Pixels.Read(image,r);for(int y=0;y<r.Height;y++)Buffer.BlockCopy(tile,y*r.Width*4,panel,(y*r.Width*3+col*r.Width)*4,r.Width*4);col++;}
            Verification.Png(Path.Combine(dir,name+"-before-after-reference.png"),Pixels.From(panel,r.Width*3,r.Height,PixelFormats.Bgra32));
            log.Add($"{name}: masked RGB MAE before {a/n:F2}, after {b/n:F2}, changed outside effective mask {outside}");Verification.Require(outside==0&&b<a,name+" pixel check");
        }
        foreach(var (name,src,fx,fy,rx,ry) in new[]{("station-lamp",anime,.406,.078,.049,.100),("suit-patch",photo,.334,.753,.091,.091)}){
            int w=src.PixelWidth,h=src.PixelHeight;var mask=new Mask(w,h);
            for(int y=0;y<h;y++)for(int x=0;x<w;x++){double dx=(x/(double)w-fx)/rx,dy=(y/(double)h-fy)/ry;if(dx*dx+dy*dy<=1)mask.Data[y*w+x]=255;}
            var repair=AiEdits.Erase(src,mask,4,3,ai,opt,default).GetAwaiter().GetResult()!;var result=Pixels.Write(src,repair.Area,repair.Data);
            var area=Mask.Pad(mask.Bounds(),45,w,h);var before=Pixels.Read(src,area);var after=Pixels.Read(result,area);var panel=new byte[before.Length*2];
            for(int y=0;y<area.Height;y++){int stride=area.Width*4;Buffer.BlockCopy(before,y*stride,panel,y*stride*2,stride);Buffer.BlockCopy(after,y*stride,panel,y*stride*2+stride,stride);}
            Verification.Png(Path.Combine(dir,name+"-before-after.png"),Pixels.From(panel,area.Width*2,area.Height,PixelFormats.Bgra32));
        }
        foreach(var (name,src) in new[]{("anime",anime),("photo",photo)}){var mask=AiEdits.Segment(src,ai,opt,default).GetAwaiter().GetResult();
            if(name=="anime"){
                double Mean(double x,double y){int n=0;double sum=0;for(int yy=(int)(y*mask.H)-8;yy<=(int)(y*mask.H)+8;yy++)for(int xx=(int)(x*mask.W)-8;xx<=(int)(x*mask.W)+8;xx++){sum+=mask.Data[yy*mask.W+xx];n++;}return sum/(255*n);}
                double face=Mean(.212,.224),coat=Mean(.207,.510),wall=Mean(.805,.452);log.Add($"anime matte confidence: face {face:F3}, coat {coat:F3}, background wall {wall:F3}");
                Verification.Require(face>.75&&coat>.8&&wall<.15,"Anime subject matte region check");
            }
            var q=Effects.Blur(src,mask,75,16,2,false,true,default)!;Verification.Png(Path.Combine(dir,name+"-background.png"),Pixels.Write(src,q.Area,q.Data));
            Verification.Png(Path.Combine(dir,name+"-foreground.png"),Pixels.From(mask.Data,mask.W,mask.H,PixelFormats.Gray8));}
    }
}

