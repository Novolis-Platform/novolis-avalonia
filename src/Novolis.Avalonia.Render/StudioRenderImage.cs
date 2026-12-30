using SkiaSharp;

namespace Novolis.Avalonia.Render;

/// <summary>PNG/JPEG still helpers for Picture Viewer save and auto-save.</summary>
public static class StudioRenderImage
{
    public static string Extension(string format) =>
        StudioRenderSettings.NormalizeFormat(format) == "jpeg" ? ".jpg" : ".png";

    public static string Allocate(string folder, string stem, string format)
    {
        Directory.CreateDirectory(folder);
        return Path.Combine(folder, $"{stem}-{DateTime.Now:yyyyMMdd-HHmmss}{Extension(format)}");
    }

    public static string CopyAs(string source, string dest, string format)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(dest));
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        var normalized = StudioRenderSettings.NormalizeFormat(format);
        var sourceIsJpeg = source.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)
            || source.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase);
        if (normalized == "png" && !sourceIsJpeg)
        {
            File.Copy(source, dest, overwrite: true);
            return dest;
        }

        using var bitmap = SKBitmap.Decode(source)
            ?? throw new InvalidOperationException("Could not decode still " + source);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(
            normalized == "jpeg" ? SKEncodedImageFormat.Jpeg : SKEncodedImageFormat.Png,
            92);
        using var stream = File.Create(dest);
        data.SaveTo(stream);
        return dest;
    }
}
