using System.IO;
using System.Security.Cryptography;
using System.Windows.Media.Imaging;

namespace ImageQuick;

// Keep disk replacement separate from encoding. The verified snapshot also opens
// a Save As result without a second decode or a post-commit stat of the target.
internal static class ImageStore
{
    internal static Picture Save(Picture source, BitmapSource pixels, string path,
        string? expected, bool backup, int quality)
    {
        string format = Codec.Format(path);
        if (source.Frames > 1 && expected == source.Hash)
            throw new IOException("多帧文件请另存为新文件，避免覆盖其他帧。");

        return Commit(path, expected, backup,
            stream => Codec.Encode(stream, format, source, pixels, quality),
            check => {
                if (check.Format != format || check.Image.PixelWidth != pixels.PixelWidth ||
                    check.Image.PixelHeight != pixels.PixelHeight) throw new IOException("编码格式或尺寸校验失败。");
                if (format == "webp" && source.Web is {} web &&
                    (!web.Same(check.Web) || web.Lossless && !Codec.EqualPixels(pixels, check.Image)))
                    throw new IOException("WebP 元数据或无损像素校验失败。");
                if (format != "png") return;
                if (source.Png != null && !source.Png.Same(check.Png)) throw new IOException("PNG 元数据校验失败。");
                if (!Codec.EqualPixels(pixels, check.Image)) throw new IOException("PNG 无损像素校验失败。");
            });
    }

    internal static Picture Duplicate(string source, string target, string hash, string? expected, bool backup) =>
        Commit(target, expected, backup, output => {
            using var input = File.OpenRead(source);
            input.CopyTo(output);
        }, check => {
            if (check.Hash != hash) throw new IOException("源文件已被其他程序修改。");
        });

    static Picture Commit(string target, string? expected, bool backup, Action<Stream> write, Action<Picture> verify)
    {
        string directory = Path.GetDirectoryName(Path.GetFullPath(target))!;
        string temp = Path.Combine(directory, $".imagequick-{Guid.NewGuid():N}.tmp");
        try {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                write(stream);
                stream.Flush(true);
            }
            var result = Codec.Read(temp);
            verify(result);
            if (expected == null) {
                File.Move(temp, target); // Never overwrite a target that appeared during encoding.
            } else {
                // Disallow concurrent writers until replacement. Windows needs delete sharing for Replace.
                using var original = new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                if (Convert.ToHexString(SHA256.HashData(original)) != expected)
                    throw new IOException("目标已由其他程序修改，请另存为或重新打开。");
                string? copy = backup ? target + "." + DateTime.Now.ToString("yyyyMMdd-HHmmss-fffffff") + ".bak" : null;
                File.Replace(temp, target, copy, true);
            }
            return result;
        } finally {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }
}
