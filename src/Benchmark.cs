using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
namespace ImageQuick;
internal static class Benchmark
{
    internal static int Run(string destination,string gallery,string? sample){
        Directory.CreateDirectory(destination);var file=Path.Combine(destination,"performance.txt");var lines=new List<string>();
        void Note(string value){lines.Add(value);File.WriteAllLines(file,lines);}
        var proc=Process.GetCurrentProcess();DateTime started=proc.StartTime.ToUniversalTime();
        var app=new Application();var w=new Viewer(new Options()){ShowActivated=false};bool ran=false;int code=1;
        w.ContentRendered+=async(_,_)=>{
            if(ran)return;ran=true;
            try{
                Note($"process start to WPF ContentRendered {(DateTime.UtcNow-started).TotalMilliseconds:F0} ms");
                await Task.Delay(3000);proc.Refresh();Note($"idle working set {proc.WorkingSet64/1048576d:F1} MiB, private {proc.PrivateMemorySize64/1048576d:F1} MiB");
                var cpu=proc.TotalProcessorTime;await Task.Delay(3000);proc.Refresh();Note($"idle CPU over 3 s {(proc.TotalProcessorTime-cpu).TotalMilliseconds:F1} ms");
                var sw=Stopwatch.StartNew();await w.Open(gallery);await Dispatcher.Yield(DispatcherPriority.ContextIdle);Note($"first image incl folder scan + UI {sw.ElapsedMilliseconds} ms; count {w.Files.Length}");
                await Task.Delay(600);proc.Refresh();Note($"ordinary browsing working set {proc.WorkingSet64/1048576d:F1} MiB");
                var durations=new List<double>();int limit=Math.Min(1001,w.Files.Length);
                for(int i=1;i<limit;i++){sw.Restart();Verification.Require(await w.Navigate(i),"Navigation "+i);await Dispatcher.Yield(DispatcherPriority.Background);durations.Add(sw.Elapsed.TotalMilliseconds);}
                if(durations.Count>0){durations.Sort();Note($"navigation including dispatcher, median {durations[durations.Count/2]:F1} ms, p95 {durations[(int)(durations.Count*.95)]:F1} ms");}
                await Task.Delay(1200);proc.Refresh();Note($"after {limit} images working set {proc.WorkingSet64/1048576d:F1} MiB, private {proc.PrivateMemorySize64/1048576d:F1} MiB");
                Note($"viewer GPU dedicated {GpuMemory.Dedicated()} bytes; AI native modules {proc.Modules.Cast<ProcessModule>().Count(m=>m.ModuleName.Equals("onnxruntime.dll",StringComparison.OrdinalIgnoreCase))}");
                if(sample!=null){await w.Open(sample);await Task.Delay(650);w.SetTool(Tool.Crop);w.CanvasView.SetCropSize(1100,720);await Dispatcher.Yield(DispatcherPriority.ContextIdle);w.UpdateLayout();
                    var bmp=new RenderTargetBitmap((int)w.ActualWidth,(int)w.ActualHeight,96,96,System.Windows.Media.PixelFormats.Pbgra32);bmp.Render(w);Verification.Png(Path.Combine(destination,"crop-ui.png"),bmp);}
                code=0;
            }catch(Exception ex){Note(ex.ToString());}finally{app.Shutdown();}
        };app.Run(w);return code;
    }
}

