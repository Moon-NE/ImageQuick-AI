using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Microsoft.VisualBasic.FileIO;

namespace ImageQuick;

internal sealed partial class Viewer
{
    internal Task Open(string path) => ChangePicture(path, 0);
    internal Task<bool> Navigate(int index) => ChangePicture(null, index);

    // A navigation owns the window until the old document is saved/discarded and
    // its replacement decoded. No user command may commit to either half-way.
    async Task<bool> ChangePicture(string? path, int index)
    {
        if (transitioning || saving || closing) return false;
        if (path == null) {
            if ((uint)index >= Files.Length) return false;
            if (index == Index) { grid = false; Status(); return true; }
        }
        transitioning = true;
        try {
            CanvasView.EndGesture();
            if (!await Leave()) return false;
            CancelWork();
            Status();
            var files = Files;
            if (path != null) {
                string full = Path.GetFullPath(path);
                bool directory = Directory.Exists(full);
                files = await Task.Run(() => Gallery.Scan(directory ? full : Path.GetDirectoryName(full)!, opt.Sort));
                index = directory ? 0 : FindPath(files, full);
                if ((uint)index >= files.Length) {
                    Message(L("文件夹中没有可打开的图片。","No supported images were found.","対応する画像がありません。"));
                    return false;
                }
            }
            // An explicit reopen must see an external replacement even when its size
            // and last-write timestamp happen to match the cached file.
            if (path != null) Gallery.Invalidate(files[index]);
            var picture = await Gallery.Load(files[index], CancellationToken.None);
            ShowPicture(files, index, picture);
            return true;
        } catch (Exception ex) { Message(ex.Message); return false; }
        finally { transitioning = false; Status(); }
    }

    static int FindPath(string[] files, string path) =>
        Array.FindIndex(files, f => string.Equals(f, path, StringComparison.OrdinalIgnoreCase));

    void SetFiles(string[] files, int index)
    {
        // Menu callbacks capture a document and its undo stack.
        if (CanvasView.ContextMenu is { HasItems: true } menu) menu.Items.Clear();
        Index = index;
        if (files == Files) return;
        selecting = true;
        try { Files = files; strip.ItemsSource = Files; }
        finally { selecting = false; }
        if (grid) GridItems();
        else album.ItemsSource = null;
    }

    void ShowPicture(string[] files, int index, Picture pic)
    {
        grid = editing = compare = false;
        SetFiles(files, index);
        Doc = new(pic, (long)opt.HistoryMB << 20);
        CanvasView.Tool = Tool.View;
        CanvasView.Reset(pic.Image);
        task.Text = "";
        SelectIndex();
        Preload();
    }

    async Task RefreshOrder()
    {
        if (Index < 0) return;
        transitioning = true;
        try {
            Status();
            string current = Files[Index];
            var files = await Task.Run(() => Gallery.Scan(Path.GetDirectoryName(current)!, opt.Sort));
            int index = FindPath(files, current);
            if (index < 0) throw new FileNotFoundException(L("当前文件已移走，保留原列表。", "File moved. Keeping the current list.", "ファイルが移動されました。元の一覧を保持します。"));
            SetFiles(files, index);
            SelectIndex();
        } catch (Exception ex) { Message(ex.Message); }
        finally { transitioning = false; Status(); }
    }

    async void Preload()
    {
        load.Cancel();
        load.Dispose();
        var token = (load = new()).Token;
        var files = Files;
        int index = Index;
        if (index < 0) return;
        for (int distance = 1; distance <= opt.Preload; distance++) {
            foreach (int i in new[] { index + distance, index - distance }) {
                if ((uint)i >= files.Length) continue;
                try { await Gallery.Load(files[i], token); }
                catch (OperationCanceledException) { return; }
                catch (Exception ex) when (ex is not OutOfMemoryException) {
                    // Opening this file explicitly will report the error to the user.
                    System.Diagnostics.Trace.TraceWarning("Preload: {0}", ex.Message);
                }
            }
        }
    }

    async Task<bool> Leave(){
        if (Doc == null || (!Doc.Dirty && !HasPendingCrop)) return true;
        if (working) CancelWork();
        if (opt.AutoSave) return await SaveCore(false);
        var answer=MessageBox.Show(this,L("保存当前图片的修改？","Save changes to this image?","この画像の変更を保存しますか？"),"ImageQuick AI",MessageBoxButton.YesNoCancel,MessageBoxImage.Question);
        return answer==MessageBoxResult.No||answer==MessageBoxResult.Yes&&await SaveCore(false);
    }
    internal Task<bool> Save(bool asNew, Func<BitmapSource>? resize=null, string? suggestedName=null) =>
        transitioning || closing ? Task.FromResult(false) : SaveCore(asNew, resize, suggestedName);

    async Task<bool> SaveCore(bool asNew, Func<BitmapSource>? resize=null, string? suggestedName=null)
    {
        if(Doc==null||Index<0||saving||working)return false;if(!asNew&&!Doc.Dirty&&!HasPendingCrop)return true;
        var pendingCrop=HasPendingCrop?CropOperation():null;
        CanvasView.EndGesture();saving=true;Status();try{
            var doc=Doc;string src=Files[Index],path=src;int quality=opt.Quality;
            if(asNew){var d=new SaveFileDialog{FileName=suggestedName??Path.GetFileName(src),InitialDirectory=Path.GetDirectoryName(src),Filter="PNG|*.png|JPEG|*.jpg;*.jpeg|WebP|*.webp|BMP|*.bmp|TIFF|*.tif;*.tiff",FilterIndex=Array.IndexOf(new[]{"png","jpg","webp","bmp","tif"},Codec.Format(src))+1};
                if(d.ShowDialog(this)!=true)return false;path=d.FileName;}
            bool same=string.Equals(path,src,StringComparison.OrdinalIgnoreCase);string fmt=Codec.Format(path);
            if (!Gallery.Extensions.Contains(Path.GetExtension(path),StringComparer.OrdinalIgnoreCase)) {
                Message(L("请选择支持的图片扩展名。","Choose a supported image extension.","対応している画像の拡張子を選んでください。"));
                return false;
            }
            if(same&&(doc.Original.ConvertedColor||fmt!=doc.Original.Format)){Message(L("此文件使用特殊色彩空间、浮点像素或与扩展名不同的格式。请另存为新文件。","This file uses a converted color model, floating point pixels or a mismatched extension. Save to a new file.","特殊な色空間・浮動小数点画像または拡張子の不一致です。別名で保存してください。"));return false;}
            string? expected=same?doc.DiskHash:File.Exists(path)?await Task.Run(()=>Codec.Digest(path)):null;
            var transform=resize??pendingCrop;
            bool changed=doc.Dirty||transform!=null;
            if(doc.Original.Frames>1 && !same && changed && MessageBox.Show(this,L("将当前帧另存为单帧图片？","Save the current frame as a single image?","現在のフレームを単一画像として保存しますか？"),Title,MessageBoxButton.OKCancel)!=MessageBoxResult.OK)return false;
            if(asNew && (fmt!=doc.Original.Format || changed && (fmt=="jpg" || fmt=="webp" && doc.Original.Web?.Lossless!=true || doc.Original.SourceBits>32 && fmt=="bmp"))){
                if(!SaveOptions(fmt,ref quality))return false;
            }
            if(!changed&&same)return true;
            var output = transform != null ? await Task.Run(transform) : doc.Current;
            var written = await Task.Run(() => !changed && !same && fmt == doc.Original.Format
                ? ImageStore.Duplicate(src, path, doc.DiskHash, expected, opt.Backup)
                : ImageStore.Save(doc.Original, output, path, expected, opt.Backup, quality));

            Gallery.Invalidate(path);
            if (same) {
                if (transform != null) doc.Replace(output);
                doc.MarkSaved(written);
                if (transform != null) RefreshEdit();
                strip.Items.Refresh();
                SelectIndex();
            } else {
                CancelWork();
                string[] files;
                try { files = await Task.Run(() => Gallery.Scan(Path.GetDirectoryName(path)!, opt.Sort)); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                    files = [];
                    Message(L("图片已保存，无法刷新文件夹。","Saved, but could not refresh the folder.","保存済み。フォルダーを更新できません。") + "\n" + ex.Message);
                }
                int index = FindPath(files, path);
                if (index < 0) { files = [path]; index = 0; }
                ShowPicture(files, index, written);
            }
            if(editing)SelectTool(Tool.View);
            task.Text=L("已保存","Saved","保存済み");return true;
        }catch(Exception ex){Message(ex.Message);return false;}finally{saving=false;Status();}
    }
    async void ClosingWindow(object? sender,CancelEventArgs e){if(allowClose)return;e.Cancel=true;if(saving||transitioning||closing)return;closing=true;try{CancelWork();if(await Leave()){allowClose=true;_ = Dispatcher.BeginInvoke(Close);}}finally{closing=false;}}
    async Task Delete(){
        if(Index<0||saving||transitioning||closing)return;
        transitioning=true;
        try{
            CancelWork();load.Cancel();
            int removed=Index;string path=Files[removed];
            Status();
            if (await Task.Run(() => Codec.Digest(path)) != Doc!.DiskHash) {
                Gallery.Invalidate(path);
                Message(L("文件已被其他程序修改，请重新打开后再删除。","This file changed on disk. Reopen it before deleting.","ファイルが変更されました。開き直してから削除してください。"));
                return;
            }
            FileSystem.DeleteFile(path,UIOption.OnlyErrorDialogs,RecycleOption.SendToRecycleBin,UICancelOption.ThrowException);
            Gallery.Invalidate(path);
            editing=grid=compare=false;
            SetFiles(Files.Where(f=>f!=path).ToArray(),-1);
            Doc=null;CanvasView.Tool=Tool.View;CanvasView.Reset(null);Title="ImageQuick AI";
            if(Files.Length>0){
                int next=Math.Min(removed,Files.Length-1);
                try{ShowPicture(Files,next,await Gallery.Load(Files[next],CancellationToken.None));}
                catch{grid=true;GridItems();throw;}
            }
        }catch(OperationCanceledException){}catch(Exception ex){Message(ex.Message);}finally{transitioning=false;Status();}
    }
}
