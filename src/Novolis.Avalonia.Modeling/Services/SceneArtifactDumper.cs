using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Threading;
using Novolis.Avalonia.Modeling.Session;
using Novolis.Avalonia.Modeling.Ui;
using Novolis.Math.Geometry;
using Novolis.Modeling;

namespace Novolis.Avalonia.Modeling.Services;

/// <summary>Writes inspectable SceneLab artifacts (viewport PNG, window PNG, scene JSON, mesh OBJ/stats, manifest).</summary>
public sealed class SceneArtifactDumper
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public SceneArtifactDumper(SceneSessionService session, string dataRoot, bool dataRootIsDumpsDirectory = false)
    {
        Session = session ?? throw new ArgumentNullException(nameof(session));
        DataRoot = string.IsNullOrWhiteSpace(dataRoot)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Novolis", "SceneLab")
            : dataRoot;
        DumpsDirectory = dataRootIsDumpsDirectory
            ? DataRoot
            : SceneViewportExporter.DumpsDirectory(DataRoot);
    }

    public SceneSessionService Session { get; }
    public string DataRoot { get; }
    public string DumpsDirectory { get; }
    public string ManifestPath => Path.Combine(DumpsDirectory, "last-artifact.json");

    public async Task<SceneArtifactResult> DumpAsync(
        string kind,
        Window? window,
        SceneViewportControl? viewport,
        CancellationToken cancellationToken = default)
    {
        kind = (kind ?? "all").Trim().ToLowerInvariant();
        Directory.CreateDirectory(DumpsDirectory);

        var result = new SceneArtifactResult
        {
            Kind = kind,
            CapturedAtUtc = DateTime.UtcNow.ToString("O"),
            DocumentPath = Session.DocumentPath,
            DocumentName = Session.Document.Name,
            NodeCount = Session.Document.Nodes.Count,
            ManifestPath = ManifestPath,
        };

        if (kind is "all" or "scene" or "dumpscene")
            result.ScenePath = DumpSceneCopy();

        if (kind is "all" or "mesh" or "dumpmesh")
        {
            var (obj, stats) = DumpMeshArtifacts();
            result.MeshObjPath = obj;
            result.MeshStatsPath = stats;
            FillMeshStats(result);
        }

        if (kind is "all" or "viewport" or "dumpviewport")
        {
            if (viewport is null)
                result.Notes = Append(result.Notes, "viewport control missing");
            else
            {
                var path = SceneViewportExporter.AllocatePath(DumpsDirectory, "viewport");
                var ok = await SceneViewportExporter.ExportViewportPngAsync(viewport, path, cancellationToken)
                    .ConfigureAwait(false);
                result.ViewportPngPath = ok ? path : null;
                if (!ok)
                    result.Notes = Append(result.Notes, "viewport png failed");
            }
        }

        if (kind is "all" or "window" or "dumpui" or "dumpwindow")
        {
            if (window is null)
                result.Notes = Append(result.Notes, "window missing");
            else
            {
                var path = SceneViewportExporter.AllocatePath(DumpsDirectory, "window");
                var ok = await Dispatcher.UIThread.InvokeAsync(() =>
                    SceneViewportExporter.ExportWindowPngAsync(window, viewport, path, cancellationToken));
                result.WindowPngPath = ok ? path : null;
                if (!ok)
                    result.Notes = Append(result.Notes, "window png failed");
            }
        }

        if (viewport is not null)
        {
            result.Backend = viewport.Backend.ToString();
            result.LastPresentMs = viewport.FrameMeter.LastMs;
            result.AvgPresentMs = viewport.FrameMeter.AvgMs;
            result.FpsEstimate = viewport.FrameMeter.Fps;
            result.ViewportError = viewport.LastError;
        }

        await File.WriteAllTextAsync(ManifestPath, JsonSerializer.Serialize(result, Json), cancellationToken)
            .ConfigureAwait(false);
        await File.WriteAllTextAsync(
                Path.Combine(DumpsDirectory, "last-document.path"),
                (Session.DocumentPath ?? "") + Environment.NewLine,
                cancellationToken)
            .ConfigureAwait(false);

        return result;
    }

    private string DumpSceneCopy()
    {
        var path = SceneViewportExporter.AllocatePath(DumpsDirectory, "scene", "nov3djson");
        if (!string.IsNullOrWhiteSpace(Session.DocumentPath) && File.Exists(Session.DocumentPath))
            File.Copy(Session.DocumentPath, path, overwrite: true);
        else
            SceneSerializer.Save(Session.Document, path);
        return path;
    }

    private (string? ObjPath, string StatsPath) DumpMeshArtifacts()
    {
        var statsPath = SceneViewportExporter.AllocatePath(DumpsDirectory, "mesh-stats", "json");
        var mesh = FindPrimaryMesh(Session.Document);
        if (mesh is null)
        {
            File.WriteAllText(statsPath, JsonSerializer.Serialize(new { error = "no mesh node" }, Json));
            return (null, statsPath);
        }

        var editable = MeshEditBake.ReadBakedOrTessellate(mesh);
        var objPath = SceneViewportExporter.AllocatePath(DumpsDirectory, "mesh", "obj");
        WavefrontObjWriter.Write(objPath, editable, mesh.Name);

        var stats = new
        {
            meshId = mesh.Id,
            name = mesh.Name,
            vertexCount = editable.VertexCount,
            triangleCount = editable.TriangleCount,
            indexCount = editable.Indices.Count,
            baked = mesh.Vertices is { Length: > 0 },
        };
        File.WriteAllText(statsPath, JsonSerializer.Serialize(stats, Json));
        return (objPath, statsPath);
    }

    private void FillMeshStats(SceneArtifactResult result)
    {
        var mesh = FindPrimaryMesh(Session.Document);
        if (mesh is null)
            return;
        var editable = MeshEditBake.ReadBakedOrTessellate(mesh);
        result.VertexCount = editable.VertexCount;
        result.TriangleCount = editable.TriangleCount;
        result.MeshName = mesh.Name;
    }

    private static MeshNode? FindPrimaryMesh(SceneDocument document)
    {
        if (document.SelectionId is { } sel && document.Find(sel) is MeshNode selected)
            return selected;
        return document.Nodes.OfType<MeshNode>().FirstOrDefault();
    }

    private static string Append(string? existing, string note) =>
        string.IsNullOrWhiteSpace(existing) ? note : existing + "; " + note;
}
