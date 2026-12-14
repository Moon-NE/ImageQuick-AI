using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Security.Cryptography;
namespace ImageQuick;
internal static class Verification
{
    internal static void Require(bool ok,string message){if(!ok)throw new InvalidDataException(message);}
    internal static BitmapSource Pattern(int w,int h,bool high=false){
        int b=high?8:4;var a=new byte[checked(w*h*b)];
        for(int y=0;y<h;y++)for(int x=0;x<w;x++){int i=(y*w+x)*b;
            for(int c=0;c<b;c++)a[i+c]=(byte)((x/(3+c)+y*(c+1)+x%11*11+c*47)%256);
        }return Pixels.From(a,w,h,high?PixelFormats.Rgba64:PixelFormats.Bgra32);
    }
    internal static void Png(string path,BitmapSource img,PngInfo? meta=null){var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(img));using var s=File.Create(path);
        if(meta==null){enc.Save(s);return;}using var raw=new MemoryStream();enc.Save(raw);raw.Position=0;PngInfo.Read(raw,s,meta);}
    static byte[] Zip(string txt){using var o=new MemoryStream();using(var z=new ZLibStream(o,CompressionMode.Compress,true))z.Write(Encoding.UTF8.GetBytes(txt));return o.ToArray();}
    static string Unique(string root){string path=Path.Combine(root,DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N")[..6]);Directory.CreateDirectory(path);return path;}
    internal static int Run(string[] args){
        string root=Unique(args.Length>0?Path.GetFullPath(args[0]):Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),"ImageQuickAI-checks"));
        var lines=new List<string>();int failed=0;
        void Test(string name,Action test){var sw=Stopwatch.StartNew();try{test();lines.Add($"PASS  {name}  {sw.ElapsedMilliseconds} ms");}catch(Exception ex){failed++;lines.Add("FAIL  "+name+"  "+ex);}File.WriteAllLines(Path.Combine(root,"checks.txt"),lines);}
        Test("Update rollback on a locked file or failed restart", () => {
            foreach (bool locked in new[] { true, false }) {
                string app = Unique(root), stage = Unique(app), source = Directory.CreateDirectory(Path.Combine(stage, "new")).FullName;
                string[] names = ["first.dll", "added.dll", "last.dll"];
                foreach (var name in names) {
                    File.WriteAllText(Path.Combine(source, name), "new");
                    if (name != "added.dll") File.WriteAllText(Path.Combine(app, name), "old");
                }
                using var hold = locked ? File.OpenRead(Path.Combine(app, "last.dll")) : null;
                bool launched = false;
                try {
                    UpdateInstall.Apply(app, stage, names, () => { launched = true; throw new IOException("Simulated startup failure"); });
                    throw new InvalidDataException("Expected update failure");
                } catch (IOException) { }
                Require(launched != locked && File.ReadAllText(Path.Combine(app, "first.dll")) == "old" &&
                    File.ReadAllText(Path.Combine(app, "last.dll")) == "old" && !File.Exists(Path.Combine(app, "added.dll")),
                    "Rollback failed");
            }
        });
        Test("Reject unsafe ZIP paths and protect settings and CUDA", () => {
            foreach (string name in new[] { "../outside.dll", "C:/system.dll", "licenses/../../evil.dll", "settings.json",
                "providers/cuda/extra.dll", "licenses/CUDA/LICENSE", "ja/../bad.dll", "a.dll:stream" }) {
                string stage = Unique(root), archive = Path.Combine(stage, "package.zip");
                using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create)) zip.CreateEntry(name);
                try {
                    UpdateInstall.Extract(root, stage, Updates.Current, Codec.Digest(archive), true);
                    throw new IOException("Invalid path accepted: " + name);
                } catch (InvalidDataException e) when (e.Message.StartsWith("Unexpected update path:")) { }
            }
        });
        var meta=new PngInfo();string workflow="""{"last_node_id":1,"last_link_id":0,"nodes":[{"id":1,"type":"KSampler","pos":[20,20],"size":[300,260],"flags":{},"order":0,"mode":0,"inputs":[],"outputs":[],"properties":{},"widgets_values":[123,"fixed",20,7,"euler","normal",1]}],"links":[],"groups":[],"config":{},"extra":{},"version":0.4}""";
        meta.Kept.Add(new("tEXt",Encoding.UTF8.GetBytes("workflow\0"+workflow)));
        meta.Kept.Add(new("zTXt",[..Encoding.ASCII.GetBytes("prompt\0\0"),..Zip("""{"1":{"class_type":"KSampler","inputs":{"seed":123,"steps":20,"cfg":7,"sampler_name":"euler","scheduler":"normal"}}}""")]));
        meta.Kept.Add(new("iTXt",[..Encoding.ASCII.GetBytes("parameters\0\u0001\0zh\0\0"),..Zip("正向=光；负向=噪点；LoRA=fixture；模型=测试")]));
        meta.Kept.Add(new("iTXt",Encoding.UTF8.GetBytes("custom\0\0\0\0\0日本語・中文")));
        string file=Path.Combine(root,"fixture.png");Png(file,Pattern(256,192),meta);var pic=Codec.Read(file);
        Test("PNG chunks, alpha, exact crop, undo/redo, safe overwrite, backup",()=>{
            var doc=new Document(pic,32<<20);var r=new Int32Rect(11,17,167,133);var crop=Pixels.Crop(doc.Current,r);doc.Replace(crop);doc.Undo();Require(!doc.Dirty&&Codec.EqualPixels(doc.Current,pic.Image),"Undo");doc.Redo();
            var hash=ImageStore.Save(pic,doc.Current,file,pic.Hash,true,95).Hash;var check=Codec.Read(file);Require(meta.Same(check.Png)&&Codec.EqualPixels(crop,check.Image)&&hash==check.Hash,"Round trip");
            Require(Pixels.Read(pic.Image,r).SequenceEqual(Pixels.Read(check.Image,Pixels.All(check.Image))),"Exact ROI");Require(Directory.GetFiles(root,"*.bak").Length==1,"Backup");
        });
        Test("PNG 16-bit RGBA crop and local effect, transparent hidden colors",()=>{
            var path=Path.Combine(root,"16bit.png");Png(path,Pattern(91,79,true),meta);var p=Codec.Read(path);Require(p.Image.Format==PixelFormats.Rgba64,"16-bit input");var m=new Mask(91,79);m.Line(new(37,32),new(43,43),8,false);
            var patch=Effects.Blur(p.Image,m,80,8,2,false,false,default)!;var changed=Pixels.Write(p.Image,patch.Area,patch.Data);
            ImageStore.Save(p,changed,path,p.Hash,false,95);var dst=Codec.Read(path);Require(dst.Image.Format==PixelFormats.Rgba64&&Codec.EqualPixels(changed,dst.Image)&&meta.Same(dst.Png),"16-bit output");});
        Test("Blur, mosaic, four right rotations, flips, patch undo/redo",()=>{
            var m=new Mask(256,192);m.Line(new(70,60),new(90,76),8,false);m.Line(new(71,61),new(72,62),2,true);
            foreach(bool mosaic in new[]{false,true}){var patch=Effects.Blur(pic.Image,m,90,9,0,mosaic,false,default)!;var d=new Document(pic,1<<20);d.Patch(patch.Area,patch.Data);Require(d.Dirty,"Blur changed no pixels");var edited=d.Current;var a=Pixels.Read(pic.Image,Pixels.All(pic.Image));var b=Pixels.Read(edited,Pixels.All(edited));
                for(int i=0;i<m.Data.Length;i++)if(m.Data[i]==0)Require(a.AsSpan(i*4,4).SequenceEqual(b.AsSpan(i*4,4)),"Unmasked pixel changed");
                d.Undo();Require(!d.Dirty&&Codec.EqualPixels(d.Current,pic.Image),"Patch undo");d.Redo();Require(Codec.EqualPixels(d.Current,edited),"Patch redo");}
            foreach(bool mosaic in new[]{false,true}){var patch=Effects.Blur(pic.Image,m,70,11,2,mosaic,false,default)!;ImageStore.Save(pic,Pixels.Write(pic.Image,patch.Area,patch.Data),Path.Combine(root,mosaic?"edit-mosaic.png":"edit-blur.png"),null,false,95);}
            ImageStore.Save(pic,Pixels.Turn(pic.Image,1),Path.Combine(root,"edit-rotate.png"),null,false,95);
            var img=pic.Image;for(int i=0;i<4;i++)img=Pixels.Turn(img,1);Require(Codec.EqualPixels(pic.Image,img),"Rotation");Require(Codec.EqualPixels(img,Pixels.Turn(Pixels.Turn(img,0,true),0,true)),"Flip");});
        Test("Reject external change and sharing violation without touching target",()=>{
            string p=Path.Combine(root,"locked.png");File.Copy(file,p);var hash=Codec.Digest(p);
            try{ImageStore.Save(pic,pic.Image,p,"WRONG",false,95);throw new InvalidDataException("Stale replacement accepted");}catch(IOException){}
            using(var hold=new FileStream(p,FileMode.Open,FileAccess.Read,FileShare.Read)){try{ImageStore.Save(pic,pic.Image,p,hash,false,95);throw new InvalidDataException("Lock ignored");}catch(IOException){}}
            Require(Codec.Digest(p)==hash&&!Directory.EnumerateFiles(root,".imagequick-*").Any(),"Damaged target or temporary leaked");
        });
        Test("Copy and overwrite guards, multiframe originals, repeated save and undo", () => {
            string copy = Path.Combine(root, "copy.png");
            var source = Codec.Read(file);
            var first = ImageStore.Duplicate(file, copy, source.Hash, null, false);
            Require(first.Hash == source.Hash && first.FileLength == new FileInfo(copy).Length, "Copy identity");
            void Reject(Action operation) {
                try { operation(); }
                catch (IOException) {
                    Require(Codec.Digest(copy) == first.Hash && !Directory.EnumerateFiles(root, ".imagequick-*").Any(), "Overwrite or leak");
                    return;
                }
                throw new InvalidDataException("Unsafe write accepted");
            }
            Reject(() => ImageStore.Duplicate(file, copy, "STALE", first.Hash, false));
            Reject(() => ImageStore.Duplicate(file, copy, first.Hash, null, false));
            Reject(() => ImageStore.Save(first with { Frames = 2 }, first.Image, copy, first.Hash, false, 95));
            var doc = new Document(first, 1 << 20);
            doc.Replace(Pixels.Crop(doc.Current, new(2, 3, 90, 71)));
            doc.MarkSaved(ImageStore.Save(first, doc.Current, copy, doc.DiskHash, false, 95));
            doc.Undo();
            Require(doc.Dirty && doc.DiskHash == Codec.Digest(copy), "Undo changed disk identity");
            doc.MarkSaved(ImageStore.Save(first, doc.Current, copy, doc.DiskHash, false, 95));
            Require(!doc.Dirty && Codec.EqualPixels(first.Image, Codec.Read(copy).Image), "Resave after undo");
        });
        Test("Cache coalescing, cancelled waiter, invalidation, eviction and failed retry", () => {
            var cache = new MemoryCache<object>(_ => 1, 2, 2);
            using var start = new ManualResetEventSlim();
            using var finish = new ManualResetEventSlim();
            int decodes = 0;
            object Decode() { Interlocked.Increment(ref decodes); return new(); }
            object Blocked() { start.Set(); Require(finish.Wait(5000), "Decoder timed out"); return Decode(); }
            Task<object> Get(string key) => cache.GetAsync(key, Decode, default);
            var owner = cache.GetAsync("a|1", Blocked, default);
            Require(start.Wait(5000), "Decoder did not start");
            var waiter = Get("A|1");
            using var cancel = new CancellationTokenSource();
            var cancelled = cache.GetAsync("a|1", Decode, cancel.Token);
            cancel.Cancel();
            try { cancelled.GetAwaiter().GetResult(); throw new InvalidDataException("Cancelled waiter completed"); }
            catch (OperationCanceledException) { }
            finally { finish.Set(); }
            Require(owner.Result == waiter.Result && decodes == 1, "Duplicate decode");
            var b = Get("b|1").Result;
            cache.RemoveFile("a");
            Require(Get("a|1").Result != owner.Result && Get("b|1").Result == b, "Wrong entry invalidated");
            cache.Budget = 1;
            Require(Get("b|1").Result == b && Get("a|1").Result != owner.Result && decodes == 4, "LRU budget");
            try { cache.GetAsync("bad", () => throw new IOException(), default).GetAwaiter().GetResult(); }
            catch (IOException) { }
            Require(Get("bad").Result != null && decodes == 5, "Failed load poisoned the cache");
            start.Reset(); finish.Reset();
            var stale = cache.GetAsync("stale|1", Blocked, default);
            Require(start.Wait(5000), "Delayed decode did not start");
            cache.RemoveFile("stale");
            var fresh = Get("stale|1").Result;
            finish.Set();
            Require(stale.Result != fresh && Get("stale|1").Result == fresh, "Stale decode replaced new entry");
        });
        Test("Settings compatibility, unknown fields, invalid bounds and recovery backup", () => {
            string path = Path.Combine(root, "settings.json");
            File.WriteAllText(path, """{"Language":"ja","Backend":3,"Preload":999,"Thumb":-1,"Quality":0,"Brush":9999,"Future":42}""");
            var opt = Options.Load(path);
            Require(opt.Language=="ja" && opt.Backend==Backend.CPU && opt.Preload==2 && opt.Thumb==48 &&
                opt.Quality==1 && opt.Brush==512 && !opt.CheckUpdatesOnStartup, "Settings defaults or ranges");
            opt.Store(path);
            Require(Options.Load(path).Extra!["Future"].GetInt32()==42, "Unknown field lost");
            File.WriteAllText(path, "{invalid");
            opt = Options.Load(path);
            Require(opt.LoadError != null && File.ReadAllText(path)=="{invalid", "Invalid settings overwritten");
            opt.Store(path);
            Require(File.ReadAllText(Directory.GetFiles(root, "settings.json.*.bak").Single())=="{invalid" &&
                Options.Load(path).LoadError==null, "Settings recovery failed");
        });
        Test("Filter tails, cancelled processing and last-row pixel mismatch", () => {
            var image = Pattern(129, 257, true);
            var m = new Mask(129, 257);
            Require(m.Bounds().IsEmpty, "Empty bounds");
            m.Data[^1] = 255; m.Data[129+4] = 1;
            Require(m.Bounds() == new Int32Rect(4,1,125,256), "Mask edge");
            var last = new Int32Rect(128,256,1,1);
            var bytes = Pixels.Read(image,last); bytes[^1] ^= 1;
            Require(!Codec.EqualPixels(image,Pixels.Write(image,last,bytes)), "Last partial strip missed");
            try { Effects.Blur(image,m,80,8,2,false,true,new CancellationToken(true)); throw new InvalidDataException("Cancellation ignored"); }
            catch (OperationCanceledException) { }
        });
        Test("Save As JPG WebP BMP TIFF and reopen",()=>{foreach(var ext in new[]{"jpg","webp","bmp","tif"}){var p=Path.Combine(root,"converted."+ext);ImageStore.Save(pic,pic.Image,p,null,false,95);var dst=Codec.Read(p);Require(dst.Image.PixelWidth==256&&dst.Image.PixelHeight==192,ext);}});
        Test("BMP V5 alpha, lossless WebP transparent RGB and preserved XMP",()=>{
            var path=Path.Combine(root,"alpha.bmp");ImageStore.Save(pic,pic.Image,path,null,false,95);
            Require(Codec.EqualPixels(pic.Image,Codec.Read(path).Image),"BMP alpha lost");
            var web=new WebInfo{Lossless=true};web.Metadata.Add(("XMP ",Encoding.UTF8.GetBytes("<x:xmpmeta xmlns:x='adobe:ns:meta/'/>")));
            path=Path.Combine(root,"lossless.webp");using(var f=File.Create(path))WebP.Encode(f,pic.Image,80,web);
            var original=Codec.Read(path);Require(Codec.EqualPixels(pic.Image,original.Image)&&original.Web!.Same(web),"Initial WebP lossless");
            var crop=Pixels.Crop(original.Image,new(1,2,170,110));ImageStore.Save(original,crop,path,original.Hash,false,70);
            var saved=Codec.Read(path);Require(Codec.EqualPixels(crop,saved.Image)&&saved.Web!.Same(web),"WebP edited pixels or XMP");
        });
        Test("Grayscale plus alpha, 8-bit and 16-bit PNG color model preservation",()=>{
            foreach(bool high in new[]{false,true}){var img=Pattern(128,96,high);var bytes=Pixels.Read(img,Pixels.All(img));GrayPng.MakeGray(bytes,high);img=Pixels.From(bytes,128,96,img.Format);
                var gray=new PngInfo{ColorType=4,Depth=high?16:8};gray.Kept.AddRange(meta.Kept);var p=Path.Combine(root,high?"gray16.png":"gray8.png");
                using(var f=File.Create(p))GrayPng.Encode(f,gray,img);var original=Codec.Read(p);var crop=Pixels.Crop(original.Image,new(10,7,93,83));
                ImageStore.Save(original,crop,p,original.Hash,false,95);var outpic=Codec.Read(p);Require(outpic.Png?.ColorType==4&&outpic.Png.Depth==gray.Depth&&Codec.EqualPixels(outpic.Image,crop)&&gray.Same(outpic.Png),"Gray PNG mismatch");
            }
        });
        Test("JPEG EXIF orientation, camera provenance and ICC survive crop",()=>{
            string path=Path.Combine(root,"exif.jpg");var metadata=new BitmapMetadata("jpg");metadata.SetQuery("/app1/ifd/{ushort=274}",(ushort)6);metadata.SetQuery("/app1/ifd/{ushort=271}","ImageQuick fixture");
            var ctx=new System.Collections.ObjectModel.ReadOnlyCollection<ColorContext>([new ColorContext(PixelFormats.Bgra32)]);
            var e=new JpegBitmapEncoder{QualityLevel=95};e.Frames.Add(BitmapFrame.Create(pic.Image,null,metadata,ctx));using(var f=File.Create(path))e.Save(f);
            var p=Codec.Read(path);Require(p.Image.PixelWidth==192&&(ushort)p.Metadata!.GetQuery("/app1/ifd/{ushort=274}")==1,"Orientation");
            ImageStore.Save(p,Pixels.Crop(p.Image,new(0,0,110,90)),path,p.Hash,false,95);var v=Codec.Read(path);
            Require(v.Image.PixelWidth==110&&v.Image.PixelHeight==90&&v.Metadata!.GetQuery("/app1/ifd/{ushort=271}").ToString()=="ImageQuick fixture","EXIF camera");
            Require(v.Colors!=null&&v.Colors.Count>0,"JPEG profile");
        });
        Test("1001 naturally sorted files, separate thumbnail and preload caches",()=>{
            var folder=Path.Combine(root,"gallery");Directory.CreateDirectory(folder);
            var thumb=Path.Combine(folder,"item1.png");Png(thumb,Pattern(72,48));for(int i=2;i<=1001;i++)File.Copy(thumb,Path.Combine(folder,"item"+i+".png"));
            var files=Gallery.Scan(folder,Order.Name);Require(files.Length==1001&&Path.GetFileName(files[9])=="item10.png","Natural order");var sw=Stopwatch.StartNew();
            foreach(var path in files){Gallery.Thumb(path,64,default).GetAwaiter().GetResult();Gallery.Load(path,default).GetAwaiter().GetResult();}
            lines.Add($"gallery 1001 × 72×48 decode+thumbnails {sw.ElapsedMilliseconds} ms, process working set {Environment.WorkingSet/1048576d:F1} MiB");
            sw.Restart();for(int i=950;i<1000;i++)Gallery.Load(files[i],default).GetAwaiter().GetResult();lines.Add($"cached lookup {sw.Elapsed.TotalMilliseconds/50:F3} ms mean (50 calls)");
            Gallery.Pictures.Clear();Gallery.Thumbnails.Clear();
        });
        Test("1532 / 2048 / 4096 full-resolution decode and exact crop",()=>{foreach(int size in new[]{1532,2048,4096}){
            string path=Path.Combine(root,size+".png");Png(path,Pattern(size,size),meta);var sw=Stopwatch.StartNew();var p=Codec.Read(path);lines.Add($"decode {size}×{size} {sw.ElapsedMilliseconds} ms");var r=new Int32Rect(21,17,1200,1000);var crop=Pixels.Crop(p.Image,r);
            var target=Path.Combine(root,"crop"+size+".png");ImageStore.Save(p,crop,target,null,false,95);Require(Codec.Read(target).Png!.Same(meta),"Chunk check");}});
        lines.Add("DXGI adapters: "+string.Join(" / ",Adapters.Names()));
        var providers=args.Skip(1).Where(s=>Enum.TryParse<Backend>(s,out _)).Select(Enum.Parse<Backend>).ToArray();
        if(providers.Length==0)providers=[Backend.CPU,Backend.DirectML,Backend.CUDA];
        foreach(var backend in providers){Test("Actual "+backend+" model inference (fallback disabled)",()=>{
            using var ai=new Inference{ProfileFolder=root};var opt=new Options{Backend=backend,Gpu=int.TryParse(args.FirstOrDefault(s=>s.StartsWith("--gpu="))?[6..],out int gpu)?gpu:0};var m=new Mask(256,192);m.Line(new(111,75),new(118,84),7,false);
            var patch=AiEdits.Erase(pic.Image,m,2,2,ai,opt,default,false).GetAwaiter().GetResult()!;var result=Pixels.Write(pic.Image,patch.Area,patch.Data);
            Require(!Codec.EqualPixels(result,pic.Image),"Unchanged inpaint");lines.Add($"{backend} LaMa load {ai.LoadMilliseconds} ms, run {ai.Milliseconds} ms, worker dedicated {ai.DedicatedBytes} bytes, kernels {ai.Kernels}");Require(ai.Kernels.Contains(backend switch{Backend.CUDA=>"CUDAExecutionProvider",Backend.DirectML=>"DmlExecutionProvider",_=>"CPUExecutionProvider"},StringComparison.OrdinalIgnoreCase),"No kernels on requested backend: "+ai.Kernels);ImageStore.Save(pic,result,Path.Combine(root,backend+"-inpaint.png"),null,false,95);
            var seg=AiEdits.Segment(pic.Image,ai,opt,default,false).GetAwaiter().GetResult();Require(seg.Data.Max()>seg.Data.Min(),"Constant segmentation");lines.Add($"{backend} U2NetP load {ai.LoadMilliseconds} ms, run {ai.Milliseconds} ms, worker dedicated {ai.DedicatedBytes} bytes, kernels {ai.Kernels}");Require(ai.Kernels.Contains(backend switch{Backend.CUDA=>"CUDAExecutionProvider",Backend.DirectML=>"DmlExecutionProvider",_=>"CPUExecutionProvider"},StringComparison.OrdinalIgnoreCase),"No kernels on requested backend: "+ai.Kernels);
            var blur=Effects.Blur(pic.Image,seg,65,12,2,false,true,default)!;var bg=Pixels.Write(pic.Image,blur.Area,blur.Data);ImageStore.Save(pic,bg,Path.Combine(root,backend+"-background.png"),null,false,95);
            Require(meta.Same(Codec.Read(Path.Combine(root,backend+"-background.png")).Png),"AI metadata");ai.Release();Require(!ai.Loaded,"Worker retained");
        });}
        Test("Invalid GPU index recovery to CPU and cancellation",()=>{
            using var ai=new Inference();var opt=new Options{Backend=Backend.DirectML,Gpu=999};AiEdits.Segment(pic.Image,ai,opt,default).GetAwaiter().GetResult();Require(ai.LastBackend=="CPU"&&ai.Reason.Contains("DirectML"),"Fallback missing");
            using var cancel=new CancellationTokenSource();cancel.CancelAfter(30);try{AiEdits.Erase(pic.Image,MakeMask(),2,2,ai,opt,cancel.Token).GetAwaiter().GetResult();throw new InvalidDataException("Cancel ignored");}catch(OperationCanceledException){}
            Mask MakeMask(){var m=new Mask(256,192);m.Line(new(60,60),new(80,80),12,false);return m;}
        });
        Test("Worker input guard, idle release and shutdown", () => {
            using var ai = new Inference();
            var model = Models.Default(false);
            try { ai.Run(false, [], [], Backend.CPU, 0, model, default).GetAwaiter().GetResult(); throw new InvalidDataException("Invalid frame accepted"); }
            catch (ArgumentException) { }
            Require(!ai.Loaded, "Malformed input started a process");
            var rgb = new byte[320*320*3];
            ai.Run(false, rgb, [], Backend.CPU, 0, model, default).GetAwaiter().GetResult();
            Require(ai.Loaded, "Worker stopped before deadline");
            ai.Run(false, rgb, [], Backend.CPU, 0, model, default).GetAwaiter().GetResult();
            Require(ai.LoadMilliseconds == 0, "Warm session was recreated");
            ai.IdleTime = TimeSpan.FromMilliseconds(50);
            Require(SpinWait.SpinUntil(() => !ai.Loaded, 5000), "Idle worker retained");
            ai.Dispose();
            try { ai.Run(false, rgb, [], Backend.CPU, 0, model, default).GetAwaiter().GetResult(); throw new InvalidDataException("Worker restarted after dispose"); }
            catch (ObjectDisposedException) { }
        });
        var sampleDir=args.Skip(1).FirstOrDefault(Directory.Exists);if(sampleDir!=null)Test("Quality comparison with clean references",()=>Quality.Run(root,sampleDir,lines));
        return failed==0?0:1;
    }
}

