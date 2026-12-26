using System.Numerics;
using Novolis.Avalonia.Cad.Core;
using Novolis.Avalonia.Cad.Session;
using Novolis.Cad.Dxf;
using Novolis.Cad.Primitives;
using Novolis.Cad.Query;

namespace Novolis.Avalonia.Cad.Services;

/// <summary>Industry import/export and shaded stills for the CAD session.</summary>
public static class CadExchangeActions
{
    public static CadCommandResultDto ExportStl(CadDocumentSession document, CadCommandDto command) =>
        Write(CadSessionActionIds.ExportStl, command, path => CadStlWriter.Write(document.Document, path));

    public static CadCommandResultDto ExportObj(CadDocumentSession document, CadCommandDto command) =>
        Write(CadSessionActionIds.ExportObj, command, path => CadObjWriter.Write(document.Document, path));

    public static CadCommandResultDto ExportStep(CadDocumentSession document, CadCommandDto command) =>
        Write(CadSessionActionIds.ExportStep, command, path => CadStepWriter.Write(document.Document, path));

    public static CadCommandResultDto ExportDxf(CadDocumentSession document, CadCommandDto command) =>
        Write(CadSessionActionIds.ExportDxf, command, path => DxfCadExporter.Write(document.Document, path));

    public static CadCommandResultDto ExportShadedPng(CadDocumentSession document, CadCommandDto command) =>
        Write(CadSessionActionIds.ExportShadedPng, command, path =>
            CadPreview.WritePng(document.Document, path, ParseView(command), solidIds: ResolveSolidIds(document, command)));

    public static CadCommandResultDto ExportContactSheet(CadDocumentSession document, CadCommandDto command) =>
        Write(CadSessionActionIds.ExportContactSheet, command, path =>
            CadPreview.WriteContactSheet(document.Document, path, solidIds: ResolveSolidIds(document, command)));

    public static CadCommandResultDto ExportSvg(CadDocumentSession document, CadCommandDto command) =>
        Write(CadSessionActionIds.ExportSvg, command, path =>
            CadPreview.WriteSvg(document.Document, path, ParseView(command), solidIds: ResolveSolidIds(document, command)));

    public static CadCommandResultDto ExportCycles(CadDocumentSession document, CadCommandDto command)
    {
        if (string.IsNullOrWhiteSpace(command.Path))
            return Fail(CadSessionActionIds.ExportCycles, "path required.", "badPath");
        try
        {
            var written = CadCycles.RenderDocument(
                command.Path,
                document.Document,
                solidIds: ResolveSolidIds(document, command),
                views: ParseCycleViews(command));
            return Ok(CadSessionActionIds.ExportCycles, command.Path, written.ToArray());
        }
        catch (Exception ex)
        {
            return Fail(CadSessionActionIds.ExportCycles, ex.Message, "cycles");
        }
    }

    public static CadCommandResultDto RenderStill(CadDocumentSession document, CadCommandDto command)
    {
        var engine = (command.Kind ?? command.Tool ?? "software").Trim().ToLowerInvariant();
        IReadOnlyCollection<Guid>? solidIds;
        try
        {
            solidIds = ResolveSolidIds(document, command, defaultToSelection: true);
        }
        catch (InvalidOperationException ex)
        {
            return Fail(CadSessionActionIds.RenderStill, ex.Message, "noSelection");
        }

        try
        {
            return engine switch
            {
                "software" or "shaded" or "preview" => WriteStill(
                    command,
                    path => CadPreview.WritePng(document.Document, path, ParseView(command), solidIds: solidIds)),
                "svg" => WriteStill(
                    command,
                    path => CadPreview.WriteSvg(document.Document, path, ParseView(command), solidIds: solidIds)),
                "sheet" or "contact" => WriteStill(
                    command,
                    path => CadPreview.WriteContactSheet(document.Document, path, solidIds: solidIds)),
                "silk" => WriteStill(
                    command,
                    path => CadSilkStill.WritePng(document.Document, path, ParseView(command), solidIds: solidIds)),
                "cycles" => RenderCycles(document, command, solidIds),
                _ => Fail(CadSessionActionIds.RenderStill, $"Unknown render engine '{engine}'.", "badEngine"),
            };
        }
        catch (Exception ex)
        {
            return Fail(CadSessionActionIds.RenderStill, ex.Message, "render");
        }
    }

    public static IReadOnlyCollection<Guid>? ResolveSolidIds(
        CadDocumentSession document,
        CadCommandDto command,
        bool defaultToSelection = false)
    {
        var target = (command.Realization ?? Prop(command, "target") ?? "").Trim().ToLowerInvariant();
        if (target is "document" or "all" or "scene")
            return null;

        var ids = CadObjectActions.Selection(document, command);
        if (target is "selection" or "selected")
        {
            if (ids.Count == 0)
                throw new InvalidOperationException("Select one or more objects to render.");
            return ids;
        }

        if (defaultToSelection && ids.Count > 0)
            return ids;
        return ids.Count > 0 && defaultToSelection ? ids : null;
    }

    public static CadCommandResultDto ImportDxf(CadDocumentSession document, CadCommandDto command)
    {
        if (string.IsNullOrWhiteSpace(command.Path) || !File.Exists(command.Path))
            return Fail(CadSessionActionIds.ImportDxf, "DXF path required / missing.", "badPath");

        var imported = DxfCadImporter.ImportFile(command.Path);
        document.ReplaceDocument(imported.Document);
        return Ok(
            CadSessionActionIds.ImportDxf,
            $"Imported {imported.WallCount} walls, {imported.SpaceCount} spaces, {imported.OpeningCount} openings.");
    }

    public static CadCommandResultDto ImportStl(CadDocumentSession document, CadCommandDto command) =>
        ImportMeshFile(CadSessionActionIds.ImportStl, document, command, path =>
        {
            var mesh = CadStlReader.Read(path);
            return [new CadNamedMesh(Path.GetFileNameWithoutExtension(path), mesh.Vertices, mesh.Indices)];
        });

    public static CadCommandResultDto ImportObj(CadDocumentSession document, CadCommandDto command) =>
        ImportMeshFile(CadSessionActionIds.ImportObj, document, command, CadObjReader.Read);

    public static CadCommandResultDto ImportStep(CadDocumentSession document, CadCommandDto command) =>
        ImportMeshFile(CadSessionActionIds.ImportStep, document, command, CadStepReader.Read);

    private static CadCommandResultDto ImportMeshFile(
        string actionId,
        CadDocumentSession document,
        CadCommandDto command,
        Func<string, IReadOnlyList<CadNamedMesh>> read)
    {
        if (string.IsNullOrWhiteSpace(command.Path) || !File.Exists(command.Path))
            return Fail(actionId, "Mesh path required / missing.", "badPath");

        var meshes = read(command.Path);
        if (meshes.Count == 0)
            return Fail(actionId, "File has no mesh.", "empty");

        var layerId = CadVec.EnsureDefaultLayer(document.Document);
        var added = 0;
        foreach (var mesh in meshes)
        {
            document.Document.Entities.Add(new CadEntity
            {
                Name = UniqueName(document.Document, mesh.Name),
                Kind = "mesh",
                MeshVertices = mesh.Vertices.Select(CadVec.From).ToList(),
                MeshIndices = mesh.Indices.ToList(),
                LayerId = layerId,
            });
            added++;
        }

        document.MarkDirty();
        return Ok(actionId, added == 1 ? "Imported 1 mesh." : $"Imported {added} meshes.");
    }

    private static string UniqueName(CadDocument document, string name)
    {
        var stem = string.IsNullOrWhiteSpace(name) ? "mesh" : name;
        var candidate = stem;
        var n = 2;
        while (document.Entities.Any(entity => string.Equals(entity.Name, candidate, StringComparison.OrdinalIgnoreCase)))
            candidate = stem + "-" + n++;
        return candidate;
    }

    public static CadCommandResultDto Measure(CadDocumentSession document)
    {
        var ids = document.SelectedIds.Count > 0
            ? document.SelectedIds.ToList()
            : document.SelectedId is { } selectedId ? [selectedId] : [];
        if (ids.Count == 0)
            return Fail(CadSessionActionIds.Measure, "Select one object to size, or two objects to measure.", "noSelection");

        var boxes = new List<(Guid Id, Vector3 Min, Vector3 Max, Vector3 Center)>();
        foreach (var entityId in ids)
        {
            if (TryBounds(document, entityId, out var box))
                boxes.Add(box);
        }

        if (boxes.Count == 0)
            return Fail(CadSessionActionIds.Measure, "Selection has no measurable geometry.", "noGeometry");

        if (boxes.Count == 1)
        {
            var size = boxes[0].Max - boxes[0].Min;
            return Ok(
                CadSessionActionIds.Measure,
                string.Create(
                    System.Globalization.CultureInfo.InvariantCulture,
                    $"Size {size.X:0.###} x {size.Y:0.###} x {size.Z:0.###} m."));
        }

        var distance = Vector3.Distance(boxes[0].Center, boxes[1].Center);
        return Ok(
            CadSessionActionIds.Measure,
            string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $"Center distance {distance:0.###} m between first and second selection."));
    }

    private static bool TryBounds(
        CadDocumentSession document,
        Guid entityId,
        out (Guid Id, Vector3 Min, Vector3 Max, Vector3 Center) box)
    {
        box = default;
        var entity = document.Document.Entities.FirstOrDefault(e => e.Id == entityId);
        if (entity is null)
            return false;
        var points = CadVec.EnumerateWorldPoints(entity).ToArray();
        if (points.Length == 0)
            return false;
        var min = points[0];
        var max = points[0];
        foreach (var p in points)
        {
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
        }

        box = (entityId, min, max, (min + max) * 0.5f);
        return true;
    }

    private static CadCommandResultDto WriteStill(CadCommandDto command, Action<string> write)
    {
        if (string.IsNullOrWhiteSpace(command.Path))
            return Fail(CadSessionActionIds.RenderStill, "path required.", "badPath");
        write(command.Path);
        return Ok(CadSessionActionIds.RenderStill, command.Path, [command.Path]);
    }

    private static CadCommandResultDto RenderCycles(
        CadDocumentSession document,
        CadCommandDto command,
        IReadOnlyCollection<Guid>? solidIds)
    {
        if (string.IsNullOrWhiteSpace(command.Path))
            return Fail(CadSessionActionIds.RenderStill, "path required.", "badPath");
        var written = CadCycles.RenderDocument(
            command.Path,
            document.Document,
            solidIds: solidIds,
            views: ParseCycleViews(command));
        return Ok(CadSessionActionIds.RenderStill, command.Path, written.ToArray());
    }

    private static IReadOnlyList<string>? ParseCycleViews(CadCommandDto command)
    {
        var name = (command.Mode ?? command.Prompt)?.Trim().ToLowerInvariant();
        return string.IsNullOrWhiteSpace(name) ? null : [name];
    }

    private static string? Prop(CadCommandDto command, string key) =>
        command.Properties is not null && command.Properties.TryGetValue(key, out var value) ? value : null;

    private static string? ViewName(string? value)
    {
        var name = value?.Trim().ToLowerInvariant();
        return name is "front" or "back" or "right" or "left" or "top" or "bottom" or "iso" ? name : null;
    }

    private static CadView? ParseView(CadCommandDto command)
    {
        var name = ViewName(command.Mode) ?? ViewName(command.Prompt) ?? ViewName(command.Kind);
        if (string.IsNullOrWhiteSpace(name))
            return null;
        return name switch
        {
            "front" => new CadView().Orbit(180f).Elevation(0f),
            "back" => new CadView().Orbit(0f).Elevation(0f),
            "right" => new CadView().Orbit(90f).Elevation(0f),
            "left" => new CadView().Orbit(-90f).Elevation(0f),
            "top" => new CadView().Orbit(0f).Elevation(89f),
            "bottom" => new CadView().Orbit(0f).Elevation(-89f),
            _ => new CadView(),
        };
    }

    private static CadCommandResultDto Write(string actionId, CadCommandDto command, Action<string> write)
    {
        if (string.IsNullOrWhiteSpace(command.Path))
            return Fail(actionId, "path required.", "badPath");
        write(command.Path);
        return Ok(actionId, command.Path, [command.Path]);
    }

    private static CadCommandResultDto Ok(string id, string message, string[]? paths = null) => new()
    {
        Ok = true,
        ActionId = id,
        Message = message,
        Paths = paths,
    };

    private static CadCommandResultDto Fail(string id, string message, string code) => new()
    {
        Ok = false,
        ActionId = id,
        Message = message,
        ErrorCode = code,
    };
}
