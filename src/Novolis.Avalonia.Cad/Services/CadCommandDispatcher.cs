using System.Globalization;
using System.Numerics;
using Novolis.Avalonia.Cad.Commands;
using Novolis.Avalonia.Cad.Core;
using Novolis.Avalonia.Cad.Session;
using Novolis.Cad.Primitives;
using Novolis.Cad.Query;
using Novolis.Commands.Expressions;
using Novolis.Math.Geometry;

namespace Novolis.Avalonia.Cad.Services;

public sealed class CadCommandDispatcher
{
    private readonly CadDocumentSession _session;
    private readonly CadCommandBus _bus;
    private readonly CadEditorSettings _settings;

    public CadCommandDispatcher(CadDocumentSession session, CadCommandBus bus, CadEditorSettings settings)
    {
        _session = session;
        _bus = bus;
        _settings = settings;
    }

    /// <summary>
    /// Optional session Execute for verbs that map to catalogued actions
    /// (<c>exportscene</c>, <c>setmaterial</c>, <c>extrudeprofile</c>, …).
    /// </summary>
    public Func<CadCommandDto, CadCommandResultDto>? SessionExecute { get; set; }

    public CadToolKind ActiveTool { get; private set; } = CadToolKind.Select;

    /// <summary>Optional success report from the last dispatched command, such as a joint gap.</summary>
    public string? LastReport { get; private set; }

    public event Action? ToolChanged;

    public event Action? FitRequested;

    public event Action? SaveRequested;

    public event Action? DumpArtifactsRequested;

    public event Action? ElevationChanged;

    /// <summary>
    /// Dispatches a single call or a <c>;</c>-separated script
    /// (e.g. <c>Line(Point(0,1), Point(1,1)); Circle(Point(2,2), 0.5);</c>).
    /// Returns null on success, otherwise an error message.
    /// </summary>
    public string? TryDispatch(string prompt)
    {
        LastReport = null;
        var script = FunctionCallParser.TryParseScript(prompt);
        if (!script.Success)
            return script.Message ?? "Could not parse command.";

        foreach (var call in script.Calls)
        {
            var err = DispatchOne(call);
            if (err is not null)
                return err;
        }

        return null;
    }

    private string? DispatchOne(FunctionCall call)
    {
        var name = call.Name.ToLowerInvariant();

        if (!call.HasParentheses || call.Arguments.Count == 0)
        {
            return name switch
            {
                "line" => EnterTool(CadToolKind.Line),
                "circle" => EnterTool(CadToolKind.Circle),
                "rect" or "rectangle" => EnterTool(CadToolKind.Rect),
                "spline" => EnterTool(CadToolKind.Spline),
                "polyline" or "pline" => EnterTool(CadToolKind.Polyline),
                "arc" => EnterTool(CadToolKind.Arc),
                "wall" => EnterTool(CadToolKind.Wall),
                "dimension" or "dim" => EnterTool(CadToolKind.Dimension),
                "select" => EnterTool(CadToolKind.Select),
                "move" => EnterTool(CadToolKind.Move),
                "undo" => Do(() => _bus.Undo()),
                "redo" => Do(() => _bus.Redo()),
                "delete" => DeleteSelection(call),
                "fit" => Do(() => FitRequested?.Invoke()),
                "save" => Do(() => SaveRequested?.Invoke()),
                "open" => "Open(path).",
                "insert" => "Insert(path, name, x, y, z[, yawDegrees]) copies a unit into this document.",
                "size" => "Size(w,h,d) sets the selected box size.",
                "place" => "Place(x,y,z) moves the selection to that centre.",
                "dump" or "dumpall" or "dumpmodel" or "dumpui" => Do(() => DumpArtifactsRequested?.Invoke()),
                "bridgescene" or "bridge" => ExecSession(CadSessionActionIds.BridgeScene),
                "snap" => "Snap(on|off) or Snap(true|false).",
                "axis" or "axislock" or "lock" => "AxisLock(none|x|y|z).",
                "exportscene" => "ExportScene(path) writes .nov3djson.",
                "level" or "elevation" or "zlevel" => "Level(y) sets drawing elevation (world Y).",
                "box" => "Box(w,h,d) or Box(x,y,z,w,h,d).",
                "cylinder" => "Cylinder(r,h), Cylinder(x,y,z,r,h), or Cylinder(x,y,z,r,h,ax,ay,az).",
                "sphere" => "Sphere(r) or Sphere(x,y,z,r).",
                "cone" => "Cone(r,h) or Cone(x,y,z,r,h).",
                "wedge" => "Wedge(w,h,d) or Wedge(x,y,z,w,h,d).",
                "tube" => "Tube(rOuter,rInner,h), Tube(x,y,z,rOuter,rInner,h), or Tube(x,y,z,rOuter,rInner,h,ax,ay,az).",
                "copy" => ExecSession(CadSessionActionIds.Copy),
                "rotate" => "Rotate(degrees).",
                "scale" => "Scale(factor).",
                "polararray" or "polar" => ExecSession(CadSessionActionIds.PolarArray),
                "offset" => "Offset(distance).",
                "trim" => ExecSession(CadSessionActionIds.Trim),
                "extend" => ExecSession(CadSessionActionIds.Extend),
                "normal" or "cylindernormal" => "Normal(ax,ay,az) sets the selected cylinder axis.",
                "door" => "Door(x1,y1,z1,x2,y2,z2[, height]) adds a swinging door.",
                "hatch" => "Hatch(x1,y1,z1,x2,y2,z2[, height[, face]]) adds a double-leaf hatch.",
                "swing" => "Swing(percent[, leaf]) opens the selected door or hatch.",
                "extrude" or "extrudeprofile" => "Extrude(points…, height) or Extrude(height) on a rect selection. Negative height reverses the sketch normal.",
                "joint" => "Joint(a, b) reports the live closest gap in millimetres.",
                "sketch" => "Sketch() or Sketch(Point…).",
                "hole" => ExecSession(CadSessionActionIds.Hole),
                "revolve" => ExecSession(CadSessionActionIds.Revolve),
                "fillet" => ExecSession(CadSessionActionIds.Fillet),
                "chamfer" => ExecSession(CadSessionActionIds.Chamfer),
                "sweep" => ExecSession(CadSessionActionIds.Sweep),
                "loft" => "Loft() on selected profiles, or Loft(name…).",
                "shell" => "Shell() or Shell(thickness).",
                "boolean" => "Boolean() on two selected solids, or Boolean(target, cutter).",
                "cut" or "extrudecut" => ExecSession(CadSessionActionIds.ExtrudeCut),
                "material" or "setmaterial" => "Material(name) or SetMaterial(name) on selection.",
                "paint" => "Paint(coating) or Paint(face, coating) on selection.",
                "decal" => "Decal(face, artwork, u, v, width, height[, order]). Same order cannot overlap.",
                "looks" => Looks(call),
                "workspace" or "setworkspace" => "Workspace(cad|modeling|preview).",
                "studio" or "setstudioworkspace" => "Studio(draft2d|draft3d|model|stage|rendering|simulation|walkabout).",
                _ => ExecSessionOrUnknown(call.Name, name),
            };
        }

        return name switch
        {
            "line" => AddLine(call),
            "circle" => AddCircle(call),
            "rect" or "rectangle" => AddRect(call),
            "spline" => AddSpline(call),
            "polyline" or "pline" => AddPolyline(call),
            "arc" => AddArc(call),
            "wall" => AddWall(call),
            "dimension" or "dim" => AddDimension(call),
            "box" => AddBox(call),
            "cylinder" => AddCylinder(call),
            "tube" => AddTube(call),
            "normal" or "cylindernormal" => SetCylinderNormal(call),
            "door" => AddDoor(call, french: false),
            "hatch" => AddDoor(call, french: true),
            "swing" => SwingDoor(call),
            "sphere" => AddSphere(call),
            "cone" => AddCone(call),
            "wedge" => AddWedge(call),
            "copy" => SessionCopy(call),
            "rotate" => SessionRotate(call),
            "scale" => SessionScale(call),
            "polararray" or "polar" => SessionPolar(call),
            "offset" => SessionOffset(call),
            "trim" => ExecSession(CadSessionActionIds.Trim),
            "extend" => ExecSession(CadSessionActionIds.Extend),
            "move" => Move(call),
            "level" or "elevation" or "zlevel" => SetLevel(call),
            "extrude" or "extrudeprofile" => Extrude(call),
            "sketch" => Sketch(call),
            "select" => SelectByName(call),
            "loft" => Loft(call),
            "shell" => Shell(call),
            "boolean" => Boolean(call),
            "material" or "setmaterial" => SetMaterial(call),
            "paint" => Paint(call),
            "decal" => Decal(call),
            "looks" => Looks(call),
            "exportscene" => ExportScene(call),
            "bridgescene" or "bridge" => ExecSession(CadSessionActionIds.BridgeScene),
            "snap" or "setsnap" => SetSnapCmd(call),
            "axis" or "axislock" or "lock" or "setaxislock" => SetAxisLockCmd(call),
            "workspace" or "setworkspace" => SessionWorkspace(CadSessionActionIds.SetWorkspace, call),
            "studio" or "setstudioworkspace" => SessionWorkspace(CadSessionActionIds.SetStudioWorkspace, call),
            "tool" or "settool" => SessionTool(call),
            "save" => SaveToPath(call),
            "open" => OpenFromPath(call),
            "insert" => InsertUnit(call),
            "size" => SizeSelection(call),
            "place" => PlaceSelection(call),
            "dump" or "dumpall" or "dumpmodel" or "dumpui" => Do(() => DumpArtifactsRequested?.Invoke()),
            "delete" => DeleteSelection(call),
            "joint" => Joint(call),
            "undo" => Do(() => _bus.Undo()),
            "redo" => Do(() => _bus.Redo()),
            "fit" => Do(() => FitRequested?.Invoke()),
            "point" or "pt" or "vec" or "xyz" => "Point is a nested constructor, e.g. Line(Point(0,1), Point(1,1)).",
            _ => SessionForward(call),
        };
    }

    public void EmitAdd(CadEntity entity, bool keepTool = false)
    {
        _bus.Execute(new AddEntityCommand(entity));
        if (!keepTool)
            EnterTool(CadToolKind.Select);
    }

    public string? EnterTool(CadToolKind tool)
    {
        ActiveTool = tool;
        ToolChanged?.Invoke();
        return null;
    }

    private string? AddLine(FunctionCall call)
    {
        string? errA = null, errB = null;
        if (call.Arguments.Count == 2)
        {
            var okA = TryPoint(call.Arguments[0], out var a, out errA);
            var okB = TryPoint(call.Arguments[1], out var b, out errB);
            if (okA && okB)
            {
                _bus.Execute(new AddEntityCommand(new CadEntity
                {
                    Name = NextName("Line"),
                    Kind = "line",
                    A = a,
                    B = b,
                    Style = new CadStyle { Linetype = "Continuous" },
                }));
                return null;
            }

            if (errA is not null)
                return errA;
            if (errB is not null)
                return errB;
        }

        if (!RequireNumbers(call, 4, out var n, out var err))
            return err;
        var y = _settings.Settings.DrawElevation;
        _bus.Execute(new AddEntityCommand(new CadEntity
        {
            Name = NextName("Line"),
            Kind = "line",
            A = CadVec.Plan((float)n[0], (float)n[1], y),
            B = CadVec.Plan((float)n[2], (float)n[3], y),
            Style = new CadStyle { Linetype = "Continuous" },
        }));
        return null;
    }

    private string? AddCircle(FunctionCall call)
    {
        string? errPt = null;
        if (call.Arguments.Count == 2
            && TryPoint(call.Arguments[0], out var center, out errPt)
            && call.Arguments[1].Number is { } radius)
        {
            _bus.Execute(new AddEntityCommand(new CadEntity
            {
                Name = NextName("Circle"),
                Kind = "circle",
                Center = center,
                Radius = (float)radius,
                Normal = [0f, 1f, 0f],
            }));
            return null;
        }

        if (errPt is not null && call.Arguments.Count == 2)
            return errPt;

        if (!RequireNumbers(call, 3, out var n, out var err))
            return err;
        var y = _settings.Settings.DrawElevation;
        _bus.Execute(new AddEntityCommand(new CadEntity
        {
            Name = NextName("Circle"),
            Kind = "circle",
            Center = CadVec.Plan((float)n[0], (float)n[1], y),
            Radius = (float)n[2],
            Normal = [0f, 1f, 0f],
        }));
        return null;
    }

    private string? AddRect(FunctionCall call)
    {
        string? errA = null, errB = null;
        if (call.Arguments.Count == 2)
        {
            var okA = TryPoint(call.Arguments[0], out var a, out errA);
            var okB = TryPoint(call.Arguments[1], out var b, out errB);
            if (okA && okB)
            {
                _bus.Execute(new AddEntityCommand(new CadEntity
                {
                    Name = NextName("Rect"),
                    Kind = "rect",
                    A = a,
                    B = b,
                    Normal = [0f, 1f, 0f],
                }));
                return null;
            }

            if (errA is not null)
                return errA;
            if (errB is not null)
                return errB;
        }

        if (!RequireNumbers(call, 4, out var n, out var err))
            return err;
        var y = _settings.Settings.DrawElevation;
        _bus.Execute(new AddEntityCommand(new CadEntity
        {
            Name = NextName("Rect"),
            Kind = "rect",
            A = CadVec.Plan((float)n[0], (float)n[1], y),
            B = CadVec.Plan((float)n[2], (float)n[3], y),
            Normal = [0f, 1f, 0f],
        }));
        return null;
    }

    private string? AddWall(FunctionCall call)
    {
        // Wall(Point, Point) | Wall(Point, Point, thickness) | Wall(Point, Point, thickness, height)
        // Wall(x1,z1,x2,z2) | Wall(x1,z1,x2,z2,thickness,height)
        float? thickness = null;
        float? height = null;
        float[]? a;
        float[]? b;

        if (call.Arguments.Count is >= 2 and <= 4
            && TryPoint(call.Arguments[0], out a, out _)
            && TryPoint(call.Arguments[1], out b, out _))
        {
            if (call.Arguments.Count >= 3)
            {
                if (call.Arguments[2].Number is not { } t)
                    return "Wall thickness must be a number.";
                thickness = (float)t;
            }

            if (call.Arguments.Count >= 4)
            {
                if (call.Arguments[3].Number is not { } h)
                    return "Wall height must be a number.";
                height = (float)h;
            }
        }
        else if (call.Arguments.Count is 4 or 6)
        {
            if (!RequireNumbers(call, call.Arguments.Count, out var n, out var err))
                return err;
            var y = _settings.Settings.DrawElevation;
            a = CadVec.Plan((float)n[0], (float)n[1], y);
            b = CadVec.Plan((float)n[2], (float)n[3], y);
            if (n.Length >= 6)
            {
                thickness = (float)n[4];
                height = (float)n[5];
            }
        }
        else
        {
            return "Wall(Point(a), Point(b)[, thickness[, height]]) or Wall(x1,z1,x2,z2[, t, h]).";
        }

        _bus.Execute(new AddEntityCommand(new CadEntity
        {
            Name = NextName("Wall"),
            Kind = "wall",
            A = a,
            B = b,
            Thickness = thickness ?? 0.15f,
            Height = height ?? 2.4f,
            Level = CadVec.LevelFromElevation(_settings.Settings.DrawElevation),
        }));
        return null;
    }

    private string? AddDimension(FunctionCall call)
    {
        string? errA = null, errB = null;
        if (call.Arguments.Count is 2 or 3)
        {
            var okA = TryPoint(call.Arguments[0], out var a, out errA);
            var okB = TryPoint(call.Arguments[1], out var b, out errB);
            if (okA && okB)
            {
                var offset = call.Arguments.Count == 3 && call.Arguments[2].Number is { } o
                    ? (float)o
                    : 0.35f;
                _bus.Execute(new AddEntityCommand(new CadEntity
                {
                    Name = NextName("Dimension"),
                    Kind = "dimension",
                    A = a,
                    B = b,
                    Height = offset,
                }));
                return null;
            }

            if (errA is not null)
                return errA;
            if (errB is not null)
                return errB;
        }

        if (call.Arguments.Count is not (4 or 5)
            || !RequireNumbers(call, call.Arguments.Count, out var n, out _))
            return "Dim(Point(a), Point(b)[, offset]) or Dim(x1,z1,x2,z2[, offset]).";

        var y = _settings.Settings.DrawElevation;
        _bus.Execute(new AddEntityCommand(new CadEntity
        {
            Name = NextName("Dimension"),
            Kind = "dimension",
            A = CadVec.Plan((float)n[0], (float)n[1], y),
            B = CadVec.Plan((float)n[2], (float)n[3], y),
            Height = n.Length >= 5 ? (float)n[4] : 0.35f,
        }));
        return null;
    }

    private string? AddSpline(FunctionCall call)
    {
        var y = _settings.Settings.DrawElevation;
        var fit = new List<Vector3>();

        if (call.Arguments.Count >= 2 && call.Arguments.All(a => a.IsCall))
        {
            foreach (var arg in call.Arguments)
            {
                if (!TryPoint(arg, out var p, out var err))
                    return err;
                fit.Add(CadVec.To(p));
            }
        }
        else
        {
            if (call.Arguments.Count < 4 || call.Arguments.Count % 2 != 0)
                return "Spline expects Point(...) args or an even number of XZ values.";

            for (var i = 0; i < call.Arguments.Count; i += 2)
            {
                if (call.Arguments[i].Number is not { } x || call.Arguments[i + 1].Number is not { } z)
                    return $"Spline arguments {i + 1}/{i + 2} must be numbers.";
                fit.Add(new Vector3((float)x, y, (float)z));
            }
        }

        var (degree, controls, knots, weights) = NurbsCurve.FromFitPoints(fit);
        _bus.Execute(new AddEntityCommand(new CadEntity
        {
            Name = NextName("Spline"),
            Kind = "spline",
            Degree = degree,
            ControlPoints = controls.Select(CadVec.From).ToList(),
            Knots = knots,
            Weights = weights,
            FitPoints = fit.Select(CadVec.From).ToList(),
            Closed = false,
            Normal = [0f, 1f, 0f],
        }));
        return null;
    }

    private string? Extrude(FunctionCall call)
    {
        if (SessionExecute is null)
            return "Extrude requires session Execute.";

        if (call.Arguments.Count == 1 && call.Arguments[0].Number is { } hOnly)
        {
            // Prefer selected rect footprint; fall back to last rect.
            var entity = _session.SelectedEntity
                         ?? _session.Document.Entities.LastOrDefault(e =>
                             e.Kind.Equals("rect", StringComparison.OrdinalIgnoreCase));
            if (entity?.A is null || entity.B is null)
                return "Extrude(height) needs a selected (or last) rect.";

            var a = CadVec.To(entity.A);
            var b = CadVec.To(entity.B);
            var points =
                $"{Fmt(a.X)},{Fmt(a.Y)},{Fmt(a.Z)};{Fmt(b.X)},{Fmt(a.Y)},{Fmt(a.Z)};{Fmt(b.X)},{Fmt(a.Y)},{Fmt(b.Z)};{Fmt(a.X)},{Fmt(a.Y)},{Fmt(b.Z)}";
            return SessionResult(SessionExecute(new CadCommandDto
            {
                ActionId = CadSessionActionIds.ExtrudeProfile,
                Properties = new Dictionary<string, string>
                {
                    ["points"] = points,
                    ["height"] = Fmt(hOnly),
                },
            }));
        }

        // Extrude(Point, Point, …, height) — last arg height, rest footprint
        if (call.Arguments.Count >= 4 && call.Arguments[^1].Number is { } height)
        {
            var pts = new List<string>();
            for (var i = 0; i < call.Arguments.Count - 1; i++)
            {
                if (!TryPoint(call.Arguments[i], out var p, out var err))
                    return err;
                pts.Add($"{Fmt(p[0])},{Fmt(p[1])},{Fmt(p[2])}");
            }

            return SessionResult(SessionExecute(new CadCommandDto
            {
                ActionId = CadSessionActionIds.ExtrudeProfile,
                Properties = new Dictionary<string, string>
                {
                    ["points"] = string.Join(';', pts),
                    ["height"] = Fmt(height),
                },
            }));
        }

        return "Extrude(height) or Extrude(Point…, height).";
    }

    private string? Sketch(FunctionCall call)
    {
        if (SessionExecute is null)
            return "Sketch requires session Execute.";
        if (call.Arguments.Count == 0)
            return SessionResult(SessionExecute(new CadCommandDto { ActionId = CadSessionActionIds.AddSketch }));
        if (call.Arguments.Count < 3)
            return "Sketch(Point, Point, Point…).";

        var pts = new List<string>();
        foreach (var arg in call.Arguments)
        {
            if (!TryPoint(arg, out var p, out var err))
                return err;
            pts.Add($"{Fmt(p[0])},{Fmt(p[1])},{Fmt(p[2])}");
        }

        return SessionResult(SessionExecute(new CadCommandDto
        {
            ActionId = CadSessionActionIds.AddSketch,
            Properties = new Dictionary<string, string>
            {
                ["points"] = string.Join(';', pts),
            },
        }));
    }

    private string? SelectByName(FunctionCall call)
    {
        if (SessionExecute is null)
            return "Select requires session Execute.";
        if (call.Arguments.Count == 0)
            return EnterTool(CadToolKind.Select);

        if (call.Arguments.Count == 2
            && call.Arguments[1].Text is { Length: > 0 }
            && call.Arguments[1].Number is null)
        {
            var name = (call.Arguments[0].Text ?? call.Arguments[0].Raw).Trim().Trim('"');
            var kind = (call.Arguments[1].Text ?? call.Arguments[1].Raw).Trim().Trim('"');
            if (TryFindNamed(_session.Document, name, kind, out var match, out var findError))
            {
                return SessionResult(SessionExecute(new CadCommandDto
                {
                    ActionId = CadSessionActionIds.Select,
                    MemberIds = [match.Id],
                }));
            }

            if (!TryFindNamed(_session.Document, name, kind: null, out var first, out _)
                || !TryFindNamed(_session.Document, kind, kind: null, out var second, out _))
                return findError;

            return SessionResult(SessionExecute(new CadCommandDto
            {
                ActionId = CadSessionActionIds.Select,
                MemberIds = [first.Id, second.Id],
            }));
        }

        var ids = new List<Guid>();
        foreach (var arg in call.Arguments)
        {
            var name = (arg.Text ?? arg.Raw).Trim().Trim('"');
            if (name.Length == 0)
                return "Select(name…).";
            if (!TryFindNamed(_session.Document, name, kind: null, out var match, out var findError))
                return findError;
            ids.Add(match.Id);
        }

        return SessionResult(SessionExecute(new CadCommandDto
        {
            ActionId = CadSessionActionIds.Select,
            MemberIds = [.. ids],
        }));
    }

    private string? Loft(FunctionCall call)
    {
        if (SessionExecute is null)
            return "Loft requires session Execute.";
        if (call.Arguments.Count == 0)
            return SessionResult(SessionExecute(new CadCommandDto { ActionId = CadSessionActionIds.Loft }));
        if (call.Arguments.Count < 2)
            return "Loft(name, name…).";

        var ids = new List<Guid>();
        foreach (var arg in call.Arguments)
        {
            var name = (arg.Text ?? arg.Raw).Trim().Trim('"');
            if (!TryFindNamed(_session.Document, name, kind: null, out var match, out var findError))
                return findError;
            ids.Add(match.Id);
        }

        return SessionResult(SessionExecute(new CadCommandDto
        {
            ActionId = CadSessionActionIds.Loft,
            MemberIds = [.. ids],
        }));
    }

    private string? Shell(FunctionCall call)
    {
        if (SessionExecute is null)
            return "Shell requires session Execute.";
        var dto = new CadCommandDto { ActionId = CadSessionActionIds.Shell };
        if (call.Arguments.Count == 1)
        {
            if (call.Arguments[0].Number is not { } thickness)
                return "Shell(thickness).";
            dto.Properties = new Dictionary<string, string> { ["thickness"] = Fmt(thickness) };
        }
        else if (call.Arguments.Count > 1)
            return "Shell() or Shell(thickness).";
        return SessionResult(SessionExecute(dto));
    }

    private string? Boolean(FunctionCall call)
    {
        if (SessionExecute is null)
            return "Boolean requires session Execute.";
        if (call.Arguments.Count == 0)
            return SessionResult(SessionExecute(new CadCommandDto { ActionId = CadSessionActionIds.Boolean }));
        if (call.Arguments.Count != 2)
            return "Boolean(target, cutter).";

        var names = call.Arguments.Select(arg => (arg.Text ?? arg.Raw).Trim().Trim('"')).ToArray();
        var ids = new Guid[2];
        for (var i = 0; i < 2; i++)
        {
            if (!TryFindNamed(_session.Document, names[i], kind: null, out var match, out var findError))
                return findError;
            ids[i] = match.Id;
        }

        return SessionResult(SessionExecute(new CadCommandDto
        {
            ActionId = CadSessionActionIds.Boolean,
            TargetId = ids[0],
            CutterId = ids[1],
            EntityId = ids[0],
        }));
    }

    private string? SetMaterial(FunctionCall call)
    {
        if (SessionExecute is null)
            return "Material requires session Execute.";
        if (call.Arguments.Count < 1)
            return "Material(name).";
        var name = call.Arguments[0].Text ?? call.Arguments[0].Raw;
        return SessionResult(SessionExecute(new CadCommandDto
        {
            ActionId = CadSessionActionIds.SetMaterial,
            Kind = name,
        }));
    }

    private string? Paint(FunctionCall call)
    {
        if (SessionExecute is null)
            return "Paint requires session Execute.";
        if (call.Arguments.Count is < 1 or > 2)
            return "Paint(coating) or Paint(face, coating).";
        var dto = new CadCommandDto { ActionId = CadSessionActionIds.Paint };
        if (call.Arguments.Count == 1)
            dto.Kind = call.Arguments[0].Text ?? call.Arguments[0].Raw;
        else
        {
            dto.Mode = call.Arguments[0].Text ?? call.Arguments[0].Raw;
            dto.Kind = call.Arguments[1].Text ?? call.Arguments[1].Raw;
            dto.Properties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["face"] = dto.Mode ?? "",
            };
        }

        return SessionResult(SessionExecute(dto));
    }

    private string? Decal(FunctionCall call)
    {
        if (SessionExecute is null)
            return "Decal requires session Execute.";
        if (call.Arguments.Count is < 6 or > 7)
            return "Decal(face, artwork, u, v, width, height[, order]).";
        if (call.Arguments[2].Number is not { } u
            || call.Arguments[3].Number is not { } v
            || call.Arguments[4].Number is not { } width
            || call.Arguments[5].Number is not { } height)
            return "Decal needs numeric u, v, width, and height.";
        var order = call.Arguments.Count == 7 && call.Arguments[6].Number is { } level ? level : 0;
        return SessionResult(SessionExecute(new CadCommandDto
        {
            ActionId = CadSessionActionIds.Decal,
            Mode = call.Arguments[0].Text ?? call.Arguments[0].Raw,
            Kind = call.Arguments[1].Text ?? call.Arguments[1].Raw,
            Properties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["face"] = call.Arguments[0].Text ?? call.Arguments[0].Raw,
                ["artwork"] = call.Arguments[1].Text ?? call.Arguments[1].Raw,
                ["u"] = u.ToString(CultureInfo.InvariantCulture),
                ["v"] = v.ToString(CultureInfo.InvariantCulture),
                ["width"] = width.ToString(CultureInfo.InvariantCulture),
                ["height"] = height.ToString(CultureInfo.InvariantCulture),
                ["order"] = order.ToString(CultureInfo.InvariantCulture),
            },
        }));
    }

    private string? Looks(FunctionCall call)
    {
        if (SessionExecute is null)
            return "Looks requires session Execute.";
        if (call.Arguments.Count != 0)
            return "Looks().";
        var result = SessionExecute(new CadCommandDto { ActionId = CadSessionActionIds.Looks });
        if (result.Ok)
            LastReport = result.Message;
        return SessionResult(result);
    }

    private string? SaveToPath(FunctionCall call)
    {
        if (call.Arguments.Count == 0)
        {
            SaveRequested?.Invoke();
            return null;
        }

        if (SessionExecute is null)
            return "Save requires session Execute.";
        if (call.Arguments.Count != 1)
            return "Save() or Save(path).";
        var path = call.Arguments[0].Text ?? call.Arguments[0].Raw;
        return SessionResult(SessionExecute(new CadCommandDto
        {
            ActionId = CadSessionActionIds.Save,
            Path = path,
        }));
    }

    private string? InsertUnit(FunctionCall call)
    {
        if (call.Arguments.Count is < 5 or > 6)
            return "Insert(path, name, x, y, z[, yawDegrees]).";
        var path = call.Arguments[0].Text ?? call.Arguments[0].Raw;
        var name = call.Arguments[1].Text ?? call.Arguments[1].Raw;
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(name))
            return "Insert(path, name, x, y, z[, yawDegrees]).";
        if (call.Arguments[2].Number is not { } x
            || call.Arguments[3].Number is not { } y
            || call.Arguments[4].Number is not { } z)
            return "Insert(path, name, x, y, z[, yawDegrees]).";
        var yaw = 0d;
        if (call.Arguments.Count == 6)
        {
            if (call.Arguments[5].Number is not { } yawValue)
                return "Insert(path, name, x, y, z[, yawDegrees]).";
            yaw = yawValue;
        }

        try
        {
            _session.InsertUnit(path, name, (float)x, (float)y, (float)z, (float)yaw);
            return null;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or InvalidDataException)
        {
            return ex.Message;
        }
    }

    private string? SizeSelection(FunctionCall call)
    {
        if (SessionExecute is null)
            return "Size requires session Execute.";
        if (!RequireNumbers(call, 3, out var n, out var err))
            return err;
        if (_session.SelectedId is null)
            return "Nothing selected.";
        foreach (var (field, value) in new[] { ("width", n[0]), ("boxheight", n[1]), ("boxdepth", n[2]) })
        {
            var result = SessionExecute(new CadCommandDto
            {
                ActionId = CadSessionActionIds.SetFeatureSize,
                Properties = new Dictionary<string, string>
                {
                    ["field"] = field,
                    ["value"] = value.ToString(CultureInfo.InvariantCulture),
                },
            });
            if (!result.Ok)
                return result.Message;
        }

        return null;
    }

    private string? PlaceSelection(FunctionCall call)
    {
        if (!RequireNumbers(call, 3, out var n, out var err))
            return err;
        if (_session.SelectedEntity is not { } entity)
            return "Nothing selected.";
        if (!CadWorkFrame.TryPose(entity, out var pose))
            return "Selection has no placement.";
        _bus.Execute(new MoveEntitiesCommand(
            [_session.SelectedId!.Value],
            (float)n[0] - pose[0],
            (float)n[1] - pose[1],
            (float)n[2] - pose[2]));
        return null;
    }

    private string? OpenFromPath(FunctionCall call)
    {
        if (SessionExecute is null)
            return "Open requires session Execute.";
        if (call.Arguments.Count != 1)
            return "Open(path).";
        var path = call.Arguments[0].Text ?? call.Arguments[0].Raw;
        return SessionResult(SessionExecute(new CadCommandDto
        {
            ActionId = CadSessionActionIds.Open,
            Path = path,
        }));
    }

    private string? ExportScene(FunctionCall call)
    {
        if (SessionExecute is null)
            return "ExportScene requires session Execute.";
        if (call.Arguments.Count < 1)
            return "ExportScene(path).";
        var path = call.Arguments[0].Text ?? call.Arguments[0].Raw;
        return SessionResult(SessionExecute(new CadCommandDto
        {
            ActionId = CadSessionActionIds.ExportScene,
            Path = path,
        }));
    }

    private string? SetSnapCmd(FunctionCall call)
    {
        if (call.Arguments.Count < 1)
            return "Snap(on|off).";
        var raw = (call.Arguments[0].Text ?? call.Arguments[0].Raw).Trim().ToLowerInvariant();
        var on = raw is "on" or "true" or "1" or "yes";
        var off = raw is "off" or "false" or "0" or "no";
        if (!on && !off)
            return "Snap(on|off).";
        if (SessionExecute is null)
        {
            _settings.Settings.SnapToGrid = on;
            return null;
        }

        return SessionResult(SessionExecute(new CadCommandDto
        {
            ActionId = CadSessionActionIds.SetSnap,
            Snap = on,
        }));
    }

    private string? SetAxisLockCmd(FunctionCall call)
    {
        if (call.Arguments.Count < 1)
            return "AxisLock(none|x|y|z).";
        var axis = (call.Arguments[0].Text ?? call.Arguments[0].Raw).Trim().ToLowerInvariant();
        if (SessionExecute is null)
        {
            _settings.Settings.AxisLock = axis is "x" or "y" or "z" ? axis : "none";
            return null;
        }

        return SessionResult(SessionExecute(new CadCommandDto
        {
            ActionId = CadSessionActionIds.SetAxisLock,
            Kind = axis,
        }));
    }

    private string? SessionWorkspace(string actionId, FunctionCall call)
    {
        if (SessionExecute is null)
            return "Workspace commands require session Execute.";
        if (call.Arguments.Count < 1)
            return $"{call.Name}(name).";
        var ws = call.Arguments[0].Text ?? call.Arguments[0].Raw;
        return SessionResult(SessionExecute(new CadCommandDto
        {
            ActionId = actionId,
            Workspace = ws,
            Kind = ws,
        }));
    }

    private string? SessionTool(FunctionCall call)
    {
        if (SessionExecute is null)
            return "Tool requires session Execute.";
        if (call.Arguments.Count < 1)
            return "Tool(name).";
        var tool = call.Arguments[0].Text ?? call.Arguments[0].Raw;
        return SessionResult(SessionExecute(new CadCommandDto
        {
            ActionId = CadSessionActionIds.SetTool,
            Tool = tool,
        }));
    }

    private string? ExecSession(string actionId)
    {
        if (SessionExecute is null)
            return $"'{actionId}' requires session Execute.";
        return SessionResult(SessionExecute(new CadCommandDto { ActionId = actionId }));
    }

    private string? ExecSessionOrUnknown(string displayName, string actionId)
    {
        if (SessionExecute is null)
            return $"Unknown command '{displayName}'.";
        var result = SessionExecute(new CadCommandDto { ActionId = actionId });
        if (!result.Ok
            && string.Equals(result.ErrorCode, "unknownAction", StringComparison.OrdinalIgnoreCase))
            return $"Unknown command '{displayName}'.";
        return SessionResult(result);
    }

    private string? SessionForward(FunctionCall call)
    {
        if (SessionExecute is null)
            return $"Unknown command '{call.Name}'.";

        var dto = new CadCommandDto { ActionId = call.Name.ToLowerInvariant() };
        if (call.Arguments.Count > 0)
        {
            dto.Properties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < call.Arguments.Count; i++)
            {
                var raw = call.Arguments[i].IsCall
                    ? call.Arguments[i].Call!.OriginalPrompt
                    : call.Arguments[i].Raw;
                dto.Properties[$"arg{i}"] = raw;
                if (i == 0)
                {
                    dto.Kind = call.Arguments[i].Text ?? raw;
                    dto.Path = call.Arguments[i].Text ?? raw;
                    dto.Workspace = call.Arguments[i].Text ?? raw;
                    dto.Tool = call.Arguments[i].Text ?? raw;
                    dto.Prompt = call.Arguments[i].Text ?? raw;
                    dto.Mode = call.Arguments[i].Text ?? raw;
                }
            }

            if (call.Arguments.Count >= 3
                && call.Arguments[0].Number is { } x
                && call.Arguments[1].Number is { } y
                && call.Arguments[2].Number is { } z)
            {
                dto.Properties["x"] = Fmt(x);
                dto.Properties["y"] = Fmt(y);
                dto.Properties["z"] = Fmt(z);
            }

            if (call.Arguments.Count == 2
                && call.Arguments[0].Text is { Length: > 0 } field
                && call.Arguments[1].Number is { } value)
            {
                dto.Properties[field] = Fmt(value);
            }
        }

        var result = SessionExecute(dto);
        if (!result.Ok && string.Equals(result.ErrorCode, "unknownAction", StringComparison.OrdinalIgnoreCase))
            return $"Unknown command '{call.Name}'.";
        return SessionResult(result);
    }

    private static string? SessionResult(CadCommandResultDto result) =>
        result.Ok ? null : result.Message;

    private string? SetLevel(FunctionCall call)
    {
        if (!RequireNumbers(call, 1, out var n, out var err))
            return err;
        _settings.Settings.DrawElevation = (float)n[0];
        ElevationChanged?.Invoke();
        return null;
    }

    private string? AddBox(FunctionCall call)
    {
        if (call.Arguments.Count == 3)
        {
            if (!RequireNumbers(call, 3, out var n, out var err))
                return err;
            var box = new CadEntity
            {
                Name = NextName("Box"),
                Kind = "box",
                Center = CadVec.Xyz(0, (float)n[1] * 0.5f, 0),
                HalfExtents = [(float)n[0] * 0.5f, (float)n[1] * 0.5f, (float)n[2] * 0.5f],
            };
            _bus.Execute(new AddEntityCommand(box));
            _session.SelectEntities([box.Id]);
            return null;
        }

        if (!RequireNumbers(call, 6, out var m, out var err6))
            return err6;
        var placed = new CadEntity
        {
            Name = NextName("Box"),
            Kind = "box",
            Center = CadVec.Xyz((float)m[0], (float)m[1], (float)m[2]),
            HalfExtents = [(float)m[3] * 0.5f, (float)m[4] * 0.5f, (float)m[5] * 0.5f],
        };
        _bus.Execute(new AddEntityCommand(placed));
        _session.SelectEntities([placed.Id]);
        return null;
    }

    private string? AddCylinder(FunctionCall call)
    {
        if (call.Arguments.Count == 2)
        {
            if (!RequireNumbers(call, 2, out var n, out var err))
                return err;
            var upright = new CadEntity
            {
                Name = NextName("Cylinder"),
                Kind = "cylinder",
                Center = CadVec.Xyz(0, (float)n[1] * 0.5f, 0),
                Radius = (float)n[0],
                Height = (float)n[1],
            };
            _bus.Execute(new AddEntityCommand(upright));
            _session.SelectEntities([upright.Id]);
            return null;
        }

        if (call.Arguments.Count is 5 or 8)
        {
            if (!RequireNumbers(call, call.Arguments.Count, out var n, out var err))
                return err;
            var placed = new CadEntity
            {
                Name = NextName("Cylinder"),
                Kind = "cylinder",
                Center = CadVec.Xyz((float)n[0], (float)n[1], (float)n[2]),
                Radius = (float)n[3],
                Height = (float)n[4],
            };
            if (call.Arguments.Count == 8)
                placed.Normal = CadVec.Xyz((float)n[5], (float)n[6], (float)n[7]);
            _bus.Execute(new AddEntityCommand(placed));
            _session.SelectEntities([placed.Id]);
            return null;
        }

        return "Cylinder(r,h), Cylinder(x,y,z,r,h), or Cylinder(x,y,z,r,h,ax,ay,az).";
    }

    private string? AddTube(FunctionCall call)
    {
        if (call.Arguments.Count == 3)
        {
            if (!RequireNumbers(call, 3, out var n, out var err))
                return err;
            if (n[1] <= 0 || n[1] >= n[0])
                return "Tube inner radius must be greater than zero and smaller than the outer radius.";
            var upright = new CadEntity
            {
                Name = NextName("Tube"),
                Kind = "tube",
                Center = CadVec.Xyz(0, (float)n[2] * 0.5f, 0),
                Radius = (float)n[0],
                RadiusTop = (float)n[1],
                Height = (float)n[2],
            };
            _bus.Execute(new AddEntityCommand(upright));
            _session.SelectEntities([upright.Id]);
            return null;
        }

        if (call.Arguments.Count is 6 or 9)
        {
            if (!RequireNumbers(call, call.Arguments.Count, out var n, out var err))
                return err;
            if (n[4] <= 0 || n[4] >= n[3])
                return "Tube inner radius must be greater than zero and smaller than the outer radius.";
            var placed = new CadEntity
            {
                Name = NextName("Tube"),
                Kind = "tube",
                Center = CadVec.Xyz((float)n[0], (float)n[1], (float)n[2]),
                Radius = (float)n[3],
                RadiusTop = (float)n[4],
                Height = (float)n[5],
            };
            if (call.Arguments.Count == 9)
                placed.Normal = CadVec.Xyz((float)n[6], (float)n[7], (float)n[8]);
            _bus.Execute(new AddEntityCommand(placed));
            _session.SelectEntities([placed.Id]);
            return null;
        }

        return "Tube(rOuter,rInner,h), Tube(x,y,z,rOuter,rInner,h), or Tube(x,y,z,rOuter,rInner,h,ax,ay,az).";
    }

    private string? SetCylinderNormal(FunctionCall call)
    {
        if (!RequireNumbers(call, 3, out var n, out var err))
            return err;
        if (_session.SelectedId is null)
            return "Nothing selected.";
        var entity = _session.Document.Entities.FirstOrDefault(e => e.Id == _session.SelectedId.Value);
        if (entity is null || entity.Kind is not ("cylinder" or "tube"))
            return "Select a cylinder or tube.";
        var axis = new Vector3((float)n[0], (float)n[1], (float)n[2]);
        if (axis.LengthSquared() < 1e-10f)
            return "Normal(ax,ay,az) needs a non-zero axis.";
        axis = Vector3.Normalize(axis);
        var before = entity.Normal is { Length: >= 3 } prev ? (float[])prev.Clone() : null;
        var next = CadVec.From(axis);
        _bus.Execute(new MutateEntityFieldsCommand(
            entity.Id,
            "Set cylinder axis",
            e => e.Normal = next,
            e => e.Normal = before is null ? null : (float[])before.Clone()));
        return null;
    }

    private string? AddDoor(FunctionCall call, bool french)
    {
        if (french)
        {
            if (call.Arguments.Count is < 6 or > 8)
                return "Hatch(x1,y1,z1,x2,y2,z2[, height[, face]]).";
        }
        else if (call.Arguments.Count is not (6 or 7))
            return "Door(x1,y1,z1,x2,y2,z2[, height]).";
        var numericCount = french && call.Arguments.Count == 8 ? 7 : call.Arguments.Count;
        var n = new double[numericCount];
        for (var i = 0; i < numericCount; i++)
        {
            if (call.Arguments[i].Number is not { } value)
                return $"Argument {i + 1} must be a number (got '{call.Arguments[i].Raw}').";
            n[i] = value;
        }
        var a = new Vector3((float)n[0], (float)n[1], (float)n[2]);
        var b = new Vector3((float)n[3], (float)n[4], (float)n[5]);
        var height = numericCount >= 7 ? (float)n[6] : 2.1f;
        var face = french && call.Arguments.Count == 8
            ? (call.Arguments[7].Text ?? call.Arguments[7].Raw ?? "in")
            : "in";
        var door = french
            ? CadDoors.French(NextName("Hatch"), a, b, height, face: face)
            : CadDoors.Classic(NextName("Door"), a, b, height);
        if (french)
        {
            door.OpeningType = "hatch";
            door.Tags = ["opening", "hatch", "door"];
        }

        _bus.Execute(new AddEntityCommand(door));
        _session.SelectEntities([door.Id]);
        return null;
    }

    private string? SwingDoor(FunctionCall call)
    {
        if (call.Arguments.Count is not (1 or 2))
            return "Swing(percent[, leaf]).";
        if (!RequireNumbers(call, call.Arguments.Count, out var n, out var err))
            return err;
        if (_session.SelectedId is null)
            return "Nothing selected.";
        var entity = _session.Document.Entities.FirstOrDefault(e => e.Id == _session.SelectedId.Value);
        if (entity is null || !CadDoors.IsDoor(entity))
            return "Select a door or hatch.";
        var before = entity.Leaves?.Select(item => item.Swing.Degrees).ToArray();
        var beforePercent = entity.Leaves?.Select(item => item.Swing.Percent).ToArray();
        try
        {
            if (call.Arguments.Count == 2)
                CadDoors.SetOpenPercent(entity, (float)n[0], (int)n[1]);
            else if (entity.Leaves is { Count: > 0 })
            {
                for (var i = 0; i < entity.Leaves.Count; i++)
                    CadDoors.SetOpenPercent(entity, (float)n[0], i);
            }
        }
        catch (Exception ex)
        {
            return ex.Message;
        }

        var after = entity.Leaves?.Select(item => item.Swing.Degrees).ToArray();
        var afterPercent = entity.Leaves?.Select(item => item.Swing.Percent).ToArray();
        if (entity.Leaves is { Count: > 0 } && before is not null && after is not null
            && beforePercent is not null && afterPercent is not null)
        {
            for (var i = 0; i < entity.Leaves.Count; i++)
            {
                entity.Leaves[i].Swing.Degrees = before[i];
                entity.Leaves[i].Swing.Percent = beforePercent[i];
            }

            _bus.Execute(new MutateEntityFieldsCommand(
                entity.Id,
                "Swing door",
                e =>
                {
                    if (e.Leaves is null)
                        return;
                    for (var i = 0; i < e.Leaves.Count && i < after.Length; i++)
                    {
                        e.Leaves[i].Swing.Degrees = after[i];
                        e.Leaves[i].Swing.Percent = afterPercent[i];
                    }
                },
                e =>
                {
                    if (e.Leaves is null)
                        return;
                    for (var i = 0; i < e.Leaves.Count && i < before.Length; i++)
                    {
                        e.Leaves[i].Swing.Degrees = before[i];
                        e.Leaves[i].Swing.Percent = beforePercent[i];
                    }
                }));
        }

        return null;
    }

    private string? AddSphere(FunctionCall call)
    {
        if (call.Arguments.Count == 1)
        {
            if (!RequireNumbers(call, 1, out var n, out var err))
                return err;
            var upright = new CadEntity
            {
                Name = NextName("Sphere"),
                Kind = "sphere",
                Center = CadVec.Xyz(0, (float)n[0], 0),
                Radius = (float)n[0],
            };
            _bus.Execute(new AddEntityCommand(upright));
            _session.SelectEntities([upright.Id]);
            return null;
        }

        if (!RequireNumbers(call, 4, out var m, out var err4))
            return err4;
        var placed = new CadEntity
        {
            Name = NextName("Sphere"),
            Kind = "sphere",
            Center = CadVec.Xyz((float)m[0], (float)m[1], (float)m[2]),
            Radius = (float)m[3],
        };
        _bus.Execute(new AddEntityCommand(placed));
        _session.SelectEntities([placed.Id]);
        return null;
    }

    private string? AddCone(FunctionCall call)
    {
        if (call.Arguments.Count == 2)
        {
            if (!RequireNumbers(call, 2, out var n, out var err))
                return err;
            return SessionResult(SessionOrFail(new CadCommandDto
            {
                ActionId = CadSessionActionIds.AddCone,
                Properties = new Dictionary<string, string>
                {
                    ["radius"] = n[0].ToString(CultureInfo.InvariantCulture),
                    ["height"] = n[1].ToString(CultureInfo.InvariantCulture),
                },
            }));
        }

        if (!RequireNumbers(call, 5, out var m, out var err5))
            return err5;
        return SessionResult(SessionOrFail(new CadCommandDto
        {
            ActionId = CadSessionActionIds.AddCone,
            Center = [(float)m[0], (float)m[1], (float)m[2]],
            Properties = new Dictionary<string, string>
            {
                ["radius"] = m[3].ToString(CultureInfo.InvariantCulture),
                ["height"] = m[4].ToString(CultureInfo.InvariantCulture),
            },
        }));
    }

    private string? AddWedge(FunctionCall call)
    {
        if (call.Arguments.Count == 3)
        {
            if (!RequireNumbers(call, 3, out var n, out var err))
                return err;
            return SessionResult(SessionOrFail(new CadCommandDto
            {
                ActionId = CadSessionActionIds.AddWedge,
                Spacing = [(float)n[0] * 0.5f, (float)n[1] * 0.5f, (float)n[2] * 0.5f],
            }));
        }

        if (!RequireNumbers(call, 6, out var m, out var err6))
            return err6;
        return SessionResult(SessionOrFail(new CadCommandDto
        {
            ActionId = CadSessionActionIds.AddWedge,
            Center = [(float)m[0], (float)m[1], (float)m[2]],
            Spacing = [(float)m[3] * 0.5f, (float)m[4] * 0.5f, (float)m[5] * 0.5f],
        }));
    }

    private string? AddPolyline(FunctionCall call)
    {
        var y = _settings.Settings.DrawElevation;
        var pts = new List<string>();
        if (call.Arguments.Count >= 2 && call.Arguments.All(a => a.IsCall))
        {
            foreach (var arg in call.Arguments)
            {
                if (!TryPoint(arg, out var p, out var err))
                    return err;
                pts.Add($"{p[0].ToString(CultureInfo.InvariantCulture)},{p[1].ToString(CultureInfo.InvariantCulture)},{p[2].ToString(CultureInfo.InvariantCulture)}");
            }
        }
        else
        {
            if (call.Arguments.Count < 4 || call.Arguments.Count % 2 != 0)
                return "Polyline expects Point(...) args or an even number of XZ values.";
            for (var i = 0; i < call.Arguments.Count; i += 2)
            {
                if (call.Arguments[i].Number is not { } x || call.Arguments[i + 1].Number is not { } z)
                    return $"Polyline arguments {i + 1}/{i + 2} must be numbers.";
                pts.Add($"{((float)x).ToString(CultureInfo.InvariantCulture)},{y.ToString(CultureInfo.InvariantCulture)},{((float)z).ToString(CultureInfo.InvariantCulture)}");
            }
        }

        return SessionResult(SessionOrFail(new CadCommandDto
        {
            ActionId = CadSessionActionIds.AddPolyline,
            Properties = new Dictionary<string, string> { ["points"] = string.Join(';', pts) },
        }));
    }

    private string? AddArc(FunctionCall call)
    {
        if (call.Arguments.Count == 4 && call.Arguments[0].IsCall)
        {
            if (!TryPoint(call.Arguments[0], out var c, out var err))
                return err;
            if (call.Arguments[1].Number is not { } r || call.Arguments[2].Number is not { } start || call.Arguments[3].Number is not { } end)
                return "Arc(Point, radius, startDegrees, endDegrees).";
            return SessionResult(SessionOrFail(ArcDto(c, (float)r, (float)start, (float)end)));
        }

        if (!RequireNumbers(call, 6, out var n, out var numErr))
            return numErr;
        return SessionResult(SessionOrFail(ArcDto(
            CadVec.Xyz((float)n[0], (float)n[1], (float)n[2]),
            (float)n[3],
            (float)n[4],
            (float)n[5])));
    }

    private static CadCommandDto ArcDto(float[] center, float radius, float startDegrees, float endDegrees) => new()
    {
        ActionId = CadSessionActionIds.AddArc,
        Center = center,
        Properties = new Dictionary<string, string>
        {
            ["radius"] = radius.ToString(CultureInfo.InvariantCulture),
            ["start"] = (startDegrees * (MathF.PI / 180f)).ToString(CultureInfo.InvariantCulture),
            ["end"] = (endDegrees * (MathF.PI / 180f)).ToString(CultureInfo.InvariantCulture),
        },
    };

    private string? SessionCopy(FunctionCall call)
    {
        var dto = new CadCommandDto { ActionId = CadSessionActionIds.Copy };
        if (call.Arguments.Count == 3 && RequireNumbers(call, 3, out var n, out _))
            dto.Spacing = [(float)n[0], (float)n[1], (float)n[2]];
        return SessionResult(SessionOrFail(dto));
    }

    private string? SessionRotate(FunctionCall call)
    {
        if (!RequireNumbers(call, 1, out var n, out var err))
            return err;
        return SessionResult(SessionOrFail(new CadCommandDto
        {
            ActionId = CadSessionActionIds.Rotate,
            Properties = new Dictionary<string, string> { ["degrees"] = n[0].ToString(CultureInfo.InvariantCulture) },
        }));
    }

    private string? SessionScale(FunctionCall call)
    {
        if (!RequireNumbers(call, 1, out var n, out var err))
            return err;
        return SessionResult(SessionOrFail(new CadCommandDto
        {
            ActionId = CadSessionActionIds.Scale,
            Properties = new Dictionary<string, string> { ["factor"] = n[0].ToString(CultureInfo.InvariantCulture) },
        }));
    }

    private string? SessionPolar(FunctionCall call)
    {
        var count = 6;
        if (call.Arguments.Count >= 1 && call.Arguments[0].Number is { } n)
            count = (int)n;
        return SessionResult(SessionOrFail(new CadCommandDto
        {
            ActionId = CadSessionActionIds.PolarArray,
            Counts = [count],
        }));
    }

    private string? SessionOffset(FunctionCall call)
    {
        if (!RequireNumbers(call, 1, out var n, out var err))
            return err;
        return SessionResult(SessionOrFail(new CadCommandDto
        {
            ActionId = CadSessionActionIds.Offset,
            Properties = new Dictionary<string, string> { ["distance"] = n[0].ToString(CultureInfo.InvariantCulture) },
        }));
    }

    private CadCommandResultDto SessionOrFail(CadCommandDto command)
    {
        if (SessionExecute is not null)
            return SessionExecute(command);
        var cad = new CadSessionService(_session, _settings, _bus, this);
        return cad.Execute(command);
    }

    private string? Move(FunctionCall call)
    {
        if (!RequireNumbers(call, 3, out var n, out var err))
            return err;
        var ids = _session.SelectedIds.Count > 0
            ? _session.SelectedIds.ToArray()
            : _session.SelectedId is { } selected ? [selected] : [];
        if (ids.Length == 0)
            return "Nothing selected.";
        _bus.Execute(new MoveEntitiesCommand(ids, (float)n[0], (float)n[1], (float)n[2]));
        return null;
    }

    private string? DeleteSelection(FunctionCall call)
    {
        if (call.Arguments.Count == 0)
        {
            if (_session.SelectedId is null)
                return "Nothing selected.";
            _bus.Execute(new DeleteEntitiesCommand([_session.SelectedId.Value]));
            return null;
        }

        if (call.Arguments.Count is not 1 and not 2)
            return "Delete() or Delete(name[, kind|live]).";

        var name = (call.Arguments[0].Text ?? call.Arguments[0].Raw).Trim().Trim('"');
        var kind = call.Arguments.Count == 2
            ? (call.Arguments[1].Text ?? call.Arguments[1].Raw).Trim().Trim('"')
            : null;
        if (string.Equals(kind, "live", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var live = CadQuery.Live(_session.Document, name);
                _bus.Execute(new DeleteEntitiesCommand([live.EntityId]));
                return null;
            }
            catch (InvalidOperationException ex)
            {
                return ex.Message;
            }
        }

        var matches = _session.Document.Entities
            .Where(entity => string.Equals(entity.Name, name, StringComparison.OrdinalIgnoreCase)
                             && (kind is null || string.Equals(entity.Kind, kind, StringComparison.OrdinalIgnoreCase)))
            .Select(entity => entity.Id)
            .ToList();
        if (matches.Count == 0)
            return kind is null ? $"No object named '{name}'." : $"No {kind} named '{name}'.";
        _bus.Execute(new DeleteEntitiesCommand(matches));
        return null;
    }

    private string? Joint(FunctionCall call)
    {
        if (call.Arguments.Count != 2)
            return "Joint(a, b).";
        var a = (call.Arguments[0].Text ?? call.Arguments[0].Raw).Trim().Trim('"');
        var b = (call.Arguments[1].Text ?? call.Arguments[1].Raw).Trim().Trim('"');
        try
        {
            var joint = CadQuery.Joint(_session.Document, a, b);
            LastReport = $"{a}/{b} min {joint.DistanceMm:0.######} mm hits {joint.Hits}";
            return null;
        }
        catch (InvalidOperationException ex)
        {
            return ex.Message;
        }
    }

    private string? Do(Action action)
    {
        action();
        return null;
    }

    private static bool TryFindNamed(
        CadDocument document,
        string name,
        string? kind,
        out CadEntity match,
        out string? error)
    {
        match = null!;
        error = null;
        var consumed = CadConsumedOperands.Collect(document);
        var matches = document.Entities
            .Where(entity => string.Equals(entity.Name, name, StringComparison.OrdinalIgnoreCase)
                             && (kind is null || string.Equals(entity.Kind, kind, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        if (matches.Count == 0)
        {
            error = kind is null ? $"No object named '{name}'." : $"No {kind} named '{name}'.";
            return false;
        }

        var live = matches.Where(entity => !consumed.Contains(entity.Id)).ToList();
        var pool = live.Count > 0 ? live : matches;
        if (pool.Count > 1)
        {
            error = $"Object name '{name}' is ambiguous.";
            return false;
        }

        match = pool[0];
        return true;
    }

    private string NextName(string prefix)
    {
        var n = _session.Document.Entities.Count(e =>
            (e.Name ?? string.Empty).StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) + 1;
        return $"{prefix} {n}";
    }

    private bool TryPoint(ExpressionArg arg, out float[] xyz, out string? error)
    {
        xyz = [];
        error = null;
        var y = _settings.Settings.DrawElevation;

        if (arg.Call is { } call)
        {
            var n = call.Name.ToLowerInvariant();
            if (n is not ("point" or "pt" or "vec" or "xyz" or "pos"))
            {
                error = $"Expected Point(...), got {call.Name}(...).";
                return false;
            }

            if (call.Arguments.Count == 2
                && call.Arguments[0].Number is { } x2
                && call.Arguments[1].Number is { } z2)
            {
                xyz = CadVec.Plan((float)x2, (float)z2, y);
                return true;
            }

            if (call.Arguments.Count == 3
                && call.Arguments[0].Number is { } x3
                && call.Arguments[1].Number is { } y3
                && call.Arguments[2].Number is { } z3)
            {
                xyz = CadVec.Xyz((float)x3, (float)y3, (float)z3);
                return true;
            }

            error = "Point(x,z) or Point(x,y,z).";
            return false;
        }

        error = "Expected Point(...).";
        return false;
    }

    private static bool RequireNumbers(FunctionCall call, int count, out double[] numbers, out string? error)
    {
        numbers = new double[count];
        if (call.Arguments.Count != count)
        {
            error = $"'{call.Name}' expects {count} number argument(s), got {call.Arguments.Count}.";
            return false;
        }

        for (var i = 0; i < count; i++)
        {
            if (call.Arguments[i].Number is not { } value)
            {
                error = $"Argument {i + 1} must be a number (got '{call.Arguments[i].Raw}').";
                numbers = [];
                return false;
            }

            numbers[i] = value;
        }

        error = null;
        return true;
    }

    private static string Fmt(double value) =>
        value.ToString("0.########", CultureInfo.InvariantCulture);

    public static string FormatInvariant(double value) => Fmt(value);
}
