using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32;
namespace ImageQuick;
internal sealed class Options
{
    public string Language{get;set;}="zh"; public string Theme{get;set;}="System";
    public Order Sort{get;set;} public int Thumb{get;set;}=80;public int Preload{get;set;}=1;
    public int CacheMB{get;set;}=64;public int HistoryMB{get;set;}=128;
    public Backend Backend{get;set;} public int Gpu{get;set;} public int Idle{get;set;}=3;
    public int Brush{get;set;}=48;public bool Auto{get;set;}=true;public int Quality{get;set;}=95;
    public bool Backup{get;set;} public bool AutoSave{get;set;}
    public bool CheckUpdatesOnStartup{get;set;}
    public string EraseModel{get;set;}="";public string EraseHash{get;set;}="";public string SegModel{get;set;}="";public string SegHash{get;set;}="";
    internal Model GetModel(bool erase)=>erase && EraseModel!=""?new(EraseModel,EraseHash):!erase&&SegModel!=""?new(SegModel,SegHash):Models.Default(erase);
    internal static string FilePath=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ImageQuickAI","settings.json");
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
    internal string? LoadError { get; private set; }

    internal static Options Load(string? path = null)
    {
        try {
            var options = JsonSerializer.Deserialize<Options>(File.ReadAllText(path ?? FilePath))
                ?? throw new JsonException("Empty settings");
            options.Thumb = Math.Clamp(options.Thumb, 48, 144);
            options.Preload = Math.Clamp(options.Preload, 0, 2);
            options.CacheMB = Math.Clamp(options.CacheMB, 32, 1024);
            options.HistoryMB = Math.Clamp(options.HistoryMB, 32, 1024);
            options.Idle = Math.Clamp(options.Idle, 1, 30);
            options.Brush = Math.Clamp(options.Brush, 1, 512);
            options.Quality = Math.Clamp(options.Quality, 1, 100);
            options.Gpu = Math.Max(0, options.Gpu);
            if (!Enum.IsDefined(options.Sort)) options.Sort = Order.Name;
            if (!Enum.IsDefined(options.Backend)) options.Backend = Backend.Auto;
            options.EraseModel ??= "";
            options.SegModel ??= "";
            options.EraseHash ??= "";
            options.SegHash ??= "";
            return options;
        } catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) {
            return new();
        } catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) {
            return new() { LoadError = ex.Message };
        }
    }

    internal void Store(string? path = null)
    {
        path ??= FilePath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string tmp = path + "." + Guid.NewGuid().ToString("N");
        try {
            File.WriteAllText(tmp, JsonSerializer.Serialize(this));
            if (LoadError != null && File.Exists(path))
                File.Replace(tmp, path, tmp + ".bak");
            else File.Move(tmp, path, true);
            LoadError = null;
        } finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }
    internal bool Dark=>Theme=="Dark"||Theme=="System" && Convert.ToInt32(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","AppsUseLightTheme",1))==0;
    internal string L(string zh,string en,string ja)=>Language switch {"en"=>en,"ja"=>ja,_=>zh};
}

