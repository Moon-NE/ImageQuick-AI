using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static ImageQuick.Ui;

namespace ImageQuick;

internal sealed partial class Viewer
{
    bool CanUsePreview => Doc != null && Index >= 0 && !editing && !grid && !working && !saving && !transitioning && !closing;
    bool settingBackground;
    int copyRequest;

    void InstallPreviewMenu()
    {
        var menu = new ContextMenu();
        menu.Resources.MergedDictionaries.Add(Resources);
        menu.Resources.MergedDictionaries.Add(new ResourceDictionary {
            Source = new Uri("/ImageQuickAI;component/PreviewMenu.xaml", UriKind.Relative)
        });
        menu.SetResourceReference(StyleProperty, typeof(ContextMenu));
        CanvasView.ContextMenu = menu;
        CanvasView.PreviewMenuRequested += point => {
            if (!CanUsePreview) return;
            PopulatePreviewMenu(menu);
            menu.PlacementTarget = CanvasView;
            menu.Placement = PlacementMode.RelativePoint;
            menu.HorizontalOffset = point.X;
            menu.VerticalOffset = point.Y;
            menu.IsOpen = true;
        };
        CanvasView.ContextMenuOpening += (_, e) => {
            if (!CanUsePreview || CanvasView.IsMouseCaptured) { e.Handled = true; return; }
            PopulatePreviewMenu(menu);
            menu.ClearValue(ContextMenu.PlacementProperty);
            menu.HorizontalOffset = menu.VerticalOffset = 0;
        };
    }

    void PopulatePreviewMenu(ContextMenu menu)
    {
        menu.Items.Clear();
        var document = Doc!;
        var path = Files[Index];
        TextBlock Glyph(string glyph) => new() {
            Text = glyph, FontSize = 17, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
            HorizontalAlignment = HorizontalAlignment.Center
        };
        MenuItem Item(ItemsControl parent, string label, string glyph, Action? click = null, string shortcut = "", bool quick = false)
        {
            var item = new MenuItem { Header = label, InputGestureText = shortcut, Width = quick ? 108 : parent == menu ? 324 : 260 };
            AutomationProperties.SetName(item, label);
            if (quick) {
                var content = new StackPanel();
                content.Children.Add(Glyph(glyph));
                var caption = Text(label);
                caption.Margin = new(0, 4, 0, 0);
                caption.HorizontalAlignment = HorizontalAlignment.Center;
                content.Children.Add(caption);
                item.Header = content;
                item.Tag = "QuickAction";
                item.ToolTip = shortcut.Length == 0 ? label : label + " · " + shortcut;
            } else {
                item.Icon = Glyph(glyph);
            }
            if (click != null) item.Click += (_, _) => {
                if (!CanUsePreview || Doc != document) return;
                try { click(); } catch (Exception ex) { Message(ex.Message); }
            };
            parent.Items.Add(item);
            return item;
        }
        void Divider() {
            var divider = new Separator { Width = 320, Height = 1, Margin = new(2, 4, 2, 4) };
            divider.SetResourceReference(BackgroundProperty, "Line");
            menu.Items.Add(divider);
        }
        Item(menu, L("复制","Copy","コピー"), "\uE8C8", async () => await CopyPreview(false), "Ctrl+C", true);
        Item(menu, L("编辑","Edit","編集"), "\uE70F", () => SetTool(Tool.Erase), quick: true);
        Item(menu, L("删除","Delete","削除"), "\uE74D", async () => await Delete(), "Delete", true);
        Divider();
        Item(menu, L("另存为","Save as","名前を付けて保存"), "\uE792", async () => await Save(true), document.Dirty ? "Ctrl+Shift+S" : "Ctrl+S");
        var openWith = Item(menu, L("打开方式","Open with","プログラムから開く"), "\uE8A7");
        void ChooseApp() => PreviewShell.ChooseApplication(new WindowInteropHelper(this).Handle, path);
        void Picker() => Item(openWith, L("选择其他应用","Choose another app","別のアプリを選択"), "\uE8A7", ChooseApp);
        Picker();
        openWith.SubmenuOpened += (_, _) => {
            openWith.Items.Clear();
            foreach (var app in PreviewShell.RecommendedApps(path))
                Item(openWith, app.Name, "\uECAA", () => app.Open(path));
            Picker();
        };
        Item(menu, L("复制路径","Copy path","パスのコピー"), "\uE71B", async () => await CopyPreview(true), "Ctrl+Shift+C");
        Divider();
        Item(menu, L("调整图像大小","Resize image","画像のサイズ変更"), "\uE740", async () => await ResizePreview());
        var setAs = Item(menu, L("设置为","Set as","設定"), "\uE91B");
        Item(setAs, L("锁屏","Lock screen","ロック画面"), "\uE72E", async () => await SetPreviewBackground(true), "Ctrl+L");
        Item(setAs, L("桌面背景","Desktop background","背景"), "\uE91B", async () => await SetPreviewBackground(false), "Ctrl+B");
    }

    internal static MemoryStream EncodePreviewPng(BitmapSource image)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        var stream = new MemoryStream();
        encoder.Save(stream);
        stream.Position = 0;
        return stream;
    }

    async Task CopyPreview(bool pathOnly)
    {
        if (!CanUsePreview) return;
        int request = ++copyRequest;
        var document = Doc!;
        try {
            if (pathOnly) {
                Clipboard.SetText(Files[Index]);
            } else {
                var image = CanvasView.Comparison ?? document.Current;
                using var png = await Task.Run(() => EncodePreviewPng(image));
                if (copyRequest != request || Doc != document || closing || allowClose) return;
                var data = new DataObject();
                data.SetData("PNG", png, false);
                data.SetImage(Pixels.Convert(image, PixelFormats.Bgra32));
                Clipboard.SetDataObject(data, true);
            }
            if (Doc == document) task.Text = pathOnly ? L("已复制路径","Path copied","パスをコピーしました") : L("已复制图片","Image copied","画像をコピーしました");
        } catch (Exception ex) { Message(ex.Message); }
    }

    async Task SetPreviewBackground(bool lockScreen)
    {
        if (!CanUsePreview || settingBackground) return;
        settingBackground = true;
        var document = Doc!;
        var image = CanvasView.Comparison ?? document.Current;
        try {
            if (lockScreen) {
                using var png = await Task.Run(() => EncodePreviewPng(image));
                using var stream = png.AsRandomAccessStream();
                await Windows.System.UserProfile.LockScreen.SetImageStreamAsync(stream);
            } else {
                await Task.Run(() => PreviewShell.SetWallpaper(image));
            }
            if (Doc == document) task.Text = lockScreen ? L("已设置锁屏","Lock screen set","ロック画面を設定しました") : L("已设置桌面背景","Desktop background set","背景を設定しました");
        } catch (Exception ex) {
            Message(L("Windows 未能设置此图片。","Windows could not set this image.","Windows で画像を設定できませんでした。") + "\n" + ex.Message);
        } finally { settingBackground = false; }
    }
}
