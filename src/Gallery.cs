using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ImageQuick;

internal enum Order { Name, Modified, Size }
internal static class Gallery
{
    internal static readonly string[] Extensions = [".png", ".jpg", ".jpeg", ".webp", ".bmp", ".tif", ".tiff"];
    [DllImport("shlwapi.dll", CharSet=CharSet.Unicode)] static extern int StrCmpLogicalW(string a,string b);
    internal static string[] Scan(string folder, Order order)
    {
        var files = new DirectoryInfo(folder).EnumerateFiles().Where(f => Extensions.Contains(f.Extension, StringComparer.OrdinalIgnoreCase));
        var names = Comparer<string>.Create(StrCmpLogicalW);
        var sorted = order switch {
            Order.Modified => files.OrderByDescending(f=>f.LastWriteTimeUtc).ThenBy(f=>f.Name,names),
            Order.Size => files.OrderByDescending(f=>f.Length).ThenBy(f=>f.Name,names),
            _ => files.OrderBy(f=>f.Name,names)
        };
        return sorted.Select(f=>f.FullName).ToArray();
    }
    internal static readonly MemoryCache<Picture> Pictures=new(p=>p.Bytes,128L<<20);
    internal static readonly MemoryCache<BitmapSource> Thumbnails=new(p=>(long)p.PixelWidth*p.PixelHeight*4,12L<<20);
    static readonly SemaphoreSlim ThumbSlots=new(3);
    static readonly SemaphoreSlim DecodeSlots=new(2);
    static string Key(string path) { var f=new FileInfo(path); return path+"|"+f.Length+"|"+f.LastWriteTimeUtc.Ticks; }
    internal static async Task<Picture> Load(string path,CancellationToken ct)
    {
        var key=Key(path);
        if(Pictures.TryGet(key,out var hit)) return hit!;
        await DecodeSlots.WaitAsync(ct);
        try {
            if(Pictures.TryGet(key,out hit))return hit!;
            var value=await Task.Run(()=>Codec.Read(path),ct);
            ct.ThrowIfCancellationRequested();
            Pictures.Put(key,value);return value;
        } finally { DecodeSlots.Release(); }
    }
    internal static async Task<BitmapSource> Thumb(string path,int size,CancellationToken ct)
    {
        var key=Key(path)+"|"+size;
        if(Thumbnails.TryGet(key,out var hit))return hit!;
        await ThumbSlots.WaitAsync(ct);
        try {
            if(Thumbnails.TryGet(key,out hit))return hit!;
            var value=await Task.Run(()=>Codec.Thumbnail(path,size),ct);
            ct.ThrowIfCancellationRequested();
            Thumbnails.Put(key,value);return value;
        } finally { ThumbSlots.Release(); }
    }
}
internal sealed class MemoryCache<T>(Func<T,long> measure,long limit) where T:class
{
    readonly Dictionary<string,LinkedListNode<(string Key,T Value)>> map=new(StringComparer.OrdinalIgnoreCase);
    readonly LinkedList<(string Key,T Value)> list=new();
    long bytes;
    internal long Budget {get {lock(map)return limit;} set {lock(map){limit=value; Trim();}}}
    void Trim(){while(bytes>limit && list.Last is {} n){bytes-=measure(n.Value.Value);map.Remove(n.Value.Key);list.RemoveLast();}}
    internal bool TryGet(string key,out T? value){lock(map){if(map.TryGetValue(key,out var n)){list.Remove(n);list.AddFirst(n);value=n.Value.Value;return true;}value=null;return false;}}
    internal void Put(string key,T value){lock(map){if(map.ContainsKey(key)||measure(value)>limit)return;map[key]=list.AddFirst((key,value));bytes+=measure(value);Trim();}}
    internal void Clear(){lock(map){map.Clear();list.Clear();bytes=0;}}
}

