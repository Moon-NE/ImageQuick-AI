using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ImageQuick;

internal static class PreviewShell
{
    [ComImport, Guid("973810AE-9599-4B88-9E4D-6EE98C9552DA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IEnumAssocHandlers {
        [PreserveSig] int Next(uint count, out IAssocHandler handler, out uint fetched);
    }
    [ComImport, Guid("F04061AC-1659-4A3F-A954-775AA57FC083"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAssocHandler {
        void GetName([MarshalAs(UnmanagedType.LPWStr)] out string name);
        [PreserveSig] int GetUIName([MarshalAs(UnmanagedType.LPWStr)] out string name);
        void GetIconLocation([MarshalAs(UnmanagedType.LPWStr)] out string path, out int index);
        [PreserveSig] int IsRecommended();
        void MakeDefault([MarshalAs(UnmanagedType.LPWStr)] string description);
        void Invoke(IDataObject data);
    }
    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItem {
        void BindToHandler(IntPtr bindContext, in Guid handler, in Guid iid, out IDataObject data);
    }
    [DllImport("shell32.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
    static extern int SHAssocEnumHandlers(string extension, uint filter, out IEnumAssocHandlers handlers);
    [DllImport("shell32.dll", CharSet=CharSet.Unicode, ExactSpelling=true, PreserveSig=false)]
    static extern void SHCreateItemFromParsingName(string path, IntPtr bindContext, in Guid iid, out IShellItem item);
    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
    struct OpenAsInfo { public string File; public string? Class; public uint Flags; }
    [DllImport("shell32.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
    static extern int SHOpenWithDialog(IntPtr parent, in OpenAsInfo info);

    [DllImport("shell32.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
    static extern int SHParseDisplayName(string name, IntPtr bindContext, out IntPtr item, uint attributes, IntPtr resultAttributes);
    [DllImport("shell32.dll", ExactSpelling=true)]
    static extern int SHOpenFolderAndSelectItems(IntPtr item, uint count, IntPtr children, uint flags);

    internal static void RevealFile(string path)
    {
        if (File.Exists(path)) {
            int result = SHParseDisplayName(path, IntPtr.Zero, out var item, 0, IntPtr.Zero);
            try {
                // With no child list, the shell opens the parent of this absolute item and selects it.
                if (result >= 0 && item != IntPtr.Zero && SHOpenFolderAndSelectItems(item, 0, IntPtr.Zero, 0) >= 0)
                    return;
            } finally { Marshal.FreeCoTaskMem(item); }
        }
        // A file can be moved while its preview is still open.
        var directory = Path.GetDirectoryName(path);
        if (directory == null || !Directory.Exists(directory)) throw new DirectoryNotFoundException(directory ?? path);
        using var explorer = Process.Start(new ProcessStartInfo(directory) { UseShellExecute = true, Verb = "open" });
    }

    internal sealed record AssociatedApp(string Name, Action<string> Open);
    internal static IEnumerable<AssociatedApp> RecommendedApps(string path)
    {
        const uint recommended = 1;
        if (SHAssocEnumHandlers(Path.GetExtension(path), recommended, out var handlers) < 0) yield break;
        try {
            var seen = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
            while (handlers.Next(1, out var handler, out uint fetched) == 0 && fetched == 1) {
                if (handler.GetUIName(out var name) == 0 && !string.IsNullOrWhiteSpace(name) && seen.Add(name))
                    yield return new(name, file => OpenAssociatedFile(handler, file));
            }
        } finally { Marshal.ReleaseComObject(handlers); }
    }

    static void OpenAssociatedFile(IAssocHandler handler, string path)
    {
        SHCreateItemFromParsingName(path, IntPtr.Zero, typeof(IShellItem).GUID, out var item);
        try {
            Guid dataHandler = new("B8C0BD9F-ED24-455C-83E6-D5390C4FE8C4"); // BHID_DataObject
            item.BindToHandler(IntPtr.Zero, dataHandler, typeof(IDataObject).GUID, out var data);
            try { handler.Invoke(data); } finally { Marshal.ReleaseComObject(data); }
        } finally { Marshal.ReleaseComObject(item); }
    }

    internal static void ChooseApplication(IntPtr parent, string path)
    {
        const uint execute = 4;
        int result = SHOpenWithDialog(parent, new OpenAsInfo { File = path, Flags = execute });
        if (result != unchecked((int)0x800704C7)) Marshal.ThrowExceptionForHR(result);
    }

    [DllImport("user32.dll", EntryPoint="SystemParametersInfoW", CharSet=CharSet.Unicode, SetLastError=true)]
    static extern bool GetWallpaper(uint action, uint length, StringBuilder path, uint flags);
    [DllImport("user32.dll", EntryPoint="SystemParametersInfoW", CharSet=CharSet.Unicode, SetLastError=true)]
    static extern bool SetWallpaperPath(uint action, uint parameter, string path, uint flags);

    internal static void SetWallpaper(BitmapSource image)
    {
        var directory = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(Options.FilePath)!, "Backgrounds"));
        var current = new StringBuilder(32768);
        if (!GetWallpaper(0x0073, (uint)current.Capacity, current, 0)) throw new Win32Exception();
        string path = Path.Combine(directory.FullName, "Desktop.bmp");
        if (string.Equals(current.ToString(), path, StringComparison.OrdinalIgnoreCase))
            path = Path.Combine(directory.FullName, "Desktop2.bmp");
        string temp = Path.Combine(directory.FullName, Guid.NewGuid().ToString("N") + ".tmp");
        try {
            var encoder = new BmpBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(Pixels.Convert(image, PixelFormats.Bgr24)));
            using (var output = File.Create(temp)) encoder.Save(output);
            File.Move(temp, path, true);
            if (!SetWallpaperPath(0x0014, 0, path, 3)) throw new Win32Exception();
        } finally { File.Delete(temp); }
    }
}
