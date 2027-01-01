using System.Globalization;
using System.Numerics;
using Novolis.Avalonia.Cad.Commands;
using Novolis.Avalonia.Cad.Core;
using Novolis.Cad.Primitives;

namespace Novolis.Avalonia.Cad.Session;

internal static class CadModify2dActions
{
    public static CadCommandResultDto Offset(CadCommandBus bus, CadDocumentSession document, CadCommandDto command)
    {
        var entity = Selected(document, command);
        if (entity is null)
            return Fail(CadSessionActionIds.Offset, "Select a line, circle, arc, rect, or polyline.", "noSelection");
        var distance = PropFloat(command, "distance", PropFloat(command, "arg0", 0.1f));
        var before = CadReplaceEntitiesCommand.Clone(entity);
        if (!TryOffset(entity, distance))
            return Fail(CadSessionActionIds.Offset, "Offset works on line, circle, arc, rect, and polyline.", "badKind");
        var after = CadReplaceEntitiesCommand.Clone(entity);
        Restore(document, before);
        bus.Execute(new CadReplaceEntitiesCommand("Offset", [before], [after]));
        return Ok(CadSessionActionIds.Offset, $"Offset {distance.ToString("0.###", CultureInfo.InvariantCulture)} m.");
    }

    public static CadCommandResultDto Trim(CadCommandBus bus, CadDocumentSession document, CadCommandDto command)
    {
        if (!TryTwoLines(document, command, out var target, out var cutter, out var error))
            return Fail(CadSessionActionIds.Trim, error, "badArgs");
        if (!TryIntersect(target, cutter, out var hit))
            return Fail(CadSessionActionIds.Trim, "The selected lines do not meet.", "noHit");
        var before = CadReplaceEntitiesCommand.Clone(target);
        target.B = CadVec.From(hit);
        var after = CadReplaceEntitiesCommand.Clone(target);
        Restore(document, before);
        bus.Execute(new CadReplaceEntitiesCommand("Trim", [before], [after]));
        return Ok(CadSessionActionIds.Trim, "Trimmed line.");
    }

    public static CadCommandResultDto Extend(CadCommandBus bus, CadDocumentSession document, CadCommandDto command)
    {
        if (!TryTwoLines(document, command, out var target, out var cutter, out var error))
            return Fail(CadSessionActionIds.Extend, error, "badArgs");
        if (!TryIntersectInfinite(target, cutter, out var hit))
            return Fail(CadSessionActionIds.Extend, "The selected lines do not meet.", "noHit");
        var before = CadReplaceEntitiesCommand.Clone(target);
        target.B = CadVec.From(hit);
        var after = CadReplaceEntitiesCommand.Clone(target);
        Restore(document, before);
        bus.Execute(new CadReplaceEntitiesCommand("Extend", [before], [after]));
        return Ok(CadSessionActionIds.Extend, "Extended line.");
    }

    private static bool TryOffset(CadEntity entity, float distance)
    {
        switch (entity.Kind.ToLowerInvariant())
        {
            case "line" when entity.A is not null && entity.B is not null:
            {
                var a = CadVec.To(entity.A);
                var b = CadVec.To(entity.B);
                var dir = new Vector3(b.X - a.X, 0, b.Z - a.Z);
                if (dir.LengthSquared() < 1e-10f)
                    return false;
                dir = Vector3.Normalize(dir);
                var n = new Vector3(-dir.Z, 0, dir.X) * distance;
                entity.A = CadVec.From(a + n);
                entity.B = CadVec.From(b + n);
                return true;
            }
            case "circle" or "arc" when entity.Center is not null:
                entity.Radius = MathF.Max(0.001f, entity.Radius + distance);
                return true;
            case "rect" when entity.A is not null && entity.B is not null:
            {
                var a = CadVec.To(entity.A);
                var b = CadVec.To(entity.B);
                var sx = MathF.Sign(b.X - a.X);
                var sz = MathF.Sign(b.Z - a.Z);
                if (sx == 0) sx = 1;
                if (sz == 0) sz = 1;
                entity.A = CadVec.From(new Vector3(a.X - sx * distance, a.Y, a.Z - sz * distance));
                entity.B = CadVec.From(new Vector3(b.X + sx * distance, b.Y, b.Z + sz * distance));
                return true;
            }
            case "polyline" when entity.Points is { Count: >= 2 }:
            {
                var pts = entity.Points.Select(p => CadVec.To(p)).ToList();
                var next = new List<Vector3>(pts.Count);
                for (var i = 0; i < pts.Count; i++)
                {
                    var prev = pts[i == 0 ? (entity.Closed ? pts.Count - 1 : 0) : i - 1];
                    var cur = pts[i];
                    var following = pts[i == pts.Count - 1 ? (entity.Closed ? 0 : pts.Count - 1) : i + 1];
                    var d0 = new Vector3(cur.X - prev.X, 0, cur.Z - prev.Z);
                    var d1 = new Vector3(following.X - cur.X, 0, following.Z - cur.Z);
                    if (d0.LengthSquared() < 1e-10f) d0 = d1;
                    if (d1.LengthSquared() < 1e-10f) d1 = d0;
                    if (d0.LengthSquared() < 1e-10f)
                        return false;
                    var n0 = Vector3.Normalize(new Vector3(-d0.Z, 0, d0.X));
                    var n1 = Vector3.Normalize(new Vector3(-d1.Z, 0, d1.X));
                    var n = n0 + n1;
                    if (n.LengthSquared() < 1e-10f)
                        n = n0;
                    next.Add(cur + Vector3.Normalize(n) * distance);
                }

                entity.Points = next.Select(p => CadVec.From(p)).ToList();
                return true;
            }
            default:
                return false;
        }
    }

    private static bool TryTwoLines(
        CadDocumentSession document,
        CadCommandDto command,
        out CadEntity target,
        out CadEntity cutter,
        out string error)
    {
        target = null!;
        cutter = null!;
        error = "Select two lines.";
        var ids = command.MemberIds is { Length: >= 2 }
            ? command.MemberIds
            : document.SelectedIds.Count >= 2
                ? document.SelectedIds.ToArray()
                : [];
        if (ids.Length < 2)
            return false;
        var a = document.Document.Entities.FirstOrDefault(e => e.Id == ids[0]);
        var b = document.Document.Entities.FirstOrDefault(e => e.Id == ids[1]);
        if (a is null || b is null || a.Kind != "line" || b.Kind != "line" || a.A is null || a.B is null || b.A is null || b.B is null)
        {
            error = "Trim and Extend need two lines.";
            return false;
        }

        target = a;
        cutter = b;
        return true;
    }

    private static bool TryIntersect(CadEntity a, CadEntity b, out Vector3 hit) =>
        TryIntersect(CadVec.To(a.A!), CadVec.To(a.B!), CadVec.To(b.A!), CadVec.To(b.B!), infinite: false, out hit);

    private static bool TryIntersectInfinite(CadEntity a, CadEntity b, out Vector3 hit) =>
        TryIntersect(CadVec.To(a.A!), CadVec.To(a.B!), CadVec.To(b.A!), CadVec.To(b.B!), infinite: true, out hit);

    private static bool TryIntersect(Vector3 a0, Vector3 a1, Vector3 b0, Vector3 b1, bool infinite, out Vector3 hit)
    {
        hit = default;
        var r = new Vector2(a1.X - a0.X, a1.Z - a0.Z);
        var s = new Vector2(b1.X - b0.X, b1.Z - b0.Z);
        var denom = r.X * s.Y - r.Y * s.X;
        if (MathF.Abs(denom) < 1e-8f)
            return false;
        var qp = new Vector2(b0.X - a0.X, b0.Z - a0.Z);
        var t = (qp.X * s.Y - qp.Y * s.X) / denom;
        var u = (qp.X * r.Y - qp.Y * r.X) / denom;
        if (!infinite && (t < -1e-4f || t > 1.0001f || u < -1e-4f || u > 1.0001f))
            return false;
        hit = new Vector3(a0.X + t * (a1.X - a0.X), a0.Y, a0.Z + t * (a1.Z - a0.Z));
        return true;
    }

    private static CadEntity? Selected(CadDocumentSession document, CadCommandDto command)
    {
        var id = command.EntityId ?? document.SelectedId;
        return id is { } value ? document.Document.Entities.FirstOrDefault(e => e.Id == value) : null;
    }

    private static void Restore(CadDocumentSession document, CadEntity before)
    {
        var index = document.Document.Entities.FindIndex(e => e.Id == before.Id);
        if (index >= 0)
            document.Document.Entities[index] = CadReplaceEntitiesCommand.Clone(before);
    }

    private static float PropFloat(CadCommandDto command, string key, float fallback)
    {
        if (command.Properties is not null
            && command.Properties.TryGetValue(key, out var raw)
            && float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
            return value;
        return fallback;
    }

    private static CadCommandResultDto Ok(string id, string message) =>
        new() { Ok = true, ActionId = id, Message = message };

    private static CadCommandResultDto Fail(string id, string message, string code) =>
        new() { Ok = false, ActionId = id, Message = message, ErrorCode = code };
}
