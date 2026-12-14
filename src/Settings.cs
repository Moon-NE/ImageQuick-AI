using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using static ImageQuick.Ui;
namespace ImageQuick;
internal static class Adapters
{
    [DllImport("dxgi.dll")]static extern int CreateDXGIFactory1(ref Guid iid,out IntPtr factory);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate int EnumAdapter(IntPtr self,uint index,out IntPtr p);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate int GetDesc(IntPtr self,out Desc desc);
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]struct Desc{
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string Name;public uint Vendor,Device,Sub,Revision;public UIntPtr Dedicated,System,Shared;public long Luid;public uint Flags;
    }
    static T Method<T>(IntPtr p,int i) where T:Delegate=>Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(p),i*IntPtr.Size));
    internal static string[] Names(){var items=new List<string>();var iid=new Guid("770aae78-f26f-4dba-a829-253c83d1b387");if(CreateDXGIFactory1(ref iid,out var f)<0)return [];
        try{var next=Method<EnumAdapter>(f,12);for(uint i=0;next(f,i,out var a)==0;i++){try{if(Method<GetDesc>(a,10)(a,out var d)==0)items.Add(i+" · "+d.Name);}finally{Marshal.Release(a);}}}finally{Marshal.Release(f);}return items.ToArray();}
}
internal sealed partial class Viewer
{
    Task<(ReleaseInfo? Latest,bool Failed)>? updateCheck;

    long lastUpdateCheck;
    Task<(ReleaseInfo? Latest,bool Failed)> CheckForUpdates(bool force=false){
        if(updateCheck is {IsCompleted:false})return updateCheck;
        if(!force && updateCheck is {IsCompletedSuccessfully:true} && !updateCheck.Result.Failed &&
            Stopwatch.GetElapsedTime(lastUpdateCheck)<TimeSpan.FromMinutes(10)) return updateCheck;
        return updateCheck=ReadLatest();
    }
    async Task<(ReleaseInfo?,bool)> ReadLatest(){
        try{
            var latest=await Updates.Latest();
            lastUpdateCheck=Stopwatch.GetTimestamp();
            var row=(StackPanel)settingsButton.Content;
            if(row.Children.Count>1)row.Children.RemoveAt(1);
            string tip=L("设置","Settings","設定");
            if(latest!=null&&latest.Version>Updates.Current){
                tip=L("有新版本","Update available","更新があります")+" · v"+latest.Version;
                var notice=Text("v"+latest.Version,12,"Accent");notice.Margin=new(6,0,0,0);row.Children.Add(notice);
            }
            settingsButton.ToolTip=tip;System.Windows.Automation.AutomationProperties.SetName(settingsButton,tip);
            return (latest,false);
        }catch(Exception ex) when(ex is System.Net.Http.HttpRequestException or OperationCanceledException or IOException
            or System.Text.Json.JsonException or InvalidOperationException or KeyNotFoundException or InvalidDataException){
            return (null,true);
        }
    }
    void UpdateSettings(Window window, Panel panel, Action<UpdateInstall> accept)
    {
        panel.Children.Add(Text(L("当前版本", "Current version", "現在のバージョン") + "  v" + Updates.Current +
            L("  ·  支持应用内更新", "  ·  In-app updates", "  ·  アプリ内更新対応")));
        Check(panel, L("启动时检查更新", "Check for updates at startup", "起動時に更新を確認"),
            opt.CheckUpdatesOnStartup, b => opt.CheckUpdatesOnStartup = b);
        var row = new WrapPanel();
        var check = new Button { Content = L("检查更新", "Check for updates", "更新を確認") };
        var install = new Button { Visibility = Visibility.Collapsed };
        var manual = new Button { Visibility = Visibility.Collapsed,
            Content = L("打开 GitHub 发布页", "Open GitHub Releases", "GitHub リリースを開く") };
        var status = Text("");
        var bar = new ProgressBar { Maximum = 100, Height = 5, Margin = new(0, 4, 0, 4), Visibility = Visibility.Collapsed };
        row.Children.Add(check);
        row.Children.Add(install);
        row.Children.Add(manual);
        panel.Children.Add(row);
        panel.Children.Add(bar);
        panel.Children.Add(status);
        ReleaseInfo? available = null;
        CancellationTokenSource? download = null;
        string action = L("下载并重启安装", "Download & restart", "ダウンロードして再起動");
        window.Closed += (_, _) => download?.Cancel();
        check.Click += async (_, _) => await Refresh(true);
        manual.Click += (_, _) => {
            try { Process.Start(new ProcessStartInfo(Updates.ReleasesUrl) { UseShellExecute = true }); }
            catch (System.ComponentModel.Win32Exception ex) { status.Text = ex.Message; }
        };
        install.Click += async (_, _) => {
            if (download != null) { download.Cancel(); return; }
            if (available?.Package is not { } package) return;
            using var cancel = download = new CancellationTokenSource();
            check.IsEnabled = false;
            install.Content = L("取消下载", "Cancel", "キャンセル");
            bar.Value = 0;
            bar.Visibility = Visibility.Visible;
            UpdateInstall? pending = null;
            try {
                pending = new UpdateInstall(AppContext.BaseDirectory);
                string label = L("正在下载", "Downloading", "ダウンロード中");
                status.Text = label + "…";
                var progress = new Progress<int>(n => {
                    if (download == cancel && !bar.IsIndeterminate) {
                        bar.Value = n;
                        status.Text = $"{label}  {n}%";
                    }
                });
                await Updates.Download(package, pending.Archive, progress, cancel.Token);
                bar.IsIndeterminate = true;
                status.Text = L("正在校验更新文件…", "Verifying update…", "更新ファイルを確認中…");
                await pending.Prepare(available, cancel.Token);
                cancel.Token.ThrowIfCancellationRequested();
                accept(pending);
                pending = null;
                window.Close();
            } catch (OperationCanceledException) when (cancel.IsCancellationRequested) {
                status.Text = L("已取消更新。", "Update cancelled.", "更新をキャンセルしました。");
            } catch (Exception ex) {
                status.Text = L("更新未安装。请检查网络、目录写入权限和磁盘空间后重试。",
                    "Update not installed. Check your connection, write access and free disk space, then retry.",
                    "更新できませんでした。接続、書き込み権限、空き容量を確認して再試行してください。") + "\n" + ex.Message;
            } finally {
                if (pending != null) await Task.Run(pending.Dispose);
                download = null;
                install.Content = action;
                check.IsEnabled = true;
                bar.IsIndeterminate = false;
                bar.Visibility = Visibility.Collapsed;
            }
        };
        async Task Refresh(bool force = false)
        {
            check.IsEnabled = false;
            install.Visibility = manual.Visibility = Visibility.Collapsed;
            status.Text = L("正在检查 GitHub…", "Checking GitHub…", "GitHub を確認中…");
            var (latest, failed) = await CheckForUpdates(force);
            if (!window.IsVisible) return;
            check.IsEnabled = true;
            if (latest == null) {
                status.Text = failed ? L("无法读取版本信息，请重试。", "Could not read release information. Try again.", "リリース情報を取得できません。再試行してください。") :
                    L("暂未找到公开的正式版。", "No public stable release found.", "公開済みの正式版が見つかりません。");
                manual.Visibility = Visibility.Visible;
            } else if (latest.Version <= Updates.Current) {
                status.Text = L("已是最新正式版。", "You have the latest release.", "最新の正式版です。");
            } else if (latest.Package is { } package) {
                available = latest;
                string kind = package.Overlay ? L("覆盖更新包", "Update package", "差分更新") :
                    L("无匹配更新包，使用完整包", "No matching update. Full package", "対応する差分なし・完全版");
                status.Text = $"v{latest.Version}  ·  {kind}  ·  {package.Size / 1048576.0:F1} MiB";
                install.Content = action;
                install.Visibility = Visibility.Visible;
            } else {
                status.Text = $"v{latest.Version}  ·  " + L("没有可校验的安装包。", "No verifiable package available.", "検証できるパッケージがありません。");
                manual.Visibility = Visibility.Visible;
            }
        }
        window.Loaded += async (_, _) => await Refresh();
    }

    async Task<bool> RestartForUpdate(UpdateInstall update)
    {
        if (closing || transitioning || saving || working) return false;
        closing = true;
        try {
            CancelWork();
            if (!await Leave()) return false;
            IsEnabled = false;
            await update.Commit(Index >= 0 && Index < Files.Length ? Files[Index] : null);
            allowClose = true;
            Close();
            return true;
        } catch (Exception ex) {
            Message(L("无法启动更新。", "Could not start the update.", "更新を開始できません。") + "\n" + ex.Message);
            return false;
        } finally { closing = false; if (!allowClose) IsEnabled = true; }
    }

    bool SaveOptions(string fmt,ref int quality){
        var w=new Window{Owner=this,Title=L("保存选项","Save options","保存設定"),Width=440,SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner,ResizeMode=ResizeMode.NoResize};Theme(w,opt);
        var p=new StackPanel{Margin=new(20)};w.Content=p;
        p.Children.Add(Text(fmt.ToUpperInvariant(),17));p.Children.Add(Text(L("JPEG 和 WebP 将重新有损编码。JPEG 或 BMP 可能失去透明度。跨格式保存可能降低位深或丢失 ICC、EXIF、XMP 及生成参数。PNG 原格式保存会校验生成参数。","JPEG and WebP are lossy. JPEG or BMP may lose transparency. Changing formats can lose bit depth, profiles and metadata. PNG-to-PNG saves verify generation parameters.","JPEG・WebP は非可逆です。JPEG・BMP では透明情報、形式の変換では色深度・プロファイル・生成情報を失う場合があります。PNG の上書きは生成情報を検証します。")));
        int q=quality;if(fmt is "jpg" or "webp")Slider(p,L("编码质量","Quality","品質"),1,100,q,n=>q=n);
        p.Children.Add(Button(L("保存","Save","保存"),"\uE74E",()=>w.DialogResult=true));var ok=w.ShowDialog()==true;quality=q;return ok;
    }
    bool StoreSettings()
    {
        try { opt.Store(); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            Message(L("设置仅在本次运行生效，无法写入文件。","Settings could not be saved. Changes apply to this session only.","設定を保存できません。今回の起動中のみ有効です。") + "\n" + ex.Message);
            return false;
        }
    }

    async void Settings(){
        if(saving||transitioning||working||closing)return;
        UpdateInstall? pending = null;
        var w=new Window{Owner=this,Title=L("设置","Settings","設定"),Width=540,Height=690,MaxHeight=SystemParameters.WorkArea.Height-40,WindowStartupLocation=WindowStartupLocation.CenterOwner};Theme(w,opt);
        var p=new StackPanel{Margin=new(20,10,20,16)};w.Content=new ScrollViewer{Content=p,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        void Head(string text){var t=Text(text,18);t.FontWeight=FontWeights.SemiBold;t.Margin=new(0,18,0,6);p.Children.Add(t);}
        Head(L("软件更新","Software updates","ソフトウェア更新"));UpdateSettings(w,p,update => pending = update);
        Head(L("浏览","Viewer","表示"));
        Choice(p,L("界面语言（下次打开生效）","Language (next launch)","言語（次回起動時）"),["简体中文","English","日本語"],Array.IndexOf(new[]{"zh","en","ja"},opt.Language),i=>opt.Language=new[]{"zh","en","ja"}[i]);
        Choice(p,L("主题","Theme","テーマ"),[L("跟随系统","System","システム"),L("浅色","Light","ライト"),L("深色","Dark","ダーク")],Array.IndexOf(new[]{"System","Light","Dark"},opt.Theme),i=>{opt.Theme=new[]{"System","Light","Dark"}[i];Theme(this,opt);Theme(w,opt);});
        Choice(p,L("图片排序","Sort images","並び順"),[L("自然文件名","Natural name","ファイル名"),L("最近修改优先","Newest first","更新日時"),L("大文件优先","Largest first","サイズ")],(int)opt.Sort,i=>opt.Sort=(Order)i);
        Slider(p,L("缩略图 (px)","Thumbnail size (px)","サムネイル (px)"),48,144,opt.Thumb,n=>opt.Thumb=n);
        Slider(p,L("每侧预加载张数","Preload on each side","前後の先読み数"),0,2,opt.Preload,n=>opt.Preload=n);
        Slider(p,L("原图缓存 (MiB)","Image cache (MiB)","画像キャッシュ (MiB)"),32,512,opt.CacheMB,n=>opt.CacheMB=n);
        Slider(p,L("撤销历史 (MiB)","History (MiB)","履歴 (MiB)"),32,512,opt.HistoryMB,n=>opt.HistoryMB=n);
        Head(L("本地 AI","Local AI","ローカル AI"));var names=Adapters.Names();p.Children.Add(Text(string.Join("\n",names),12,"Muted"));
        var diag=Text("",12);void Details()=>diag.Text=L("最近后端 / 模型","Last backend / model","直近のエンジン / モデル")+"   "+ai.LastBackend+"  "+ai.LastModel+"\n"+L("模型加载 / 推理","Model load / inference","モデル読込 / 推論")+"   "+ai.LoadMilliseconds+" / "+ai.Milliseconds+" ms\n"+(ai.Loaded?L("推理进程已加载","Worker loaded","読込済み"):L("推理进程已释放","Worker unloaded","解放済み"))+"\n"+L("回退原因","Fallback reason","フォールバック理由")+"   "+(ai.Reason==""?"—":ai.Reason);Details();p.Children.Add(diag);
        Choice(p,L("推理后端","Inference backend","推論エンジン"),Enum.GetNames<Backend>(),(int)opt.Backend,i=>{opt.Backend=(Backend)i;ai.Release();Details();});
        Slider(p,L("GPU 设备序号（按后端）","GPU device index (per backend)","GPU 番号（エンジン別）"),0,Math.Max(1,names.Length-1),opt.Gpu,n=>{opt.Gpu=n;ai.Release();Details();});
        Slider(p,L("空闲释放时间 (分钟)","Unload after idle (minutes)","自動解放 (分)"),1,30,opt.Idle,n=>opt.Idle=n);
        p.Children.Add(Button(L("释放模型和显存","Unload models","モデルを解放"),"",()=>{ai.Release();Details();}));
        foreach(bool erase in new[]{true,false}){
            int selection=0;
            var line=Text((erase?"LaMa · ":"U²-NetP · ")+Path.GetFileName(opt.GetModel(erase).Path));p.Children.Add(line);
            p.Children.Add(Button(L("选择已适配的 ONNX 模型","Choose compatible ONNX model","互換 ONNX モデルを選択"),"",async()=>{
                var d=new OpenFileDialog{Filter="ONNX|*.onnx"};if(d.ShowDialog(w)!=true)return;try{
                    int request=++selection;
                    line.Text=L("正在校验模型，请稍候…","Verifying model, please wait…","モデルを確認中です…");
                    var hash=await Task.Run(()=>Codec.Digest(d.FileName));
                    if(!w.IsVisible || selection!=request)return;
                    if(erase){opt.EraseModel=d.FileName;opt.EraseHash=hash;}else{opt.SegModel=d.FileName;opt.SegHash=hash;}ai.Release();line.Text=Path.GetFileName(d.FileName);
                }catch(Exception ex){
                    if(!w.IsVisible)return;
                    line.Text=Path.GetFileName(opt.GetModel(erase).Path);
                    Message(ex.Message);
                }
            }));
        }
        p.Children.Add(Button(L("恢复内置模型","Use bundled models","同梱モデルに戻す"),"",()=>{opt.EraseModel=opt.SegModel=opt.EraseHash=opt.SegHash="";ai.Release();w.Close();}));
        Head(L("编辑与保存","Editing and saving","編集と保存"));Slider(p,L("默认笔刷 (px)","Default brush (px)","既定のブラシ (px)"),1,512,opt.Brush,n=>opt.Brush=n);
        Check(p,L("松开鼠标后自动应用","Apply on mouse release","マウスを離して適用"),opt.Auto,b=>opt.Auto=b);
        Slider(p,L("默认编码质量","Default quality","既定の品質"),1,100,opt.Quality,n=>opt.Quality=n);
        Check(p,L("覆盖时备份原图","Back up before overwriting","上書き前にバックアップ"),opt.Backup,b=>opt.Backup=b);
        Check(p,L("切换图片时自动保存","Auto-save on navigation","移動時に自動保存"),opt.AutoSave,b=>opt.AutoSave=b);
        p.Children.Add(Button(L("将本程序添加到默认应用候选","Register as an available viewer","既定アプリの候補に登録"),"",()=>{try{Registration.AddViewer();Message(L("已登记。请在 Windows 默认应用中选择图片格式。","Registered. Select image formats in Windows default apps.","登録しました。Windows の既定アプリで形式を選択してください。"));}catch(Exception ex){Message(ex.Message);}}));
        p.Children.Add(Button(L("Windows 默认应用设置","Windows default apps","Windows の既定アプリ"),"",()=>Process.Start(new ProcessStartInfo("ms-settings:defaultapps"){UseShellExecute=true})));
        Head(L("免责声明","Disclaimer","免責事項"));
        p.Children.Add(Text(L(
            "本软件按现状提供。AI 处理结果可能与预期不同，请自行核对。覆盖保存会替换原图，请先备份重要图片。",
            "This software is provided as is. Please review AI edits, as results may differ from what you expect. Saving overwrites the original image. Back up important images first.",
            "本ソフトウェアは現状のまま提供されます。AI による編集結果が意図と異なる場合がありますので、ご確認ください。保存すると元の画像が上書きされます。大切な画像は事前にバックアップしてください。")));
        var credit=Text(L("制作人：Moon_NE","Created by Moon_NE","制作者：Moon_NE"),14);
        credit.FontWeight=FontWeights.SemiBold;credit.Margin=new(0,10,0,12);p.Children.Add(credit);
        p.Children.Add(Button(L("第三方组件与模型许可","Third-party and model licenses","第三者提供のソフトウェア・モデルのライセンス"),"",()=>{
            string file=Path.Combine(AppContext.BaseDirectory,opt.Language=="zh"?"第三方组件.md":"THIRD_PARTY.md");
            try{var info=new ProcessStartInfo("notepad.exe"){UseShellExecute=false};info.ArgumentList.Add(file);Process.Start(info);}
            catch(Exception ex){Message(ex.Message);}
        }));
        p.Children.Add(Button(L("完成","Done","完了"),"",w.Close));var old=opt.Sort;w.ShowDialog();
        bool stored = StoreSettings();
        if (pending != null) {
            if (stored && await RestartForUpdate(pending)) { pending.Dispose(); return; }
            await Task.Run(pending.Dispose);
        }
        ApplyCache();SetupStrip();CanvasView.BrushSize=opt.Brush;if(CanvasView.Tool!=Tool.Crop)Panel();
        if (old != opt.Sort) await RefreshOrder();
        Preload();Status();
    }
}

