using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace ImageQuick;

internal sealed record ReleaseInfo(Version Version,string DownloadUrl,bool HasPackage);

internal static class Updates
{
    const string Repository="Moon-NE/ImageQuick-AI";
    const string Package="ImageQuickAI-win-x64.zip";
    internal const string ReleasesUrl="https://github.com/"+Repository+"/releases";
    static readonly HttpClient Client=new(){Timeout=TimeSpan.FromSeconds(10)};
    internal static readonly Version Current=Normalize(typeof(Updates).Assembly.GetName().Version!);

    static Version Normalize(Version v)=>v.Revision>0?v:new(v.Major,v.Minor,Math.Max(0,v.Build));

    internal static ReleaseInfo Parse(JsonElement release){
        string tag=release.GetProperty("tag_name").GetString()??"";
        string number=tag.StartsWith('v')||tag.StartsWith('V')?tag[1..]:tag;
        if(!number.All(c=>char.IsAsciiDigit(c)||c=='.')||!Version.TryParse(number,out var version))
            throw new InvalidDataException("Invalid release version");
        bool hasPackage=release.GetProperty("assets").EnumerateArray().Any(asset=>
            asset.GetProperty("name").GetString()==Package&&asset.GetProperty("state").GetString()=="uploaded");
        string url=hasPackage?$"{ReleasesUrl}/download/{tag}/{Package}":$"{ReleasesUrl}/tag/{tag}";
        return new(Normalize(version),url,hasPackage);
    }

    internal static async Task<ReleaseInfo?> Latest(){
        using var request=new HttpRequestMessage(HttpMethod.Get,$"https://api.github.com/repos/{Repository}/releases/latest");
        request.Headers.UserAgent.ParseAdd("ImageQuickAI/"+Current);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var response=await Client.SendAsync(request).ConfigureAwait(false);
        if(response.StatusCode==HttpStatusCode.NotFound)return null;
        response.EnsureSuccessStatusCode();
        using var data=JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false));
        return Parse(data.RootElement);
    }
}
