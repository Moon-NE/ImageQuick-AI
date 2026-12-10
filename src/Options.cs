using System.IO;
using System.Text.Json;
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
    internal static Options Load(){try{return JsonSerializer.Deserialize<Options>(File.ReadAllText(FilePath))??new();}catch{return new();}}
    internal void Store(){Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);string tmp=FilePath+"."+Guid.NewGuid().ToString("N");try{File.WriteAllText(tmp,JsonSerializer.Serialize(this));File.Move(tmp,FilePath,true);}finally{if(File.Exists(tmp))File.Delete(tmp);}}
    internal bool Dark=>Theme=="Dark"||Theme=="System" && Convert.ToInt32(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","AppsUseLightTheme",1))==0;
    internal string L(string zh,string en,string ja)=>Language switch {"en"=>en,"ja"=>ja,_=>zh};
}

