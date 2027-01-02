using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Novolis.Avalonia.Modeling.Ui;

namespace Novolis.Avalonia.Modeling.Services;

/// <summary>PNG capture helpers for scene viewports (GL readback or Avalonia RenderTargetBitmap).</summary>
public static class SceneViewportExporter
{
    public static string ExportsDirectory(string root) => Path.Combine(root, "exports");

    public static string DumpsDirectory(string root) => Path.Combine(root, "dumps");

    public static string AllocatePath(string directory, string kind, string extension = "png") =>
        Path.Combine(directory, $"{kind}-{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}.{extension}");

    public static bool TryExportControlPng(Control control, string path)
    {
        try
        {
            control.UpdateLayout();
            var w = System.Math.Max(1, (int)System.Math.Ceiling(control.Bounds.Width));
            var h = System.Math.Max(1, (int)System.Math.Ceiling(control.Bounds.Height));
            if (w < 2 || h < 2)
                return false;

            using var bitmap = new RenderTargetBitmap(new PixelSize(w, h), new Vector(96, 96));
            bitmap.Render(control);
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(dir))
                Directory.CreateDirectory(dir);
            using var stream = File.Create(path);
            bitmap.Save(stream, PngBitmapEncoderOptions.Default);
            return stream.Length > 32;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Writes top-down RGBA8888 bytes to a PNG file.</summary>
    public static bool TryWriteRgbaPng(string path, ReadOnlySpan<byte> rgbaTopDown, int width, int height)
    {
        try
        {
            if (width < 2 || height < 2 || rgbaTopDown.Length < width * height * 4)
                return false;

            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(dir))
                Directory.CreateDirectory(dir);

            using var bmp = new WriteableBitmap(
                new PixelSize(width, height),
                new Vector(96, 96),
                PixelFormat.Rgba8888,
                AlphaFormat.Opaque);
            using (var fb = bmp.Lock())
            {
                unsafe
                {
                    fixed (byte* src = rgbaTopDown)
                        Buffer.MemoryCopy(src, (void*)fb.Address, fb.RowBytes * height, width * height * 4);
                }
            }

            using var stream = File.Create(path);
            bmp.Save(stream, PngBitmapEncoderOptions.Default);
            return stream.Length > 32;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Captures the window chrome, then paints the live OpenGL viewport into the
    /// viewport rectangle. <c>RenderTargetBitmap</c> cannot see OpenGL.
    /// </summary>
    public static async Task<bool> ExportWindowPngAsync(
        Control window,
        SceneViewportControl? viewport,
        string path,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        byte[]? rgba = null;
        var frameWidth = 0;
        var frameHeight = 0;
        if (viewport is not null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var framePath = path + ".viewport.png";
            try
            {
                if (await viewport.CapturePngAsync(framePath).ConfigureAwait(true))
                    TryReadPngRgba(framePath, out rgba, out frameWidth, out frameHeight);
            }
            finally
            {
                if (File.Exists(framePath))
                    File.Delete(framePath);
            }
        }

        if (!TryExportControlPng(window, path))
            return false;
        if (viewport is null || rgba is null)
            return true;

        return TryCompositeViewport(window, viewport, path, rgba, frameWidth, frameHeight);
    }

    static bool TryReadPngRgba(string path, out byte[] rgba, out int width, out int height)
    {
        rgba = [];
        width = 0;
        height = 0;
        try
        {
            using var loaded = new Bitmap(path);
            width = loaded.PixelSize.Width;
            height = loaded.PixelSize.Height;
            if (width < 2 || height < 2)
                return false;
            using var bitmap = new WriteableBitmap(
                loaded.PixelSize,
                new Vector(96, 96),
                PixelFormat.Rgba8888,
                AlphaFormat.Opaque);
            using var dest = bitmap.Lock();
            loaded.CopyPixels(
                new PixelRect(loaded.PixelSize),
                dest.Address,
                dest.RowBytes * height,
                dest.RowBytes);
            rgba = new byte[width * height * 4];
            for (var y = 0; y < height; y++)
                System.Runtime.InteropServices.Marshal.Copy(
                    dest.Address + y * dest.RowBytes,
                    rgba,
                    y * width * 4,
                    width * 4);
            return true;
        }
        catch
        {
            return false;
        }
    }

    static bool TryCompositeViewport(
        Control window,
        Control viewport,
        string path,
        byte[] rgba,
        int frameWidth,
        int frameHeight)
    {
        try
        {
            if (frameWidth < 2 || frameHeight < 2 || rgba.Length < frameWidth * frameHeight * 4)
                return File.Exists(path);

            var origin = viewport.TranslatePoint(new Point(0, 0), window);
            if (origin is null)
                return File.Exists(path);

            using var loaded = new Bitmap(path);
            var width = loaded.PixelSize.Width;
            var height = loaded.PixelSize.Height;
            using var bitmap = new WriteableBitmap(
                loaded.PixelSize,
                new Vector(96, 96),
                PixelFormat.Rgba8888,
                AlphaFormat.Opaque);
            using (var dest = bitmap.Lock())
            {
                loaded.CopyPixels(
                    new PixelRect(loaded.PixelSize),
                    dest.Address,
                    dest.RowBytes * height,
                    dest.RowBytes);
                var destX = (int)System.Math.Round(origin.Value.X);
                var destY = (int)System.Math.Round(origin.Value.Y);
                var destW = System.Math.Max(1, (int)System.Math.Round(viewport.Bounds.Width));
                var destH = System.Math.Max(1, (int)System.Math.Round(viewport.Bounds.Height));
                unsafe
                {
                    var pixels = (byte*)dest.Address;
                    for (var y = 0; y < destH; y++)
                    {
                        var wy = destY + y;
                        if ((uint)wy >= (uint)height)
                            continue;
                        var sy = y * frameHeight / destH;
                        for (var x = 0; x < destW; x++)
                        {
                            var wx = destX + x;
                            if ((uint)wx >= (uint)width)
                                continue;
                            var sx = x * frameWidth / destW;
                            var src = (sy * frameWidth + sx) * 4;
                            var dst = wy * dest.RowBytes + wx * 4;
                            pixels[dst] = rgba[src];
                            pixels[dst + 1] = rgba[src + 1];
                            pixels[dst + 2] = rgba[src + 2];
                            pixels[dst + 3] = 255;
                        }
                    }
                }
            }

            var temp = path + ".tmp";
            using (var stream = File.Create(temp))
                bitmap.Save(stream, PngBitmapEncoderOptions.Default);
            if (new FileInfo(temp).Length <= 32)
                return File.Exists(path) && new FileInfo(path).Length > 32;
            File.Copy(temp, path, overwrite: true);
            File.Delete(temp);
            return new FileInfo(path).Length > 32;
        }
        catch
        {
            return File.Exists(path) && new FileInfo(path).Length > 32;
        }
    }

    public static async Task<bool> ExportViewportPngAsync(
        SceneViewportControl viewport,
        string path,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(viewport);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        if (await viewport.CapturePngAsync(path).ConfigureAwait(false))
            return true;
        if (File.Exists(path) && new FileInfo(path).Length > 32)
            return true;

        // CPU/compose fallback only. GL viewports already wrote the framebuffer or failed.
        if (viewport.ShadedPreview || viewport.Backend == SceneViewportBackendKind.OpenGl)
            return false;

        for (var i = 0; i < 8; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            viewport.RequestPresent();
            await Task.Delay(40, cancellationToken).ConfigureAwait(true);
            if (TryExportControlPng(viewport, path))
                return true;
        }

        return false;
    }
}
