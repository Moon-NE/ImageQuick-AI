using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static ImageQuick.Ui;
namespace ImageQuick;
internal sealed partial class Viewer
{
    int cropAngle;
    bool HasPendingCrop=>CanvasView.Tool==Tool.Crop&&Doc!=null&&
        (cropAngle!=0||CanvasView.Crop!=Pixels.All(Doc.Current));
    Func<BitmapSource> CropOperation(){
        var source=Doc!.Current;
        var selection=CanvasView.Crop;
        int angle=cropAngle;
        return ()=>Pixels.Crop(Pixels.Straighten(source,angle),selection);
    }
    string ToolName(Tool t)=>t switch {
        Tool.Erase=>L("AI 修复","AI repair","AI 修復"),Tool.Blur=>L("局部模糊","Blur","部分ぼかし"),
        Tool.Background=>L("背景虚化","Background blur","背景ぼかし"),Tool.Mosaic=>L("马赛克","Mosaic","モザイク"),
        Tool.Crop=>L("裁剪","Crop","切り抜き"),_=>L("浏览","View","表示")};
    internal void SetTool(Tool t){
        if(Doc==null||saving||transitioning||closing)return;SelectTool(t);
    }
    void SelectTool(Tool t){
        CancelWork();editing=t!=Tool.View;grid=false;CanvasView.Tool=t;CanvasView.Preview=null;
        CanvasView.Subtract=false;
        CanvasView.SetMask(null);
        CanvasView.ShowMask=t!=Tool.Background;
        if(editing && t!=Tool.Crop)CanvasView.SetMask(new Mask(Doc!.Current.PixelWidth,Doc.Current.PixelHeight));
        CanvasView.ResetCrop();CanvasView.Ratio=0;cropAngle=0;Panel();Status();if(t==Tool.Background)_=Recognize();
    }
    void Panel(){
        parameters.Children.Clear();brush=null;cropInput=null;var t=CanvasView.Tool;if(t==Tool.View)return;
        var head=Text(ToolName(t),17);head.FontWeight=FontWeights.SemiBold;head.Margin=new(2,6,0,10);parameters.Children.Add(head);
        void Cmd(string label,Action action){var b=Button(label,"",action);b.SetResourceReference(BackgroundProperty,"Shell");parameters.Children.Add(b);}
        if(t==Tool.Crop){
            var ratios=new[]{"", "原图","1:1","3:2","2:3","4:3","3:4","16:9","9:16"};
            var ratioChoice=Choice(parameters,L("宽高比","Aspect ratio","縦横比"),[L("自由","Free","自由"),L("原始比例","Original","元の比率"),..ratios.Skip(2)],0,i=>{
                double ratio=i switch{0=>0,1=>Doc!.Current.PixelWidth/(double)Doc.Current.PixelHeight,_=>double.Parse(ratios[i].Split(':')[0])/double.Parse(ratios[i].Split(':')[1])};CropRatio(ratio);
            });
            var input=cropInput=new TextBox{Text=CanvasView.Crop.Width+" × "+CanvasView.Crop.Height,Margin=new(2,6,2,4),Padding=new(5)};
            var label=Text(L("自定义宽 × 高","Custom width × height","幅 × 高さ"));label.Margin=new(2,8,0,0);parameters.Children.Add(label);parameters.Children.Add(input);
            int[]? Dimensions(){var a=input.Text.Split(['×','x','X',':',' '],StringSplitOptions.RemoveEmptyEntries);if(a.Length==2&&int.TryParse(a[0],out int w)&&int.TryParse(a[1],out int h)&&w>0&&h>0)return [w,h];Message(L("请输入两个正整数。","Enter two positive integers.","正の整数を2つ入力してください。"));return null;}
            Cmd(L("设置像素尺寸","Set pixel dimensions","ピクセル数を指定"),()=>{if(Dimensions() is {} a){ratioChoice.SelectedIndex=0;CanvasView.Ratio=0;CanvasView.SetCropSize(a[0],a[1]);}});
            Cmd(L("设为自定义比例","Set custom ratio","指定の比率にする"),()=>{if(Dimensions() is {} a){ratioChoice.SelectedIndex=-1;CropRatio(a[0]/(double)a[1]);}});
            Slider(parameters,L("水平校正 (°)","Straighten (°)","傾き補正 (°)"),-30,30,cropAngle,n=>{cropAngle=n;StraightPreview(n);Status();}).Name="StraightenAngle";
            Cmd(L("应用裁剪","Apply crop","切り抜きを適用"),async()=>{if(!HasPendingCrop||working||transitioning||saving)return;await GeometryTask(CropOperation());});
            Cmd(L("重置裁剪","Reset crop","リセット"),()=>{CanvasView.ResetCrop();SetTool(Tool.Crop);});
        }else{
            brush=Slider(parameters,L("笔刷直径 (px)","Brush diameter (px)","ブラシ径 (px)"),1,512,CanvasView.BrushSize,n=>{CanvasView.BrushSize=n;CanvasView.InvalidateVisual();});
            if(t!=Tool.Erase && t!=Tool.Mosaic)Slider(parameters,L("模糊强度","Blur strength","ぼかしの強さ"),0,100,intensity,n=>{intensity=n;QueuePreview();});
            if(t==Tool.Mosaic)Slider(parameters,L("马赛克块 (px)","Block size (px)","ブロック (px)"),2,128,block,n=>{block=n;QueuePreview();});
            if(t==Tool.Erase)Slider(parameters,L("遮罩扩展 (px)","Mask expansion (px)","マスク拡張 (px)"),0,24,expand,n=>expand=n);
            Slider(parameters,L("羽化 (px)","Feather (px)","ぼかし境界 (px)"),0,32,feather,n=>{feather=n;QueuePreview();});
            Check(parameters,t==Tool.Background?L("从主体移除","Subtract foreground","前景から除く"):L("擦除遮罩","Subtract mask","マスクを消す"),CanvasView.Subtract,b=>CanvasView.Subtract=b);
            Check(parameters,L("显示遮罩","Show mask","マスクを表示"),CanvasView.ShowMask,b=>CanvasView.ShowMask=b);
            Slider(parameters,L("遮罩透明度 (%)","Mask opacity (%)","マスク不透明度 (%)"),5,95,(int)(CanvasView.MaskOpacity*100),n=>{CanvasView.MaskOpacity=n/100d;CanvasView.InvalidateVisual();});
            if(t!=Tool.Background)Check(parameters,L("松开鼠标时应用","Apply on release","マウスを離して適用"),opt.Auto,b=>{opt.Auto=b;StoreSettings();});
            else{
                Cmd(L("重新识别主体","Detect subject again","被写体を再検出"),async()=>await Recognize());
                Cmd(L("反转前景与背景","Invert mask","マスクを反転"),()=>{if(working||CanvasView.Mask is not {} m)return;for(int i=0;i<m.Data.Length;i++)m.Data[i]=(byte)(255-m.Data[i]);CanvasView.RefreshMask();QueuePreview();});
            }
            Cmd(L("应用","Apply","適用"),async()=>await ApplyTool());
            Cmd(L("清除遮罩","Clear mask","マスクをクリア"),()=>{if(working||CanvasView.Mask is not {} m)return;preview.Cancel();Array.Clear(m.Data);CanvasView.Preview=null;CanvasView.RefreshMask();if(t==Tool.Background)QueuePreview();});
            Cmd(L("取消处理","Cancel processing","処理を中止"),CancelWork);
        }
        Cmd(L("恢复打开时的原图","Restore original","元の画像に戻す"),()=>{if(Doc!=null&&!saving&&!working&&!transitioning){CancelWork();Doc.Restore();RefreshEdit();}});
        Cmd(L("返回浏览","Back to viewer","表示に戻る"),()=>SetTool(Tool.View));
    }
    void CropRatio(double ratio){CanvasView.Ratio=ratio;if(ratio<=0||Doc==null)return;int w=Doc.Current.PixelWidth,h=Doc.Current.PixelHeight;if(w/(double)h>ratio)w=(int)Math.Round(h*ratio);else h=(int)Math.Round(w/ratio);CanvasView.SetCropSize(w,h);}
    CancellationToken RestartPreview()
    {
        preview.Cancel();
        preview.Dispose();
        return (preview = new()).Token;
    }

    async void StraightPreview(int angle){
        var token=RestartPreview();if(Doc==null)return;var src=Doc.Current;try{await Task.Delay(80,token);var value=await Task.Run(()=>Pixels.Straighten(src,angle,token),token);if(!token.IsCancellationRequested){CanvasView.Preview=value;CanvasView.InvalidateVisual();}}catch(OperationCanceledException){}catch(Exception ex){if(!token.IsCancellationRequested)Message(ex.Message);}
    }
    void Stroke(bool released){if(working||saving||transitioning)return;if(released&&CanvasView.Tool!=Tool.Background&&opt.Auto)_=ApplyTool();else QueuePreview();}
    void CancelWork(){
        bool wasWorking=working;
        revision++;job.Cancel();preview.Cancel();working=false;
        CanvasView.IsHitTestVisible=true;CanvasView.Preview=null;CanvasView.InvalidateVisual();task.Text="";
        if(wasWorking)Status();
    }
    void RefreshEdit(){
        if(Doc==null)return;var t=CanvasView.Tool;var old=CanvasView.Source;CanvasView.Source=Doc.Current;CanvasView.Preview=null;
        if(old==null||old.PixelWidth!=Doc.Current.PixelWidth||old.PixelHeight!=Doc.Current.PixelHeight)CanvasView.Fit();
        if(t!=Tool.View&&t!=Tool.Crop)CanvasView.SetMask(new(Doc.Current.PixelWidth,Doc.Current.PixelHeight));
        cropAngle=0;CanvasView.Ratio=0;CanvasView.ResetCrop();CanvasView.InvalidateVisual();Status();if(t==Tool.Crop)Panel();
    }
    (long Ticket,CancellationToken Token) StartWork(){CancelWork();job.Dispose();working=true;CanvasView.IsHitTestVisible=false;task.Text=L("处理中…","Processing…","処理中…");Status();return (revision,(job=new()).Token);}
    void Finish(long ticket){if(ticket!=revision)return;working=false;CanvasView.IsHitTestVisible=true;task.Text="";Status();}
    async Task Recognize(){
        if(Doc==null||saving||transitioning||working)return;var (ticket,ct)=StartWork();var src=Doc.Current;
        try{var m=await Task.Run(()=>AiEdits.Segment(src,ai,opt,ct),ct);if(ticket!=revision)return;CanvasView.SetMask(m);CanvasView.RefreshMask();}
        catch(OperationCanceledException){return;}catch(Exception ex){if(ticket==revision)Message(ex.Message);return;}finally{Finish(ticket);}
        if(ticket==revision)QueuePreview();
    }
    internal async Task ApplyTool(){
        if(Doc==null||CanvasView.Mask is not {} mask||working||saving||transitioning)return;
        var (ticket,ct)=StartWork();var src=Doc.Current;var t=CanvasView.Tool;
        try{
            Patch? patch=t==Tool.Erase?await Task.Run(()=>AiEdits.Erase(src,mask,expand,feather,ai,opt,ct),ct):
                await Task.Run(()=>Effects.Blur(src,mask,intensity,block,feather,t==Tool.Mosaic,t==Tool.Background,ct),ct);
            if(ticket!=revision||patch==null)return;Doc.Patch(patch.Area,patch.Data);RefreshEdit();
            if(t==Tool.Background)SetTool(Tool.View);
        }catch(OperationCanceledException){}catch(Exception ex){if(ticket==revision)Message(ex.Message);}finally{Finish(ticket);}
    }
    async void QueuePreview(){
        var t=CanvasView.Tool;
        if(t is not (Tool.Background or Tool.Mosaic or Tool.Blur)||working||Doc==null||CanvasView.Mask is not {} m)return;
        var ct=RestartPreview();
        var src=Doc.Current;int strength=intensity,px=block,f=feather;
        try{
            await Task.Delay(85,ct);int w=m.W,h=m.H;double k=Math.Min(1,900d/Math.Max(w,h));
            int pw=Math.Max(1,(int)(w*k)),ph=Math.Max(1,(int)(h*k));var mask=new Mask(pw,ph);
            for(int y=0;y<ph;y++)for(int x=0;x<pw;x++)mask.Data[y*pw+x]=m.Data[(int)((long)y*h/ph)*w+(int)((long)x*w/pw)];
            var image=await Task.Run(()=>{
                BitmapSource small=k>=1?src:Pixels.Frozen(new TransformedBitmap(src,new ScaleTransform(pw/(double)w,ph/(double)h)));
                var patch=Effects.Blur(small,mask,strength,Math.Max(2,(int)(px*k)),(int)(f*k),t==Tool.Mosaic,t==Tool.Background,ct);
                return patch==null?small:Pixels.Write(small,patch.Area,patch.Data);
            },ct);if(!ct.IsCancellationRequested){CanvasView.Preview=image;CanvasView.InvalidateVisual();}
        }catch(OperationCanceledException){}catch(Exception ex){if(!ct.IsCancellationRequested)task.Text=ex.Message;}
    }
    async void Geometry(int turns,bool x=false,bool y=false){if(Doc==null||saving||working||transitioning)return;var src=Doc.Current;await GeometryTask(()=>Pixels.Turn(src,turns,x,y));}
    async Task GeometryTask(Func<BitmapSource> operation){
        var (ticket,ct)=StartWork();try{var result=await Task.Run(operation,ct);if(ticket==revision){Doc!.Replace(result);RefreshEdit();if(CanvasView.Tool==Tool.Background)SetTool(Tool.View);}}
        catch(OperationCanceledException){}catch(Exception ex){if(ticket==revision)Message(ex.Message);}finally{Finish(ticket);}
    }
}

