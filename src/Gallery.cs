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
    internal static readonly MemoryCache<Picture> Pictures = new(p => p.Bytes, 64L << 20, 2);
    internal static readonly MemoryCache<BitmapSource> Thumbnails = new(p => (long)p.PixelWidth * p.PixelHeight * 4, 12L << 20, 3);

    static string Key(string path)
    {
        var file = new FileInfo(path);
        return $"{path}|{file.Length}|{file.LastWriteTimeUtc.Ticks}";
    }

    internal static Task<Picture> Load(string path, CancellationToken ct) =>
        Pictures.GetAsync(Key(path), () => Codec.Read(path), ct);

    internal static Task<BitmapSource> Thumb(string path, int size, CancellationToken ct) =>
        Thumbnails.GetAsync($"{Key(path)}|{size}", () => Codec.Thumbnail(path, size), ct);

    internal static void Invalidate(string path)
    {
        Pictures.RemoveFile(path);
        Thumbnails.RemoveFile(path);
    }
}

internal sealed class MemoryCache<T>(Func<T,long> measure, long limit, int concurrency) where T : class
{
    readonly Dictionary<string,LinkedListNode<(string Key,T Value)>> map = new(StringComparer.OrdinalIgnoreCase);
    readonly LinkedList<(string Key,T Value)> list = new();
    readonly Dictionary<string,Task<T>> pending = new(StringComparer.OrdinalIgnoreCase);
    readonly SemaphoreSlim slots = new(concurrency, concurrency);
    long bytes;

    internal long Budget { set { lock (map) { limit = value; Trim(); } } }

    void Remove(LinkedListNode<(string Key,T Value)> node)
    {
        bytes -= measure(node.Value.Value);
        map.Remove(node.Value.Key);
        list.Remove(node);
    }

    void Trim()
    {
        while (bytes > limit && list.Last is {} node) Remove(node);
    }

    // Caller holds the lock. Completed entries use the LRU, active decodes share a task.
    Task<T>? Find(string key)
    {
        if (!map.TryGetValue(key, out var node)) return pending.GetValueOrDefault(key);
        list.Remove(node);
        list.AddFirst(node);
        return Task.FromResult(node.Value.Value);
    }

    internal async Task<T> GetAsync(string key, Func<T> decode, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Task<T>? work;
        lock (map) work = Find(key);
        if (work != null) return await work.WaitAsync(ct).ConfigureAwait(false);

        await slots.WaitAsync(ct).ConfigureAwait(false);
        bool owner = false;
        try {
            lock (map) {
                work = Find(key);
                if (work == null) {
                    ct.ThrowIfCancellationRequested();
                    // WIC cannot cancel a running decode. Keep it usable by other callers.
                    pending[key] = work = Task.Run(decode);
                    owner = true;
                }
            }
            if (!owner) return await work.WaitAsync(ct).ConfigureAwait(false);
            var value = await work.ConfigureAwait(false);
            lock (map) {
                long cost = measure(value);
                if (pending.GetValueOrDefault(key) == work && cost <= limit) {
                    map[key] = list.AddFirst((key, value));
                    bytes += cost;
                    Trim();
                }
            }
            ct.ThrowIfCancellationRequested();
            return value;
        } finally {
            if (owner) lock (map) {
                if (pending.GetValueOrDefault(key) == work) pending.Remove(key);
            }
            slots.Release();
        }
    }

    internal void RemoveFile(string path)
    {
        string prefix = path + "|";
        bool Matches(string key) => key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        lock (map) {
            foreach (var key in map.Keys.Where(Matches).ToArray()) Remove(map[key]);
            foreach (var key in pending.Keys.Where(Matches).ToArray()) pending.Remove(key);
        }
    }

    internal void Clear()
    {
        lock (map) { pending.Clear(); map.Clear(); list.Clear(); bytes = 0; }
    }
}
