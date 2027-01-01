using System.Globalization;
using System.Text.Json;
using Novolis.Avalonia.Cad.Commands;
using Novolis.Avalonia.Cad.Core;
using Novolis.Avalonia.Cad.Services;
using Novolis.Cad.Primitives;
using Novolis.Cad.Query;
using Novolis.Cad.SceneBridge;
using Novolis.Modeling;

namespace Novolis.Avalonia.Cad.Session;

/// <summary>Drafting / appearance / bridge actions shared by UI and agent Execute.</summary>
internal static class CadDraftingActions
{
    public static CadCommandResultDto ExportScene(CadDocumentSession document, CadCommandDto command)
    {
        var path = command.Path;
        if (string.IsNullOrWhiteSpace(path))
        {
            var basePath = document.DocumentPath;
            path = string.IsNullOrWhiteSpace(basePath)
                ? Path.Combine(Path.GetTempPath(), $"{Sanitize(document.Document.Name)}.nov3djson")
                : Path.ChangeExtension(basePath, ".nov3djson");
        }

        CadSceneBridge.SaveNov3dJson(document.Document, path!, new CadSceneBridgeOptions
        {
            EnsureStudioLights = PropBool(command, "ensureStudioLights", true),
        });
        return Ok(CadSessionActionIds.ExportScene, path!, [path!]);
    }

    public static (CadCommandResultDto Result, SceneDocument Scene) BridgeScene(
        CadDocumentSession document,
        CadCommandDto command)
    {
        IReadOnlyCollection<Guid>? solidIds = null;
        try
        {
            solidIds = CadExchangeActions.ResolveSolidIds(document, command);
        }
        catch (InvalidOperationException)
        {
            solidIds = null;
        }

        var scene = CadSceneBridge.ToSceneDocument(document.Document, new CadSceneBridgeOptions
        {
            EnsureStudioLights = PropBool(command, "ensureStudioLights", true),
            SolidIds = solidIds,
        });
        return (Ok(CadSessionActionIds.BridgeScene, $"Bridged {scene.Nodes.OfType<MeshNode>().Count()} meshes."), scene);
    }

    public static CadCommandResultDto SetMaterial(CadCommandBus bus, CadDocumentSession document, CadCommandDto command)
    {
        var ids = CadObjectActions.Selection(document, command);
        if (ids.Count == 0)
            return Fail(CadSessionActionIds.SetMaterial, "Select an entity.", "noSelection");

        var material = command.Kind
                       ?? Prop(command, "material")
                       ?? Prop(command, "name")
                       ?? "";
        var next = string.IsNullOrWhiteSpace(material) ? null : material;
        if (next is not null)
            CadMaterialLibrary.For(document.Document).Ensure(next);
        bus.Execute(new MutateEntitiesCommand(ids, "Set material", entity =>
        {
            var before = entity.Material;
            var beforeProps = CloneProperties(entity.Properties);
            return (
                e =>
                {
                    e.Material = next;
                    CadMaterialLibrary.ClearFinishOverrides(e);
                },
                e =>
                {
                    e.Material = before;
                    e.Properties = CloneProperties(beforeProps);
                });
        }));
        return Ok(CadSessionActionIds.SetMaterial, $"Material → {material}");
    }

    public static CadCommandResultDto Paint(CadCommandBus bus, CadDocumentSession document, CadCommandDto command)
    {
        var ids = CadObjectActions.Selection(document, command);
        if (ids.Count == 0)
            return Fail(CadSessionActionIds.Paint, "Select an entity.", "noSelection");

        var coating = command.Kind ?? Prop(command, "coating") ?? Prop(command, "name") ?? "";
        if (string.IsNullOrWhiteSpace(coating))
            return Fail(CadSessionActionIds.Paint, "Paint(coating) or Paint(face, coating).", "usage");
        var face = Prop(command, "face") ?? command.Mode ?? SelectedFaceName(document);
        bus.Execute(new MutateEntitiesCommand(ids, "Paint", entity =>
        {
            var beforeCoating = entity.Coating;
            var beforeFaces = CloneFaces(entity.Faces);
            return (
                e => CadLook.Paint(document.Document, e, coating, face),
                e =>
                {
                    e.Coating = beforeCoating;
                    e.Faces = CloneFaces(beforeFaces);
                });
        }));
        return Ok(CadSessionActionIds.Paint, string.IsNullOrWhiteSpace(face)
            ? $"Paint → {coating}"
            : $"Paint {face} → {coating}");
    }

    public static CadCommandResultDto Decal(CadCommandBus bus, CadDocumentSession document, CadCommandDto command)
    {
        var ids = CadObjectActions.Selection(document, command);
        if (ids.Count == 0)
            return Fail(CadSessionActionIds.Decal, "Select an entity.", "noSelection");

        var face = Prop(command, "face") ?? command.Mode ?? SelectedFaceName(document) ?? "";
        var artwork = command.Kind ?? Prop(command, "artwork") ?? "";
        if (string.IsNullOrWhiteSpace(face) || string.IsNullOrWhiteSpace(artwork))
            return Fail(CadSessionActionIds.Decal, "Select a face, then Decal(artwork, u, v, width, height[, order]).", "usage");

        var u = PropFloat(command, "u", 0f);
        var v = PropFloat(command, "v", 0f);
        var width = PropFloat(command, "width", 0.1f);
        var height = PropFloat(command, "height", 0.1f);
        var order = (int)PropFloat(command, "order", 0f);
        var rotation = PropFloat(command, "rotation", 0f);
        var name = Prop(command, "decal");
        try
        {
            bus.Execute(new MutateEntitiesCommand(ids, "Decal", entity =>
            {
                var beforeFaces = CloneFaces(entity.Faces);
                return (
                    e => CadLook.AddDecal(document.Document, e, face, artwork, u, v, width, height, order, rotation, name),
                    e => e.Faces = CloneFaces(beforeFaces));
            }));
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or FileNotFoundException)
        {
            return Fail(CadSessionActionIds.Decal, ex.Message, "decal");
        }

        return Ok(CadSessionActionIds.Decal, $"Decal {artwork} on {face} order {order}");
    }

    public static CadCommandResultDto Looks(CadDocumentSession document, CadCommandDto command)
    {
        var ids = CadObjectActions.Selection(document, command);
        if (ids.Count == 0)
            return Fail(CadSessionActionIds.Looks, "Select an entity.", "noSelection");
        var entity = document.Document.Entities.First(item => item.Id == ids[0]);
        CadLook.Validate(document.Document);
        var look = CadLook.Resolve(document.Document, entity);
        var lines = new List<string>
        {
            $"material {look.Material.Name} density {look.Material.Density:0.###}",
            $"coating {look.Coating ?? "none"}",
        };
        foreach (var face in look.Faces)
        {
            var decals = face.Decals.Count == 0
                ? "no decals"
                : string.Join(", ", face.Decals.Select(decal => $"{decal.Name}@{decal.Order}"));
            lines.Add($"{face.Name}: coating {face.Coating ?? "none"}; {decals}");
        }

        return Ok(CadSessionActionIds.Looks, string.Join(" | ", lines));
    }

    private static List<CadFaceLook>? CloneFaces(List<CadFaceLook>? faces)
    {
        if (faces is null)
            return null;
        return faces.Select(face => new CadFaceLook
        {
            Name = face.Name,
            Sample = face.Sample?.ToArray(),
            Normal = face.Normal?.ToArray(),
            Coating = face.Coating,
            Decals = face.Decals?.Select(decal => new CadFaceDecal
            {
                Id = decal.Id,
                Name = decal.Name,
                Artwork = decal.Artwork,
                Order = decal.Order,
                U = decal.U,
                V = decal.V,
                Width = decal.Width,
                Height = decal.Height,
                RotationDeg = decal.RotationDeg,
            }).ToList(),
        }).ToList();
    }

    public static CadCommandResultDto ListMaterials(CadDocumentSession document)
    {
        var names = CadMaterialLibrary.For(document.Document).Names();
        return new CadCommandResultDto
        {
            Ok = true,
            ActionId = CadSessionActionIds.ListMaterials,
            Message = string.Join(", ", names),
            Paths = names.ToArray(),
        };
    }

    public static CadCommandResultDto SetMaterialFinish(CadCommandBus bus, CadDocumentSession document, CadCommandDto command)
    {
        var ids = CadObjectActions.Selection(document, command);
        if (ids.Count == 0)
            return Fail(CadSessionActionIds.SetMaterialFinish, "Select an entity.", "noSelection");

        var updates = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        foreach (var key in new[]
                 {
                     "roughness", "metalness", "coat", "sheen", "emission", "grainMm", "reliefMm", "density",
                     "transmission", "ior", "alpha", "anisotropy", "albedoR", "albedoG", "albedoB",
                 })
        {
            var raw = Prop(command, key);
            if (raw is not null
                && float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
                updates[key] = value;
        }

        if (updates.Count == 0)
            return Fail(CadSessionActionIds.SetMaterialFinish, "Provide a finish field.", "missingFinish");

        bus.Execute(new MutateEntitiesCommand(ids, "Set material finish", entity =>
        {
            var before = CloneProperties(entity.Properties);
            return (
                e =>
                {
                    foreach (var (key, value) in updates)
                        CadMaterialLibrary.SetFinishOverride(e, key, value);
                },
                e => e.Properties = CloneProperties(before));
        }));
        return Ok(CadSessionActionIds.SetMaterialFinish, "Material finish updated.");
    }

    private static Dictionary<string, JsonElement>? CloneProperties(Dictionary<string, JsonElement>? source) =>
        source is null ? null : new Dictionary<string, JsonElement>(source, StringComparer.OrdinalIgnoreCase);

    public static CadCommandResultDto SetWallSide(CadCommandBus bus, CadDocumentSession document, CadCommandDto command)
    {
        var id = command.EntityId ?? document.SelectedId;
        if (id is null)
            return Fail(CadSessionActionIds.SetWallSide, "Select a wall.", "noSelection");
        var entity = document.Document.Entities.FirstOrDefault(e => e.Id == id.Value);
        if (entity is null || !entity.Kind.Equals("wall", StringComparison.OrdinalIgnoreCase))
            return Fail(CadSessionActionIds.SetWallSide, "Wall entity required.", "badEntity");

        var side = (Prop(command, "side") ?? "A").Trim().ToUpperInvariant();
        Guid? shapeId = null;
        if (Guid.TryParse(Prop(command, "shapeId") ?? command.Kind, out var parsed))
            shapeId = parsed;

        var before = entity.Sides is null
            ? null
            : JsonSerializer.Serialize(entity.Sides);
        bus.Execute(new MutateEntityFieldsCommand(
            entity.Id,
            "Set wall side",
            e =>
            {
                e.Sides ??= new CadWallSides();
                if (side is "B")
                    e.Sides.B = new CadWallSide { ShapeId = shapeId };
                else
                    e.Sides.A = new CadWallSide { ShapeId = shapeId };
            },
            e =>
            {
                e.Sides = string.IsNullOrEmpty(before)
                    ? null
                    : JsonSerializer.Deserialize<CadWallSides>(before);
            }));
        return Ok(CadSessionActionIds.SetWallSide, $"Wall side {side} → {shapeId}");
    }

    public static CadCommandResultDto AddWall(CadCommandBus bus, CadCommandDto command)
    {
        var pts = ParsePoints(command);
        CadEntity entity;
        if (pts is { Count: >= 2 })
        {
            entity = new CadEntity
            {
                Name = Prop(command, "name") ?? "Wall",
                Kind = "wall",
                Points = pts,
                Height = PropFloat(command, "height", 2.4f),
                Thickness = PropFloat(command, "thickness", 0.15f),
                Level = (int)PropFloat(command, "level", 0f),
            };
        }
        else if (command.Center is { Length: >= 3 } && TryPropVec3(command, "b", out var b))
        {
            entity = new CadEntity
            {
                Name = Prop(command, "name") ?? "Wall",
                Kind = "wall",
                A = command.Center,
                B = b,
                Height = PropFloat(command, "height", 2.4f),
                Thickness = PropFloat(command, "thickness", 0.15f),
                Level = (int)PropFloat(command, "level", 0f),
            };
        }
        else if (TryPropVec3(command, "a", out var a) && TryPropVec3(command, "b", out var b2))
        {
            entity = new CadEntity
            {
                Name = Prop(command, "name") ?? "Wall",
                Kind = "wall",
                A = a,
                B = b2,
                Height = PropFloat(command, "height", 2.4f),
                Thickness = PropFloat(command, "thickness", 0.15f),
                Level = (int)PropFloat(command, "level", 0f),
            };
        }
        else
        {
            return Fail(CadSessionActionIds.AddWall, "Need points or a/b.", "badArgs");
        }

        bus.Execute(new AddEntityCommand(entity));
        return Ok(CadSessionActionIds.AddWall, $"Wall {entity.Id}", [entity.Id.ToString()]);
    }

    public static CadCommandResultDto ExtrudeProfile(CadCommandBus bus, CadCommandDto command)
    {
        var pts = ParsePoints(command);
        if (pts is not { Count: >= 3 })
            return Fail(CadSessionActionIds.ExtrudeProfile, "Closed profile points required (>=3).", "badArgs");

        var height = PropFloat(command, "height", 2.4f);
        // Rect-like AABB → box; otherwise wall loop from polyline.
        if (pts.Count is 4 or 5)
        {
            var minX = pts.Min(p => p[0]);
            var maxX = pts.Max(p => p[0]);
            var minZ = pts.Min(p => p[2]);
            var maxZ = pts.Max(p => p[2]);
            var cx = (minX + maxX) * 0.5f;
            var cz = (minZ + maxZ) * 0.5f;
            var box = new CadEntity
            {
                Name = Prop(command, "name") ?? "Extrude",
                Kind = "box",
                Center = [cx, height * 0.5f, cz],
                HalfExtents = [(maxX - minX) * 0.5f, height * 0.5f, (maxZ - minZ) * 0.5f],
            };
            bus.Execute(new AddEntityCommand(box));
            return Ok(CadSessionActionIds.ExtrudeProfile, $"Box {box.Id}", [box.Id.ToString()]);
        }

        var wall = new CadEntity
        {
            Name = Prop(command, "name") ?? "Extrude Wall",
            Kind = "wall",
            Points = pts,
            Height = height,
            Thickness = PropFloat(command, "thickness", 0.2f),
        };
        bus.Execute(new AddEntityCommand(wall));
        return Ok(CadSessionActionIds.ExtrudeProfile, $"Wall {wall.Id}", [wall.Id.ToString()]);
    }

    public static CadCommandResultDto AddDimension(CadCommandBus bus, CadCommandDto command)
    {
        if (!TryPropVec3(command, "a", out var a) || !TryPropVec3(command, "b", out var b))
        {
            if (command.Center is { Length: >= 3 } && TryPropVec3(command, "b", out b))
                a = command.Center;
            else
                return Fail(CadSessionActionIds.AddDimension, "Need a and b.", "badArgs");
        }

        var entity = new CadEntity
        {
            Name = Prop(command, "name") ?? "Dimension",
            Kind = "dimension",
            A = a,
            B = b,
            Height = PropFloat(command, "offset", 0.35f),
        };
        bus.Execute(new AddEntityCommand(entity));
        return Ok(CadSessionActionIds.AddDimension, $"Dimension {entity.Id}", [entity.Id.ToString()]);
    }

    public static CadCommandResultDto AddLine(CadCommandBus bus, CadCommandDto command)
    {
        if (!TryEndpoints(command, out var a, out var b))
            return Fail(CadSessionActionIds.AddLine, "Need a and b.", "badArgs");
        var entity = new CadEntity
        {
            Name = "Line",
            Kind = "line",
            A = a,
            B = b,
            Style = new CadStyle { Linetype = "Continuous" },
        };
        bus.Execute(new AddEntityCommand(entity));
        return Ok(CadSessionActionIds.AddLine, $"Line {entity.Id}", [entity.Id.ToString()]);
    }

    public static CadCommandResultDto AddCircle(CadCommandBus bus, CadCommandDto command)
    {
        var center = command.Center ?? (TryPropVec3(command, "center", out var c) ? c : null);
        if (center is null)
            return Fail(CadSessionActionIds.AddCircle, "Need center.", "badArgs");
        var radius = PropFloat(command, "radius", command.Tolerance ?? 1f);
        var entity = new CadEntity
        {
            Name = "Circle",
            Kind = "circle",
            Center = center,
            Radius = radius,
        };
        bus.Execute(new AddEntityCommand(entity));
        return Ok(CadSessionActionIds.AddCircle, $"Circle {entity.Id}", [entity.Id.ToString()]);
    }

    public static CadCommandResultDto AddRect(CadCommandBus bus, CadCommandDto command)
    {
        if (!TryEndpoints(command, out var a, out var b))
            return Fail(CadSessionActionIds.AddRect, "Need a and b corners.", "badArgs");
        var entity = new CadEntity
        {
            Name = "Rect",
            Kind = "rect",
            A = a,
            B = b,
        };
        bus.Execute(new AddEntityCommand(entity));
        return Ok(CadSessionActionIds.AddRect, $"Rect {entity.Id}", [entity.Id.ToString()]);
    }

    public static CadCommandResultDto AddSpline(CadCommandBus bus, CadCommandDto command)
    {
        var pts = ParsePoints(command);
        if (pts is not { Count: >= 2 })
            return Fail(CadSessionActionIds.AddSpline, "Need points (>=2).", "badArgs");
        var fit = pts.Select(p => new System.Numerics.Vector3(p[0], p[1], p[2])).ToList();
        var (degree, controls, knots, weights) = Novolis.Math.Geometry.NurbsCurve.FromFitPoints(fit);
        var entity = new CadEntity
        {
            Name = "Spline",
            Kind = "spline",
            Degree = degree,
            ControlPoints = controls.Select(CadVec.From).ToList(),
            Knots = knots,
            Weights = weights,
            FitPoints = pts,
            Closed = PropBool(command, "closed", false),
        };
        bus.Execute(new AddEntityCommand(entity));
        return Ok(CadSessionActionIds.AddSpline, $"Spline {entity.Id}", [entity.Id.ToString()]);
    }

    public static CadCommandResultDto AddBox(CadCommandBus bus, CadDocumentSession document, CadCommandDto command)
    {
        var center = command.Center ?? [0f, 0.5f, 0f];
        var he = command.Spacing ?? [0.5f, 0.5f, 0.5f];
        if (command.Properties is not null && command.Properties.TryGetValue("halfExtents", out var heRaw))
            he = ParseVec3(heRaw) ?? he;
        var entity = new CadEntity
        {
            Name = Prop(command, "name") ?? "Box",
            Kind = "box",
            Center = center,
            HalfExtents = he,
        };
        bus.Execute(new AddEntityCommand(entity));
        document.SelectEntities([entity.Id]);
        return Ok(CadSessionActionIds.AddBox, $"Box {entity.Id}", [entity.Id.ToString()]);
    }

    private static bool TryEndpoints(CadCommandDto command, out float[] a, out float[] b)
    {
        a = null!;
        b = null!;
        if (TryPropVec3(command, "a", out a) && TryPropVec3(command, "b", out b))
            return true;
        if (command.Center is { Length: >= 3 } && TryPropVec3(command, "b", out b))
        {
            a = command.Center;
            return true;
        }

        return false;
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
        var raw = Prop(command, key);
        if (raw is null)
            return false;
        var parsed = ParseVec3(raw);
        if (parsed is null)
            return false;
        vec = parsed;
        return true;
    }

    private static string? Prop(CadCommandDto command, string key) =>
        command.Properties is not null && command.Properties.TryGetValue(key, out var v) ? v : null;

    private static float PropFloat(CadCommandDto command, string key, float fallback)
    {
        var raw = Prop(command, key);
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

    private static string? SelectedFaceName(CadDocumentSession document) =>
        document.SelectedComponent is { Kind: CadComponentKind.Face, FaceName: { Length: > 0 } name }
            ? name
            : null;

    private static string Sanitize(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        return string.IsNullOrWhiteSpace(name) ? "scene" : name;
    }

    private static CadCommandResultDto Ok(string id, string message, string[]? artifacts = null) =>
        new()
        {
            Ok = true,
            ActionId = id,
            Message = message,
            Paths = artifacts,
        };

    private static CadCommandResultDto Fail(string id, string message, string code) =>
        new()
        {
            Ok = false,
            ActionId = id,
            Message = message,
            ErrorCode = code,
        };
}
