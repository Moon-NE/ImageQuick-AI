using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;

namespace ImageQuick;

// The helper runs from a private copy of this build. It cannot replace anything
// until the viewer accepts the user's save decision and exits normally.
internal sealed class UpdateInstall : IDisposable
{
    const string Exe = "ImageQuickAI.exe", Prefix = ".imagequick-update-";
    const string RestartKey = "IMAGEQUICK_UPDATE_RESTART";
    readonly string stage;
    Process? helper;
    bool committed;

    internal UpdateInstall(string root)
    {
        stage = Path.Combine(root, Prefix + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
    }

    internal string Archive => Path.Combine(stage, "package.zip");

    internal async Task Prepare(ReleaseInfo release, CancellationToken token)
    {
        var package = release.Package!;
        if (release.Version <= Updates.Current) throw new InvalidDataException("Not a newer version");
        string runner = Path.Combine(stage, "runner");
        await Task.Run(() => CopyRunner(runner, package.Overlay, token), token).ConfigureAwait(false);
        var start = new ProcessStartInfo(Path.Combine(runner, Exe)) {
            WorkingDirectory = runner, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true,
            ArgumentList = { "--install-update", Environment.ProcessId.ToString(), release.Version.ToString(),
                package.Hash, package.Overlay ? "overlay" : "full" }
        };
        helper = Process.Start(start) ?? throw new IOException("Cannot start update helper");
        string? result = await helper.StandardOutput.ReadLineAsync(token).AsTask()
            .WaitAsync(TimeSpan.FromMinutes(3), token).ConfigureAwait(false);
        if (result != "READY") throw new InvalidDataException(result ?? "Update helper stopped");
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern bool CreateHardLink(string link, string file, IntPtr security);

    void CopyRunner(string runner, bool overlay, CancellationToken token)
    {
        Directory.CreateDirectory(runner);
        const string deps = "ImageQuickAI.deps.json";
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Exe, deps, "ImageQuickAI.runtimeconfig.json" };
        string root = Directory.GetParent(stage)!.FullName;
        // On NTFS, share unchanged runtime files. Updated files must be independent
        // so Windows can replace the originals while this helper is running.
        var changed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (overlay) {
            using var zip = ZipFile.OpenRead(Archive);
            foreach (var entry in zip.Entries) changed.Add(entry.FullName);
        }
        using var json = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root, deps)));
        var target = json.RootElement.GetProperty("runtimeTarget").GetProperty("name").GetString()!;
        foreach (var lib in json.RootElement.GetProperty("targets").GetProperty(target).EnumerateObject())
            foreach (string kind in new[] { "runtime", "native" })
                if (lib.Value.TryGetProperty(kind, out var group))
                    foreach (var file in group.EnumerateObject())
                        if (file.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) files.Add(Path.GetFileName(file.Name));
        foreach (string file in files) {
            token.ThrowIfCancellationRequested();
            string source = Path.Combine(root, file), copy = Path.Combine(runner, file);
            if (!overlay || changed.Contains(file) || !CreateHardLink(copy, source, IntPtr.Zero)) File.Copy(source, copy);
        }
    }

    internal async Task Commit(string? image)
    {
        if (helper == null || helper.HasExited) throw new IOException("Update helper is no longer running");
        helper.StandardInput.WriteLine(JsonSerializer.Serialize(image ?? ""));
        helper.StandardInput.Flush();
        string? result = await helper.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10));
        if (result != "ACCEPTED") throw new IOException(result ?? "Update helper did not respond");
        committed = true;
    }

    public void Dispose()
    {
        if (!committed) {
            try {
                if (helper != null && !helper.HasExited) {
                    helper.StandardInput.Close();
                    if (!helper.WaitForExit(250)) { helper.Kill(); helper.WaitForExit(5000); }
                }
                Cleanup(stage);
            } catch (Exception ex) { Trace.TraceWarning(ex.Message); }
        }
        helper?.Dispose();
    }

    static void Cleanup(string directory)
    {
        if (Directory.Exists(directory) && !File.Exists(Path.Combine(directory, "keep-backup")))
            Directory.Delete(directory, true);
    }

    internal static int Run(string[] args)
    {
        using var output = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
        using var input = new StreamReader(Console.OpenStandardInput());
        string? log = null;
        try {
            var runner = new DirectoryInfo(AppContext.BaseDirectory);
            var stage = runner.Parent!;
            string root = stage.Parent!.FullName;
            if (runner.Name != "runner" || !stage.Name.StartsWith(Prefix, StringComparison.Ordinal) ||
                !Guid.TryParseExact(stage.Name[Prefix.Length..], "N", out var id)) return 1;
            using var parent = Process.GetProcessById(int.Parse(args[1]));
            _ = parent.Handle;
            if (!string.Equals(parent.MainModule?.FileName, Path.Combine(root, Exe), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Unexpected update parent");
            var version = Version.Parse(args[2]);
            if (version <= Updates.Current) return 1;
            using var guard = new FileStream(Path.Combine(root, ".imagequick-update.lock"), FileMode.CreateNew,
                FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
            if (FileVersionInfo.GetVersionInfo(Path.Combine(root, Exe)).ProductVersion?.Split('+')[0] != Updates.Current.ToString())
                throw new InvalidDataException("The installed version changed. Restart and check again.");
            var files = Extract(root, stage.FullName, version, args[3], args[4] == "overlay");
            output.WriteLine("READY");
            string? line = input.ReadLine();
            if (line == null) return 1;
            string image = JsonSerializer.Deserialize<string>(line) ?? "";
            log = Path.Combine(stage.FullName, "install-error.txt");
            output.WriteLine("ACCEPTED");
            if (!parent.WaitForExit(30000)) throw new TimeoutException("Viewer did not close");
            if (parent.ExitCode != 0) throw new IOException("Viewer exit code " + parent.ExitCode);
            try {
                Apply(root, stage.FullName, files, () => Restart(root, image, id, null));
                return 0;
            } catch (Exception ex) {
                if (File.Exists(Path.Combine(stage.FullName, "keep-backup"))) throw;
                Restart(root, image, id, ex.Message);
                return 2;
            }
        } catch (Exception ex) {
            if (log == null) output.WriteLine(ex.Message);
            else {
                try { File.WriteAllText(log, ex.ToString()); } catch (Exception e) { Trace.TraceWarning(e.Message); }
                var opt = Options.Load();
                string alert = opt.L("更新未完成。请保留备份及错误记录。", "Update incomplete. Keep the backup and error log.",
                    "更新が完了しませんでした。バックアップとエラーログを保管してください。");
                MessageBox.Show(alert + "\n" + ex.Message + "\n" + log, "ImageQuick AI", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            return 1;
        }
    }

    internal static string[] Extract(string root, string stage, Version target, string digest, bool overlay)
    {
        using var stream = File.OpenRead(Path.Combine(stage, "package.zip"));
        if (!Convert.ToHexString(SHA256.HashData(stream)).Equals(digest, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("SHA-256 mismatch");
        stream.Position = 0;
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long remaining = 2L << 30;
        string prefix = overlay ? "" : "ImageQuickAI/";
        foreach (var entry in zip.Entries) {
            if (!entry.FullName.StartsWith(prefix, StringComparison.Ordinal) || files.Count >= 2048 || entry.Length > remaining)
                throw new InvalidDataException("Unexpected package layout or size");
            remaining -= entry.Length;
            string name = entry.FullName[prefix.Length..];
            string[] parts = name.Split('/');
            if (parts.Any(p => p.Length == 0 || p.EndsWith('.') || p.EndsWith(' ') || p.Contains('~') ||
                p.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || p.Equals("settings.json", StringComparison.OrdinalIgnoreCase)) ||
                !Allowed(parts) || !files.Add(name) || (entry.ExternalAttributes & 0xf0000000) == 0xa0000000 ||
                (entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("Unexpected update path: " + name);
            CheckDestination(root, name);
            string path = Path.Combine(stage, "new", name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            entry.ExtractToFile(path);
        }
        if (!files.Contains(Exe) || !files.Contains("ImageQuickAI.dll") ||
            (!overlay && !new[] { "ImageQuickAI.deps.json", "ImageQuickAI.runtimeconfig.json", "coreclr.dll",
                "providers/cpu/onnxruntime.dll", "providers/directml/DirectML.dll",
                "models/inpainting/lama.onnx", "models/segmentation/u2netp.onnx" }.All(files.Contains)) ||
            Updates.Normalize(AssemblyName.GetAssemblyName(Path.Combine(stage, "new", "ImageQuickAI.dll")).Version!) != target ||
            FileVersionInfo.GetVersionInfo(Path.Combine(stage, "new", Exe)).ProductVersion?.Split('+')[0] != target.ToString())
            throw new InvalidDataException("Unexpected application version");
        return files.OrderBy(name => name == Exe ? 0 : 1).ToArray();
    }

    static bool Allowed(string[] parts) => parts switch {
        [var file] => file.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ||
            file is Exe or "createdump.exe" or "ImageQuickAI.deps.json" or "ImageQuickAI.runtimeconfig.json" or "models.json"
                or "USER_GUIDE.md" or "使用说明.md" or "THIRD_PARTY.md" or "第三方组件.md" or "检查本机兼容性.cmd" or "station-lamp-before-after.png",
        ["ja" or "zh-Hans", var file] => file.EndsWith(".resources.dll", StringComparison.OrdinalIgnoreCase),
        ["licenses", var folder, ..] => !folder.Equals("cuda", StringComparison.OrdinalIgnoreCase),
        ["providers", "cpu" or "directml", var file] => file.EndsWith(".dll", StringComparison.OrdinalIgnoreCase),
        ["models", "inpainting", "lama.onnx"] or ["models", "segmentation", "u2netp.onnx"] => true,
        _ => false
    };

    static void CheckDestination(string root, string name)
    {
        string path = root;
        foreach (var part in name.Split('/')) {
            path = Path.Combine(path, part);
            if ((Directory.Exists(path) || File.Exists(path)) && File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("Linked update path: " + path);
        }
    }

    internal static void Apply(string root, string stage, string[] files, Action restart)
    {
        var installed = new Stack<(string Target, string? Backup)>();
        try {
            foreach (string name in files) {
                CheckDestination(root, name);
                string source = Path.Combine(stage, "new", name), target = Path.Combine(root, name);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                string? backup = null;
                if (File.Exists(target)) {
                    backup = Path.Combine(stage, "backup", name);
                    Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
                    File.Replace(source, target, backup);
                } else File.Move(source, target);
                installed.Push((target, backup));
            }
            restart();
        } catch (Exception error) {
            var failures = new List<Exception>();
            while (installed.TryPop(out var item)) {
                try {
                    if (item.Backup == null) File.Delete(item.Target);
                    else File.Move(item.Backup, item.Target, true);
                } catch (Exception ex) { failures.Add(ex); }
            }
            if (failures.Count > 0) {
                File.WriteAllText(Path.Combine(stage, "keep-backup"), error.ToString());
                throw new AggregateException("Backup: " + stage, failures.Prepend(error));
            }
            throw;
        }
    }

    static void Restart(string root, string image, Guid id, string? error)
    {
        var info = new ProcessStartInfo(Path.Combine(root, Exe)) { UseShellExecute = false, WorkingDirectory = root };
        if (File.Exists(image)) info.ArgumentList.Add(image);
        info.Environment[RestartKey] = $"{id:N}|{Environment.ProcessId}|{error}";
        using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, @"Local\ImageQuickAI-" + id);
        using var app = Process.Start(info) ?? throw new IOException("Cannot restart ImageQuick AI");
        for (int i = 0; i < 300 && !ready.WaitOne(100); i++)
            if (app.HasExited && app.ExitCode != 0) throw new IOException("Startup failed: " + app.ExitCode);
    }

    internal static void OnRestart(Viewer viewer, Options options)
    {
        string? value = Environment.GetEnvironmentVariable(RestartKey);
        if (value == null) return;
        Environment.SetEnvironmentVariable(RestartKey, null);
        string[] parts = value.Split('|', 3);
        if (parts.Length != 3 || !Guid.TryParseExact(parts[0], "N", out var id) || !int.TryParse(parts[1], out int pid)) return;
        viewer.SourceInitialized += async (_, _) => {
            try {
                using var ready = EventWaitHandle.OpenExisting(@"Local\ImageQuickAI-" + id);
                ready.Set();
                using var helper = Process.GetProcessById(pid);
                await helper.WaitForExitAsync();
            } catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or WaitHandleCannotBeOpenedException) {
                Trace.TraceInformation(ex.Message);
            }
            try { await Task.Run(() => Cleanup(Path.Combine(AppContext.BaseDirectory, Prefix + id.ToString("N")))); }
            catch (Exception ex) { Trace.TraceWarning(ex.Message); }
        };
        if (parts[2] != "") viewer.Loaded += (_, _) => MessageBox.Show(viewer,
            options.L("更新失败，已恢复原版本。", "Update failed. The previous version was restored.", "更新に失敗したため、元のバージョンに戻しました。")
            + "\n" + parts[2], "ImageQuick AI", MessageBoxButton.OK, MessageBoxImage.Warning);
    }
}
