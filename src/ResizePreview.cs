using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static ImageQuick.Ui;

namespace ImageQuick;

internal sealed partial class Viewer
{
    async Task ResizePreview()
    {
        if (!CanUsePreview) return;
        var source = Doc!.Current;
        int originalWidth = source.PixelWidth, originalHeight = source.PixelHeight;
        var dialog = new Window {
            Title = L("调整图像大小","Resize image","画像のサイズ変更"), Owner = this,
            Width = 390, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        Theme(dialog, opt);
        var panel = new StackPanel { Margin = new(18) };
        dialog.Content = panel;
        panel.Children.Add(Text(L("原始尺寸","Original size","元のサイズ") + $"   {originalWidth} × {originalHeight} px"));
        TextBox Dimension(string label, int value) {
            var caption = new Label { Content = label, Padding = new(0,10,0,3) };
            caption.SetResourceReference(ForegroundProperty, "Ink");
            panel.Children.Add(caption);
            var box = new TextBox { Text = value.ToString(), Padding = new(6), MaxLength = 10 };
            caption.Target = box;
            panel.Children.Add(box);
            return box;
        }
        var width = Dimension(L("宽度 (px)","Width (px)","幅 (px)"), originalWidth);
        var height = Dimension(L("高度 (px)","Height (px)","高さ (px)"), originalHeight);
        bool linked = true, syncing = false, lastWasWidth = true;
        var ok = new Button { Content = L("另存为…","Save as…","名前を付けて保存…"), IsDefault = true };
        void Update(bool fromWidth) {
            if (syncing) return;
            lastWasWidth = fromWidth;
            if (linked) {
                var edited = fromWidth ? width : height;
                var other = fromWidth ? height : width;
                if (int.TryParse(edited.Text, out int px) && px > 0) {
                    double ratio = fromWidth ? (double)originalHeight / originalWidth : (double)originalWidth / originalHeight;
                    syncing = true;
                    other.Text = Math.Max(1, Math.Round(px * ratio)).ToString("0");
                    syncing = false;
                }
            }
            ok.IsEnabled = int.TryParse(width.Text, out int w) && int.TryParse(height.Text, out int h)
                && w > 0 && h > 0 && (long)w*h <= Array.MaxLength / Pixels.Bpp(source);
        }
        width.TextChanged += (_, _) => Update(true);
        height.TextChanged += (_, _) => Update(false);
        Check(panel, L("保持宽高比","Keep aspect ratio","縦横比を維持"), true, value => { linked = value; Update(lastWasWidth); });
        var buttons = Row(); buttons.HorizontalAlignment = HorizontalAlignment.Right;
        panel.Children.Add(buttons);
        buttons.Children.Add(new Button { Content = L("取消","Cancel","キャンセル"), IsCancel = true });
        buttons.Children.Add(ok);
        ok.Click += (_, _) => dialog.DialogResult = true;
        dialog.Loaded += (_, _) => { width.Focus(); width.SelectAll(); };
        if (dialog.ShowDialog() != true) return;
        int w = int.Parse(width.Text), h = int.Parse(height.Text);
        var path = Files[Index];
        string name = Path.GetFileNameWithoutExtension(path) + $"_{w}x{h}" + Path.GetExtension(path);
        await Save(true, () => ResizePixels(source, w, h), name);
    }

    internal static BitmapSource ResizePixels(BitmapSource source, int width, int height)
    {
        if (width == source.PixelWidth && height == source.PixelHeight) return source;
        var scaled = new TransformedBitmap(source, new ScaleTransform((double)width/source.PixelWidth, (double)height/source.PixelHeight));
        return Pixels.Materialize(Pixels.Convert(scaled, source.Format));
    }
}
