using System.Windows;
using System.Windows.Media.Imaging;

namespace ImageQuick;

internal sealed class Mask(int w,int h)
{
    internal readonly int W=w,H=h;
    internal byte[] Data=new byte[checked(w*h)];
    internal void Line(Point a,Point b,double radius,bool erase){
        radius=Math.Max(.5,radius);
        double dx=b.X-a.X,dy=b.Y-a.Y,len=dx*dx+dy*dy;
        int left=Math.Max(0,(int)Math.Floor(Math.Min(a.X,b.X)-radius)),right=Math.Min(W-1,(int)Math.Ceiling(Math.Max(a.X,b.X)+radius));
        int top=Math.Max(0,(int)Math.Floor(Math.Min(a.Y,b.Y)-radius)),bottom=Math.Min(H-1,(int)Math.Ceiling(Math.Max(a.Y,b.Y)+radius));
        for(int y=top;y<=bottom;y++)for(int x=left;x<=right;x++){
            double t=len==0?0:Math.Clamp(((x+.5-a.X)*dx+(y+.5-a.Y)*dy)/len,0,1);
            double px=x+.5-(a.X+t*dx),py=y+.5-(a.Y+t*dy);
            if(px*px+py*py<=radius*radius)Data[y*W+x]=erase?(byte)0:(byte)255;
        }
    }
    internal Int32Rect Bounds(){
        int left = W, top = H, right = -1, bottom = -1;
        for (int y = 0; y < H; y++) {
            var row = Data.AsSpan(y * W, W);
            int start = row.IndexOfAnyExcept((byte)0);
            if (start < 0) continue;
            left = Math.Min(left, start);
            right = Math.Max(right, row.LastIndexOfAnyExcept((byte)0));
            top = Math.Min(top, y);
            bottom = y;
        }
        return right < 0 ? Int32Rect.Empty : new(left, top, right - left + 1, bottom - top + 1);
    }
    internal static Int32Rect Pad(Int32Rect r,int padding,int w,int h){
        int l=Math.Max(0,r.X-padding),t=Math.Max(0,r.Y-padding);
        return new(l,t,Math.Min(w,r.X+r.Width+padding)-l,Math.Min(h,r.Y+r.Height+padding)-t);
    }
    internal float[] Weights(Int32Rect area,int expand,int feather,bool invert=false,float[]? scratch=null,CancellationToken ct=default){
        ct.ThrowIfCancellationRequested();
        int w=area.Width,h=area.Height;var a=new float[w*h];for(int y=0;y<h;y++)for(int x=0;x<w;x++){
            float f=Data[(y+area.Y)*W+x+area.X]/255f;a[y*w+x]=invert?1-f:f;
        }
        if(expand>0){var tmp=scratch??new float[a.Length];var options=new ParallelOptions{CancellationToken=ct};Parallel.For(0,h,options,y=>{for(int x=0;x<w;x++){float m=0;for(int n=Math.Max(0,x-expand);n<=Math.Min(w-1,x+expand);n++)m=Math.Max(m,a[y*w+n]);tmp[y*w+x]=m;}});
            Parallel.For(0,w,options,x=>{for(int y=0;y<h;y++){float m=0;for(int n=Math.Max(0,y-expand);n<=Math.Min(h-1,y+expand);n++)m=Math.Max(m,tmp[n*w+x]);a[y*w+x]=m;}});}
        if(feather>0)Effects.Smooth(a,w,h,Math.Max(1,feather/2),scratch??new float[a.Length],ct);return a;
    }
}
internal sealed record Patch(Int32Rect Area,byte[] Data);
internal static class Effects
{
    // Three separable box convolutions approximate a Gaussian with bounded work per pixel.
    internal static void Smooth(float[] input, int w, int h, int radius, float[] tmp, CancellationToken ct)
    {
        if (radius <= 0) return;
        int n = 2 * radius + 1;
        var options = new ParallelOptions { CancellationToken = ct };
        for (int pass = 0; pass < 3; pass++) {
            Parallel.For(0, h, options, y => {
                int row = y * w;
                double sum = 0;
                for (int k = -radius; k <= radius; k++) sum += input[row + Math.Clamp(k, 0, w - 1)];
                for (int x = 0; x < w; x++) {
                    tmp[row + x] = (float)(sum / n);
                    sum += input[row + Math.Min(w - 1, x + radius + 1)] - input[row + Math.Max(0, x - radius)];
                }
            });

            // Walk adjacent columns together. Preserve the original summation order
            // for every pixel, including float subtraction before double accumulation.
            const int tile = 64;
            Parallel.For(0, (w + tile - 1) / tile, options, block => {
                int left = block * tile, count = Math.Min(tile, w - left);
                Span<double> sums = stackalloc double[tile];
                sums.Clear();
                for (int k = -radius; k <= radius; k++) {
                    int row = Math.Clamp(k, 0, h - 1) * w + left;
                    for (int x = 0; x < count; x++) sums[x] += tmp[row + x];
                }
                for (int y = 0; y < h; y++) {
                    int row = y * w + left;
                    int add = Math.Min(h - 1, y + radius + 1) * w + left;
                    int remove = Math.Max(0, y - radius) * w + left;
                    for (int x = 0; x < count; x++) {
                        input[row + x] = (float)(sums[x] / n);
                        sums[x] += tmp[add + x] - tmp[remove + x];
                    }
                }
            });
        }
    }
    internal static int Read(byte[] bytes,int i,int channel,bool high){
        if(!high)return bytes[i*4+channel];
        int p=i*8+(2-channel)*2;return bytes[p]|bytes[p+1]<<8;
    }
    internal static void Blend(byte[] bytes,int i,int c,bool high,double target,double alpha){
        if(alpha<=0)return;
        int n=Math.Clamp((int)Math.Round(Read(bytes,i,c,high)*(1-alpha)+target*alpha),0,high?65535:255);
        if(!high){bytes[i*4+c]=(byte)n;return;}int p=i*8+(2-c)*2;bytes[p]=(byte)n;bytes[p+1]=(byte)(n>>8);
    }
    internal static Patch? Blur(BitmapSource src,Mask mask,int strength,int block,int feather,bool mosaic,bool background,CancellationToken ct){
        ct.ThrowIfCancellationRequested();
        if(!mosaic && strength<=0)return null;
        var rect=background?Pixels.All(src):mask.Bounds();if(rect.IsEmpty)return null;
        int radius=Math.Max(1,(int)Math.Round(Math.Max(src.PixelWidth,src.PixelHeight)*strength/8500.0));
        rect=Mask.Pad(rect,(mosaic?block:radius*3)+3*feather,mask.W,mask.H);
        if(mosaic){int l=rect.X/block*block,t=rect.Y/block*block;
            rect=new(l,t,Math.Min(mask.W,((rect.X+rect.Width+block-1)/block)*block)-l,Math.Min(mask.H,((rect.Y+rect.Height+block-1)/block)*block)-t);}
        int w=rect.Width,h=rect.Height;bool high=Pixels.Bpp(src)==8;
        var result=Pixels.Read(src,rect);
        var scratch = mosaic && feather == 0 ? null : new float[w*h];
        var alpha=mask.Weights(rect,0,feather,background,scratch,ct);
        var weights=new float[w*h];for(int i=0;i<weights.Length;i++){
            float opacity=high?(result[i*8+6]+256*result[i*8+7])/65535f:result[i*4+3]/255f;
            weights[i]=opacity*(background?1-mask.Data[i]/255f:1);
        }
        void Filter(float[] a){
            if(!mosaic){Smooth(a,w,h,radius,scratch!,ct);return;}
            for(int y=0;y<h;y+=block)for(int x=0;x<w;x+=block){int y1=Math.Min(h,y+block),x1=Math.Min(w,x+block);double sum=0;
                for(int yy=y;yy<y1;yy++)for(int xx=x;xx<x1;xx++)sum+=a[yy*w+xx];
                float avg=(float)(sum/((x1-x)*(y1-y)));for(int yy=y;yy<y1;yy++)Array.Fill(a,avg,yy*w+x,x1-x);}
        }
        var denom=(float[])weights.Clone();Filter(denom);
        var chan=new float[w*h];
        for(int c=0;c<3;c++){ct.ThrowIfCancellationRequested();for(int i=0;i<chan.Length;i++)chan[i]=Read(result,i,c,high)*weights[i];
            Filter(chan);for(int i=0;i<chan.Length;i++)if(denom[i]>.0001f)Blend(result,i,c,high,chan[i]/denom[i],alpha[i]);}
        return new(rect,result);
    }
}

