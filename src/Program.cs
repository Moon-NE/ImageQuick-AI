using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Runtime.InteropServices;
namespace ImageQuick;
internal static class Program
{
    [STAThread] static int Main(string[] args){
        if(args.Length==5&&args[0]=="--install-update")return UpdateInstall.Run(args);
        System.Windows.Media.RenderOptions.ProcessRenderMode=System.Windows.Interop.RenderMode.SoftwareOnly;
        if(args.Length==3&&args[0]=="--worker")return Worker.MainLoop(Enum.Parse<Backend>(args[1]),int.Parse(args[2]));
        if(args.Length==4&&args[0]=="--quality"){
            Directory.CreateDirectory(args[1]);var notes=new List<string>();
            try{Quality.Run(args[1],args[2],notes,Enum.Parse<Backend>(args[3]));return 0;}
            catch(Exception ex){notes.Add(ex.ToString());return 1;}
            finally{File.WriteAllLines(Path.Combine(args[1],"quality-metrics.txt"),notes);}
        }
        if(args.Length==2&&args[0]=="--probe")return Compatibility.Run(args[1]);
        if(args.Length>=1&&args[0]=="--check")return Verification.Run(args.Skip(1).ToArray());
        if(args.Length>=3&&args[0]=="--benchmark")return Benchmark.Run(args[1],args[2],args.ElementAtOrDefault(3));
        if(args.Length>=2&&args[0]=="--ui-check")return UiCheck.Run(args[1]);
        if(args.Length==2&&args[0]=="--preview-clipboard-check")return UiCheck.Run(args[1],true);
        // Keep the executable in place while this viewer has an open document.
        using var running=File.OpenRead(Environment.ProcessPath!);
        var app=new Application();var options=Options.Load();var window=new Viewer(options);
        UpdateInstall.OnRestart(window,options);
        if(args.Length>0)window.Loaded+=async(_,_)=>await window.Open(args[0]);
        return app.Run(window);
    }
}

