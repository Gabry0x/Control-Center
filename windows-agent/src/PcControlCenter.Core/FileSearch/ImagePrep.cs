using SkiaSharp;

namespace PcControlCenter.Core.FileSearch;

/// <summary>
/// Pictures made small for the embedding model and for the app's previews, in memory only: nothing is written to disk.
/// Turned upright by their EXIF orientation, at most <see cref="ModelSide"/> pixels a side, JPEG. Big JPEG photos are
/// decoded straight at a reduced size, so a 12-megapixel photo does not take 50 MB of memory.
/// </summary>
public static class ImagePrep
{
    /// <summary>Kinds of picture that can be read (HEIC and SVG are found by name only).</summary>
    public static readonly string[] Readable = { ".jpg", ".jpeg", ".png", ".gif", ".webp", ".bmp" };
    public const int ModelSide = 1024;
    public const int ThumbSide = 320;
    /// <summary>Bigger files are skipped (found by name only): reading them would take too much memory.</summary>
    public const long MaxBytes = 60L * 1024 * 1024;
    public const long MaxPixels = 40_000_000;

    public static bool IsReadable(string extension) => Readable.Contains(extension.ToLowerInvariant());

    /// <summary>The picture for the embedding model; null when it cannot be read (damaged, too big, not a picture).</summary>
    public static byte[]? ForModel(string path) => Shrink(path, ModelSide, 85);

    /// <summary>A small preview for the app (never stored).</summary>
    public static byte[]? Thumbnail(string path) => Shrink(path, ThumbSide, 80);

    public static byte[]? Shrink(string path, int side, int quality)
    {
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists || file.Length == 0 || file.Length > MaxBytes || !IsReadable(file.Extension)) return null;
            using var stream = File.OpenRead(path);
            using var codec = SKCodec.Create(stream);
            if (codec is null) return null;
            var (w, h) = (codec.Info.Width, codec.Info.Height);
            if (w <= 0 || h <= 0) return null;
            var scale = Math.Min(1f, side / (float)Math.Max(w, h));
            // JPEG can decode at 1/2, 1/4, 1/8 of the size; other formats decode whole (they are within MaxPixels).
            var target = Math.Min(side, Math.Max(w, h));
            var dims = codec.GetScaledDimensions(scale);
            // The codec rounds down: ask for a bigger step until the picture is at least the size wanted.
            while (Math.Max(dims.Width, dims.Height) < target && scale < 1)
            {
                scale = Math.Min(1f, scale * 1.5f);
                dims = codec.GetScaledDimensions(scale);
            }
            if ((long)dims.Width * dims.Height > MaxPixels) return null;
            var info = new SKImageInfo(dims.Width, dims.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
            using var decoded = new SKBitmap(info);
            var result = codec.GetPixels(info, decoded.GetPixels());
            if (result is not (SKCodecResult.Success or SKCodecResult.IncompleteInput)) return null;

            var k = Math.Min(1f, side / (float)Math.Max(dims.Width, dims.Height));
            int tw = Math.Max(1, (int)Math.Round(dims.Width * k)), th = Math.Max(1, (int)Math.Round(dims.Height * k));
            using var small = tw == dims.Width && th == dims.Height
                ? decoded.Copy()
                : decoded.Resize(new SKImageInfo(tw, th, SKColorType.Rgba8888, SKAlphaType.Premul), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
            if (small is null) return null;
            using var upright = Upright(small, codec.EncodedOrigin);
            using var image = SKImage.FromBitmap(upright);
            using var data = image.Encode(SKEncodedImageFormat.Jpeg, quality);
            return data?.ToArray();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>Applies the EXIF orientation (phone photos are often stored sideways), on a white background (JPEG has no transparency).</summary>
    private static SKBitmap Upright(SKBitmap bmp, SKEncodedOrigin origin)
    {
        float w = bmp.Width, h = bmp.Height;
        var swap = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        // x' = a·x + b·y + c,  y' = d·x + e·y + f
        var m = origin switch
        {
            SKEncodedOrigin.TopRight => new SKMatrix(-1, 0, w, 0, 1, 0, 0, 0, 1),
            SKEncodedOrigin.BottomRight => new SKMatrix(-1, 0, w, 0, -1, h, 0, 0, 1),
            SKEncodedOrigin.BottomLeft => new SKMatrix(1, 0, 0, 0, -1, h, 0, 0, 1),
            SKEncodedOrigin.LeftTop => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),
            SKEncodedOrigin.RightTop => new SKMatrix(0, -1, h, 1, 0, 0, 0, 0, 1),
            SKEncodedOrigin.RightBottom => new SKMatrix(0, -1, h, -1, 0, w, 0, 0, 1),
            SKEncodedOrigin.LeftBottom => new SKMatrix(0, 1, 0, -1, 0, w, 0, 0, 1),
            _ => SKMatrix.Identity,
        };
        var output = new SKBitmap(swap ? bmp.Height : bmp.Width, swap ? bmp.Width : bmp.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(output);
        canvas.Clear(SKColors.White);
        canvas.SetMatrix(m);
        using var source = SKImage.FromBitmap(bmp);
        canvas.DrawImage(source, 0, 0, new SKSamplingOptions(SKFilterMode.Linear));
        canvas.Flush();
        return output;
    }
}
