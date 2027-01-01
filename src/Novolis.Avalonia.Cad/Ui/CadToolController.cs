using Avalonia;
using Avalonia.Media;
using Novolis.Avalonia.Cad.Core;
using Novolis.Avalonia.Cad.Session;
using Novolis.Cad.Primitives;
using Novolis.Avalonia.Cad.Services;
using Novolis.Math.Geometry;
using System.Globalization;
using System.Numerics;
using System.Text;

namespace Novolis.Avalonia.Cad.Ui;

public sealed class CadToolController
{
    private readonly CadCommandDispatcher _dispatcher;
    private readonly CadEditorSettings _settings;
    private readonly List<Vector3> _points = [];
    private readonly StringBuilder _typed = new();
    private Vector3? _hover;
    private Vector3? _continuousAnchor;
    private bool _closeSplineHint;

    public CadToolController(CadCommandDispatcher dispatcher, CadEditorSettings settings)
    {
        _dispatcher = dispatcher;
        _settings = settings;
        _dispatcher.ToolChanged += () =>
        {
            if (_dispatcher.ActiveTool != CadToolKind.Line)
                _continuousAnchor = null;
            _points.Clear();
            _typed.Clear();
            _hover = null;
            _closeSplineHint = false;
            if (_dispatcher.ActiveTool == CadToolKind.Line && _settings.Settings.ContinuousLine && _continuousAnchor is { } anchor)
                _points.Add(anchor);
            Changed?.Invoke();
        };
    }

    /// <summary>When set, commits go through session Execute (agent parity); otherwise bus EmitAdd.</summary>
    public Func<CadCommandDto, CadCommandResultDto>? SessionExecute { get; set; }

    public event Action? Changed;

    public bool ContinuousLine
    {
        get => _settings.Settings.ContinuousLine;
        set
        {
            _settings.Settings.ContinuousLine = value;
            if (!value)
                _continuousAnchor = null;
            Changed?.Invoke();
        }
    }

    public bool IsDrawingTool => _dispatcher.ActiveTool is
        CadToolKind.Line or CadToolKind.Circle or CadToolKind.Rect
        or CadToolKind.Wall or CadToolKind.Dimension or CadToolKind.Spline
        or CadToolKind.Polyline or CadToolKind.Arc;

    public bool HasTypedInput => _typed.Length > 0;

    public string TypedInput => _typed.ToString();

    public string PromptHint
    {
        get
        {
            var hint = _dispatcher.ActiveTool switch
            {
                CadToolKind.Line when ContinuousLine && _points.Count > 0 =>
                    "Line continuous: next point or type length (Esc ends chain)",
                CadToolKind.Line => _points.Count == 0
                    ? "Line: first point or type x,z"
                    : "Line: second point or type length / x,z",
                CadToolKind.Circle => _points.Count == 0
                    ? "Circle: center or type x,z"
                    : "Circle: radius point or type radius",
                CadToolKind.Rect => _points.Count == 0
                    ? "Rect: first corner or type x,z"
                    : "Rect: opposite corner or type width x depth",
                CadToolKind.Spline when _closeSplineHint =>
                    "Spline: near start — click to close",
                CadToolKind.Spline => _points.Count == 0
                    ? "Spline: points or type x,z (near start closes · Enter finishes)"
                    : $"Spline: {_points.Count} pts — click / type x,z / near start closes / Enter",
                CadToolKind.Polyline when _closeSplineHint =>
                    "Polyline: near start — click to close",
                CadToolKind.Polyline => _points.Count == 0
                    ? "Polyline: points or type x,z (near start closes · Enter finishes)"
                    : $"Polyline: {_points.Count} pts — click / type x,z / near start closes / Enter",
                CadToolKind.Arc => _points.Count switch
                {
                    0 => "Arc: center or type x,z",
                    1 => "Arc: start point or type radius",
                    _ => "Arc: end point",
                },
                CadToolKind.Wall => _points.Count == 0
                    ? "Wall: first point or type x,z"
                    : "Wall: next point or type length / x,z (Enter finishes)",
                CadToolKind.Dimension => _points.Count == 0
                    ? "Dimension: first point or type x,z"
                    : "Dimension: second point or type length / x,z",
                CadToolKind.Move => "Move: drag an axis handle or the marked object. Esc cancels.",
                _ => "Select: click or drag a rectangle to mark objects. Esc cancels.",
            };
            return HasTypedInput ? $"{hint}  ·  {TypedInput}" : hint;
        }
    }

    public bool IsCollectingSpline => _dispatcher.ActiveTool == CadToolKind.Spline && _points.Count > 0;

    public bool IsCollectingPolyline => _dispatcher.ActiveTool == CadToolKind.Polyline && _points.Count > 0;

    public bool IsCollectingWall => _dispatcher.ActiveTool == CadToolKind.Wall && _points.Count > 0;

    public bool TryCommitActive()
    {
        if (TryCommitSpline())
            return true;
        if (TryCommitPolyline())
            return true;
        return TryCommitWall();
    }

    public bool TryCommitWall()
    {
        if (_dispatcher.ActiveTool != CadToolKind.Wall || _points.Count < 2)
            return false;

        var pts = string.Join(';', _points.Select(VecProp));
        CommitViaSessionOrBus(
            CadSessionActionIds.AddWall,
            () => new CadEntity
            {
                Name = "Wall",
                Kind = "wall",
                Points = _points.Select(CadVec.From).ToList(),
                Height = 2.4f,
                Thickness = 0.15f,
            },
            new Dictionary<string, string>
            {
                ["points"] = pts,
                ["height"] = "2.4",
                ["thickness"] = "0.15",
            });
        _points.Clear();
        Changed?.Invoke();
        return true;
    }

    private void CommitViaSessionOrBus(
        string actionId,
        Func<CadEntity> buildEntity,
        Dictionary<string, string> properties)
    {
        if (SessionExecute is not null)
        {
            SessionExecute(new CadCommandDto
            {
                ActionId = actionId,
                Properties = properties,
            });
            return;
        }

        _dispatcher.EmitAdd(buildEntity());
    }

    private static string VecProp(Vector3 v) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{v.X},{v.Y},{v.Z}");

    public void Cancel()
    {
        if (HasTypedInput)
        {
            _typed.Clear();
            Changed?.Invoke();
            return;
        }

        _points.Clear();
        _hover = null;
        _continuousAnchor = null;
        _closeSplineHint = false;
        _dispatcher.EnterTool(CadToolKind.Select);
        Changed?.Invoke();
    }

    public bool TryAppendTyped(char value)
    {
        if (!IsDrawingTool)
            return false;
        if (!(char.IsDigit(value) || value is '.' or ',' or '-' or '@' or 'x' or 'X' or '*' or ' '))
            return false;
        _typed.Append(value);
        Changed?.Invoke();
        return true;
    }

    public bool TryBackspaceTyped()
    {
        if (_typed.Length == 0)
            return false;
        _typed.Length--;
        Changed?.Invoke();
        return true;
    }

    public bool TryApplyTyped(string? text = null)
    {
        var raw = (text ?? _typed.ToString()).Trim();
        if (raw.Length == 0 || !IsDrawingTool)
            return false;

        _typed.Clear();
        if (!TryResolveTypedPoint(raw, out var point))
        {
            Changed?.Invoke();
            return false;
        }

        OnClick(point, 40);
        return true;
    }

    public static bool LooksLikeTypedInput(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;
        var trimmed = text.Trim();
        return trimmed[0] is '@' or '-' or '.' || char.IsDigit(trimmed[0]);
    }

    public bool TryCommitSpline(bool closed = false)
    {
        if (_dispatcher.ActiveTool != CadToolKind.Spline || _points.Count < 2)
            return false;

        var pts = string.Join(';', _points.Select(VecProp));
        CommitViaSessionOrBus(
            CadSessionActionIds.AddSpline,
            () => CadSplineEntityFactory.FromFitPoints(_points, closed),
            new Dictionary<string, string>
            {
                ["points"] = pts,
                ["closed"] = closed ? "true" : "false",
            });
        _points.Clear();
        _closeSplineHint = false;
        Changed?.Invoke();
        return true;
    }

    public bool TryCommitPolyline(bool closed = false)
    {
        if (_dispatcher.ActiveTool != CadToolKind.Polyline || _points.Count < 2)
            return false;

        var pts = string.Join(';', _points.Select(VecProp));
        CommitViaSessionOrBus(
            CadSessionActionIds.AddPolyline,
            () => new CadEntity
            {
                Name = "Polyline",
                Kind = "polyline",
                Points = _points.Select(CadVec.From).ToList(),
                Closed = closed,
            },
            new Dictionary<string, string>
            {
                ["points"] = pts,
                ["closed"] = closed ? "true" : "false",
            });
        _points.Clear();
        _closeSplineHint = false;
        Changed?.Invoke();
        return true;
    }

    public void OnHover(Vector3 world)
    {
        _hover = world;
        _closeSplineHint = ShouldCloseSpline(world) || ShouldClosePolyline(world);
        Changed?.Invoke();
    }

    public void OnClick(Vector3 world, float pixelsPerMeter)
    {
        world = ApplyElevation(world);

        switch (_dispatcher.ActiveTool)
        {
            case CadToolKind.Line:
                HandleLineClick(world);
                break;

            case CadToolKind.Circle:
                _points.Add(world);
                if (_points.Count >= 2)
                {
                    var c = _points[0];
                    var r = Vector3.Distance(
                        new Vector3(c.X, 0, c.Z),
                        new Vector3(_points[1].X, 0, _points[1].Z));
                    _dispatcher.EmitAdd(new CadEntity
                    {
                        Name = "Circle",
                        Kind = "circle",
                        Center = CadVec.From(c),
                        Radius = r,
                        Normal = [0f, 1f, 0f],
                    });
                    _points.Clear();
                }

                break;

            case CadToolKind.Rect:
                _points.Add(world);
                if (_points.Count >= 2)
                {
                    var a = _points[0];
                    var b = _points[1];
                    _dispatcher.EmitAdd(new CadEntity
                    {
                        Name = "Rect",
                        Kind = "rect",
                        A = CadVec.From(a),
                        B = CadVec.Plan(b.X, b.Z, a.Y),
                        Normal = [0f, 1f, 0f],
                    });
                    _points.Clear();
                }

                break;

            case CadToolKind.Spline:
                if (ShouldCloseSpline(world) && _points.Count >= 2)
                {
                    TryCommitSpline(closed: true);
                    break;
                }

                _points.Add(world);
                break;

            case CadToolKind.Polyline:
                if (ShouldClosePolyline(world) && _points.Count >= 2)
                {
                    TryCommitPolyline(closed: true);
                    break;
                }

                _points.Add(world);
                break;

            case CadToolKind.Arc:
                _points.Add(world);
                if (_points.Count >= 3)
                {
                    var c = _points[0];
                    var start = _points[1];
                    var end = _points[2];
                    var r = Vector3.Distance(new Vector3(c.X, 0, c.Z), new Vector3(start.X, 0, start.Z));
                    var a0 = MathF.Atan2(start.Z - c.Z, start.X - c.X);
                    var a1 = MathF.Atan2(end.Z - c.Z, end.X - c.X);
                    CommitViaSessionOrBus(
                        CadSessionActionIds.AddArc,
                        () => new CadEntity
                        {
                            Name = "Arc",
                            Kind = "arc",
                            Center = CadVec.From(c),
                            Radius = r,
                            StartAngle = a0,
                            EndAngle = a1,
                            Normal = [0f, 1f, 0f],
                        },
                        new Dictionary<string, string>
                        {
                            ["center"] = VecProp(c),
                            ["radius"] = r.ToString(CultureInfo.InvariantCulture),
                            ["start"] = a0.ToString(CultureInfo.InvariantCulture),
                            ["end"] = a1.ToString(CultureInfo.InvariantCulture),
                        });
                    _points.Clear();
                }

                break;

            case CadToolKind.Wall:
                _points.Add(world);
                break;

            case CadToolKind.Dimension:
                _points.Add(world);
                if (_points.Count >= 2)
                {
                    CommitViaSessionOrBus(
                        CadSessionActionIds.AddDimension,
                        () => new CadEntity
                        {
                            Name = "Dimension",
                            Kind = "dimension",
                            A = CadVec.From(_points[0]),
                            B = CadVec.From(_points[1]),
                            Height = 0.35f,
                        },
                        new Dictionary<string, string>
                        {
                            ["a"] = VecProp(_points[0]),
                            ["b"] = VecProp(_points[1]),
                            ["offset"] = "0.35",
                        });
                    _points.Clear();
                }

                break;
        }

        Changed?.Invoke();
        _ = pixelsPerMeter; // reserved for future pixel thresholds at call site
    }

    private void HandleLineClick(Vector3 world)
    {
        if (_points.Count == 0 && ContinuousLine && _continuousAnchor is { } anchor)
            _points.Add(ApplyElevation(anchor));

        _points.Add(world);
        if (_points.Count < 2)
            return;

        var a = _points[0];
        var b = _points[1];
        _dispatcher.EmitAdd(new CadEntity
        {
            Name = "Line",
            Kind = "line",
            A = CadVec.From(a),
            B = CadVec.From(b),
            Style = new CadStyle { Linetype = "Continuous" },
        }, keepTool: ContinuousLine);

        if (ContinuousLine)
        {
            _continuousAnchor = b;
            _points.Clear();
            _points.Add(b);
            _dispatcher.EnterTool(CadToolKind.Line);
        }
        else
        {
            _continuousAnchor = null;
            _points.Clear();
        }
    }

    private bool ShouldCloseSpline(Vector3 world)
    {
        if (_dispatcher.ActiveTool != CadToolKind.Spline || _points.Count < 2)
            return false;
        return NearFirstPoint(world);
    }

    private bool ShouldClosePolyline(Vector3 world)
    {
        if (_dispatcher.ActiveTool != CadToolKind.Polyline || _points.Count < 2)
            return false;
        return NearFirstPoint(world);
    }

    private bool NearFirstPoint(Vector3 world)
    {
        var first = _points[0];
        var dx = world.X - first.X;
        var dz = world.Z - first.Z;
        var dist = MathF.Sqrt(dx * dx + dz * dz);
        // ~10px at typical zoom ≈ handled by caller via world snap radius; use 0.15m default close radius
        // plus relative to span of points.
        var span = 0f;
        for (var i = 1; i < _points.Count; i++)
        {
            var d = Vector3.Distance(
                new Vector3(_points[0].X, 0, _points[0].Z),
                new Vector3(_points[i].X, 0, _points[i].Z));
            span = System.Math.Max(span, d);
        }

        var threshold = System.Math.Max(0.12f, span * 0.04f);
        return dist <= threshold;
    }

    private bool TryResolveTypedPoint(string raw, out Vector3 point)
    {
        point = default;
        var relative = raw.StartsWith('@');
        var body = relative ? raw[1..] : raw;
        var unit = _settings.Settings.DisplayUnit;
        var elevation = _settings.Settings.DrawElevation;

        if (TryParseSizePair(body, unit, out var width, out var depth))
        {
            if (_points.Count == 0)
                return false;
            var origin = relative || _dispatcher.ActiveTool == CadToolKind.Rect
                ? _points[0]
                : ApplyElevation(_hover ?? _points[0]);
            var sx = MathF.Sign((_hover?.X ?? origin.X + 1f) - origin.X);
            var sz = MathF.Sign((_hover?.Z ?? origin.Z + 1f) - origin.Z);
            if (sx == 0) sx = 1;
            if (sz == 0) sz = 1;
            point = new Vector3(origin.X + sx * width, elevation, origin.Z + sz * depth);
            return true;
        }

        if (body.Contains(',') || body.Contains(' '))
        {
            var parts = body.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length is < 2 or > 3)
                return false;
            if (!TryParseDisplay(parts[0], unit, out var x))
                return false;
            float y = elevation;
            float z;
            if (parts.Length == 2)
            {
                if (!TryParseDisplay(parts[1], unit, out z))
                    return false;
            }
            else
            {
                if (!TryParseDisplay(parts[1], unit, out y) || !TryParseDisplay(parts[2], unit, out z))
                    return false;
            }

            var basis = relative
                ? (_points.Count > 0 ? _points[^1] : Vector3.Zero)
                : Vector3.Zero;
            point = new Vector3(basis.X + x, relative ? basis.Y + (parts.Length == 3 ? y : 0f) : y, basis.Z + z);
            if (!relative && parts.Length == 2)
                point.Y = elevation;
            return true;
        }

        if (!TryParseDisplay(body, unit, out var length) || length <= 0f)
            return false;

        if (_dispatcher.ActiveTool is CadToolKind.Circle or CadToolKind.Arc)
        {
            if (_points.Count == 0)
                return false;
            var center = _points[0];
            var hover = ApplyElevation(_hover ?? center + Vector3.UnitX);
            var dir = DirectionXz(center, hover);
            point = center + dir * length;
            return true;
        }

        if (_points.Count == 0 && !(_dispatcher.ActiveTool == CadToolKind.Line && ContinuousLine && _continuousAnchor is not null))
            return false;

        var start = _points.Count > 0
            ? _points[^1]
            : ApplyElevation(_continuousAnchor!.Value);
        var toward = ApplyElevation(_hover ?? start + Vector3.UnitX);
        point = start + DirectionXz(start, toward) * length;
        return true;
    }

    private static bool TryParseSizePair(string body, string unit, out float width, out float depth)
    {
        width = 0;
        depth = 0;
        var sep = body.IndexOfAny(['x', 'X', '*']);
        if (sep <= 0 || sep >= body.Length - 1)
            return false;
        return TryParseDisplay(body[..sep], unit, out width)
               && TryParseDisplay(body[(sep + 1)..], unit, out depth)
               && width > 0f
               && depth > 0f;
    }

    private static bool TryParseDisplay(string text, string unit, out float meters)
    {
        meters = 0;
        if (!float.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var display))
            return false;
        meters = (float)CadUnits.ToMeters(display, unit);
        return true;
    }

    private static Vector3 DirectionXz(Vector3 from, Vector3 to)
    {
        var delta = new Vector3(to.X - from.X, 0f, to.Z - from.Z);
        return delta.LengthSquared() < 1e-10f ? Vector3.UnitX : Vector3.Normalize(delta);
    }

    private Vector3 ApplyElevation(Vector3 world) =>
        new(world.X, _settings.Settings.DrawElevation, world.Z);

    public void DrawPreview(DrawingContext context, Func<Vector3, Point> worldToScreen, double pixelsPerMeter) =>
        CadToolPreviewPainter.Draw(
            context,
            worldToScreen,
            pixelsPerMeter,
            _dispatcher.ActiveTool,
            _points,
            _hover,
            _closeSplineHint,
            _settings.Settings.DrawElevation);
}