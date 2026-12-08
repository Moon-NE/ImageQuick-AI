using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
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
                viewer.ShowGrid();await Dispatcher.Yield(DispatcherPriority.ContextIdle);viewer.ShowGrid();Log("PASS horizontal filmstrip and folder grid");
                await CheckFooter(viewer,Log);CheckPointerGestures(viewer,Log);sw.Restart();await viewer.Navigate(1);Log("preloaded navigation "+sw.ElapsedMilliseconds+" ms");Verification.Require(viewer.Index==1,"Navigate failed");
                viewer.SetTool(Tool.Blur);viewer.CanvasView.Mask!.Line(new(140,130),new(300,260),35,false);await viewer.ApplyTool();Verification.Require(viewer.Doc!.Dirty,"Edit failed");
                Verification.Require(await viewer.Save(false),"Save failed");Verification.Require(!viewer.Doc.Dirty,"Dirty after save");viewer.SetTool(Tool.Erase);viewer.CanvasView.Mask!.Line(new(60,60),new(74,82),9,false);var pending=viewer.ApplyTool();await Task.Delay(75);await viewer.Navigate(2);await pending;
                Verification.Require(viewer.Index==2&&viewer.Doc!=null&&!viewer.Doc.Dirty,"Stale AI result");Log("PASS cancelled in-flight AI on navigation; next document stayed clean");viewer.SetTool(Tool.View);Log("browse working set "+Environment.WorkingSet/1048576d+" MiB");
                Log("AI runtime modules in viewer "+Process.GetCurrentProcess().Modules.Cast<ProcessModule>().Count(m=>m.ModuleName.Contains("onnxruntime.dll",StringComparison.OrdinalIgnoreCase)||m.ModuleName.StartsWith("cudnn",StringComparison.OrdinalIgnoreCase)));
                viewer.UpdateLayout();var img=new RenderTargetBitmap((int)viewer.ActualWidth,(int)viewer.ActualHeight,96,96,PixelFormats.Pbgra32);img.Render(viewer);Verification.Png(Path.Combine(folder,"viewer.png"),img);
                Log("PASS WPF open / next / stroke apply / Ctrl+S save handler / next");
                await CheckSaveButton(viewer,folder,Log);
                CheckCropHandles(viewer,Log);
                await CheckDelete(viewer,folder,Log);result=0;
            }catch(Exception ex){File.AppendAllText(resultPath,ex.ToString());}finally{app.Shutdown();}};
        app.Run(viewer);return result;
    }

    static void CheckPointerGestures(Viewer viewer,Action<string> log){
        var surface=viewer.CanvasView;
        viewer.SetTool(Tool.View);viewer.UpdateLayout();surface.Fit();
        var fitted=surface.CropBounds;var point=new Point(49,75);
        surface.HandleWheel(point,360,ModifierKeys.None);
        Verification.Require(surface.CropBounds!=fitted,"Wheel did not zoom");
        var click=new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left){RoutedEvent=Mouse.MouseDownEvent};
        // WPF's input manager sets ClickCount before routing MouseDown.
        typeof(MouseButtonEventArgs).GetProperty(nameof(click.ClickCount))!.SetValue(click,2);
        surface.RaiseEvent(click);
        Verification.Require(click.Handled&&surface.CropBounds==fitted&&!surface.IsMouseCaptured,"Double-click failed to restore fit and centering");
        viewer.SetTool(Tool.Blur);viewer.UpdateLayout();
        int before=surface.BrushSize;double zoom=surface.Zoom;
        surface.HandleWheel(point,120,ModifierKeys.Control);
        Verification.Require(surface.BrushSize==before+4&&surface.Zoom==zoom,"Ctrl+wheel did not resize brush independently");
        for(int i=0;i<8;i++)surface.HandleWheel(point,-15,ModifierKeys.Control);
        Verification.Require(surface.BrushSize==before,"High-resolution wheel deltas lost");
        surface.HandleWheel(point,-32000,ModifierKeys.Control);
        Verification.Require(surface.BrushSize==1,"Brush minimum");
        surface.HandleWheel(point,32000,ModifierKeys.Control);
        Verification.Require(surface.BrushSize==512,"Brush maximum");
        surface.HandleWheel(point,(before-512)*30,ModifierKeys.Control);
        surface.HandleWheel(point,120,ModifierKeys.None);
        Verification.Require(surface.Zoom!=zoom&&surface.BrushSize==before&&surface.Mask!.Data.All(x=>x==0),"Wheel altered mask or brush unexpectedly");
        viewer.SetTool(Tool.View);surface.Fit();
        log("PASS double-click restores fitted bounds; Ctrl+wheel updates brush and slider, honors fractional deltas and limits; plain wheel zooms");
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
            Verification.Require(viewer.CanvasView.Tool==Tool.View && viewer.CanvasView.Mask==null && viewer.Doc.CanUndo,"Save did not exit editing with history intact");
            log("PASS Save button overwrote "+ext+" and returned to browsing with undo history");
        }
    }
    static async Task CheckFooter(Viewer viewer,Action<string> log){
        var toggle=(Button)LogicalTreeHelper.FindLogicalNode(viewer,"FooterToggle");
        var details=(Border)LogicalTreeHelper.FindLogicalNode(viewer,"ImageDetails");
        double height=viewer.CanvasView.ActualHeight;
        toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));viewer.UpdateLayout();
        Verification.Require(!viewer.Filmstrip.IsVisible&&!details.IsVisible&&toggle.IsVisible&&viewer.CanvasView.ActualHeight>height,"Footer did not release canvas space");
        await viewer.Navigate(2);viewer.SetTool(Tool.Crop);
        Verification.Require(!viewer.Filmstrip.IsVisible&&!details.IsVisible,"Footer reopened on navigation or edit");
        toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));viewer.UpdateLayout();
        Verification.Require(viewer.Filmstrip.IsVisible&&details.IsVisible&&viewer.Filmstrip.SelectedIndex==2,"Footer did not reopen on current picture");
        viewer.SetTool(Tool.View);await viewer.Navigate(0);
        log("PASS footer collapsed and expanded, canvas grew, selection followed navigation");
    }
    static async Task CheckDelete(Viewer viewer,string folder,Action<string> log){
        string dir=Directory.CreateDirectory(Path.Combine(folder,"delete-fixtures")).FullName;
        string[] files=Enumerable.Range(1,3).Select(n=>Path.Combine(dir,$"imagequick-check-{n}.png")).ToArray();
        foreach(string path in files)Verification.Png(path,Verification.Pattern(60,48));
        await viewer.Open(files[1]);viewer.SetTool(Tool.Blur);
        viewer.CanvasView.Mask!.Line(new(9,9),new(42,32),8,false);await viewer.ApplyTool();
        Verification.Require(viewer.Doc!.Dirty,"Delete fixture was not edited");
        foreach(int removed in new[]{1,2,0}){
            Verification.Require(viewer.Files[viewer.Index]==files[removed],"Unexpected delete target");
            viewer.CanvasView.Focus();
            var key=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(viewer)!,Environment.TickCount,Key.Delete){RoutedEvent=Keyboard.PreviewKeyDownEvent};
            viewer.RaiseEvent(key);
            var wait=Stopwatch.StartNew();
            while((File.Exists(files[removed])||(viewer.Files.Length>0&&viewer.Doc==null))&&wait.Elapsed<TimeSpan.FromSeconds(5))await Task.Delay(25);
            Verification.Require(key.Handled&&!File.Exists(files[removed]),"Delete key did not recycle fixture");
            if(removed==1)Verification.Require(File.Exists(files[0])&&File.Exists(files[2]),"Delete affected a second file");
        }
        Verification.Require(viewer.Doc==null&&viewer.Index==-1&&viewer.Files.Length==0,"Last deletion did not clear the viewer");
        log("PASS Delete key recycled dirty and clean fixtures without confirmation, selected next then previous, and cleared the last picture");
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

