using System.Globalization;
using Novolis.Avalonia.Cad.Commands;
using Novolis.Avalonia.Cad.Core;
using Novolis.Cad.Primitives;

namespace Novolis.Avalonia.Cad.Session;

internal static class CadPrimitiveActions
{
    public static CadCommandResultDto AddCylinder(CadCommandBus bus, CadDocumentSession document, CadCommandDto command)
    {
        var radius = PropFloat(command, "radius", 0.5f);
        var height = PropFloat(command, "height", 1f);
        var center = command.Center ?? [0f, height * 0.5f, 0f];
        var entity = new CadEntity
        {
            Name = Prop(command, "name") ?? "Cylinder",
            Kind = "cylinder",
            Center = center,
            Radius = radius,
            Height = height,
        };
        return Add(bus, document, CadSessionActionIds.AddCylinder, entity);
    }

    public static CadCommandResultDto AddSphere(CadCommandBus bus, CadDocumentSession document, CadCommandDto command)
    {
        var radius = PropFloat(command, "radius", 0.5f);
        var center = command.Center ?? [0f, radius, 0f];
        var entity = new CadEntity
        {
            Name = Prop(command, "name") ?? "Sphere",
            Kind = "sphere",
            Center = center,
            Radius = radius,
        };
        return Add(bus, document, CadSessionActionIds.AddSphere, entity);
    }

    public static CadCommandResultDto AddCone(CadCommandBus bus, CadDocumentSession document, CadCommandDto command)
    {
        var radius = PropFloat(command, "radius", 0.5f);
        var height = PropFloat(command, "height", 1f);
        var center = command.Center ?? [0f, height * 0.5f, 0f];
        var entity = new CadEntity
        {
            Name = Prop(command, "name") ?? "Cone",
            Kind = "cone",
            Center = center,
            Radius = radius,
            RadiusTop = PropFloat(command, "radiusTop", 0f),
            Height = height,
        };
        return Add(bus, document, CadSessionActionIds.AddCone, entity);
    }

    public static CadCommandResultDto AddTube(CadCommandBus bus, CadDocumentSession document, CadCommandDto command)
    {
        var radius = PropFloat(command, "radius", 0.5f);
        var inner = PropFloat(command, "radiusTop", PropFloat(command, "inner", MathF.Max(0.05f, radius - 0.15f)));
        var height = PropFloat(command, "height", 1f);
        if (inner <= 0f || inner >= radius)
            return Fail(CadSessionActionIds.AddTube, "Tube inner radius must be greater than zero and smaller than the outer radius.", "badArgs");
        var center = command.Center ?? [0f, height * 0.5f, 0f];
        var entity = new CadEntity
        {
            Name = Prop(command, "name") ?? "Tube",
            Kind = "tube",
            Center = center,
            Radius = radius,
            RadiusTop = inner,
            Height = height,
        };
        return Add(bus, document, CadSessionActionIds.AddTube, entity);
    }

    public static CadCommandResultDto AddWedge(CadCommandBus bus, CadDocumentSession document, CadCommandDto command)
    {
        var he = command.Spacing ?? [0.5f, 0.5f, 0.5f];
        var center = command.Center ?? [0f, he[1], 0f];
        var entity = new CadEntity
        {
            Name = Prop(command, "name") ?? "Wedge",
            Kind = "wedge",
            Center = center,
            HalfExtents = he,
        };
        return Add(bus, document, CadSessionActionIds.AddWedge, entity);
    }

    public static CadCommandResultDto AddPolyline(CadCommandBus bus, CadDocumentSession document, CadCommandDto command)
    {
        var pts = ParsePoints(command);
        if (pts is not { Count: >= 2 })
            return Fail(CadSessionActionIds.AddPolyline, "Need points (>=2).", "badArgs");
        var entity = new CadEntity
        {
            Name = Prop(command, "name") ?? "Polyline",
            Kind = "polyline",
            Points = pts,
            Closed = PropBool(command, "closed", false),
        };
        return Add(bus, document, CadSessionActionIds.AddPolyline, entity);
    }

    public static CadCommandResultDto AddArc(CadCommandBus bus, CadDocumentSession document, CadCommandDto command)
    {
        var center = command.Center ?? (TryPropVec3(command, "center", out var c) ? c : null);
        if (center is null)
            return Fail(CadSessionActionIds.AddArc, "Need center.", "badArgs");
        var entity = new CadEntity
        {
            Name = Prop(command, "name") ?? "Arc",
            Kind = "arc",
            Center = center,
            Radius = PropFloat(command, "radius", 1f),
            StartAngle = PropFloat(command, "start", 0f),
            EndAngle = PropFloat(command, "end", MathF.PI * 0.5f),
            Normal = [0f, 1f, 0f],
        };
        return Add(bus, document, CadSessionActionIds.AddArc, entity);
    }

    private static CadCommandResultDto Add(CadCommandBus bus, CadDocumentSession document, string actionId, CadEntity entity)
    {
        bus.Execute(new AddEntityCommand(entity));
        document.SelectEntities([entity.Id]);
        return Ok(actionId, $"{entity.Name} {entity.Id}", [entity.Id.ToString()]);
    }

    private static List<float[]>? ParsePoints(CadCommandDto command)
    {
        var raw = Prop(command, "points");
        if (string.IsNullOrWhiteSpace(raw))
            return null;
        var list = new List<float[]>();
        foreach (var part in raw.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var v = ParseVec3(part);
            if (v is not null)
                list.Add(v);
        }

        return list.Count >= 2 ? list : null;
    }

    private static float[]? ParseVec3(string raw)
    {
        var bits = raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (bits.Length < 3)
            return null;
        if (!float.TryParse(bits[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var x))
            return null;
        if (!float.TryParse(bits[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var y))
            return null;
        if (!float.TryParse(bits[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var z))
            return null;
        return [x, y, z];
    }

    private static bool TryPropVec3(CadCommandDto command, string key, out float[] vec)
    {
        vec = null!;
        var parsed = ParseVec3(Prop(command, key) ?? "");
        if (parsed is null)
            return false;
        vec = parsed;
        return true;
    }

    private static string? Prop(CadCommandDto command, string key) =>
        command.Properties is not null && command.Properties.TryGetValue(key, out var v) ? v : null;

    private static float PropFloat(CadCommandDto command, string key, float fallback)
    {
        var raw = Prop(command, key) ?? Prop(command, "arg0");
        if (key != "radius" && key != "height")
            raw = Prop(command, key);
        return raw is not null
               && float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)
            ? v
            : fallback;
    }

    private static bool PropBool(CadCommandDto command, string key, bool fallback)
    {
        var raw = Prop(command, key);
        if (raw is null)
            return fallback;
        return raw is "1" or "true" or "yes" || (bool.TryParse(raw, out var b) && b);
    }

    private static CadCommandResultDto Ok(string id, string message, string[]? artifacts = null) =>
        new() { Ok = true, ActionId = id, Message = message, Paths = artifacts };

    private static CadCommandResultDto Fail(string id, string message, string code) =>
        new() { Ok = false, ActionId = id, Message = message, ErrorCode = code };
}
