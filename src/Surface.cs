using System.Buffers;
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
            EndGesture();
            bool refit=fit && (tool==Tool.Crop || value==Tool.Crop);
            tool=value;hot=CropPart.None;brushWheelRemainder=0;
            if(refit)Fit();else InvalidateVisual();
        }
    }
    bool showMask = true;
    internal bool ShowMask {
        get => showMask;
        set {
            if (showMask == value) return;
            showMask = value;
            if (value) RefreshMask();
            else overlay = null;
            InvalidateVisual();
        }
    }
    internal bool Subtract;internal int BrushSize=48;internal double MaskOpacity=.42,Ratio;
    internal Int32Rect Crop;internal event Action<bool>? Stroke;internal event Action? ViewChanged;
    internal event Action<int>? BrushSizeRequested;
    internal event Action<Point>? PreviewMenuRequested;
    int brushWheelRemainder;
    enum CropPart { TopLeft,TopRight,BottomLeft,BottomRight,Left,Right,Top,Bottom,Move,Create,None }
    const double GripReach=24;
    const int RatioHintTolerancePercent=2;
    static readonly CropPart[] Grips=[CropPart.TopLeft,CropPart.TopRight,CropPart.BottomLeft,CropPart.BottomRight,CropPart.Left,CropPart.Right,CropPart.Top,CropPart.Bottom];
    static readonly (int Wide,int Short)[] CommonRatios=[(1,1),(5,4),(4,3),(3,2),(16,10),(16,9),(2,1),(21,9),(3,1)];
    double scale=1,ox,oy;bool fit=true,down,pan;Point last,anchor,pointer;Int32Rect start;
    MouseButton dragButton;
    bool waitingForContextClick;
    CropPart handle=CropPart.None,hot=CropPart.None;
    WriteableBitmap? overlay;
    static readonly Pen White=new(Brushes.White,1.25),Black=new(Brushes.Black,2.5);
    internal double Zoom=>scale*VisualTreeHelper.GetDpi(this).DpiScaleX;
    internal Surface(){
        ClipToBounds=true;Focusable=true;SizeChanged+=(_,_)=>{if(fit)Fit();else InvalidateVisual();};
        MouseWheel+=(_,e)=>{HandleWheel(e.GetPosition(this),e.Delta,Keyboard.Modifiers);e.Handled=true;};
        MouseDown+=OnDown;MouseMove+=OnMove;MouseUp+=OnUp;
        MouseLeave+=(_,_)=>{if(waitingForContextClick)EndGesture();hot=CropPart.None;InvalidateVisual();};
        LostMouseCapture+=(_,_)=>{down=false;pan=false;hot=CropPart.None;InvalidateVisual();};
    }
    internal void EndGesture(){
        down=false;pan=false;waitingForContextClick=false;hot=handle=CropPart.None;
        if(IsMouseCaptured)ReleaseMouseCapture();
        InvalidateVisual();
    }
    internal void Reset(BitmapSource? src){EndGesture();Source=src;Preview=null;Comparison=null;SetMask(null);ResetCrop();Fit();}
    internal void ResetCrop(){if(Source!=null)Crop=Pixels.All(Source);InvalidateVisual();}
    internal void SetMask(Mask? value){Mask=value;overlay=null;InvalidateVisual();}
    internal void RefreshMask(Int32Rect? rect = null)
    {
        if (Mask == null || !ShowMask) return;
        var r = rect ?? new Int32Rect(0, 0, Mask.W, Mask.H);
        if (r.IsEmpty) return;
        overlay ??= new WriteableBitmap(Mask.W, Mask.H, 96, 96, PixelFormats.Bgra32, null);
        int stride = checked(r.Width * 4);
        int rows = Math.Clamp(65536 / stride, 1, r.Height);
        var raw = ArrayPool<byte>.Shared.Rent(stride * rows);
        try {
            for (int start = 0; start < r.Height; start += rows) {
                int count = Math.Min(rows, r.Height - start);
                for (int y = 0; y < count; y++) {
                    int source = (r.Y + start + y) * Mask.W + r.X;
                    for (int x = 0; x < r.Width; x++) {
                        int i = y * stride + x * 4;
                        raw[i] = 202; raw[i+1] = 205; raw[i+2] = 33; raw[i+3] = Mask.Data[source + x];
                    }
                }
                overlay.WritePixels(new Int32Rect(r.X, r.Y + start, r.Width, count), raw, stride, 0);
            }
        } finally { ArrayPool<byte>.Shared.Return(raw); }
        InvalidateVisual();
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
    static Point GripPosition(Rect r,CropPart part)=>part switch{
        CropPart.TopLeft=>r.TopLeft,CropPart.TopRight=>r.TopRight,CropPart.BottomLeft=>r.BottomLeft,CropPart.BottomRight=>r.BottomRight,
        CropPart.Left=>new(r.Left,r.Top+r.Height/2),CropPart.Right=>new(r.Right,r.Top+r.Height/2),
        CropPart.Top=>new(r.Left+r.Width/2,r.Top),CropPart.Bottom=>new(r.Left+r.Width/2,r.Bottom),
        _=>throw new ArgumentOutOfRangeException(nameof(part))
    };
    CropPart HitCrop(Point p){
        if(Source==null||Crop.IsEmpty)return CropPart.None;
        var r=CropBounds;
        // Keep a small move target between the grips when the selection is zoomed out.
        if(Math.Abs(p.X-(r.Left+r.Width/2))<Math.Min(7,r.Width/6) &&
           Math.Abs(p.Y-(r.Top+r.Height/2))<Math.Min(7,r.Height/6))return CropPart.Move;
        var nearest=CropPart.None;double best=double.PositiveInfinity;
        foreach(var part in Grips){
            var delta=p-GripPosition(r,part);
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
            CropPart.Top or CropPart.Bottom=>Cursors.SizeNS,CropPart.Left or CropPart.Right=>Cursors.SizeWE,
            CropPart.Move=>Cursors.SizeAll,CropPart.Create=>Cursors.Cross,_=>Cursors.Arrow};
        e.Handled=true;
    }
    internal bool BeginCropDrag(Point position){
        handle=HitCrop(position);start=Crop;anchor=ToPixel(position);
        return handle!=CropPart.None;
    }
    void OnDown(object sender,MouseButtonEventArgs e){
        if(Source==null||down||e.ChangedButton is not (MouseButton.Left or MouseButton.Middle or MouseButton.Right))return;Focus();pointer=e.GetPosition(this);last=pointer;
        if(Tool==Tool.View && e.ChangedButton==MouseButton.Left && e.ClickCount==2){
            Fit();e.Handled=true;return;
        }
        pan=Tool==Tool.View||e.ChangedButton!=MouseButton.Left;
        waitingForContextClick=Tool==Tool.View && e.ChangedButton==MouseButton.Right;
        if(!pan){
            if(Tool==Tool.Crop){if(!BeginCropDrag(pointer))return;}
            else if(!Display(Pixels.All(Source)).Contains(pointer))return;
        }
        dragButton=e.ChangedButton;down=waitingForContextClick||CaptureMouse();if(!down)return;e.Handled=true;
        if(!pan&&Tool!=Tool.Crop)Paint(ToPixel(pointer),ToPixel(pointer));
        InvalidateVisual();
    }
    void OnMove(object sender,MouseEventArgs e){
        if(down && (dragButton switch {MouseButton.Left=>e.LeftButton,MouseButton.Middle=>e.MiddleButton,_=>e.RightButton})==MouseButtonState.Released)EndGesture();
        pointer=e.GetPosition(this);if(!down){
            if(Tool==Tool.Crop){var part=HitCrop(pointer);if(part!=hot){hot=part;InvalidateVisual();}}
            else if(Tool!=Tool.View)InvalidateVisual();
            return;
        }
        if(waitingForContextClick){
            if(Math.Abs(pointer.X-last.X)<SystemParameters.MinimumHorizontalDragDistance &&
               Math.Abs(pointer.Y-last.Y)<SystemParameters.MinimumVerticalDragDistance)return;
            waitingForContextClick=false;
            if(!CaptureMouse()){EndGesture();return;}
        }
        if(pan){fit=false;ox+=pointer.X-last.X;oy+=pointer.Y-last.Y;}
        else if(Tool==Tool.Crop)DragCrop(pointer);
        else Paint(ToPixel(last),ToPixel(pointer));
        last=pointer;InvalidateVisual();
    }
    void OnUp(object sender,MouseButtonEventArgs e){if(!down||e.ChangedButton!=dragButton)return;
        bool openMenu=dragButton==MouseButton.Right && waitingForContextClick;
        if(dragButton==MouseButton.Right)e.Handled=true;
        var release=e.GetPosition(this);
        bool paint=!pan && Tool!=Tool.Crop;
        if(!pan&&Tool==Tool.Crop)DragCrop(e.GetPosition(this));
        EndGesture();
        if(openMenu)PreviewMenuRequested?.Invoke(release);
        if(Tool==Tool.Crop)hot=HitCrop(e.GetPosition(this));else if(paint)Stroke?.Invoke(true);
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
        if(handle==CropPart.None)return;
        if(p==anchor)Crop=start;
        else if(handle==CropPart.Move){Crop=new(Math.Clamp(start.X+(int)Math.Round(p.X-anchor.X),0,w-start.Width),Math.Clamp(start.Y+(int)Math.Round(p.Y-anchor.Y),0,h-start.Height),start.Width,start.Height);}
        else if(handle is CropPart.Left or CropPart.Right or CropPart.Top or CropPart.Bottom){
            bool horizontal=handle is CropPart.Left or CropPart.Right;
            bool leading=handle is CropPart.Left or CropPart.Top;
            int origin=horizontal?start.X:start.Y,span=horizontal?start.Width:start.Height,limit=horizontal?w:h;
            int crossOrigin=horizontal?start.Y:start.X,crossSpan=horizontal?start.Height:start.Width,crossLimit=horizontal?h:w;
            double delta=horizontal?p.X-anchor.X:p.Y-anchor.Y;
            int fixedEdge=leading?origin+span:origin;
            double maxSpan=leading?fixedEdge:limit-fixedEdge;
            double crossCenter=crossOrigin+crossSpan/2d;
            double axisRatio=horizontal?Ratio:1/Ratio;
            if(Ratio>0)maxSpan=Math.Min(maxSpan,2*Math.Min(crossCenter,crossLimit-crossCenter)*axisRatio);
            span=Math.Clamp((int)Math.Round(span+(leading?-delta:delta)),1,Math.Max(1,(int)Math.Floor(maxSpan+1e-8)));
            origin=leading?fixedEdge-span:fixedEdge;
            if(Ratio>0){
                crossSpan=Math.Clamp((int)Math.Round(span/axisRatio),1,crossLimit);
                crossOrigin=Math.Clamp((int)Math.Round(crossCenter-crossSpan/2d),0,crossLimit-crossSpan);
            }
            Crop=horizontal?new(origin,crossOrigin,span,crossSpan):new(crossOrigin,origin,crossSpan,span);
        }else{
            var fixedPoint=anchor;
            if(handle!=CropPart.Create){
                var bounds=new Rect(start.X,start.Y,start.Width,start.Height);
                var corner=GripPosition(bounds,handle);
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
    internal static string? RatioLabel(Int32Rect selection){
        bool portrait=selection.Height>selection.Width;
        int wide=Math.Max(selection.Width,selection.Height),shortSide=Math.Min(selection.Width,selection.Height);
        if(shortSide<=0)return null;
        foreach(var (w,h) in CommonRatios){
            long target=(long)shortSide*w;
            long difference=Math.Abs((long)wide*h-target);
            if(difference*100>target*RatioHintTolerancePercent)continue;
            string label=portrait?$"{h}:{w}":$"{w}:{h}";
            return difference==0?label:"≈ "+label;
        }
        return null;
    }
    void DrawRatio(DrawingContext dc,string label){
        var text=new FormattedText(label,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,
            new Typeface("Segoe UI"),14,Brushes.White,VisualTreeHelper.GetDpi(this).PixelsPerDip);
        double w=text.Width+16,h=text.Height+8;
        double x=pointer.X+16+w<=ActualWidth?pointer.X+16:pointer.X-16-w;
        double y=pointer.Y+18+h<=ActualHeight?pointer.Y+18:pointer.Y-12-h;
        var box=new Rect(Math.Clamp(x,0,Math.Max(0,ActualWidth-w)),Math.Clamp(y,0,Math.Max(0,ActualHeight-h)),w,h);
        dc.DrawRoundedRectangle(Brushes.Black,null,box,4,4);dc.DrawText(text,new(box.Left+8,box.Top+4));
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
            foreach(var part in Grips){
                bool highlighted=part==active;double size=highlighted?radius+1.5:radius;
                var fill=highlighted?(TryFindResource("Accent") as Brush??Brushes.DeepSkyBlue):Brushes.White;
                dc.DrawEllipse(fill,Black,GripPosition(r,part),size,size);
            }
            if(down&&!pan&&RatioLabel(Crop) is string label)DrawRatio(dc,label);
        }else if(Tool!=Tool.View){
            if(ShowMask&&overlay!=null){dc.PushOpacity(MaskOpacity);dc.DrawImage(overlay,area);dc.Pop();}
            if(IsMouseOver){var r=Math.Max(1,BrushSize*scale/2);dc.DrawEllipse(null,Black,pointer,r,r);dc.DrawEllipse(null,White,pointer,r,r);}
        }
    }
}

