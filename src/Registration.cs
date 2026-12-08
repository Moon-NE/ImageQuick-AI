using Microsoft.Win32;
namespace ImageQuick;
internal static class Registration
{
    internal static void AddViewer(){
        string exe=Environment.ProcessPath!,command="\""+exe+"\" \"%1\"";
        const string prog="ImageQuickAI.Image",caps=@"Software\ImageQuickAI\Capabilities";
        using var app=Registry.CurrentUser.CreateSubKey(@"Software\Classes\"+prog);
        app.SetValue(null,"ImageQuick AI image");
        using(var open=app.CreateSubKey(@"shell\open\command"))open.SetValue(null,command);
        using(var icon=app.CreateSubKey("DefaultIcon"))icon.SetValue(null,"\""+exe+"\",0");
        using var cap=Registry.CurrentUser.CreateSubKey(caps);cap.SetValue("ApplicationName","ImageQuick AI");cap.SetValue("ApplicationDescription","Offline image viewer and editor");cap.SetValue("ApplicationIcon",exe+",0");
        using var formats=cap.CreateSubKey("FileAssociations");foreach(var ext in Gallery.Extensions)formats.SetValue(ext,prog);
        using var registered=Registry.CurrentUser.CreateSubKey(@"Software\RegisteredApplications");registered.SetValue("ImageQuick AI",caps);
    }
}

