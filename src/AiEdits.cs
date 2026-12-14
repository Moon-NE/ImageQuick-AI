using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ImageQuick;
internal static class AiEdits
{
    static double Sample(byte[] data,int w,int h,int channels,int c,double x,double y){
        x=Math.Clamp(x,0,w-1);y=Math.Clamp(y,0,h-1);int l=(int)x,t=(int)y,r=Math.Min(w-1,l+1),b=Math.Min(h-1,t+1);
        double u=x-l,v=y-t;return (data[(t*w+l)*channels+c]*(1-u)+data[(t*w+r)*channels+c]*u)*(1-v)+(data[(b*w+l)*channels+c]*(1-u)+data[(b*w+r)*channels+c]*u)*v;
    }
    internal static async Task<Patch?> Erase(BitmapSource src,Mask mask,int expand,int feather,Inference ai,Options opt,CancellationToken ct,bool fallback=true){
        var bounds=mask.Bounds();if(bounds.IsEmpty)return null;
        var patch=Mask.Pad(bounds,expand+3*feather+2,mask.W,mask.H);
        int side=Math.Max(224,(int)(Math.Max(patch.Width,patch.Height)*1.65)),w=mask.W,h=mask.H;
        int left=Math.Clamp(patch.X+(patch.Width-side)/2,Math.Min(0,w-side),Math.Max(0,w-side));
        int top=Math.Clamp(patch.Y+(patch.Height-side)/2,Math.Min(0,h-side),Math.Max(0,h-side));
        var real=new Int32Rect(Math.Max(0,left),Math.Max(0,top),Math.Min(w,left+side)-Math.Max(0,left),Math.Min(h,top+side)-Math.Max(0,top));
        byte[] pixels=Pixels.Read(Pixels.Convert(src,PixelFormats.Bgra32),real),rgb=new byte[512*512*3],stencil=new byte[512*512];
        var modelMask=mask.Weights(patch,expand+feather,0,ct:ct);
        Parallel.For(0,512,y=>{for(int x=0;x<512;x++){
            int i=y*512+x;double xx=left+(x+.5)*side/512-.5,yy=top+(y+.5)*side/512-.5;
            for(int c=0;c<3;c++)rgb[i*3+c]=(byte)Math.Round(Sample(pixels,real.Width,real.Height,4,2-c,xx-real.X,yy-real.Y));
            int mx=(int)Math.Round(xx)-patch.X,my=(int)Math.Round(yy)-patch.Y;
            if(mx>=0&&mx<patch.Width&&my>=0&&my<patch.Height&&modelMask[my*patch.Width+mx]>.02)stencil[i]=255;
        }});
        var predicted=await ai.Run(true,rgb,stencil,opt.Backend,opt.Gpu,opt.GetModel(true),ct,fallback).ConfigureAwait(false);
        var alpha=mask.Weights(patch,expand,feather,ct:ct);var bytes=Pixels.Read(src,patch);bool high=Pixels.Bpp(src)==8;
        Parallel.For(0,patch.Height,y=>{for(int x=0;x<patch.Width;x++){int i=y*patch.Width+x;if(alpha[i]<=0)continue;
            for(int c=0;c<3;c++)Effects.Blend(bytes,i,c,high,Sample(predicted,512,512,3,2-c,(patch.X+x-left+.5)*512/side-.5,(patch.Y+y-top+.5)*512/side-.5)*(high?257:1),alpha[i]);}});
        return new(patch,bytes);
    }
    // Fast guided upsampling. Fit a local linear matte to luminance on a bounded grid,
    // then evaluate against the original image near uncertain foreground edges.
    static Mask RefineEdges(byte[] rgb,int w,int h,byte[] prediction,byte[]? local,Int32Rect roi,CancellationToken ct){
        double Probability(double x,double y){
            double first=Sample(prediction,320,320,1,0,x*320/w-.5,y*320/h-.5)/255;
            if(local==null||x<roi.X||y<roi.Y||x>=roi.X+roi.Width||y>=roi.Y+roi.Height)return first;
            double u=(x-roi.X)/roi.Width,v=(y-roi.Y)/roi.Height;
            double edge=Math.Min(Math.Min(roi.X==0?1:u,roi.Y==0?1:v),Math.Min(roi.X+roi.Width==w?1:1-u,roi.Y+roi.Height==h?1:1-v));
            double p=Math.Clamp((Sample(local,320,320,1,0,u*320-.5,v*320-.5)/255-.12)/.79,0,1);
            return Math.Max(first,p*p*(3-2*p)*Math.Min(1,edge*12));
        }
        double scale=Math.Min(1,768d/Math.Max(w,h));int sw=Math.Max(1,(int)(w*scale)),sh=Math.Max(1,(int)(h*scale));
        var meanI=new float[sw*sh];var meanP=new float[sw*sh];var corrI=new float[sw*sh];var corrIP=new float[sw*sh];
        static double Lum(byte[] a,int i)=>(a[i]*.0722+a[i+1]*.7152+a[i+2]*.2126)/255.0;
        Parallel.For(0,sh,y=>{for(int x=0;x<sw;x++){int i=y*sw+x,xx=(int)((long)x*w/sw),yy=(int)((long)y*h/sh);
            float l=(float)Lum(rgb,(yy*w+xx)*4),p=(float)Probability((x+.5)*w/sw,(y+.5)*h/sh);
            meanI[i]=l;meanP[i]=p;corrI[i]=l*l;corrIP[i]=l*p;}});
        var scratch = new float[sw*sh];
        foreach(var a in new[]{meanI,meanP,corrI,corrIP}){ct.ThrowIfCancellationRequested();Effects.Smooth(a,sw,sh,2,scratch,ct);}
        for(int i=0;i<meanI.Length;i++){float slope=(corrIP[i]-meanI[i]*meanP[i])/(Math.Max(0,corrI[i]-meanI[i]*meanI[i])+.0016f);
            corrI[i]=slope;corrIP[i]=meanP[i]-slope*meanI[i];}
        Effects.Smooth(corrI,sw,sh,2,scratch,ct);Effects.Smooth(corrIP,sw,sh,2,scratch,ct);var mask=new Mask(w,h);
        Parallel.For(0,h,new ParallelOptions{CancellationToken=ct},y=>{for(int x=0;x<w;x++){
            double p=Probability(x+.5,y+.5);
            int i=(int)((long)y*sh/h)*sw+(int)((long)x*sw/w);double q=corrI[i]*Lum(rgb,(y*w+x)*4)+corrIP[i];
            double weight=.85*Math.Min(1,Math.Min(p,1-p)*8);mask.Data[y*w+x]=(byte)Math.Clamp((int)Math.Round((p*(1-weight)+q*weight)*255),0,255);
        }});return mask;
    }
    internal static async Task<Mask> Segment(BitmapSource src,Inference ai,Options opt,CancellationToken ct,bool fallback=true){
        int w=src.PixelWidth,h=src.PixelHeight;var raw=Pixels.Read(Pixels.Convert(src,PixelFormats.Bgra32),Pixels.All(src));byte[] input=new byte[320*320*3];
        Parallel.For(0,320,y=>{for(int x=0;x<320;x++)for(int c=0;c<3;c++)input[(y*320+x)*3+c]=(byte)Math.Round(Sample(raw,w,h,4,2-c,(x+.5)*w/320-.5,(y+.5)*h/320-.5));});
        var data=await ai.Run(false,input,[],opt.Backend,opt.Gpu,opt.GetModel(false),ct,fallback).ConfigureAwait(false);
        int left=320,top=320,right=-1,bottom=-1;
        for(int y=0;y<320;y++)for(int x=0;x<320;x++)if(data[y*320+x]>175){left=Math.Min(x,left);right=Math.Max(x,right);top=Math.Min(y,top);bottom=Math.Max(y,bottom);}
        byte[]? local=null;var roi=Int32Rect.Empty;
        if(right>=left&&bottom>=top){
            int rw=(int)Math.Ceiling((right-left+1)*w/320d),rh=(int)Math.Ceiling((bottom-top+1)*h/320d);
            int padX=(int)Math.Max(.52*rw,.19*rh),padY=(int)Math.Max(.50*rh,.25*rw);
            int x0=Math.Max(0,left*w/320-padX),y0=Math.Max(0,top*h/320-padY);
            int x1=Math.Min(w,(right+1)*w/320+padX),y1=Math.Min(h,(bottom+1)*h/320+padY);
            roi=new(x0,y0,x1-x0,y1-y0);
            if(rw>=24&&rh>=24&&(long)roi.Width*roi.Height<(long)w*h*.80){
                Parallel.For(0,320,y=>{for(int x=0;x<320;x++)for(int c=0;c<3;c++)input[(y*320+x)*3+c]=(byte)Math.Round(Sample(raw,w,h,4,2-c,x0+(x+.5)*roi.Width/320-.5,y0+(y+.5)*roi.Height/320-.5));});
                long load=ai.LoadMilliseconds,run=ai.Milliseconds,mem=ai.DedicatedBytes;string kernels=ai.Kernels,backend=ai.LastBackend;
                var candidate=await ai.Run(false,input,[],opt.Backend,opt.Gpu,opt.GetModel(false),ct,fallback).ConfigureAwait(false);
                if(backend==ai.LastBackend){ai.LoadMilliseconds+=load;ai.Milliseconds+=run;if(ai.Kernels=="")ai.Kernels=kernels;if(ai.DedicatedBytes<0)ai.DedicatedBytes=mem;}
                int overlap=0,confident=0;for(int y=top;y<=bottom;y+=2)for(int x=left;x<=right;x+=2){
                    if(data[y*320+x]<=175)continue;confident++;
                    if(Sample(candidate,320,320,1,0,((x+.5)*w/320-x0)*320/roi.Width-.5,((y+.5)*h/320-y0)*320/roi.Height-.5)>128)overlap++;
                }
                if(confident>0&&overlap>=confident*.65)local=candidate;
            }
        }
        return RefineEdges(raw,w,h,data,local,roi,ct);
    }
}

