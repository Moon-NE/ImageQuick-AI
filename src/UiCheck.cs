using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
namespace ImageQuick;
internal static class UiCheck
{
    internal static int Run(string folder){
        if(Directory.Exists(folder))folder=Path.Combine(folder,Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);var app=new Application();var opt=new Options{Backend=Backend.CPU,Preload=1};
        var viewer=new Viewer(opt);int result=1;var watch=Stopwatch.StartNew();var resultPath=Path.Combine(folder,"ui-check.txt");
        viewer.ContentRendered+=async (_,_)=>{if(File.Exists(resultPath))return;
            try{File.WriteAllText(resultPath,"WPF first render "+watch.ElapsedMilliseconds+" ms after Viewer construction\n");
                void Log(string s)=>File.AppendAllText(resultPath,s+"\n");Log("empty working set "+Environment.WorkingSet/1048576d+" MiB");var dir=Path.Combine(folder,"images");Directory.CreateDirectory(dir);
                for(int i=1;i<=3;i++)Verification.Png(Path.Combine(dir,i+".png"),Verification.Pattern(1532,1532));
                var sw=Stopwatch.StartNew();await viewer.Open(dir);Log("first image "+sw.ElapsedMilliseconds+" ms");await Task.Delay(450);viewer.UpdateLayout();var first=(System.Windows.Controls.ListBoxItem)viewer.Filmstrip.ItemContainerGenerator.ContainerFromIndex(0);var second=(System.Windows.Controls.ListBoxItem)viewer.Filmstrip.ItemContainerGenerator.ContainerFromIndex(1);
                var a=first.TranslatePoint(new Point(),viewer.Filmstrip);var b=second.TranslatePoint(new Point(),viewer.Filmstrip);Verification.Require(b.X>a.X&&Math.Abs(b.Y-a.Y)<2,"Filmstrip layout");
                viewer.ShowGrid();await Dispatcher.Yield(DispatcherPriority.ContextIdle);viewer.ShowGrid();Log("PASS horizontal filmstrip and folder grid");sw.Restart();await viewer.Navigate(1);Log("preloaded navigation "+sw.ElapsedMilliseconds+" ms");Verification.Require(viewer.Index==1,"Navigate failed");
                viewer.SetTool(Tool.Blur);viewer.CanvasView.Mask!.Line(new(140,130),new(300,260),35,false);await viewer.ApplyTool();Verification.Require(viewer.Doc!.Dirty,"Edit failed");
                Verification.Require(await viewer.Save(false),"Save failed");Verification.Require(!viewer.Doc.Dirty,"Dirty after save");viewer.SetTool(Tool.Erase);viewer.CanvasView.Mask!.Line(new(60,60),new(74,82),9,false);var pending=viewer.ApplyTool();await Task.Delay(75);await viewer.Navigate(2);await pending;
                Verification.Require(viewer.Index==2&&viewer.Doc!=null&&!viewer.Doc.Dirty,"Stale AI result");Log("PASS cancelled in-flight AI on navigation; next document stayed clean");viewer.SetTool(Tool.View);Log("browse working set "+Environment.WorkingSet/1048576d+" MiB");
                Log("AI runtime modules in viewer "+Process.GetCurrentProcess().Modules.Cast<ProcessModule>().Count(m=>m.ModuleName.Contains("onnxruntime.dll",StringComparison.OrdinalIgnoreCase)||m.ModuleName.StartsWith("cudnn",StringComparison.OrdinalIgnoreCase)));
                viewer.UpdateLayout();var img=new RenderTargetBitmap((int)viewer.ActualWidth,(int)viewer.ActualHeight,96,96,PixelFormats.Pbgra32);img.Render(viewer);Verification.Png(Path.Combine(folder,"viewer.png"),img);
                Log("PASS WPF open / next / stroke apply / Ctrl+S save handler / next");
                await CheckSaveButton(viewer,folder,Log);
                CheckCropHandles(viewer,Log);result=0;
            }catch(Exception ex){File.AppendAllText(resultPath,ex.ToString());}finally{app.Shutdown();}};
        app.Run(viewer);return result;
    }

    static async Task CheckSaveButton(Viewer viewer,string folder,Action<string> log){
        string dir=Directory.CreateDirectory(Path.Combine(folder,"overwrite")).FullName;
        string png=Path.Combine(dir,"image.png");
        Verification.Png(png,Verification.Pattern(96,64));
        var original=Codec.Read(png);
        var button=(Button)LogicalTreeHelper.FindLogicalNode(viewer,"SaveButton");
        foreach(string ext in new[]{"png","jpg","webp"}){
            string path=Path.ChangeExtension(png,ext);
            if(ext!="png")Codec.Save(original,original.Image,path,null,false,90);
            string before=Codec.Digest(path);
            await viewer.Open(path);
            viewer.SetTool(Tool.Blur);
            viewer.CanvasView.Mask!.Line(new(12,12),new(75,43),15,false);
            await viewer.ApplyTool();
            Verification.Require(viewer.Doc!.Dirty && button.IsEnabled,"Save button unavailable: "+ext);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var elapsed=Stopwatch.StartNew();
            while(viewer.Doc.Dirty && elapsed.Elapsed < TimeSpan.FromSeconds(10))await Task.Delay(25);
            var saved=Codec.Read(path);
            Verification.Require(!viewer.Doc.Dirty && saved.Format==ext && saved.Hash!=before,"Overwrite failed: "+ext);
            log("PASS Save button overwrote "+ext+" at the original path without confirmation");
        }
    }

    static void CheckCropHandles(Viewer viewer,Action<string> log){
        viewer.SetTool(Tool.Crop);viewer.UpdateLayout();
        var surface=viewer.CanvasView;
        var center=new Point(surface.ActualWidth/2,surface.ActualHeight/2);
        foreach(double zoom in new[]{1.0,0.2,1.6}){
            surface.Fit();surface.ZoomAt(center,zoom);
            foreach(bool left in new[]{true,false})foreach(bool top in new[]{true,false}){
                surface.ResetCrop();
                if(zoom>1)surface.SetCropSize(40,30);
                var start=surface.Crop;var bounds=surface.CropBounds;
                double scale=bounds.Width/start.Width;
                var press=new Point(left?bounds.Left-21:bounds.Right+21,top?bounds.Top-19:bounds.Bottom+19);
                Verification.Require(new Rect(surface.RenderSize).Contains(press),"Grip is clipped at this zoom");
                Verification.Require(surface.BeginCropDrag(press),"Grip outside crop missed");
                surface.DragCrop(press);
                Verification.Require(surface.Crop==start,"Corner jumped to pointer on grab");
                surface.DragCrop(press+new Vector((left?5:-5)*scale,(top?4:-4)*scale));
                var expected=new Int32Rect(start.X+(left?5:0),start.Y+(top?4:0),start.Width-5,start.Height-4);
                Verification.Require(surface.Crop==expected,"Wrong corner or opposite corner moved");
            }
        }
        log("PASS all four crop grips from outside, no initial jump, opposite corner fixed at 20%, 100% and 160% of fit");
        surface.Fit();surface.ZoomAt(center,0.2);surface.ResetCrop();surface.SetCropSize(8,8);
        var small=surface.Crop;var box=surface.CropBounds;double step=box.Width/small.Width;
        Verification.Require(box.Width<24 && box.Height<24,"Small crop fixture too large");
        var middle=new Point(box.Left+box.Width/2,box.Top+box.Height/2);
        Verification.Require(surface.BeginCropDrag(middle),"Small center missed");
        surface.DragCrop(middle+new Vector(step*3,step*2));
        Verification.Require(surface.Crop==new Int32Rect(small.X+3,small.Y+2,8,8),"Small crop center failed to move");
        var square=surface.Crop;box=surface.CropBounds;surface.Ratio=1;
        var near=box.BottomRight+new Vector(1,1);
        Verification.Require(surface.BeginCropDrag(near),"Overlapping bottom right grip missed");
        surface.DragCrop(near+new Vector(7*step,2*step));
        Verification.Require(surface.Crop==new Int32Rect(square.X,square.Y,15,15),"Nearest grip or locked ratio failed");
        surface.Ratio=0;
        log("PASS overlapping grips chose nearest corner, tiny center moved, 1:1 ratio preserved");
    }
}

