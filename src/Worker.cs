using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace ImageQuick;

internal static class Worker
{
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern bool SetDllDirectory(string dir);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern IntPtr LoadLibraryEx(string path,IntPtr file,uint flags);
    internal static int MainLoop(Backend backend,int gpu){
        using var rd=new BinaryReader(Console.OpenStandardInput());using var wr=new BinaryWriter(Console.OpenStandardOutput());
        InferenceSession? session=null;string? cached=null;
        try{
            string dir=Path.Combine(AppContext.BaseDirectory,"providers",backend.ToString().ToLowerInvariant());
            if (!SetDllDirectory(dir)) throw new System.ComponentModel.Win32Exception();
            if(LoadLibraryEx(Path.Combine(dir,"onnxruntime.dll"),IntPtr.Zero,0x00001100)==IntPtr.Zero)throw new System.ComponentModel.Win32Exception();
            string? profile=Environment.GetEnvironmentVariable("IMAGEQUICK_PROFILE");bool profiling=false;
            OrtEnv.Instance().DisableTelemetryEvents();
            while(true){
                bool erase;try{erase=rd.ReadBoolean();}catch(EndOfStreamException){break;}
                string path=rd.ReadString(),hash=rd.ReadString(),id=path+"|"+hash;int size=erase?512:320,n=size*size;
                var rgb=new byte[n*3];rd.BaseStream.ReadExactly(rgb);var mask=erase?new byte[n]:[];rd.BaseStream.ReadExactly(mask);
                var clock=Stopwatch.StartNew();long load=0;
                if(cached!=id){
                    session?.Dispose();session=null;cached=null;
                    if(!File.Exists(path))throw new FileNotFoundException("缺少本地模型 "+path);
                    using var modelFile = File.OpenRead(path);
                    var digest = Convert.ToHexString(SHA256.HashData(modelFile));
                    if(!string.Equals(digest,hash,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("模型 SHA-256 与登记值不符。");
                    using var options=new SessionOptions{ExecutionMode=ExecutionMode.ORT_SEQUENTIAL,EnableMemoryPattern=backend!=Backend.DirectML,IntraOpNumThreads=Math.Clamp(Environment.ProcessorCount/2,1,6),InterOpNumThreads=1,LogSeverityLevel=OrtLoggingLevel.ORT_LOGGING_LEVEL_ERROR};
                    if(profile!=null){options.ProfileOutputPathPrefix=Path.Combine(profile,backend+"-"+(erase?"LaMa":"U2NetP")+"-"+Environment.ProcessId+"-"+Guid.NewGuid().ToString("N"));options.EnableProfiling=true;profiling=true;}
                    if(backend==Backend.CUDA){using var cuda=new OrtCUDAProviderOptions();var parameters=new Dictionary<string,string>{{"device_id",gpu.ToString()},{"cudnn_conv_algo_search","HEURISTIC"},{"cudnn_conv_use_max_workspace","0"}};
                        if(long.TryParse(Environment.GetEnvironmentVariable("IMAGEQUICK_TEST_CUDA_ARENA"),out long limit))parameters["gpu_mem_limit"]=limit.ToString();
                        cuda.UpdateOptions(parameters);options.AppendExecutionProvider_CUDA(cuda);}
                    if(backend==Backend.DirectML)options.AppendExecutionProvider_DML(gpu);
                    session=new InferenceSession(path,options);cached=id;
                    load=clock.ElapsedMilliseconds;
                }
                var sess=session!;var inputs=new List<NamedOnnxValue>();float mx=erase?255:Math.Max(1,(int)rgb.Max());float[] mean=[.485f,.456f,.406f],std=[.229f,.224f,.225f];
                var image=new DenseTensor<float>(new[]{1,3,size,size});
                for(int c=0;c<3;c++)for(int i=0;i<n;i++){
                    float f=rgb[3*i+c]/mx;image.Buffer.Span[c*n+i]=erase?f:(f-mean[c])/std[c];}
                foreach(var (name,meta) in sess.InputMetadata){
                    if(meta.ElementType!=typeof(float)||meta.Dimensions.Length!=4||meta.Dimensions[2]>0&&meta.Dimensions[2]!=size||meta.Dimensions[3]>0&&meta.Dimensions[3]!=size)throw new InvalidDataException("模型输入规格不匹配 "+name);
                    if(meta.Dimensions[1]==3)inputs.Add(NamedOnnxValue.CreateFromTensor(name,image));
                    else if(erase&&meta.Dimensions[1]==1){var m=new DenseTensor<float>(new[]{1,1,size,size});for(int i=0;i<n;i++)m.Buffer.Span[i]=mask[i]>0?1:0;inputs.Add(NamedOnnxValue.CreateFromTensor(name,m));}
                    else throw new InvalidDataException("不支持的模型通道 "+name);
                }
                if(inputs.Count!=(erase?2:1))throw new InvalidDataException("模型输入数量不匹配。");
                clock.Restart();using var outputs=sess.Run(inputs,new[]{sess.OutputMetadata.Keys.First()});long ms=clock.ElapsedMilliseconds;
                var output=outputs.First().AsTensor<float>();if(!output.Dimensions.SequenceEqual(new[]{1,erase?3:1,size,size}))throw new InvalidDataException("模型输出尺寸不匹配。");
                float[] raw=output.ToArray();if(raw.Any(f=>!float.IsFinite(f)))throw new InvalidDataException("模型输出包含非有限值。");
                var bytes=new byte[raw.Length];if(erase){for(int c=0;c<3;c++)for(int i=0;i<n;i++)bytes[3*i+c]=(byte)Math.Clamp((int)Math.Round(raw[c*n+i]),0,255);}
                else{float min=raw.Min(),range=Math.Max(.000001f,raw.Max()-min);for(int i=0;i<n;i++)bytes[i]=(byte)Math.Clamp((int)Math.Round(255*(raw[i]-min)/range),0,255);}
                string kernels="";long memory=-1;
                if(profiling){var file=sess.EndProfiling();profiling=false;using var json=System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(file));
                    var counts=new Dictionary<string,int>();foreach(var evt in json.RootElement.EnumerateArray()){
                        if(evt.TryGetProperty("args",out var args)&&args.TryGetProperty("provider",out var provider)&&provider.GetString() is {} name)counts[name]=counts.GetValueOrDefault(name)+1;}
                    kernels=string.Join(", ",counts.Select(k=>k.Key+"="+k.Value));File.Delete(file);memory=GpuMemory.Dedicated();
                }
                wr.Write(true);wr.Write(load);wr.Write(ms);wr.Write(memory);wr.Write(kernels);wr.Write(bytes);wr.Flush();
            }return 0;
        }catch(Exception ex){try{wr.Write(false);wr.Write(ex.GetBaseException().Message);wr.Flush();}catch(IOException){}return 1;}
        finally{session?.Dispose();}
    }
}
