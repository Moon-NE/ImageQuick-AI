using System.Diagnostics;
using System.IO;

namespace ImageQuick;
internal enum Backend {Auto,CUDA,DirectML,CPU}
internal sealed record Model(string Path,string Hash);
internal static class Models
{
    internal static Model Default(bool erase)=>erase?
        new(System.IO.Path.Combine(AppContext.BaseDirectory,"models/inpainting/lama.onnx"),"d77be63dfd246494604f1d90cf8f3ebc96533363878ed30b440b5d383b5282fe"):
        new(System.IO.Path.Combine(AppContext.BaseDirectory,"models/segmentation/u2netp.onnx"),"309c8469258dda742793dce0ebea8e6dd393174f89934733ecc8b14c76f4ddd8");
}
internal sealed class Inference:IDisposable
{
    readonly object sync=new();
    readonly SemaphoreSlim gate = new(1, 1);
    readonly Timer idle;
    Process? worker;
    string? key;
    long lastUse;
    bool disposed;
    TimeSpan idleTime = TimeSpan.FromMinutes(3);

    internal Inference() => idle = new Timer(_ => ReleaseIdle());

    internal TimeSpan IdleTime {
        set {
            lock (sync) {
                idleTime = value;
                if (worker != null) ScheduleUnload();
            }
        }
    }

    void ScheduleUnload()
    {
        var remaining = idleTime - Stopwatch.GetElapsedTime(lastUse);
        idle.Change(remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero, Timeout.InfiniteTimeSpan);
    }

    void ReleaseIdle()
    {
        // Acquire the same gate as Run. A new inference will schedule its own deadline.
        if (!gate.Wait(0)) return;
        try {
            lock (sync) {
                if (worker == null || disposed) return;
                if (Stopwatch.GetElapsedTime(lastUse) >= idleTime) Release();
                else ScheduleUnload();
            }
        } finally { gate.Release(); }
    }
    internal string LastBackend="—",LastModel="—",Reason="";internal long Milliseconds,LoadMilliseconds,DedicatedBytes;internal string? ProfileFolder;internal long? CudaArenaLimit;internal TimeSpan GpuTimeout=TimeSpan.FromMinutes(3);internal string Kernels="";
    readonly Dictionary<string,(DateTime Until,string Error)> unavailable=new();
    internal bool Loaded{get{lock(sync)return worker is {HasExited:false};}}
    static void Stop(Process process)
    {
        try { if (!process.HasExited) process.Kill(); }
        catch (InvalidOperationException) { } // Already exited or disposed.
        catch (System.ComponentModel.Win32Exception ex) { Trace.TraceWarning("Worker stop: {0}", ex.Message); }
    }

    internal void Release()
    {
        lock (sync) {
            if (worker == null) return;
            idle.Change(Timeout.Infinite, Timeout.Infinite);
            using var process = worker;
            worker = null;
            key = null;
            Stop(process);
        }
    }

    Process GetWorker(Backend backend, int gpu)
    {
        lock (sync) {
            ObjectDisposedException.ThrowIf(disposed, this);
            string id = $"{backend}|{gpu}";
            if (key == id && worker is { HasExited: false }) return worker;
            var dir = Path.Combine(AppContext.BaseDirectory, "providers", backend.ToString().ToLowerInvariant());
            if (!File.Exists(Path.Combine(dir, "onnxruntime.dll"))) throw new FileNotFoundException("未安装运行库。");
            Release();
            var start = new ProcessStartInfo(Environment.ProcessPath!) {
                UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true,
                CreateNoWindow = true, WorkingDirectory = dir,
                ArgumentList = { "--worker", backend.ToString(), gpu.ToString() }
            };
            if (CudaArenaLimit.HasValue) start.Environment["IMAGEQUICK_TEST_CUDA_ARENA"] = CudaArenaLimit.Value.ToString();
            if (ProfileFolder != null) start.Environment["IMAGEQUICK_PROFILE"] = ProfileFolder;
            start.Environment["PATH"] = dir + ";" + AppContext.BaseDirectory + ";" + Environment.SystemDirectory;
            worker = Process.Start(start) ?? throw new IOException("无法启动本地推理进程。");
            key = id;
            return worker;
        }
    }

    internal async Task<byte[]> Run(bool erase,byte[] rgb,byte[] mask,Backend mode,int gpu,Model model,CancellationToken ct,bool fallback=true){
        int pixels = erase ? 512 * 512 : 320 * 320;
        if (rgb.Length != pixels * 3 || mask.Length != (erase ? pixels : 0))
            throw new ArgumentException("Invalid inference buffer size.");
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try { return await Task.Run(() => {
            lock (sync) ObjectDisposedException.ThrowIf(disposed, this);
            var candidates=mode switch {Backend.Auto=>new[]{Backend.CUDA,Backend.DirectML,Backend.CPU},Backend.CUDA when fallback=>[Backend.CUDA,Backend.DirectML,Backend.CPU],Backend.DirectML when fallback=>[Backend.DirectML,Backend.CPU],_=>[mode]};
            var errors=new List<string>();bool memoryPressure=false;
            foreach(var backend in candidates){
                ct.ThrowIfCancellationRequested();
                if(memoryPressure&&backend==Backend.DirectML)continue;
                string failureKey=backend+"|"+gpu+"|"+model.Hash;
                if(fallback&&unavailable.TryGetValue(failureKey,out var skip)&&skip.Until>DateTime.UtcNow){errors.Add(skip.Error);continue;}
                using var deadline=new CancellationTokenSource();
                try{
                    var proc = GetWorker(backend, gpu);
                    using var stop=CancellationTokenSource.CreateLinkedTokenSource(ct,deadline.Token);
                    using var cancel=stop.Token.Register(() => Stop(proc));
                    if(backend!=Backend.CPU)deadline.CancelAfter(GpuTimeout);
                    using var wr = new BinaryWriter(proc.StandardInput.BaseStream, System.Text.Encoding.UTF8, leaveOpen: true);
                    using var rd = new BinaryReader(proc.StandardOutput.BaseStream, System.Text.Encoding.UTF8, leaveOpen: true);
                    wr.Write(erase);wr.Write(model.Path);wr.Write(model.Hash);wr.Write(rgb);wr.Write(mask);wr.Flush();
                    if(!rd.ReadBoolean())throw new InvalidOperationException(rd.ReadString());
                    long load=rd.ReadInt64(),ms=rd.ReadInt64();DedicatedBytes=rd.ReadInt64();Kernels=rd.ReadString();var output=new byte[erase?512*512*3:320*320];rd.BaseStream.ReadExactly(output);
                    ct.ThrowIfCancellationRequested();LastBackend=backend.ToString();LastModel=Path.GetFileName(model.Path);LoadMilliseconds=load;Milliseconds=ms;Reason=string.Join(" / ",errors);return output;
                } catch (Exception ex) {
                    Release();
                    ct.ThrowIfCancellationRequested();
                    lock (sync) ObjectDisposedException.ThrowIf(disposed, this);
                    string detail = backend + " " + (deadline.IsCancellationRequested
                        ? $"GPU 超时 / GPU timeout ({GpuTimeout.TotalSeconds} s)" : ex.Message);
                    errors.Add(detail);
                    if (backend == Backend.CUDA && (detail.Contains("allocat", StringComparison.OrdinalIgnoreCase) ||
                        detail.Contains("out of memory", StringComparison.OrdinalIgnoreCase))) memoryPressure = true;
                    if (backend != Backend.CPU) unavailable[failureKey] = (DateTime.UtcNow.AddMinutes(1), detail);
                }
            }
            Reason=string.Join(" / ",errors);throw new InvalidOperationException(Reason);
        }, ct).ConfigureAwait(false); }
        finally {
            lock (sync) {
                lastUse = Stopwatch.GetTimestamp();
                gate.Release();
                if (worker != null && !disposed) ScheduleUnload();
            }
        }
    }

    public void Dispose()
    {
        lock (sync) {
            if (disposed) return;
            disposed = true;
            Release();
            idle.Dispose();
        }
    }
}
