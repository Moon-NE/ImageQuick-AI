using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ImageQuick;

internal sealed record UpdatePackage(string Url, long Size, string Hash, bool Overlay);
internal sealed record ReleaseInfo(Version Version, UpdatePackage? Package);

internal static class Updates
{
    const string Repository = "Moon-NE/ImageQuick-AI";
    internal const string ReleasesUrl = "https://github.com/" + Repository + "/releases";
    static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 2 << 20 };
    internal static readonly Version Current = Normalize(typeof(Updates).Assembly.GetName().Version!);

    internal static Version Normalize(Version v) => v.Revision > 0 ? v : new(v.Major, v.Minor, Math.Max(0, v.Build));

    internal static ReleaseInfo Parse(JsonElement release, Version installed)
    {
        string tag = release.GetProperty("tag_name").GetString() ?? "";
        string number = tag.StartsWith('v') || tag.StartsWith('V') ? tag[1..] : tag;
        if (!number.All(c => char.IsAsciiDigit(c) || c == '.') || !Version.TryParse(number, out var version))
            throw new InvalidDataException("Invalid release version");
        version = Normalize(version);
        UpdatePackage? best = null;
        foreach (var asset in release.GetProperty("assets").EnumerateArray()) {
            string name = asset.GetProperty("name").GetString() ?? "";
            bool overlay = name != "ImageQuickAI-win-x64.zip";
            if (overlay) {
                var match = Regex.Match(name, @"\AImageQuickAI-update-(v[0-9]+(?:\.[0-9]+){2,3}-)+to-v([0-9.]+)-win-x64\.zip\z");
                if (!match.Success || match.Groups[2].Value != version.ToString() ||
                    !match.Groups[1].Captures.Any(c => c.Value == $"v{installed}-")) continue;
            }
            if (asset.GetProperty("state").GetString() != "uploaded" ||
                !asset.TryGetProperty("size", out var size) || !size.TryGetInt64(out long length) ||
                length is <= 0 or > 1_073_741_824 ||
                !asset.TryGetProperty("digest", out var digest) || digest.GetString() is not string hash ||
                !Regex.IsMatch(hash, @"\Asha256:[0-9A-Fa-f]{64}\z")) continue;
            if (best == null || overlay && !best.Overlay || overlay == best.Overlay && length < best.Size)
                best = new($"{ReleasesUrl}/download/{tag}/{name}", length, hash[7..], overlay);
        }
        return new(version, best);
    }

    internal static async Task<ReleaseInfo?> Latest()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{Repository}/releases/latest");
        request.Headers.UserAgent.ParseAdd("ImageQuickAI/" + Current);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var response = await Client.SendAsync(request).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        using var data = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false));
        return Parse(data.RootElement, Current);
    }

    internal static async Task Download(UpdatePackage package, string path, IProgress<int> progress, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, package.Url);
        request.Headers.UserAgent.ParseAdd("ImageQuickAI/" + Current);
        using var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength is long size && size != package.Size)
            throw new InvalidDataException("Unexpected download length");
        using var source = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = new byte[131072];
        long total = 0;
        int last = -1;
        while (true) {
            timeout.CancelAfter(TimeSpan.FromSeconds(45));
            int read = await source.ReadAsync(buffer, timeout.Token).ConfigureAwait(false);
            if (read == 0) break;
            total += read;
            if (total > package.Size) throw new InvalidDataException("Download exceeds declared size");
            hash.AppendData(buffer, 0, read);
            await output.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
            int percent = (int)(total * 100 / package.Size);
            if (last != percent) progress.Report(last = percent);
        }
        if (total != package.Size || !package.Hash.Equals(Convert.ToHexString(hash.GetHashAndReset()), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("SHA-256 / size mismatch");
    }
}
