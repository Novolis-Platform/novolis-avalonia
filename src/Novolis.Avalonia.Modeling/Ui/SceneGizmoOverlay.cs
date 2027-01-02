using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Novolis.Avalonia.Modeling.Services;
using Novolis.Avalonia.Modeling.Session;

namespace Novolis.Avalonia.Modeling.Ui;

/// <summary>Screen-space XYZ move helper drawn above the viewport presenters.</summary>
internal sealed class SceneGizmoOverlay : Control
{
    private readonly SceneSessionService _session;
    private readonly SceneViewportCamera _camera;

    public SceneGizmoOverlay(SceneSessionService session, SceneViewportCamera camera)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _camera = camera ?? throw new ArgumentNullException(nameof(camera));
        IsHitTestVisible = false;
        HorizontalAlignment = HorizontalAlignment.Stretch;
        VerticalAlignment = VerticalAlignment.Stretch;
        _session.DocumentChanged += () =>
        {
            if (!_session.IsTimeTick)
                InvalidateVisual();
        };
        _camera.Changed += InvalidateVisual;
        SizeChanged += (_, _) => InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        if (!SceneGizmo.TryGetOrigin(_session, out var origin))
            return;

        var width = (float)Bounds.Width;
        var height = (float)Bounds.Height;
        if (Parent is Control parent && parent.Bounds.Width >= 1 && parent.Bounds.Height >= 1)
        {
            width = (float)parent.Bounds.Width;
            height = (float)parent.Bounds.Height;
        }

        var length = SceneGizmo.AxisLength(_session, _camera);
        if (!SceneGizmo.TryProject(_camera, origin, width, height, out var originScreen))
            return;

        DrawAxis(context, origin, originScreen, SceneGizmoAxis.X, length, width, height, Color.FromRgb(230, 70, 70));
        DrawAxis(context, origin, originScreen, SceneGizmoAxis.Y, length, width, height, Color.FromRgb(70, 210, 90));
        DrawAxis(context, origin, originScreen, SceneGizmoAxis.Z, length, width, height, Color.FromRgb(70, 130, 240));

        context.DrawEllipse(Brushes.White, null, new Point(originScreen.X, originScreen.Y), 4, 4);
    }

    private void DrawAxis(
        DrawingContext context,
        System.Numerics.Vector3 origin,
        System.Numerics.Vector2 originScreen,
        SceneGizmoAxis axis,
        float length,
        float width,
        float height,
        Color color)
    {
        var tip = origin + SceneGizmo.AxisVector(axis) * length;
        if (!SceneGizmo.TryProject(_camera, tip, width, height, out var tipScreen))
            return;

        var active = _camera.GizmoAxis == axis;
        var pen = new Pen(new SolidColorBrush(active ? Color.FromRgb(255, 230, 80) : color), active ? 4 : 3);
        var from = new Point(originScreen.X, originScreen.Y);
        var to = new Point(tipScreen.X, tipScreen.Y);
        context.DrawLine(pen, from, to);

        var dx = tipScreen.X - originScreen.X;
        var dy = tipScreen.Y - originScreen.Y;
        var mag = System.MathF.Sqrt(dx * dx + dy * dy);
        if (mag < 4f)
            return;

        dx /= mag;
        dy /= mag;
        var left = new Point(tipScreen.X - dx * 12 + dy * 5, tipScreen.Y - dy * 12 - dx * 5);
        var right = new Point(tipScreen.X - dx * 12 - dy * 5, tipScreen.Y - dy * 12 + dx * 5);
        context.DrawLine(pen, to, left);
        context.DrawLine(pen, to, right);
    }
}
