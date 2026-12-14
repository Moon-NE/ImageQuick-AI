using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
namespace ImageQuick;
internal static class UiCheck
{
    internal static int Run(string folder,bool previewClipboardOnly=false){
        if(Directory.Exists(folder))folder=Path.Combine(folder,Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);var app=new Application();var opt=new Options{Backend=Backend.CPU,Preload=1};
        var viewer=new Viewer(opt);int result=1;var watch=Stopwatch.StartNew();var resultPath=Path.Combine(folder,"ui-check.txt");
        viewer.ContentRendered+=async (_,_)=>{if(File.Exists(resultPath))return;
            try{File.WriteAllText(resultPath,"WPF first render "+watch.ElapsedMilliseconds+" ms after Viewer construction\n");
                void Log(string s)=>File.AppendAllText(resultPath,s+"\n");Log("empty working set "+Environment.WorkingSet/1048576d+" MiB");var dir=Path.Combine(folder,"images");Directory.CreateDirectory(dir);
                for(int i=1;i<=3;i++)Verification.Png(Path.Combine(dir,i+".png"),Verification.Pattern(1532,1532));
                var sw=Stopwatch.StartNew();await viewer.Open(dir);Log("first image "+sw.ElapsedMilliseconds+" ms");await Task.Delay(450);viewer.UpdateLayout();var first=(System.Windows.Controls.ListBoxItem)viewer.Filmstrip.ItemContainerGenerator.ContainerFromIndex(0);var second=(System.Windows.Controls.ListBoxItem)viewer.Filmstrip.ItemContainerGenerator.ContainerFromIndex(1);
                var a=first.TranslatePoint(new Point(),viewer.Filmstrip);var b=second.TranslatePoint(new Point(),viewer.Filmstrip);Verification.Require(b.X>a.X&&Math.Abs(b.Y-a.Y)<2,"Filmstrip layout");
                if(previewClipboardOnly){await CheckPreviewMenu(viewer,folder,true,Log);result=0;return;}
                viewer.ShowGrid();await Dispatcher.Yield(DispatcherPriority.ContextIdle);viewer.ShowGrid();Log("PASS horizontal filmstrip and folder grid");
                await CheckMenuBar(viewer,Log);CheckReleaseVersions(Log);
                await CheckPreviewMenu(viewer,folder,false,Log);
                await CheckFooter(viewer,Log);CheckPointerGestures(viewer,Log);sw.Restart();await viewer.Navigate(1);Log("preloaded navigation "+sw.ElapsedMilliseconds+" ms");Verification.Require(viewer.Index==1,"Navigate failed");
                viewer.SetTool(Tool.Blur);viewer.CanvasView.Mask!.Line(new(140,130),new(300,260),35,false);await viewer.ApplyTool();Verification.Require(viewer.Doc!.Dirty,"Edit failed");
                Verification.Require(await viewer.Save(false),"Save failed");Verification.Require(!viewer.Doc.Dirty,"Dirty after save");viewer.SetTool(Tool.Erase);viewer.CanvasView.Mask!.Line(new(60,60),new(74,82),9,false);var pending=viewer.ApplyTool();await Task.Delay(75);await viewer.Navigate(2);await pending;
                Verification.Require(viewer.Index==2&&viewer.Doc!=null&&!viewer.Doc.Dirty,"Stale AI result");Log("PASS cancelled in-flight AI on navigation; next document stayed clean");viewer.SetTool(Tool.View);Log("browse working set "+Environment.WorkingSet/1048576d+" MiB");
                Log("AI runtime modules in viewer "+Process.GetCurrentProcess().Modules.Cast<ProcessModule>().Count(m=>m.ModuleName.Contains("onnxruntime.dll",StringComparison.OrdinalIgnoreCase)||m.ModuleName.StartsWith("cudnn",StringComparison.OrdinalIgnoreCase)));
                viewer.UpdateLayout();var img=new RenderTargetBitmap((int)viewer.ActualWidth,(int)viewer.ActualHeight,96,96,PixelFormats.Pbgra32);img.Render(viewer);Verification.Png(Path.Combine(folder,"viewer.png"),img);
                Log("PASS WPF open / next / stroke apply / Ctrl+S save handler / next");
                await CheckSaveButton(viewer,folder,Log);
                CheckCropHandles(viewer,Log);
                await CheckCropSave(viewer,folder,Log);
                await CheckNavigation(viewer,opt,folder,Log);
                await CheckDelete(viewer,folder,Log);result=0;
            }catch(Exception ex){File.AppendAllText(resultPath,ex.ToString());}finally{app.Shutdown();}};
        app.Run(viewer);return result;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern IntPtr SendMessage(IntPtr hwnd,int message,IntPtr wParam,IntPtr lParam);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool GetKeyboardState(byte[] state);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool SetKeyboardState(byte[] state);

    static async Task CheckPreviewMenu(Viewer viewer,string folder,bool checkClipboard,Action<string> log){
        var surface=viewer.CanvasView;
        var screen=surface.PointToScreen(new Point(surface.ActualWidth/2,surface.ActualHeight/2));
        var hit=viewer.InputHitTest(viewer.PointFromScreen(screen));
        Verification.Require(hit==surface,"Preview surface hit test");
        var rightDown=new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Right){RoutedEvent=Mouse.MouseDownEvent};
        var rightUp=new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Right){RoutedEvent=Mouse.MouseUpEvent};
        var menu=surface.ContextMenu!;
        surface.RaiseEvent(rightDown);
        Verification.Require(rightDown.Handled,"Right button down ignored");
        surface.RaiseEvent(rightUp);
        Verification.Require(rightUp.Handled,"Right button up ignored");
        Verification.Require(menu.IsOpen,"Right-click did not open preview menu");
        var items=menu.Items.OfType<MenuItem>().ToArray();
        Verification.Require(items.Length==8 && items.Take(3).All(i=>Equals(i.Tag,"QuickAction")) && items[^1].Items.Count==2,"Preview menu layout or command count");
        menu.UpdateLayout();
        var snapshot=new RenderTargetBitmap((int)Math.Ceiling(menu.ActualWidth),(int)Math.Ceiling(menu.ActualHeight),96,96,PixelFormats.Pbgra32);
        snapshot.Render(menu);
        Verification.Png(Path.Combine(folder,"preview-menu.png"),snapshot);
        items[4].IsSubmenuOpen=true;
        await Dispatcher.Yield(DispatcherPriority.ContextIdle);
        Verification.Require(items[4].Items.Count>=1,"Missing Windows app picker");
        items[4].IsSubmenuOpen=false;
        menu.IsOpen=false;
        foreach(bool high in new[]{false,true}){
            var src=Verification.Pattern(53,37,high);
            var scaled=Viewer.ResizePixels(src,29,17);
            Verification.Require(scaled.PixelWidth==29 && scaled.PixelHeight==17 && scaled.Format==src.Format,"Resize dimensions or bit depth");
        }
        log("PASS right-click menu, quick actions, Windows open-with submenu, lock screen/background choices and resizing 8/16-bit images");
        if(!checkClipboard)return;
        surface.Focus();
        void Shortcut(bool shift){
            var original=new byte[256];
            Verification.Require(GetKeyboardState(original),"Read keyboard state");
            var pressed=(byte[])original.Clone();
            pressed[0x11]=pressed[0xA2]=0x80;
            pressed[0x10]=pressed[0xA0]=shift?(byte)0x80:(byte)0;
            try{
                Verification.Require(SetKeyboardState(pressed),"Set keyboard modifiers");
                var key=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(surface)!,Environment.TickCount,Key.C){RoutedEvent=Keyboard.PreviewKeyDownEvent};
                surface.RaiseEvent(key);
                Verification.Require(key.Handled,"Copy shortcut ignored");
            }finally{SetKeyboardState(original);}
        }
        Shortcut(true);
        Verification.Require(Clipboard.GetText()==viewer.Files[viewer.Index],"Ctrl+Shift+C path");
        Shortcut(false);
        var elapsed=Stopwatch.StartNew();
        while(!Clipboard.ContainsData("PNG") && elapsed.Elapsed<TimeSpan.FromSeconds(12))await Task.Delay(25);
        using var png=Clipboard.GetData("PNG") as MemoryStream;
        Verification.Require(png!=null && Clipboard.GetImage() is {} bitmap && bitmap.PixelWidth==viewer.Doc!.Current.PixelWidth,"Missing standard clipboard image or PNG");
        var decoded=BitmapDecoder.Create(png!,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad).Frames[0];
        Verification.Require(Codec.EqualPixels(viewer.Doc!.Current,decoded),"Ctrl+C changed pixels or transparency");
        log("PASS Ctrl+Shift+C clipboard text and Ctrl+C persistent clipboard PNG and bitmap, full-resolution pixels including alpha");
    }

    static async Task CheckMenuBar(Viewer viewer,Action<string> log){
        var handle=new WindowInteropHelper(viewer).Handle;
        var bar=(Border)LogicalTreeHelper.FindLogicalNode(viewer,"MenuBar");
        var repair=(Button)LogicalTreeHelper.FindLogicalNode(viewer,"RepairButton");
        var crop=(Button)LogicalTreeHelper.FindLogicalNode(viewer,"CropButton");
        IntPtr Coords(Visual visual,Point point){
            var screen=visual.PointToScreen(point);
            return new IntPtr(((int)screen.Y<<16)|((int)screen.X&0xffff));
        }
        var brandPoint=new Point(20,bar.ActualHeight/2);
        var caption=Coords(bar,brandPoint);
        Verification.Require(SendMessage(handle,0x84,IntPtr.Zero,caption)==2,"Menu bar did not hit native caption");
        var initial=viewer.WindowState;
        SendMessage(handle,0xA3,new IntPtr(2),caption);
        await Dispatcher.Yield(DispatcherPriority.ContextIdle);
        Verification.Require(viewer.WindowState==WindowState.Maximized,"Caption double-click did not maximize");
        SendMessage(handle,0xA3,new IntPtr(2),Coords(bar,brandPoint));
        await Dispatcher.Yield(DispatcherPriority.ContextIdle);
        Verification.Require(viewer.WindowState==initial,"Caption double-click did not restore");
        double width=viewer.Width;viewer.Width=viewer.MinWidth;viewer.UpdateLayout();
        foreach(var button in new[]{repair,crop}){
            var point=Coords(button,new(button.ActualWidth/2,button.ActualHeight/2));
            Verification.Require(SendMessage(handle,0x84,IntPtr.Zero,point)==1,"Toolbar button captured by window caption");
            var hit=viewer.InputHitTest(viewer.PointFromScreen(button.PointToScreen(new Point(button.ActualWidth/2,button.ActualHeight/2))));
            Verification.Require(hit is Visual v&&button.IsAncestorOf(v),"Shortcut clipped at minimum width");
        }
        repair.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Verification.Require(viewer.CanvasView.Tool==Tool.Erase,"Repair shortcut");
        viewer.SetTool(Tool.View);crop.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Verification.Require(viewer.CanvasView.Tool==Tool.Crop,"Crop shortcut");
        viewer.SetTool(Tool.View);viewer.Width=width;viewer.UpdateLayout();
        log("PASS native caption hit test, double-click maximize/restore, clickable repair and crop at minimum window width");
    }

    static void CheckReleaseVersions(Action<string> log)
    {
        const string full = "ImageQuickAI-win-x64.zip";
        const string shared = "ImageQuickAI-update-v1.0.0-v1.3.0-to-v1.10.0-win-x64.zip";
        const string single = "ImageQuickAI-update-v1.3.0-to-v1.10.0-win-x64.zip";
        object Asset(string name, long size = 100, string state = "uploaded", string? digest = null) =>
            new { name, size, state, digest = digest ?? "sha256:" + new string('a', 64), browser_download_url = "https://invalid.example/" };
        ReleaseInfo Release(string tag, params object[] assets) =>
            Updates.Parse(System.Text.Json.JsonSerializer.SerializeToElement(new { tag_name = tag, assets }), new Version(1, 3, 0));
        var next = Release("v1.10.0", Asset(full, 10), Asset(shared));
        Verification.Require(next.Version > new Version(1, 9, 9) && next.Package is { Overlay: true } &&
            next.Package.Url == Updates.ReleasesUrl + "/download/v1.10.0/" + shared, "Compatible overlay before full package");
        var smaller = Release("v1.10.0", Asset(shared), Asset(single, 50), Asset(full));
        Verification.Require(smaller.Package?.Size == 50, "Smallest compatible package");
        var fallback = Release("v1.10.0", Asset(single.Replace("v1.3.0", "v11.3.0")), Asset(single.Replace("v1.10.0", "v2.0.0")),
            Asset(single, state: "open"), Asset(single, digest: "invalid"), Asset(full));
        Verification.Require(fallback.Package is { Overlay: false }, "Source, destination, digest and upload checks");
        var same = Release("v1.10.0.0", Asset("../" + full), Asset("source.zip"), Asset(full, 0));
        Verification.Require(same.Version == next.Version && same.Package == null, "Invalid package or numeric comparison");
        Verification.Require(Release("v1.0.0").Version < next.Version, "Older release");
        log("PASS numeric versions, compatible overlay priority, size, full fallback and invalid metadata");
    }

    static async Task CheckCropSave(Viewer viewer,string folder,Action<string> log){
        var path=Path.Combine(Directory.CreateDirectory(Path.Combine(folder,"direct-crop")).FullName,"source.png");
        Verification.Png(path,Verification.Pattern(120,80));
        await viewer.Open(path);
        var surface=viewer.CanvasView;
        var save=(Button)LogicalTreeHelper.FindLogicalNode(viewer,"SaveButton");
        var crop=(Button)LogicalTreeHelper.FindLogicalNode(viewer,"CropButton");
        crop.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Verification.Require(!save.IsEnabled,"Untouched crop enabled save");
        surface.SetCropSize(72,45);
        crop.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        viewer.UpdateLayout();
        var panelSlider=(Slider)LogicalTreeHelper.FindLogicalNode(viewer,"StraightenAngle");
        panelSlider.Value=6;
        var before=viewer.Doc!.Current;
        var expected=Pixels.Crop(Pixels.Straighten(before,6),surface.Crop);
        Verification.Require(save.IsEnabled&&!viewer.Doc.Dirty&&surface.Crop.Width==72,"Pending crop did not enable Save or shortcut reset selection");
        save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var elapsed=Stopwatch.StartNew();
        while(surface.Tool==Tool.Crop&&elapsed.Elapsed<TimeSpan.FromSeconds(10))await Task.Delay(20);
        Verification.Require(surface.Tool==Tool.View&&!viewer.Doc.Dirty&&Codec.EqualPixels(expected,Codec.Read(path).Image),"Direct crop save or straighten mismatch");
        viewer.Doc.Undo();
        Verification.Require(ReferenceEquals(before,viewer.Doc.Current)&&!viewer.Doc.CanUndo,"Direct crop should be one undo step");
        viewer.Doc.Redo();
        log("PASS Save button applied pending crop and straighten in one step; verified decoded PNG pixels and undo");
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
        surface.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left){RoutedEvent=Mouse.MouseDownEvent});
        Verification.Require(surface.IsMouseCaptured,"Pan did not capture mouse");
        typeof(Window).GetMethod("OnDeactivated",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.Invoke(viewer,[EventArgs.Empty]);
        Verification.Require(!surface.IsMouseCaptured,"Interrupted pan kept mouse capture after deactivation");
        log("PASS window deactivation during a pan releases the mouse for the title bar and buttons");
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
            if(ext!="png")ImageStore.Save(original,original.Image,path,null,false,90);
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
        await viewer.Navigate(2);
        Verification.Require(!viewer.CanvasView.ContextMenu!.HasItems, "Previous document retained by preview menu");
        viewer.SetTool(Tool.Crop);
        Verification.Require(!viewer.Filmstrip.IsVisible&&!details.IsVisible,"Footer reopened on navigation or edit");
        toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));viewer.UpdateLayout();
        Verification.Require(viewer.Filmstrip.IsVisible&&details.IsVisible&&viewer.Filmstrip.SelectedIndex==2,"Footer did not reopen on current picture");
        viewer.SetTool(Tool.View);await viewer.Navigate(0);
        log("PASS footer collapsed and expanded, canvas grew, selection followed navigation");
    }
    static async Task CheckNavigation(Viewer viewer, Options opt, string folder, Action<string> log)
    {
        var dir = Directory.CreateDirectory(Path.Combine(folder, "navigation")).FullName;
        var path = Path.Combine(dir, "1.png");
        Verification.Png(path, Verification.Pattern(280, 200));
        Verification.Png(Path.Combine(dir, "2.png"), Verification.Pattern(80, 60));
        opt.Preload = 0;
        opt.AutoSave = true;
        await viewer.Open(path);
        viewer.SetTool(Tool.Crop);
        viewer.CanvasView.SetCropSize(111, 77);
        var move = viewer.Navigate(1);
        Verification.Require(!await viewer.Save(false) && !await viewer.Navigate(0), "Reentrant navigation or save");
        Verification.Require(await move && viewer.Index == 1 && viewer.Doc?.Current.PixelWidth == 80, "Wrong next document");
        Verification.Require(Codec.Read(path).Image.PixelWidth == 111 && await viewer.Navigate(0)
            && viewer.Doc?.Current.PixelWidth == 111 && !viewer.Doc.Dirty, "Stale crop or dirty state");
        viewer.SetTool(Tool.Blur);
        var surface = viewer.CanvasView;
        surface.ShowMask = false;
        surface.Mask!.Line(new(10, 10), new(90, 45), 7, false);
        surface.RefreshMask();
        surface.ShowMask = true;
        await viewer.ApplyTool();
        Verification.Require(viewer.Doc!.Dirty && await viewer.Save(false), "Edit after auto-save");
        opt.AutoSave = false;
        opt.Preload = 1;
        log("PASS pending crop auto-save, overlapping command guard, fresh reload and hidden mask edits");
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
        foreach(bool horizontal in new[]{true,false})foreach(bool leading in new[]{true,false})foreach(bool locked in new[]{false,true}){
            surface.Fit();surface.SetCropSize(48,32);surface.Ratio=locked?1.5:0;
            var start=surface.Crop;var r=surface.CropBounds;double scale=r.Width/start.Width;
            var edge=horizontal?new Point(leading?r.Left:r.Right,r.Top+r.Height/2):new Point(r.Left+r.Width/2,leading?r.Top:r.Bottom);
            double delta=(leading?1:-1)*(horizontal?12:8)*scale;
            Verification.Require(surface.BeginCropDrag(edge),"Edge grip missed");
            surface.DragCrop(edge+(horizontal?new Vector(delta,9*scale):new Vector(9*scale,delta)));
            var actual=surface.Crop;
            var expected=horizontal?new Int32Rect(start.X+(leading?12:0),start.Y+(locked?4:0),36,locked?24:32):
                new Int32Rect(start.X+(locked?6:0),start.Y+(leading?8:0),locked?36:48,24);
            Verification.Require(actual==expected,"Wrong edge, free/locked aspect or opposite midpoint");
        }
        surface.Ratio=0;
        Verification.Require(Surface.RatioLabel(new(0,0,1600,900))=="16:9"&&Surface.RatioLabel(new(0,0,891,1600))=="≈ 9:16","Crop ratio hints");
        foreach(int width in new[]{1568,1632}){
            Verification.Require(Surface.RatioLabel(new(0,0,width,900))=="≈ 16:9"&&Surface.RatioLabel(new(0,0,900,width))=="≈ 9:16","Crop ratio hint at tolerance boundary");
        }
        foreach(int width in new[]{1567,1633,1000,4000}){
            Verification.Require(Surface.RatioLabel(new(0,0,width,900))==null&&Surface.RatioLabel(new(0,0,900,width))==null,"Crop ratio hint shown outside tolerance");
        }
        log("PASS crop ratio hints appear within 2% and disappear outside the band in both orientations");
        log("PASS four edge midpoints in free and locked aspect, horizontal and portrait ratio hints");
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
        surface.ResetCrop();viewer.SetTool(Tool.View);
    }
}

