using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Microsoft.VisualBasic.FileIO;
using static ImageQuick.Ui;

namespace ImageQuick;
internal sealed partial class Viewer:Window
{
    readonly Options opt;internal readonly Surface CanvasView=new();internal Document? Doc;internal string[] Files=[];internal int Index=-1;
    readonly Inference ai=new();readonly Grid root=new(),middle=new(),stage=new();
    readonly StackPanel tools=Row(),parameters=new();readonly ListBox strip=new(),album=new();
    readonly TextBlock info=Text("",12,"Muted"),counter=Text("",12),title=Text("",15),task=Text("",12,"Accent");
    long fileLength;
    readonly StackPanel welcome=new(){HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
    readonly DispatcherTimer idle=new(){Interval=TimeSpan.FromSeconds(20)};
    Button edit=null!,repair=null!,crop=null!,save=null!,undo=null!,redo=null!,settingsButton=null!;
    Border header=null!,paramBox=null!,toolBox=null!,stripBox=null!;StackPanel? statusRow;
    Border footerBar=null!;Button footerToggle=null!;bool footerCollapsed;
    CancellationTokenSource load=new(),job=new(),preview=new(); string diskHash="",folder="";bool transitioning,working,saving,selecting,allowClose,editing,compare,grid,closing;
    int intensity=55,block=16,feather=3,expand=3;long revision;Slider? brush;TextBox? cropInput;
    WindowStyle oldStyle;WindowState oldState;bool full;Point? savedPosition;
    internal Viewer(Options options){
        opt=options;Title="ImageQuick AI";Width=1240;Height=820;MinWidth=760;MinHeight=500;WindowStartupLocation=WindowStartupLocation.CenterScreen;
        Icon=BitmapFrame.Create(new Uri("pack://application:,,,/ImageQuickAI;component/ImageQuickAI.ico"));
        Theme(this,opt);Content=root;AllowDrop=true;Build();
        InstallPreviewMenu();
        SourceInitialized+=(_,_)=>InitializeFrame();
        Deactivated+=(_,_)=>CanvasView.EndGesture();
        Loaded+=(_,_)=>{if(opt.CheckUpdatesOnStartup)_=CheckForUpdates();};
        CanvasView.ViewChanged+=Status;CanvasView.Stroke+=Stroke;CanvasView.BrushSize=opt.Brush;
        CanvasView.BrushSizeRequested+=size=>{if(brush!=null)brush.Value=size;};
        PreviewKeyDown+=Keys;PreviewKeyUp+=(_,e)=>{if(e.Key==Key.Space && compare){compare=false;CanvasView.Comparison=null;CanvasView.InvalidateVisual();}};
        Drop+=async(_,e)=>{if(e.Data.GetData(DataFormats.FileDrop) is string[] p && p.Length>0)await Open(p[0]);};
        Closing+=ClosingWindow;Closed+=(_,_)=>{idle.Stop();load.Cancel();CancelWork();ai.Dispose();};
        idle.Tick+=(_,_)=>ai.ReleaseIdle(opt.Idle);idle.Start();ApplyCache();Status();
    }
    string L(string zh,string en,string ja)=>opt.L(zh,en,ja);
    void ApplyCache(){Tile.Size=Math.Clamp(opt.Thumb,48,144);Gallery.Pictures.Budget=Math.Min(Math.Clamp(opt.CacheMB,32,1024)*1048576L,GC.GetGCMemoryInfo().TotalAvailableMemoryBytes/8);}
    void Build(){
        root.Children.Clear();root.RowDefinitions.Clear();middle.Children.Clear();middle.ColumnDefinitions.Clear();stage.Children.Clear();tools.Children.Clear();welcome.Children.Clear();
        Rows(root,GridLength.Auto,GridLength.Auto,Star,GridLength.Auto,GridLength.Auto);
        var bar=new DockPanel();var brand=Row();
        var mark=new Image{Source=Icon,Width=24,Height=24,Margin=new(6,0,9,0)};
        RenderOptions.SetBitmapScalingMode(mark,BitmapScalingMode.HighQuality);brand.Children.Add(mark);
        var word=Text("ImageQuick AI",17);word.FontWeight=FontWeights.SemiBold;brand.Children.Add(word);brand.Margin=new(0,0,18,0);DockPanel.SetDock(brand,Dock.Left);bar.Children.Add(brand);
        var right=Row();settingsButton=Button("","\uE713",Settings,L("设置","Settings","設定"));right.Children.Add(settingsButton);DockPanel.SetDock(right,Dock.Right);bar.Children.Add(right);
        var top=new WrapPanel{VerticalAlignment=VerticalAlignment.Center};void ActionButton(string t,string glyph,Action fn,string tip){top.Children.Add(Button(t,glyph,fn,tip));}
        ActionButton(L("打开","Open","開く"),"\uE8E5",Pick,L("打开图片 · Ctrl+O","Open image · Ctrl+O","画像を開く · Ctrl+O"));
        ActionButton("","\uE8B7",Folder,L("打开文件夹","Open folder","フォルダーを開く"));
        save=Button(L("保存","Save","保存"),"\uE74E",async()=>await Save(false),"Ctrl+S");save.Name="SaveButton";top.Children.Add(save);
        ActionButton("","\uE792",async()=>await Save(true),L("另存为","Save as","名前を付けて保存")+" · Ctrl+Shift+S");
        undo=Button("","\uE7A7",()=>History(false),"Ctrl+Z");redo=Button("","\uE7A6",()=>History(true),"Ctrl+Y");top.Children.Add(undo);top.Children.Add(redo);
        edit=Button(L("编辑","Edit","編集"),"\uE70F",()=>{if(!working&&!transitioning&&!saving){if(editing)SetTool(Tool.View);else SetTool(Tool.Erase);}});top.Children.Add(edit);
        repair=Button(ToolName(Tool.Erase),"\uE75C",()=>OpenTool(Tool.Erase));repair.Name="RepairButton";top.Children.Add(repair);
        crop=Button(ToolName(Tool.Crop),"\uE7A8",()=>OpenTool(Tool.Crop));crop.Name="CropButton";top.Children.Add(crop);
        ActionButton("","\uE74D",async()=>await Delete(),L("移入回收站","Recycle image","ごみ箱へ移動"));
        ActionButton("","\uE8A9",ToggleGrid,L("文件夹网格","Folder grid","一覧表示"));
        ActionButton("","\uE740",Screen,L("全屏","Full screen","全画面")+" · F11");bar.Children.Add(top);header=Bar(bar,"Panel");header.Name="MenuBar";Add(root,header,0);
        foreach(var t in new[]{Tool.Erase,Tool.Blur,Tool.Mosaic,Tool.Background,Tool.Crop}){var item=Button(ToolName(t),t switch{Tool.Erase=>"\uE75C",Tool.Crop=>"\uE7A8",Tool.Mosaic=>"\uE80A",Tool.Background=>"\uE91B",_=>"\uE790"},()=>SetTool(t));item.Tag=t;tools.Children.Add(item);}
        tools.Children.Add(Button("","\uE7AD",()=>Geometry(1),L("顺时针旋转","Rotate clockwise","右回転")));
        tools.Children.Add(Button("","\uE7AB",()=>Geometry(-1),L("逆时针旋转","Rotate left","左回転")));
        tools.Children.Add(Button("","\uE8A0",()=>Geometry(0,true),L("水平翻转","Flip horizontally","左右反転")));
        tools.Children.Add(Button("","\uE8A1",()=>Geometry(0,false,true),L("垂直翻转","Flip vertically","上下反転")));
        toolBox=Bar(tools,"Shell");Add(root,toolBox,1);
        middle.ColumnDefinitions.Add(new(){Width=Star});middle.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        stage.SetResourceReference(Grid.BackgroundProperty,"Stage");stage.Children.Add(CanvasView);
        var welcomeTitle=Text(L("打开图片","Open an image","画像を開く"),27);welcomeTitle.FontWeight=FontWeights.SemiBold;welcomeTitle.HorizontalAlignment=HorizontalAlignment.Center;welcome.Children.Add(welcomeTitle);
        var hint=Text(L("将图片或文件夹拖到这里","Drop an image or folder here","画像またはフォルダーをここにドロップ"),14,"Muted");hint.Margin=new(0,8,0,18);welcome.Children.Add(hint);
        var picks=Row();picks.HorizontalAlignment=HorizontalAlignment.Center;picks.Children.Add(Button(L("选择图片","Choose image","画像を選択"),"\uE8B9",Pick));picks.Children.Add(Button(L("选择文件夹","Choose folder","フォルダー"),"\uE8B7",Folder));welcome.Children.Add(picks);stage.Children.Add(welcome);
        foreach(int delta in new[]{-1,1}){var b=Button("",delta<0?"\uE76B":"\uE76C",async()=>await Navigate(Index+delta),delta<0?"←":"→");b.VerticalAlignment=VerticalAlignment.Center;b.HorizontalAlignment=delta<0?HorizontalAlignment.Left:HorizontalAlignment.Right;b.Margin=new(8);b.SetResourceReference(BackgroundProperty,"Panel");stage.Children.Add(b);}
        Add(middle,stage,0);var scroll=new ScrollViewer{Content=parameters,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};paramBox=Bar(scroll,"Panel");paramBox.Width=232;Add(middle,paramBox,0,1);Add(root,middle,2);
        BuildAlbum();stage.Children.Add(album);
        var foot=new DockPanel();statusRow=Row();statusRow.Children.Add(Button("−","",()=>CanvasView.ZoomAt(new(CanvasView.ActualWidth/2,CanvasView.ActualHeight/2),1/1.2)));statusRow.Children.Add(Button("100%","",CanvasView.ActualPixels));statusRow.Children.Add(Button("+","",()=>CanvasView.ZoomAt(new(CanvasView.ActualWidth/2,CanvasView.ActualHeight/2),1.2)));
        statusRow.Children.Add(Button(L("适应","Fit","全体"),"",CanvasView.Fit));statusRow.Children.Add(Button("","\uE838",Reveal,L("在资源管理器中显示","Show in Explorer","エクスプローラーで表示")));
        DockPanel.SetDock(statusRow,Dock.Right);foot.Children.Add(statusRow);var stats=Row();counter.Margin=new(6,0,12,0);stats.Children.Add(counter);title.MaxWidth=260;title.TextTrimming=TextTrimming.CharacterEllipsis;title.TextWrapping=TextWrapping.NoWrap;stats.Children.Add(title);info.Margin=new(12,0,0,0);stats.Children.Add(info);task.Margin=new(10,0,0,0);stats.Children.Add(task);foot.Children.Add(stats);
        var footer=new DockPanel();footer.SetResourceReference(BackgroundProperty,"Panel");
        footerToggle=new Button{Name="FooterToggle",MinWidth=58,Padding=new(8,2,8,2),VerticalAlignment=VerticalAlignment.Center};
        footerToggle.Click+=(_,_)=>{footerCollapsed=!footerCollapsed;LabelFooterToggle();Status();if(!footerCollapsed)SelectIndex();};
        LabelFooterToggle();DockPanel.SetDock(footerToggle,Dock.Right);footer.Children.Add(footerToggle);
        footerBar=Bar(foot,"Panel","top");footerBar.Name="ImageDetails";footer.Children.Add(footerBar);Add(root,footer,3);
        SetupStrip();stripBox=Bar(strip,"Shell","top");Add(root,stripBox,4);Status();
    }
    void OpenTool(Tool tool){
        if(CanvasView.Tool!=tool)SetTool(tool);
        else if(grid){grid=false;Status();}
    }
    void LabelFooterToggle(){
        footerToggle.Content=footerCollapsed?L("▴ 展开","▴ Show","▴ 表示"):L("▾ 收起","▾ Hide","▾ 隠す");
        string tip=footerCollapsed?L("展开图片信息和缩略图","Show image details and thumbnails","画像情報とサムネイルを表示"):L("收起图片信息和缩略图","Hide image details and thumbnails","画像情報とサムネイルを隠す");
        footerToggle.ToolTip=tip;System.Windows.Automation.AutomationProperties.SetName(footerToggle,tip);
    }
    void SetupStrip(){
        strip.SetResourceReference(BackgroundProperty,"Shell");strip.BorderThickness=new(0);strip.Height=opt.Thumb;strip.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty,ScrollBarVisibility.Auto);strip.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty,ScrollBarVisibility.Disabled);
        VirtualizingPanel.SetIsVirtualizing(strip,true);VirtualizingPanel.SetVirtualizationMode(strip,VirtualizationMode.Recycling);
        var panel=new FrameworkElementFactory(typeof(VirtualizingStackPanel));panel.SetValue(VirtualizingStackPanel.OrientationProperty,Orientation.Horizontal);strip.ItemsPanel=new ItemsPanelTemplate(panel);
        var tile=new FrameworkElementFactory(typeof(Tile));tile.SetValue(WidthProperty,(double)opt.Thumb);tile.SetValue(HeightProperty,(double)opt.Thumb-21);strip.ItemTemplate=new DataTemplate{VisualTree=tile};
        strip.SelectionChanged-=Selected;strip.SelectionChanged+=Selected;
    }
    async void Selected(object sender,SelectionChangedEventArgs e){if(!selecting&&strip.SelectedIndex>=0){int i=strip.SelectedIndex;if(!await Navigate(i))SelectIndex();}}
    void SelectIndex(){selecting=true;strip.SelectedIndex=Index;if(Index>=0&&!footerCollapsed&&!grid)strip.ScrollIntoView(Files[Index]);selecting=false;}
    void BuildAlbum(){
        album.BorderThickness=new(0);album.SetResourceReference(BackgroundProperty,"Stage");album.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty,ScrollBarVisibility.Disabled);VirtualizingPanel.SetVirtualizationMode(album,VirtualizationMode.Recycling);
        var row=new FrameworkElementFactory(typeof(AlbumRow));album.ItemTemplate=new DataTemplate{VisualTree=row};album.Visibility=Visibility.Collapsed;
    }
    internal void ShowGrid()=>ToggleGrid();
    internal ListBox Filmstrip=>strip;
    void GridItems(){int cols=Math.Max(2,(int)((stage.ActualWidth-40)/142));album.ItemsSource=Files.Chunk(cols).ToArray();}
    void ToggleGrid(){if(Files.Length==0||saving||transitioning)return;grid=!grid;if(grid)GridItems();Status();}
    internal async Task Open(string path){
        if(transitioning||saving||closing)return;transitioning=true;
        try{if(!await Leave())return;CancelWork();string p=Path.GetFullPath(path);bool dir=Directory.Exists(p);var f=dir?p:Path.GetDirectoryName(p)!;
            var files=await Task.Run(()=>Gallery.Scan(f,opt.Sort));int i=dir?0:Array.FindIndex(files,x=>string.Equals(x,p,StringComparison.OrdinalIgnoreCase));
            if(i<0||files.Length==0){Message(L("文件夹中没有可打开的图片。","No supported images were found.","対応する画像がありません。"));return;}
            var pic=await Gallery.Load(files[i],CancellationToken.None);folder=f;Files=files;selecting=true;strip.ItemsSource=Files;selecting=false;ShowPicture(i,pic);
        }catch(Exception ex){Message(ex.Message);}finally{transitioning=false;Status();}
    }
    internal async Task<bool> Navigate(int i){
        if(i<0||i>=Files.Length||transitioning||saving||closing)return false;if(i==Index){grid=false;Status();return true;}
        transitioning=true;try{if(!await Leave())return false;CancelWork();var pic=await Gallery.Load(Files[i],CancellationToken.None);ShowPicture(i,pic);return true;}
        catch(Exception ex){Message(ex.Message);return false;}finally{transitioning=false;Status();}
    }
    void ShowPicture(int i,Picture pic){
        Index=i;fileLength=new FileInfo(Files[i]).Length;grid=false;Doc=new(pic,(long)opt.HistoryMB<<20);diskHash=pic.Hash;editing=false;CanvasView.Tool=Tool.View;CanvasView.Reset(pic.Image);task.Text="";SelectIndex();Status();Preload();
    }
    internal async void Preload(){load.Cancel();var c=load=new();var files=Files;int index=Index;
        foreach(int delta in Enumerable.Range(1,Math.Clamp(opt.Preload,0,2)).SelectMany(x=>new[]{x,-x})){int i=index+delta;if(i<0||i>=files.Length)continue;try{await Gallery.Load(files[i],c.Token);}catch(OperationCanceledException){return;}catch(IOException){}catch(NotSupportedException){}catch(Exception){if(c.IsCancellationRequested)return;}}
    }
    void Status(){
        if(paramBox==null||stripBox==null)return;
        foreach(var button in tools.Children.OfType<Button>())if(button.Tag is Tool mode){if(mode==CanvasView.Tool)button.SetResourceReference(BackgroundProperty,"Hover");else button.ClearValue(BackgroundProperty);}
        bool has=Doc!=null&&Index>=0;welcome.Visibility=has?Visibility.Collapsed:Visibility.Visible;
        foreach(var b in stage.Children.OfType<Button>())b.Visibility=has&&!grid&&CanvasView.Tool!=Tool.Crop?Visibility.Visible:Visibility.Collapsed;
        album.Visibility=grid?Visibility.Visible:Visibility.Collapsed;toolBox.Visibility=editing&&!grid?Visibility.Visible:Visibility.Collapsed;paramBox.Visibility=toolBox.Visibility;
        footerToggle.Visibility=has?Visibility.Visible:Visibility.Collapsed;
        footerBar.Visibility=has&&!footerCollapsed?Visibility.Visible:Visibility.Collapsed;
        stripBox.Visibility=has&&!footerCollapsed&&!grid?Visibility.Visible:Visibility.Collapsed;
        save.IsEnabled=has&&(Doc!.Dirty||HasPendingCrop)&&!saving&&!working;
        undo.IsEnabled=has&&Doc!.CanUndo&&!working;redo.IsEnabled=has&&Doc!.CanRedo&&!working;
        edit.IsEnabled=repair.IsEnabled=crop.IsEnabled=has&&!saving&&!working&&!transitioning;
        paramBox.IsEnabled=CanvasView.IsEnabled=!saving;
        if(!has){counter.Text="";title.Text="";info.Text="";return;}
        counter.Text=(Index+1)+" / "+Files.Length;title.Text=(Doc!.Dirty||HasPendingCrop?"●  ":"")+Path.GetFileName(Files[Index]);Title=title.Text+"  ·  ImageQuick AI";
        var s=Doc.Current;long len=fileLength;
        info.Text=$"{s.PixelWidth} × {s.PixelHeight}   {Codec.Format(Files[Index]).ToUpperInvariant()}   {len/1048576d:0.##} MB   {CanvasView.Zoom:P0}";
        if(CanvasView.Tool==Tool.Crop){info.Text+=$"   → {CanvasView.Crop.Width} × {CanvasView.Crop.Height}";if(cropInput!=null&&!cropInput.IsKeyboardFocusWithin)cropInput.Text=CanvasView.Crop.Width+" × "+CanvasView.Crop.Height;}
    }
    async Task<bool> Leave(){
        if(Doc==null||(!Doc.Dirty&&!HasPendingCrop))return true;if(opt.AutoSave)return await Save(false);
        var answer=MessageBox.Show(this,L("保存当前图片的修改？","Save changes to this image?","この画像の変更を保存しますか？"),"ImageQuick AI",MessageBoxButton.YesNoCancel,MessageBoxImage.Question);
        return answer==MessageBoxResult.No||answer==MessageBoxResult.Yes&&await Save(false);
    }
    internal async Task<bool> Save(bool asNew,Func<BitmapSource>? resize=null,string? suggestedName=null){
        if(Doc==null||Index<0||saving||working)return false;if(!asNew&&!Doc.Dirty&&!HasPendingCrop)return true;
        var pendingCrop=HasPendingCrop?CropOperation():null;
        CanvasView.EndGesture();saving=true;Status();try{
            var doc=Doc;string src=Files[Index],path=src;int quality=opt.Quality;
            if(asNew){var d=new SaveFileDialog{FileName=suggestedName??Path.GetFileName(src),InitialDirectory=folder,Filter="PNG|*.png|JPEG|*.jpg;*.jpeg|WebP|*.webp|BMP|*.bmp|TIFF|*.tif;*.tiff",FilterIndex=Array.IndexOf(new[]{"png","jpg","webp","bmp","tif"},Codec.Format(src))+1};
                if(d.ShowDialog(this)!=true)return false;path=d.FileName;}
            bool same=string.Equals(path,src,StringComparison.OrdinalIgnoreCase);string fmt=Codec.Format(path);
            if(same&&(doc.Original.ConvertedColor||fmt!=doc.Original.Format)){Message(L("此文件使用特殊色彩空间、浮点像素或与扩展名不同的格式。请另存为新文件。","This file uses a converted color model, floating point pixels or a mismatched extension. Save to a new file.","特殊な色空間・浮動小数点画像または拡張子の不一致です。別名で保存してください。"));return false;}
            string? expected=same?diskHash:File.Exists(path)?await Task.Run(()=>Codec.Digest(path)):null;
            var transform=resize??pendingCrop;
            bool changed=doc.Dirty||transform!=null;
            if(doc.Original.Frames>1 && !same && changed && MessageBox.Show(this,L("将当前帧另存为单帧图片？","Save the current frame as a single image?","現在のフレームを単一画像として保存しますか？"),Title,MessageBoxButton.OKCancel)!=MessageBoxResult.OK)return false;
            if(asNew && (fmt!=doc.Original.Format || fmt is "webp" or "jpg" || (doc.Original.SourceBits>32 && fmt=="bmp"))){
                if(!SaveOptions(fmt,ref quality))return false;
            }
            if(!changed&&same)return true;
            var output=transform!=null?await Task.Run(transform):doc.Current;
            string hash=!changed && !same && fmt==doc.Original.Format?
                await Task.Run(()=>Codec.Duplicate(src,path,diskHash,expected,opt.Backup)):
                await Task.Run(()=>Codec.Save(doc.Original,output,path,expected,opt.Backup,quality));
            if(same){
                fileLength=new FileInfo(path).Length;diskHash=hash;
                if(transform!=null){doc.Replace(output);RefreshEdit();}
                doc.MarkSaved();Gallery.Pictures.Clear();Gallery.Thumbnails.Clear();strip.Items.Refresh();SelectIndex();
            }
            else{var f=Path.GetDirectoryName(path)!;var files=await Task.Run(()=>Gallery.Scan(f,opt.Sort));var pic=await Gallery.Load(path,CancellationToken.None);folder=f;Files=files;selecting=true;strip.ItemsSource=files;selecting=false;ShowPicture(Array.FindIndex(files,x=>string.Equals(path,x,StringComparison.OrdinalIgnoreCase)),pic);}
            if(editing)SelectTool(Tool.View);
            task.Text=L("已保存","Saved","保存済み");return true;
        }catch(Exception ex){Message(ex.Message);return false;}finally{saving=false;Status();}
    }
    async void ClosingWindow(object? sender,CancelEventArgs e){if(allowClose)return;e.Cancel=true;if(saving||transitioning||closing)return;closing=true;try{CancelWork();if(await Leave()){allowClose=true;_ = Dispatcher.BeginInvoke(Close);}}finally{closing=false;}}
    void Message(string s)=>MessageBox.Show(this,s,"ImageQuick AI",MessageBoxButton.OK,MessageBoxImage.Information);
    void Pick(){var d=new OpenFileDialog{Filter="Images|*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.tif;*.tiff"};if(d.ShowDialog(this)==true)_=Open(d.FileName);}
    void Folder(){var d=new OpenFolderDialog();if(d.ShowDialog(this)==true)_=Open(d.FolderName);}
    void Reveal(){
        if(Index<0 || Index>=Files.Length)return;
        try{PreviewShell.RevealFile(Files[Index]);}
        catch(Exception ex){Message(L("无法打开图片所在文件夹。","Could not open the image folder.","画像のフォルダーを開けませんでした。")+"\n"+ex.Message);}
    }
    async Task Delete(){
        if(Index<0||saving||transitioning||closing)return;
        transitioning=true;
        try{
            CancelWork();load.Cancel();
            int removed=Index;string path=Files[removed];
            FileSystem.DeleteFile(path,UIOption.OnlyErrorDialogs,RecycleOption.SendToRecycleBin,UICancelOption.ThrowException);
            Files=Files.Where(f=>f!=path).ToArray();selecting=true;strip.ItemsSource=Files;selecting=false;
            Index=-1;Doc=null;editing=grid=compare=false;CanvasView.Tool=Tool.View;CanvasView.Reset(null);Title="ImageQuick AI";
            if(Files.Length>0){
                int next=Math.Min(removed,Files.Length-1);
                try{ShowPicture(next,await Gallery.Load(Files[next],CancellationToken.None));}
                catch{grid=true;GridItems();throw;}
            }
        }catch(OperationCanceledException){}catch(Exception ex){Message(ex.Message);}finally{transitioning=false;Status();}
    }
    void Screen(){if(!full){oldStyle=WindowStyle;oldState=WindowState;savedPosition=new(Left,Top);WindowStyle=WindowStyle.None;WindowState=WindowState.Maximized;}
        else{WindowStyle=oldStyle;WindowState=oldState;if(oldState==WindowState.Normal && savedPosition is {} p){Left=p.X;Top=p.Y;}}full=!full;}
    void History(bool forward){if(Doc==null||saving||transitioning)return;CancelWork();if(forward)Doc.Redo();else Doc.Undo();RefreshEdit();}
    async void Keys(object s,KeyEventArgs e){
        bool ctrl=Keyboard.Modifiers.HasFlag(ModifierKeys.Control),shift=Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        if(ctrl&&e.Key==Key.S){e.Handled=true;if(!e.IsRepeat)await Save(shift||CanUsePreview&&Doc?.Dirty==false);return;}
        if(Keyboard.FocusedElement is TextBox||Keyboard.FocusedElement is ComboBox)return;
        if(CanUsePreview && (Keyboard.Modifiers is ModifierKeys.Control or (ModifierKeys.Control|ModifierKeys.Shift))){
            if(e.Key==Key.C||(!shift&&e.Key is Key.L or Key.B)){
                e.Handled=true;
                if(!e.IsRepeat){
                    if(e.Key==Key.C)await CopyPreview(shift);
                    else await SetPreviewBackground(e.Key==Key.L);
                }
                return;
            }
        }
        if(ctrl){switch(e.Key){case Key.O:Pick();break;case Key.Z:History(shift);break;case Key.Y:History(true);break;default:return;}}
        else switch(e.Key){case Key.Left:await Navigate(Index-1);break;case Key.Right:await Navigate(Index+1);break;case Key.E:SetTool(Tool.Erase);break;case Key.B:SetTool(Tool.Blur);break;case Key.G:SetTool(Tool.Background);break;case Key.M:SetTool(Tool.Mosaic);break;case Key.C:SetTool(Tool.Crop);break;case Key.R:Geometry(1);break;case Key.Delete:e.Handled=true;if(!e.IsRepeat)await Delete();return;case Key.F11:Screen();break;
            case Key.Escape:if(working)CancelWork();else if(grid)ToggleGrid();else if(editing)SetTool(Tool.View);else if(full)Screen();break;
            case Key.Space:if(Doc!=null&&!e.IsRepeat){compare=true;CanvasView.Comparison=Doc.Original.Image;CanvasView.InvalidateVisual();}break;
            case Key.OemOpenBrackets:case Key.OemCloseBrackets:if(brush!=null)brush.Value=Math.Clamp(brush.Value+(e.Key==Key.OemCloseBrackets?4:-4),1,512);break;default:return;}
        e.Handled=true;
    }
}
internal sealed class AlbumRow:StackPanel
{
    public AlbumRow(){Orientation=Orientation.Horizontal;DataContextChanged+=(_,_)=>{Children.Clear();if(DataContext is not string[] files)return;
        foreach(var path in files){var p=new StackPanel();var im=new Tile{Width=119,Height=84,DataContext=path};p.Children.Add(im);var t=Ui.Text(Path.GetFileName(path),11);t.Width=119;t.TextWrapping=TextWrapping.NoWrap;t.TextTrimming=TextTrimming.CharacterEllipsis;p.Children.Add(t);
            var b=new Button{Content=p,ToolTip=Path.GetFileName(path)};b.Click+=async(_,_)=>{if(Window.GetWindow(this) is Viewer v)await v.Navigate(Array.IndexOf(v.Files,path));};Children.Add(b);}
    };}
}

