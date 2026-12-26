using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Novolis.Avalonia.Agent.Protocol.Dto;

namespace Novolis.Avalonia.Agent;

internal static class AgentGlPngCapture
{
    internal static bool TryCapture(Visual root, int? maxWidth, long requestId, out UiScreenshotResponseDto response)
    {
        response = default!;
        var frames = new List<(Control Control, byte[] Png)>();
        foreach (var visual in root.GetSelfAndVisualDescendants())
        {
            if (visual is not Control control || !IsShown(control))
                continue;
            if (control.Bounds.Width < 2 || control.Bounds.Height < 2)
                continue;
            if (!TryReadFramePng(control, out var png) || png is null)
                continue;
            frames.Add((control, png));
        }

        if (frames.Count == 0)
            return false;

        if (root is Control self && frames.Count == 1 && ReferenceEquals(frames[0].Control, self))
        {
            var (w, h) = ScaledBounds(self, maxWidth);
            response = new UiScreenshotResponseDto(requestId, true, null, frames[0].Png, w, h);
            return true;
        }

        if (root is not Control target)
            return false;

        return TryComposite(target, frames, maxWidth, requestId, out response);
    }

    static bool TryComposite(
        Control target,
        List<(Control Control, byte[] Png)> frames,
        int? maxWidth,
        long requestId,
        out UiScreenshotResponseDto response)
    {
        target.UpdateLayout();
        var pixelSize = ScaledPixelSize(target, maxWidth);
        using var bitmap = new RenderTargetBitmap(pixelSize, new Vector(96, 96));
        bitmap.Render(target);
        OverlayFrames(bitmap, target, frames, pixelSize);
        using var output = new MemoryStream();
        bitmap.Save(output, PngBitmapEncoderOptions.Default);
        response = new UiScreenshotResponseDto(requestId, true, null, output.ToArray(), pixelSize.Width, pixelSize.Height);
        return true;
    }

    static void OverlayFrames(
        RenderTargetBitmap bitmap,
        Control target,
        List<(Control Control, byte[] Png)> frames,
        PixelSize pixelSize)
    {
        using var context = bitmap.CreateDrawingContext(false);
        var scaleX = pixelSize.Width / Math.Max(1.0, target.Bounds.Width);
        var scaleY = pixelSize.Height / Math.Max(1.0, target.Bounds.Height);
        foreach (var (control, png) in frames)
        {
            var origin = control.TranslatePoint(new Point(0, 0), target);
            if (origin is null)
                continue;
            using var stream = new MemoryStream(png);
            using var image = new Bitmap(stream);
            context.DrawImage(
                image,
                new Rect(0, 0, image.PixelSize.Width, image.PixelSize.Height),
                new Rect(
                    origin.Value.X * scaleX,
                    origin.Value.Y * scaleY,
                    control.Bounds.Width * scaleX,
                    control.Bounds.Height * scaleY));
        }
    }

    static PixelSize ScaledPixelSize(Control target, int? maxWidth)
    {
        var pixelSize = new PixelSize(
            Math.Max(1, (int)Math.Ceiling(target.Bounds.Width)),
            Math.Max(1, (int)Math.Ceiling(target.Bounds.Height)));
        if (maxWidth is > 0 && pixelSize.Width > maxWidth.Value)
        {
            var scale = maxWidth.Value / (double)pixelSize.Width;
            pixelSize = new PixelSize(maxWidth.Value, Math.Max(1, (int)Math.Round(pixelSize.Height * scale)));
        }

        return pixelSize;
    }

    static bool IsShown(Visual visual)
    {
        for (Visual? current = visual; current is not null; current = current.GetVisualParent())
        {
            if (!current.IsVisible || current.Opacity <= 0)
                return false;
        }

        return true;
    }

    static bool TryReadFramePng(Control control, out byte[]? png)
    {
        png = null;
        var method = control.GetType().GetMethod("TryGetLastFramePng", BindingFlags.Instance | BindingFlags.Public);
        if (method is not null && method.ReturnType == typeof(byte[]))
        {
            png = method.Invoke(control, null) as byte[];
            if (png is { Length: > 0 })
                return true;
        }

        if (!control.GetType().Name.Contains("Viewport", StringComparison.Ordinal))
            return false;
        png = RenderControlPng(control);
        return png is { Length: > 0 };
    }

    static byte[]? RenderControlPng(Control control)
    {
        try
        {
            control.UpdateLayout();
            var w = Math.Max(1, (int)Math.Ceiling(control.Bounds.Width));
            var h = Math.Max(1, (int)Math.Ceiling(control.Bounds.Height));
            if (w < 2 || h < 2)
                return null;
            using var bitmap = new RenderTargetBitmap(new PixelSize(w, h), new Vector(96, 96));
            bitmap.Render(control);
            using var stream = new MemoryStream();
            bitmap.Save(stream, PngBitmapEncoderOptions.Default);
            return stream.ToArray();
        }
        catch
        {
            return null;
        }
    }

    static (int W, int H) ScaledBounds(Control control, int? maxWidth)
    {
        var w = Math.Max(1, (int)Math.Ceiling(control.Bounds.Width));
        var h = Math.Max(1, (int)Math.Ceiling(control.Bounds.Height));
        if (maxWidth is > 0 && w > maxWidth.Value)
        {
            var scale = maxWidth.Value / (double)w;
            w = maxWidth.Value;
            h = Math.Max(1, (int)Math.Round(h * scale));
        }

        return (w, h);
    }
}
