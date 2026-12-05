using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Immutable;

namespace Novolis.Avalonia.Controls.Sketch;

/// <summary>Transparent PNG / SVG exporters for <see cref="SketchDocument"/> (no file IO).</summary>
public static class SketchExport
{
    const double Padding = 16;

    /// <summary>Renders visible strokes to an SVG document string.</summary>
    public static string ToSvg(SketchDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var bounds = ContentBounds(document);
        if (bounds is null)
        {
            return """
                <svg xmlns="http://www.w3.org/2000/svg" width="1" height="1" viewBox="0 0 1 1"/>
                """;
        }

        var b = bounds.Value;
        var ox = b.X - Padding;
        var oy = b.Y - Padding;
        var w = Math.Max(1, b.Width + Padding * 2);
        var h = Math.Max(1, b.Height + Padding * 2);
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture,
            $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{w:0.###}\" height=\"{h:0.###}\" viewBox=\"0 0 {w:0.###} {h:0.###}\">\n");

        foreach (var stroke in document.Elements)
        {
            if (!document.IsLayerVisible(stroke.LayerId) || stroke.Points.Count == 0)
                continue;
            AppendStrokeSvg(sb, stroke, ox, oy);
        }

        sb.Append("</svg>\n");
        return sb.ToString();
    }

    static void AppendStrokeSvg(StringBuilder sb, StrokeShape stroke, double ox, double oy)
    {
        var transform = SvgRotationTransform(stroke, ox, oy);
        if (stroke.Kind == SketchElementKind.Image)
        {
            AppendSvgImage(sb, stroke, ox, oy, transform);
            return;
        }

        if (stroke.Kind is SketchElementKind.Text or SketchElementKind.TextBox)
        {
            AppendSvgText(sb, stroke, ox, oy, transform);
            return;
        }

        AppendSvgVectorStroke(sb, stroke, ox, oy, transform);
    }

    static string SvgRotationTransform(StrokeShape stroke, double ox, double oy)
    {
        var rot = stroke.RotationDegrees;
        if (Math.Abs(rot) < 1e-9)
            return "";
        var center = SketchBounds.FromPoints(stroke.Points).Center;
        return $" transform=\"rotate({rot.ToString("0.###", CultureInfo.InvariantCulture)} {(center.X - ox).ToString("0.###", CultureInfo.InvariantCulture)} {(center.Y - oy).ToString("0.###", CultureInfo.InvariantCulture)})\"";
    }

    static void AppendSvgImage(StringBuilder sb, StrokeShape stroke, double ox, double oy, string transform)
    {
        if (string.IsNullOrWhiteSpace(stroke.ImagePngBase64))
            return;
        var box = SketchBounds.FromPoints(stroke.Points);
        sb.Append(CultureInfo.InvariantCulture,
            $"  <image{transform} x=\"{box.X - ox:0.###}\" y=\"{box.Y - oy:0.###}\" width=\"{box.Width:0.###}\" height=\"{box.Height:0.###}\" href=\"data:image/png;base64,{stroke.ImagePngBase64}\"/>\n");
    }

    static void AppendSvgText(StringBuilder sb, StrokeShape stroke, double ox, double oy, string transform)
    {
        var box = SketchBounds.FromPoints(stroke.Points);
        var color = string.IsNullOrWhiteSpace(stroke.StrokeColor) ? "#1e1e1e" : stroke.StrokeColor;
        if (stroke.Kind == SketchElementKind.TextBox)
            AppendSvgTextBoxRect(sb, stroke, box, ox, oy, color, transform);

        var text = EscapeXml(stroke.Text ?? "");
        var fontSize = stroke.FontSize <= 0 ? 16 : stroke.FontSize;
        var tx = stroke.Kind == SketchElementKind.Text ? stroke.Points[0].X - ox : box.X - ox + 4;
        var ty = stroke.Kind == SketchElementKind.Text ? stroke.Points[0].Y - oy + fontSize : box.Y - oy + fontSize;
        sb.Append(CultureInfo.InvariantCulture,
            $"  <text{transform} x=\"{tx:0.###}\" y=\"{ty:0.###}\" fill=\"{EscapeXml(color)}\" font-size=\"{fontSize:0.###}\" font-family=\"Segoe UI, sans-serif\">{text}</text>\n");
    }

    static void AppendSvgTextBoxRect(
        StringBuilder sb,
        StrokeShape stroke,
        SketchRect box,
        double ox,
        double oy,
        string color,
        string transform)
    {
        var fill = string.IsNullOrWhiteSpace(stroke.FillColor) ? "none" : EscapeXml(stroke.FillColor!);
        var width = stroke.StrokeWidth <= 0 ? 2 : stroke.StrokeWidth;
        sb.Append(CultureInfo.InvariantCulture,
            $"  <rect{transform} x=\"{box.X - ox:0.###}\" y=\"{box.Y - oy:0.###}\" width=\"{box.Width:0.###}\" height=\"{box.Height:0.###}\" fill=\"{fill}\" stroke=\"{EscapeXml(color)}\" stroke-width=\"{width:0.###}\"/>\n");
    }

    static void AppendSvgVectorStroke(StringBuilder sb, StrokeShape stroke, double ox, double oy, string transform)
    {
        var strokeColor = string.IsNullOrWhiteSpace(stroke.StrokeColor) ? "#1e1e1e" : stroke.StrokeColor;
        var strokeWidth = stroke.StrokeWidth <= 0 ? 2 : stroke.StrokeWidth;
        if (stroke.Points.Count == 1)
        {
            var p = stroke.Points[0];
            sb.Append(CultureInfo.InvariantCulture,
                $"  <circle{transform} cx=\"{p.X - ox:0.###}\" cy=\"{p.Y - oy:0.###}\" r=\"{Math.Max(0.25, strokeWidth * 0.5):0.###}\" fill=\"{EscapeXml(strokeColor)}\"/>\n");
            return;
        }

        AppendSvgPolyline(sb, stroke, ox, oy, transform, strokeColor, strokeWidth);
    }

    static void AppendSvgPolyline(
        StringBuilder sb,
        StrokeShape stroke,
        double ox,
        double oy,
        string transform,
        string strokeColor,
        double strokeWidth)
    {
        var closed = stroke.Closed
                     || (stroke.Points.Count >= 3 && NearlyEqual(stroke.Points[0], stroke.Points[^1]));
        var fillAttr = !string.IsNullOrWhiteSpace(stroke.FillColor) && closed
            ? EscapeXml(stroke.FillColor!)
            : "none";
        var dash = SketchStrokeStyles.SvgDashArray(stroke.StrokeStyle, strokeWidth);
        var dashAttr = dash is null ? "" : $" stroke-dasharray=\"{dash}\"";
        var tag = closed ? "polygon" : "polyline";
        sb.Append(CultureInfo.InvariantCulture,
            $"  <{tag}{transform} fill=\"{fillAttr}\" stroke=\"{EscapeXml(strokeColor)}\" stroke-width=\"{strokeWidth:0.###}\" stroke-linecap=\"round\" stroke-linejoin=\"round\"{dashAttr} points=\"");
        AppendSvgPointList(sb, stroke.Points, ox, oy, closed);
        sb.Append("/>\n");
    }

    static void AppendSvgPointList(StringBuilder sb, IReadOnlyList<SketchPoint> points, double ox, double oy, bool closed)
    {
        var count = points.Count;
        if (closed && count >= 2 && NearlyEqual(points[0], points[^1]))
            count--;
        for (var i = 0; i < count; i++)
        {
            var p = points[i];
            if (i > 0)
                sb.Append(' ');
            sb.Append(CultureInfo.InvariantCulture, $"{p.X - ox:0.###},{p.Y - oy:0.###}");
        }
    }

    /// <summary>Renders visible strokes to a PNG byte array.</summary>
    /// <param name="document">Sketch to export.</param>
    /// <param name="scale">Pixel scale relative to world units. Clamped to 0.5–8.</param>
    /// <param name="opaqueBackground">
    /// When true (default for clipboard/ChatGPT), fills a white background so browsers accept the paste.
    /// When false, leaves pixels transparent.
    /// </param>
    public static byte[] ToPng(SketchDocument document, double scale = 2, bool opaqueBackground = true)
    {
        ArgumentNullException.ThrowIfNull(document);
        scale = Math.Clamp(scale, 0.5, 8);
        var bounds = ContentBounds(document);
        if (bounds is null)
            return EncodeEmptyPng(opaqueBackground);

        var b = bounds.Value;
        var worldW = Math.Max(1, b.Width + Padding * 2);
        var worldH = Math.Max(1, b.Height + Padding * 2);
        var pixelW = Math.Max(1, (int)Math.Ceiling(worldW * scale));
        var pixelH = Math.Max(1, (int)Math.Ceiling(worldH * scale));

        var surface = new StrokeExportSurface(
            document,
            b.X - Padding,
            b.Y - Padding,
            scale,
            opaqueBackground ? Colors.White : null)
        {
            Width = pixelW,
            Height = pixelH
        };
        surface.Measure(new Size(pixelW, pixelH));
        surface.Arrange(new Rect(0, 0, pixelW, pixelH));

        using var bitmap = new RenderTargetBitmap(new PixelSize(pixelW, pixelH), new Vector(96, 96));
        bitmap.Render(surface);
        using var ms = new MemoryStream();
        bitmap.Save(ms, PngBitmapEncoderOptions.Default);
        return ms.ToArray();
    }

    static SketchRect? ContentBounds(SketchDocument document)
    {
        SketchRect? union = null;
        foreach (var stroke in document.Elements)
        {
            if (!document.IsLayerVisible(stroke.LayerId))
                continue;
            if (stroke.Points.Count == 0)
                continue;
            var b = SketchBounds.RotatedAabb(stroke.Points, stroke.RotationDegrees);
            var pad = Math.Max(1, stroke.StrokeWidth);
            if (stroke.Kind is SketchElementKind.Text or SketchElementKind.TextBox)
                pad = Math.Max(pad, stroke.FontSize);
            b = b.Inflate(pad);
            union = union is null ? b : Union(union.Value, b);
        }

        return union;
    }

    static SketchRect Union(SketchRect a, SketchRect b)
    {
        var left = Math.Min(a.X, b.X);
        var top = Math.Min(a.Y, b.Y);
        var right = Math.Max(a.Right, b.Right);
        var bottom = Math.Max(a.Bottom, b.Bottom);
        return new SketchRect(left, top, right - left, bottom - top);
    }

    static byte[] EncodeEmptyPng(bool opaque)
    {
        var surface = new StrokeExportSurface(new SketchDocument(), 0, 0, 1, opaque ? Colors.White : null)
        {
            Width = 1,
            Height = 1
        };
        surface.Measure(new Size(1, 1));
        surface.Arrange(new Rect(0, 0, 1, 1));
        using var bitmap = new RenderTargetBitmap(new PixelSize(1, 1), new Vector(96, 96));
        bitmap.Render(surface);
        using var ms = new MemoryStream();
        bitmap.Save(ms, PngBitmapEncoderOptions.Default);
        return ms.ToArray();
    }

    static bool NearlyEqual(SketchPoint a, SketchPoint b) =>
        Math.Abs(a.X - b.X) < 1e-6 && Math.Abs(a.Y - b.Y) < 1e-6;

    static string EscapeXml(string s) =>
        s.Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("\"", "&quot;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal);

    sealed class StrokeExportSurface : Control
    {
        readonly SketchDocument _document;
        readonly double _originX;
        readonly double _originY;
        readonly double _scale;
        readonly Color? _background;
        readonly Dictionary<string, Bitmap> _images = new(StringComparer.Ordinal);

        public StrokeExportSurface(
            SketchDocument document,
            double originX,
            double originY,
            double scale,
            Color? background)
        {
            _document = document;
            _originX = originX;
            _originY = originY;
            _scale = scale;
            _background = background;
        }

        public override void Render(DrawingContext context)
        {
            if (_background is { } bg)
                context.FillRectangle(new ImmutableSolidColorBrush(bg), new Rect(Bounds.Size));

            foreach (var stroke in _document.Elements)
            {
                if (!_document.IsLayerVisible(stroke.LayerId) || stroke.Points.Count == 0)
                    continue;
                DrawExportedStroke(context, stroke);
            }
        }

        void DrawExportedStroke(DrawingContext context, StrokeShape stroke)
        {
            var center = SketchBounds.FromPoints(stroke.Points).Center;
            var screenCenter = Map(center);
            using (PushRotation(context, screenCenter, stroke.RotationDegrees))
            {
                if (stroke.Kind == SketchElementKind.Image)
                    DrawImage(context, stroke);
                else if (stroke.Kind is SketchElementKind.Text or SketchElementKind.TextBox)
                    DrawText(context, stroke);
                else
                    DrawStroke(context, stroke);
            }
        }

        void DrawStroke(DrawingContext context, StrokeShape stroke)
        {
            var color = ParseStrokeColor(stroke.StrokeColor);
            var thickness = Math.Max(0.15, stroke.StrokeWidth * _scale);
            var pen = new ImmutablePen(
                new ImmutableSolidColorBrush(color),
                thickness,
                dashStyle: SketchStrokeStyles.CreateDash(stroke.StrokeStyle, thickness),
                lineCap: PenLineCap.Round,
                lineJoin: PenLineJoin.Round);

            if (stroke.Points.Count == 1)
            {
                DrawStrokeDot(context, stroke.Points[0], pen, thickness);
                return;
            }

            var closed = IsClosedStroke(stroke);
            var fill = TryParseFillBrush(stroke.FillColor, closed, color);
            var screen = BuildScreenPolyline(stroke.Points, closed);
            context.DrawGeometry(fill, pen, new PolylineGeometry(screen, isFilled: fill is not null));
        }

        void DrawStrokeDot(DrawingContext context, SketchPoint world, IPen pen, double thickness)
        {
            var p = Map(world);
            var r = Math.Max(0.5, thickness * 0.5);
            context.DrawEllipse(pen.Brush, null, p, r, r);
        }

        static bool IsClosedStroke(StrokeShape stroke) =>
            stroke.Closed
            || (stroke.Points.Count >= 3 && NearlyEqual(stroke.Points[0], stroke.Points[^1]));

        IBrush? TryParseFillBrush(string? fillColor, bool closed, Color fallback)
        {
            if (string.IsNullOrWhiteSpace(fillColor) || !closed)
                return null;
            try
            {
                return new ImmutableSolidColorBrush(Color.Parse(fillColor));
            }
            catch
            {
                return new ImmutableSolidColorBrush(fallback);
            }
        }

        List<Point> BuildScreenPolyline(IReadOnlyList<SketchPoint> points, bool closed)
        {
            var screen = new List<Point>(points.Count + 1);
            foreach (var pt in points)
                screen.Add(Map(pt));
            if (closed && screen.Count >= 3)
                CloseScreenPolyline(screen);
            return screen;
        }

        void CloseScreenPolyline(List<Point> screen)
        {
            var a = screen[0];
            var b = screen[^1];
            if (Math.Abs(a.X - b.X) > 0.5 || Math.Abs(a.Y - b.Y) > 0.5)
                screen.Add(a);
        }

        static Color ParseStrokeColor(string? strokeColor)
        {
            try
            {
                return Color.Parse(string.IsNullOrWhiteSpace(strokeColor) ? "#1e1e1e" : strokeColor);
            }
            catch
            {
                return Color.Parse("#1e1e1e");
            }
        }

        void DrawText(DrawingContext context, StrokeShape stroke)
        {
            var box = SketchBounds.FromPoints(stroke.Points);
            var color = ParseStrokeColor(stroke.StrokeColor);
            if (stroke.Kind == SketchElementKind.TextBox)
                DrawTextBoxFrame(context, stroke, box, color);

            var origin = stroke.Kind == SketchElementKind.Text
                ? Map(stroke.Points[0])
                : Map(new SketchPoint(box.X + 4, box.Y + 4));
            context.DrawText(CreateFormattedText(stroke, color), origin);
        }

        void DrawTextBoxFrame(DrawingContext context, StrokeShape stroke, SketchRect box, Color color)
        {
            var thickness = Math.Max(0.15, stroke.StrokeWidth * _scale);
            var pen = new ImmutablePen(new ImmutableSolidColorBrush(color), thickness);
            IBrush? fill = null;
            if (!string.IsNullOrWhiteSpace(stroke.FillColor))
            {
                try { fill = new ImmutableSolidColorBrush(Color.Parse(stroke.FillColor)); }
                catch { /* ignore */ }
            }

            var tl = Map(new SketchPoint(box.X, box.Y));
            var br = Map(new SketchPoint(box.Right, box.Bottom));
            context.DrawRectangle(fill, pen,
                new Rect(Math.Min(tl.X, br.X), Math.Min(tl.Y, br.Y), Math.Abs(br.X - tl.X), Math.Abs(br.Y - tl.Y)));
        }

        FormattedText CreateFormattedText(StrokeShape stroke, Color color)
        {
            var text = string.IsNullOrEmpty(stroke.Text) ? " " : stroke.Text;
            var fontSize = Math.Max(8, stroke.FontSize * _scale);
            return new FormattedText(
                text,
                CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight,
                new Typeface("Segoe UI"),
                fontSize,
                new ImmutableSolidColorBrush(color));
        }

        void DrawImage(DrawingContext context, StrokeShape stroke)
        {
            if (!_images.TryGetValue(stroke.Id, out var bmp))
            {
                if (string.IsNullOrWhiteSpace(stroke.ImagePngBase64))
                    return;
                try
                {
                    var bytes = Convert.FromBase64String(stroke.ImagePngBase64);
                    using var ms = new MemoryStream(bytes);
                    bmp = new Bitmap(ms);
                    _images[stroke.Id] = bmp;
                }
                catch
                {
                    return;
                }
            }

            var box = SketchBounds.FromPoints(stroke.Points);
            var tl = Map(new SketchPoint(box.X, box.Y));
            var br = Map(new SketchPoint(box.Right, box.Bottom));
            context.DrawImage(bmp,
                new Rect(Math.Min(tl.X, br.X), Math.Min(tl.Y, br.Y), Math.Abs(br.X - tl.X), Math.Abs(br.Y - tl.Y)));
        }

        static IDisposable PushRotation(DrawingContext context, Point center, double degrees)
        {
            if (Math.Abs(degrees) < 1e-12)
                return context.PushTransform(Matrix.Identity);
            var m = Matrix.CreateTranslation(-center.X, -center.Y)
                    * Matrix.CreateRotation(degrees * Math.PI / 180.0)
                    * Matrix.CreateTranslation(center.X, center.Y);
            return context.PushTransform(m);
        }

        Point Map(SketchPoint p) =>
            new((p.X - _originX) * _scale, (p.Y - _originY) * _scale);
    }
}
