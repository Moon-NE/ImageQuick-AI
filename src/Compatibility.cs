using System.IO;
using System.Windows.Media;
namespace ImageQuick;
internal static class Compatibility
{
    internal static int Run(string folder){
        Directory.CreateDirectory(folder);string path=Path.Combine(folder,"compatibility-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".txt");
        var report=new List<string>{"ImageQuick AI · Windows x64",System.Runtime.InteropServices.RuntimeInformation.OSDescription,
            "DXGI "+string.Join(" / ",Adapters.Names()),"LaMa SHA256 "+Models.Default(true).Hash,"U²-NetP SHA256 "+Models.Default(false).Hash};
        foreach(var model in new[]{Models.Default(true),Models.Default(false)})report.Add(File.Exists(model.Path)?"File "+model.Path+" "+Codec.Digest(model.Path):"Missing "+model.Path);
        var sample=Verification.Pattern(256,192);int failures=0;
        foreach(var ep in new[]{Backend.CPU,Backend.DirectML,Backend.CUDA}){
            string dll=Path.Combine(AppContext.BaseDirectory,"providers",ep.ToString().ToLowerInvariant(),"onnxruntime.dll");
            if(!File.Exists(dll)){report.Add(ep+" · 运行库未安装 / not installed");continue;}
            foreach(int device in ep==Backend.DirectML?Enumerable.Range(0,Adapters.Names().Count(n=>!n.Contains("Basic Render Driver"))):[0]){
                using var ai=new Inference{ProfileFolder=folder};var opt=new Options{Backend=ep,Gpu=device};
                foreach(bool erase in new[]{true,false})try{
                    if(erase){var mask=new Mask(256,192);mask.Line(new(107,68),new(120,82),7,false);AiEdits.Erase(sample,mask,3,2,ai,opt,default,false).GetAwaiter().GetResult();}
                    else AiEdits.Segment(sample,ai,opt,default,false).GetAwaiter().GetResult();
                    string expected=ep switch{Backend.CUDA=>"CUDAExecutionProvider",Backend.DirectML=>"DmlExecutionProvider",_=>"CPUExecutionProvider"};
                    Verification.Require(ai.Kernels.Contains(expected,StringComparison.OrdinalIgnoreCase),"Requested kernel missing");
                    report.Add($"PASS {ep} #{device} {(erase?"LaMa":"U²-NetP")}, load {ai.LoadMilliseconds} ms, inference {ai.Milliseconds} ms, dedicated {ai.DedicatedBytes} B, {ai.Kernels}");
                }catch(Exception ex){failures++;report.Add($"FAIL {ep} #{device} {(erase?"LaMa":"U²-NetP")}  {ex.Message}");}
                File.WriteAllLines(path,report);
            }
        }
        if(File.Exists(Path.Combine(AppContext.BaseDirectory,"providers/cuda/onnxruntime.dll"))){
            using var ai=new Inference{CudaArenaLimit=262144};try{
                AiEdits.Segment(sample,ai,new Options{Backend=Backend.CUDA},default).GetAwaiter().GetResult();
                Verification.Require(ai.LastBackend=="CPU"&&ai.Reason.Contains("CUDA"),"GPU memory limit fallback: "+ai.LastBackend+" "+ai.Reason);
                report.Add("PASS CUDA arena limit 256 KiB → CPU. "+ai.Reason);
            }catch(Exception ex){failures++;report.Add("FAIL CUDA memory-limit fallback. "+ex.Message);}
        }
        using(var timed=new Inference{GpuTimeout=TimeSpan.FromMilliseconds(1)}){
            try{AiEdits.Segment(sample,timed,new Options{Backend=Backend.DirectML},default).GetAwaiter().GetResult();
                Verification.Require(timed.LastBackend=="CPU"&&timed.Reason.Contains("timeout"),"GPU timeout recovery");
                report.Add("PASS actual GPU worker deadline → CPU. "+timed.Reason);
            }catch(Exception ex){failures++;report.Add("FAIL timeout recovery. "+ex.Message);}
        }
        File.WriteAllLines(path,report);return failures==0?0:1;
    }
}

