using System.Numerics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Novolis.Cad.Primitives;

namespace Novolis.Avalonia.Cad.Ui;

/// <summary>Small prerendered material sphere for pickers.</summary>
public sealed class CadMaterialSphere : Control
{
    private WriteableBitmap? _bitmap;
    private CadResolvedMaterial? _material;

    public CadMaterialSphere()
    {
        Width = 28;
        Height = 28;
    }

    public CadResolvedMaterial? Material
    {
        get => _material;
        set
        {
            _material = value;
            _bitmap = null;
            InvalidateVisual();
        }
    }

    public static CadResolvedMaterial Resolve(CadDocument document, string name) =>
        CadMaterialLibrary.For(document).Resolve(new CadEntity { Material = name });

    public override void Render(DrawingContext context)
    {
        var material = _material ?? new CadResolvedMaterial();
        _bitmap ??= Prerender(material, 48);
        context.DrawImage(_bitmap, new Rect(Bounds.Size));
    }

    public static WriteableBitmap Prerender(CadResolvedMaterial material, int size)
    {
        var bitmap = new WriteableBitmap(
            new PixelSize(size, size),
            new global::Avalonia.Vector(96, 96),
            PixelFormat.Bgra8888,
            AlphaFormat.Unpremul);
        using var frame = bitmap.Lock();
        var light = Vector3.Normalize(new Vector3(0.42f, 0.78f, 0.46f));
        var view = Vector3.UnitZ;
        var radius = size * 0.42f;
        var cx = size * 0.5f;
        var cy = size * 0.5f;
        var pixels = new byte[frame.RowBytes * size];
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var dx = (x + 0.5f - cx) / radius;
                var dy = (cy - (y + 0.5f)) / radius;
                var r2 = dx * dx + dy * dy;
                var offset = y * frame.RowBytes + x * 4;
                if (r2 > 1f)
                    continue;

                var dz = MathF.Sqrt(MathF.Max(0f, 1f - r2));
                var shade = CadMaterialShade.Evaluate(material, new Vector3(dx, dy, dz), light, view);
                var edge = r2 > 0.92f ? 0.55f + 0.45f * (1f - r2) / 0.08f : 1f;
                var alpha = material.Transmission > 0.01f
                    ? System.Math.Clamp(material.Alpha, 0.18f, 0.85f)
                    : System.Math.Clamp(material.Alpha, 0f, 1f);
                pixels[offset] = (byte)System.Math.Clamp((int)MathF.Round(shade[2] * edge * 255f), 0, 255);
                pixels[offset + 1] = (byte)System.Math.Clamp((int)MathF.Round(shade[1] * edge * 255f), 0, 255);
                pixels[offset + 2] = (byte)System.Math.Clamp((int)MathF.Round(shade[0] * edge * 255f), 0, 255);
                pixels[offset + 3] = (byte)System.Math.Clamp((int)MathF.Round(alpha * 255f), 0, 255);
            }
        }

        Marshal.Copy(pixels, 0, frame.Address, pixels.Length);

        return bitmap;
    }
}
