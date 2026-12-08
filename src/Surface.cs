using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ImageQuick;
internal enum Tool { View,Erase,Blur,Mosaic,Background,Crop }
internal sealed class Surface:FrameworkElement
{
    internal BitmapSource? Source,Preview,Comparison;internal Mask? Mask;
    Tool tool;
    internal Tool Tool {
        get=>tool;
        set{
            if(tool==value)return;
            bool refit=fit && (tool==Tool.Crop || value==Tool.Crop);
            tool=value;hot=CropPart.None;brushWheelRemainder=0;
            if(refit)Fit();else InvalidateVisual();
        }
    }
    internal bool ShowMask=true,Subtract;internal int BrushSize=48;internal double MaskOpacity=.42,Ratio;
    internal Int32Rect Crop;internal event Action<bool>? Stroke;internal event Action? ViewChanged;
    internal event Action<int>? BrushSizeRequested;
    int brushWheelRemainder;
    enum CropPart { TopLeft,TopRight,BottomLeft,BottomRight,Move,Create,None }
    const double GripReach=24;
    static readonly CropPart[] Corners=[CropPart.TopLeft,CropPart.TopRight,CropPart.BottomLeft,CropPart.BottomRight];
    double scale=1,ox,oy;bool fit=true,down,pan;Point last,anchor,pointer;Int32Rect start;
    CropPart handle=CropPart.None,hot=CropPart.None;
    WriteableBitmap? overlay;
    static readonly Pen White=new(Brushes.White,1.25),Black=new(Brushes.Black,2.5);
    internal double Zoom=>scale*VisualTreeHelper.GetDpi(this).DpiScaleX;
    internal Surface(){
        ClipToBounds=true;Focusable=true;SizeChanged+=(_,_)=>{if(fit)Fit();else InvalidateVisual();};
        MouseWheel+=(_,e)=>{HandleWheel(e.GetPosition(this),e.Delta,Keyboard.Modifiers);e.Handled=true;};
        MouseDown+=OnDown;MouseMove+=OnMove;MouseUp+=OnUp;
        MouseLeave+=(_,_)=>{hot=CropPart.None;InvalidateVisual();};
        LostMouseCapture+=(_,_)=>{down=false;InvalidateVisual();};
    }
    internal void Reset(BitmapSource? src){Source=src;Preview=null;Comparison=null;SetMask(null);ResetCrop();Fit();}
    internal void ResetCrop(){if(Source!=null)Crop=Pixels.All(Source);InvalidateVisual();}
    internal void SetMask(Mask? value){Mask=value;overlay=null;InvalidateVisual();}
    internal void RefreshMask(Int32Rect? rect=null){
        if(Mask==null)return;
        overlay??=new WriteableBitmap(Mask.W,Mask.H,96,96,PixelFormats.Bgra32,null);
        var r=rect??new Int32Rect(0,0,Mask.W,Mask.H);if(r.IsEmpty)return;
        var raw=new byte[checked(r.Width*r.Height*4)];
        for(int y=0;y<r.Height;y++)for(int x=0;x<r.Width;x++){int i=4*(y*r.Width+x);raw[i]=202;raw[i+1]=205;raw[i+2]=33;raw[i+3]=Mask.Data[(y+r.Y)*Mask.W+r.X+x];}
        overlay.WritePixels(r,raw,r.Width*4,0);InvalidateVisual();
    }
    internal void Fit(){
        fit=true;if(Source!=null&&ActualWidth>0&&ActualHeight>0){double inset=Tool==Tool.Crop?GripReach+2:8;
            scale=Math.Min((ActualWidth-2*inset)/Source.PixelWidth,(ActualHeight-2*inset)/Source.PixelHeight);scale=Math.Max(.0001,scale);
            ox=(ActualWidth-Source.PixelWidth*scale)/2;oy=(ActualHeight-Source.PixelHeight*scale)/2;}InvalidateVisual();ViewChanged?.Invoke();}
    protected override void OnDpiChanged(DpiScale oldDpi,DpiScale newDpi){
        base.OnDpiChanged(oldDpi,newDpi);if(fit)Fit();else ZoomAt(new(ActualWidth/2,ActualHeight/2),oldDpi.DpiScaleX/newDpi.DpiScaleX);
    }
    internal void ActualPixels()=>ZoomAt(new(ActualWidth/2,ActualHeight/2),1/Zoom);
    internal void HandleWheel(Point position,int delta,ModifierKeys modifiers){
        pointer=position;
        if(Mask!=null && Tool is (Tool.Erase or Tool.Blur or Tool.Mosaic or Tool.Background) && modifiers.HasFlag(ModifierKeys.Control)){
            const int unitsPerPixel=120/4;
            long units=(long)delta+brushWheelRemainder;
            int size=(int)Math.Clamp(BrushSize+units/unitsPerPixel,1L,512L);
            brushWheelRemainder=(size==1 && units<0 || size==512 && units>0)?0:(int)(units%unitsPerPixel);
            if(size!=BrushSize)BrushSizeRequested?.Invoke(size);
            return;
        }
        brushWheelRemainder=0;
        ZoomAt(position,Math.Pow(1.16,delta/120d));
    }
    internal void ZoomAt(Point p,double factor){if(Source==null)return;fit=false;var a=ToPixel(p);scale=Math.Clamp(scale*factor,.005,64);ox=p.X-a.X*scale;oy=p.Y-a.Y*scale;InvalidateVisual();ViewChanged?.Invoke();}
    Point ToPixel(Point p)=>new((p.X-ox)/scale,(p.Y-oy)/scale);
    internal void SetCropSize(int w,int h){if(Source==null)return;w=Math.Clamp(w,1,Source.PixelWidth);h=Math.Clamp(h,1,Source.PixelHeight);
        Crop=new(Math.Clamp(Crop.X+(Crop.Width-w)/2,0,Source.PixelWidth-w),Math.Clamp(Crop.Y+(Crop.Height-h)/2,0,Source.PixelHeight-h),w,h);InvalidateVisual();ViewChanged?.Invoke();}
    Rect Display(Int32Rect r)=>new(ox+r.X*scale,oy+r.Y*scale,r.Width*scale,r.Height*scale);
    internal Rect CropBounds=>Display(Crop);
    static Point Corner(Rect r,CropPart part)=>part switch{
        CropPart.TopLeft=>r.TopLeft,CropPart.TopRight=>r.TopRight,CropPart.BottomLeft=>r.BottomLeft,CropPart.BottomRight=>r.BottomRight,
        _=>throw new ArgumentOutOfRangeException(nameof(part))
    };
    CropPart HitCrop(Point p){
        if(Source==null||Crop.IsEmpty)return CropPart.None;
        var r=CropBounds;
        // Keep a small move target between the grips when the selection is zoomed out.
        if(Math.Abs(p.X-(r.Left+r.Width/2))<Math.Min(7,r.Width/6) &&
           Math.Abs(p.Y-(r.Top+r.Height/2))<Math.Min(7,r.Height/6))return CropPart.Move;
        var nearest=CropPart.None;double best=double.PositiveInfinity;
        foreach(var part in Corners){
            var delta=p-Corner(r,part);
            if(Math.Abs(delta.X)>GripReach||Math.Abs(delta.Y)>GripReach||delta.LengthSquared>=best)continue;
            best=delta.LengthSquared;nearest=part;
        }
        if(nearest!=CropPart.None)return nearest;
        if(r.Contains(p))return CropPart.Move;
        return Display(Pixels.All(Source)).Contains(p)?CropPart.Create:CropPart.None;
    }
    protected override void OnQueryCursor(QueryCursorEventArgs e){
        base.OnQueryCursor(e);
        if(Tool!=Tool.Crop||Source==null)return;
        var part=down?handle:HitCrop(e.GetPosition(this));
        e.Cursor=pan&&down?Cursors.Hand:part switch{
            CropPart.TopLeft or CropPart.BottomRight=>Cursors.SizeNWSE,
            CropPart.TopRight or CropPart.BottomLeft=>Cursors.SizeNESW,
            CropPart.Move=>Cursors.SizeAll,CropPart.Create=>Cursors.Cross,_=>Cursors.Arrow};
        e.Handled=true;
    }
    internal bool BeginCropDrag(Point position){
        handle=HitCrop(position);start=Crop;anchor=ToPixel(position);
        return handle!=CropPart.None;
    }
    void OnDown(object sender,MouseButtonEventArgs e){
        if(Source==null)return;Focus();pointer=e.GetPosition(this);last=pointer;
        if(Tool==Tool.View && e.ChangedButton==MouseButton.Left && e.ClickCount==2){
            Fit();e.Handled=true;return;
        }
        pan=Tool==Tool.View||e.ChangedButton!=MouseButton.Left;
        if(!pan){
            if(Tool==Tool.Crop){if(!BeginCropDrag(pointer))return;}
            else if(!Display(Pixels.All(Source)).Contains(pointer))return;
        }
        down=true;CaptureMouse();e.Handled=true;
        if(!pan&&Tool!=Tool.Crop)Paint(ToPixel(pointer),ToPixel(pointer));
        InvalidateVisual();
    }
    void OnMove(object sender,MouseEventArgs e){
        pointer=e.GetPosition(this);if(!down){
            if(Tool==Tool.Crop){var part=HitCrop(pointer);if(part!=hot){hot=part;InvalidateVisual();}}
            else if(Tool!=Tool.View)InvalidateVisual();
            return;
        }
        if(pan){fit=false;ox+=pointer.X-last.X;oy+=pointer.Y-last.Y;}
        else if(Tool==Tool.Crop)DragCrop(pointer);
        else Paint(ToPixel(last),ToPixel(pointer));
        last=pointer;InvalidateVisual();
    }
    void OnUp(object sender,MouseButtonEventArgs e){if(!down)return;down=false;ReleaseMouseCapture();
        if(Tool==Tool.Crop)hot=HitCrop(e.GetPosition(this));else if(!pan)Stroke?.Invoke(true);
        InvalidateVisual();}
    void Paint(Point a,Point b){
        if(Source==null||Mask==null)return;double rad=BrushSize*.5;Mask.Line(a,b,rad,Subtract);
        int l=(int)Math.Clamp(Math.Floor(Math.Min(a.X,b.X)-rad),0,Mask.W),r=(int)Math.Clamp(Math.Ceiling(Math.Max(a.X,b.X)+rad+1),0,Mask.W);
        int t=(int)Math.Clamp(Math.Floor(Math.Min(a.Y,b.Y)-rad),0,Mask.H),bot=(int)Math.Clamp(Math.Ceiling(Math.Max(a.Y,b.Y)+rad+1),0,Mask.H);
        if(r>l&&bot>t)RefreshMask(new(l,t,r-l,bot-t));Stroke?.Invoke(false);
    }
    internal void DragCrop(Point position){
        if(Source==null)return;int w=Source.PixelWidth,h=Source.PixelHeight;
        var p=ToPixel(position);
        if(handle==CropPart.Move){Crop=new(Math.Clamp(start.X+(int)Math.Round(p.X-anchor.X),0,w-start.Width),Math.Clamp(start.Y+(int)Math.Round(p.Y-anchor.Y),0,h-start.Height),start.Width,start.Height);}
        else{
            if(handle==CropPart.None)return;
            var fixedPoint=anchor;
            if(handle!=CropPart.Create){
                var bounds=new Rect(start.X,start.Y,start.Width,start.Height);
                var corner=Corner(bounds,handle);
                fixedPoint=new Point(bounds.Left+bounds.Right-corner.X,bounds.Top+bounds.Bottom-corner.Y);
                p=corner+(p-anchor);
            }
            double fx=Math.Clamp(Math.Round(fixedPoint.X),0,w),fy=Math.Clamp(Math.Round(fixedPoint.Y),0,h);
            double dx=Math.Clamp(p.X,0,w)-fx,dy=Math.Clamp(p.Y,0,h)-fy;
            if(Ratio>0){double width=Math.Min(Math.Max(Math.Abs(dx),Math.Abs(dy)*Ratio),Math.Min(dx<0?fx:w-fx,(dy<0?fy:h-fy)*Ratio));dx=Math.CopySign(width,dx);dy=Math.CopySign(width/Ratio,dy);}
            int left=Math.Clamp((int)Math.Round(Math.Min(fx,fx+dx)),0,w-1),top=Math.Clamp((int)Math.Round(Math.Min(fy,fy+dy)),0,h-1);
            Crop=new(left,top,Math.Clamp((int)Math.Round(Math.Abs(dx)),1,w-left),Math.Clamp((int)Math.Round(Math.Abs(dy)),1,h-top));
        }
        ViewChanged?.Invoke();InvalidateVisual();
    }
    protected override void OnRender(DrawingContext dc){
        dc.DrawRectangle(Brushes.Transparent,null,new Rect(RenderSize));if(Source==null)return;
        var area=Display(Pixels.All(Source));
        if(Comparison is {} original){
            if(original.PixelWidth!=Source.PixelWidth||original.PixelHeight!=Source.PixelHeight){double k=Math.Min(ActualWidth/original.PixelWidth,ActualHeight/original.PixelHeight);double w=original.PixelWidth*k,h=original.PixelHeight*k;area=new((ActualWidth-w)/2,(ActualHeight-h)/2,w,h);}
            dc.DrawImage(original,area);return;
        }
        dc.DrawImage(Preview??Source,area);
        if(Tool==Tool.Crop&&!Crop.IsEmpty){
            var r=CropBounds;var outside=new CombinedGeometry(GeometryCombineMode.Exclude,new RectangleGeometry(area),new RectangleGeometry(r));
            dc.PushOpacity(.56);dc.DrawGeometry(Brushes.Black,null,outside);dc.Pop();dc.DrawRectangle(null,White,r);
            dc.PushOpacity(.65);for(int i=1;i<=2;i++){double x=r.X+r.Width*i/3,y=r.Y+r.Height*i/3;dc.DrawLine(White,new(x,r.Top),new(x,r.Bottom));dc.DrawLine(White,new(r.Left,y),new(r.Right,y));}dc.Pop();
            var active=down&&!pan?handle:hot;
            double radius=Math.Clamp(Math.Min(r.Width,r.Height)/5,2.5,7.5);
            foreach(var part in Corners){
                bool highlighted=part==active;double size=highlighted?radius+1.5:radius;
                var fill=highlighted?(TryFindResource("Accent") as Brush??Brushes.DeepSkyBlue):Brushes.White;
                dc.DrawEllipse(fill,Black,Corner(r,part),size,size);
            }
        }else if(Tool!=Tool.View){
            if(ShowMask&&overlay!=null){dc.PushOpacity(MaskOpacity);dc.DrawImage(overlay,area);dc.Pop();}
            if(IsMouseOver){var r=Math.Max(1,BrushSize*scale/2);dc.DrawEllipse(null,Black,pointer,r,r);dc.DrawEllipse(null,White,pointer,r,r);}
        }
    }
}

