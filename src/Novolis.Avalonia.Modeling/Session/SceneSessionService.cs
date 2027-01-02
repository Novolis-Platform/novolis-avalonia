using System.Globalization;
using System.Numerics;
using System.Text.Json;
using Novolis.Agent.Core;
using Novolis.Agent.Surface;
using Novolis.Avalonia.Modeling.Services;
using Novolis.Math.Geometry;
using Novolis.Modeling;
using RenderScene = Novolis.Rendering.Scene.Scene;

namespace Novolis.Avalonia.Modeling.Session;

/// <summary>Scene mutations for UI and agent transports.</summary>
public sealed class SceneSessionService : ISceneSession
{
    private readonly SceneEvaluator _evaluator = new();
    private SceneDocument _document;
    private string? _path;
    private AgentLastAction? _lastAction;
    private bool _subscribed;

    public SceneSessionService(SceneDocument? document = null)
    {
        _document = document ?? SceneDocument.CreateEmpty();
        _evaluator.Bind(_document);
        Definition = SceneSessionContract.Definition;
    }

    public AgentSurfaceDefinition Definition { get; }
    public string AppId { get; set; } = "avalonia-3d";
    public SceneDocument Document => _document;
    public SceneEvaluator Evaluator => _evaluator;
    public string? DocumentPath => _path;

    public void RememberPath(string? path) => _path = path;
    public float CurrentTime { get; private set; }

    /// <summary>Maps the current evaluated document to a path-trace authoring scene.</summary>
    public RenderScene ToTraceScene() => SceneDocumentRenderingBridge.ToScene(Evaluator.Cache);
    public int Revision { get; private set; }

    /// <summary>Shaded render preview settings (ambient, exposure, clear). Runtime only.</summary>
    public SceneRenderSettings RenderSettings { get; } = new();

    public event Action? DocumentChanged;

    /// <summary>Reason passed to the last <see cref="DocumentChanged"/> raise.</summary>
    public string LastChangeReason { get; private set; } = "";
#pragma warning disable CS0067 // Scene editing has no decision gate to raise; kept for IAgentHost compliance.
    public event Action<AgentDecisionEvent>? Decision;
#pragma warning restore CS0067
    public event Action<AgentChangedEvent>? Changed;
    public event Action<AgentActionResultEvent>? ActionResult;
    /// <summary>Raised when dump/dumpall/dumpviewport/… is requested. Host should capture UI artifacts.</summary>
    public event Action<string>? DumpArtifactsRequested;
    /// <summary>Raised on Fit — hosts should frame the viewport camera.</summary>
    public event Action? FitRequested;
    /// <summary>Raised when the active camera should drive viewport look-through.</summary>
    public event Action? LookThroughRequested;
    /// <summary>Raised to open the shaded render window (host UI).</summary>
    public event Action? OpenShadeRenderRequested;
    /// <summary>Raised to save shaded render PNG; arg is optional path.</summary>
    public event Action<string?>? SaveRenderPngRequested;
    /// <summary>Raised to export the timeline as MP4. Arg is path|fps.</summary>
    public event Action<string>? ExportVideoRequested;

    public AgentHello Hello() => Definition.BuildHello(AppId);

    public AgentSnapshot Snapshot() => Snapshot(includeDocument: true);

    public AgentSnapshot Snapshot(bool includeDocument) => new()
    {
        DocumentName = _document.Name,
        NodeCount = _document.Nodes.Count,
        SelectionId = _document.SelectionId?.ToString(),
        ActiveCameraId = _document.ActiveCameraId?.ToString(),
        LastAction = _lastAction,
        Document = includeDocument ? _document : null,
        Actions = Actions().Actions,
        StateRevision = Revision,
    };

    public bool IsTimeTick =>
        string.Equals(LastChangeReason, "settime", StringComparison.Ordinal)
        || string.Equals(LastChangeReason, "setactivecamera", StringComparison.Ordinal);

    public void NotifyChanged(string reason) => RaiseChanged(reason);

    public void RequestLookThrough() => LookThroughRequested?.Invoke();

    public void CommitTime(float time)
    {
        CurrentTime = time;
        InvalidateAfterTime();
        RaiseChanged("settime");
    }

    public AgentActionsResponse Actions() => Definition.BuildActions(a =>
    {
        if (a.Id is SceneSessionActionIds.Delete or SceneSessionActionIds.SetLight or SceneSessionActionIds.SetTransform)
        {
            if (_document.SelectionId is null)
            {
                a.Enabled = false;
                a.DisabledReason = "noSelection";
            }
        }

        return a;
    });

    public AgentCommandResult Execute(AgentCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        var id = (command.ActionId ?? "").Trim().ToLowerInvariant();
        AgentCommandResult result;
        try
        {
            result = id switch
            {
                SceneSessionActionIds.New => DoNew(),
                SceneSessionActionIds.Open => DoOpen(command),
                SceneSessionActionIds.Save => DoSave(command),
                SceneSessionActionIds.ImportMesh => DoImportMesh(command),
                SceneSessionActionIds.ImportTriangles => DoImportTriangles(command),
                SceneSessionActionIds.DescribeScene => DoDescribeScene(),
                SceneSessionActionIds.GroundPhrase => DoGroundPhrase(command),
                SceneSessionActionIds.SetSceneProps => DoSetSceneProps(command),
                SceneSessionActionIds.Select => DoSelect(command),
                SceneSessionActionIds.Delete => DoDelete(),
                SceneSessionActionIds.SetVisible => DoSetVisible(command),
                SceneSessionActionIds.Rename => DoRename(command),
                SceneSessionActionIds.Reparent => DoReparent(command),
                SceneSessionActionIds.Isolate => DoIsolate(command),
                SceneSessionActionIds.ShowAll => DoShowAll(),
                SceneSessionActionIds.AddGroup => DoAddGroup(command),
                SceneSessionActionIds.Fit => DoFit(),
                SceneSessionActionIds.AddLight => DoAddLight(command),
                SceneSessionActionIds.AddCamera => DoAddCamera(command),
                SceneSessionActionIds.AddMesh => DoAddMesh(command),
                SceneSessionActionIds.AddMaterial => DoAddMaterial(command),
                SceneSessionActionIds.AddGenerator => DoAddGenerator(command),
                SceneSessionActionIds.AddBoole => DoAddBoole(command),
                SceneSessionActionIds.SetBoole => DoSetBoole(command),
                SceneSessionActionIds.AddModifier => DoAddModifier(command),
                SceneSessionActionIds.SetLight => DoSetLight(command),
                SceneSessionActionIds.SetTransform => DoSetTransform(command),
                SceneSessionActionIds.SetKeyframe => DoSetKeyframe(command),
                SceneSessionActionIds.SetTime => DoSetTime(command),
                SceneSessionActionIds.SetActiveCamera => DoSetActiveCamera(command),
                SceneSessionActionIds.MatchViewport => DoMatchViewport(command),
                SceneSessionActionIds.SetMeshMaterial => DoSetMeshMaterial(command),
                SceneSessionActionIds.EnsureStudioLights => DoEnsureStudioLights(),
                SceneSessionActionIds.OpenShadeRender => DoOpenShadeRender(command),
                SceneSessionActionIds.SaveRenderPng => DoSaveRenderPng(command),
                SceneSessionActionIds.SetEditMode => DoSetEditMode(command),
                SceneSessionActionIds.SetDisplayMode => DoSetDisplayMode(command),
                SceneSessionActionIds.MakeEditable => DoMakeEditable(command),
                SceneSessionActionIds.SelectComponents => DoSelectComponents(command),
                SceneSessionActionIds.MoveSelection => DoMoveSelection(command),
                SceneSessionActionIds.MeshEdit => DoMeshEdit(command),
                SceneSessionActionIds.Dump or SceneSessionActionIds.DumpAll => DoDump("all", command),
                SceneSessionActionIds.DumpViewport => DoDump("viewport", command),
                SceneSessionActionIds.DumpScene => DoDump("scene", command),
                SceneSessionActionIds.DumpMesh => DoDump("mesh", command),
                SceneSessionActionIds.DumpWindow => DoDump("window", command),
                SceneSessionActionIds.AddEffector => DoAddEffector(command),
                SceneSessionActionIds.SetEffector => DoSetEffector(command),
                SceneSessionActionIds.AddSpline => DoAddSpline(command),
                SceneSessionActionIds.AddEmitter => DoAddEmitter(command),
                SceneSessionActionIds.SetEmitter => DoSetEmitter(command),
                SceneSessionActionIds.SetSpline => DoSetSpline(command),
                SceneSessionActionIds.SetFollow => DoSetFollow(command),
                SceneSessionActionIds.ExportVideo => DoExportVideo(command),
                _ => Fail(id, $"Unknown action '{command.ActionId}'.", "unknownAction"),
            };
        }
        catch (Exception ex)
        {
            result = Fail(id, ex.Message, "exception");
        }

        _lastAction = new AgentLastAction
        {
            ActionId = result.ActionId ?? id,
            Ok = result.Ok,
            Message = result.Message ?? "",
            ErrorCode = result.ErrorCode,
        };
        if (_subscribed)
            ActionResult?.Invoke(new AgentActionResultEvent
            {
                Ok = result.Ok,
                ActionId = result.ActionId ?? "",
                Message = result.Message ?? "",
            });
        return result;
    }

    /// <summary>Scene editing has no decision gate; always succeeds as a no-op.</summary>
    public AgentCommandResult Continue() => Ok("continue", "No decision gate to release.");

    public void Subscribe() => _subscribed = true;

    public void ReplaceDocument(SceneDocument document, string? path = null)
    {
        _document = document ?? throw new ArgumentNullException(nameof(document));
        _document.InvalidateLookups();
        _path = path;
        CurrentTime = 0;
        _evaluator.Bind(_document);
        RaiseChanged("replace");
    }

    /// <summary>Installs a document whose evaluator was already warmed off the UI thread.</summary>
    public void ReplacePrepared(SceneDocument document, string? path, SceneEvaluator prepared)
    {
        _document = document ?? throw new ArgumentNullException(nameof(document));
        ArgumentNullException.ThrowIfNull(prepared);
        _document.InvalidateLookups();
        _path = path;
        CurrentTime = 0;
        _evaluator.Adopt(prepared);
        RaiseChanged("replace");
    }

    private AgentCommandResult DoFit()
    {
        FitRequested?.Invoke();
        return Ok(SceneSessionActionIds.Fit, "Fit.");
    }

    private AgentCommandResult DoDump(string kind, AgentCommand command)
    {
        // Optional Path overrides host dump root when the UI handler reads command.Path.
        DumpArtifactsRequested?.Invoke(string.IsNullOrWhiteSpace(command.Path) ? kind : $"{kind}|{command.Path}");
        return Ok(command.ActionId ?? kind, $"Dump '{kind}' requested.");
    }

    private AgentCommandResult DoNew()
    {
        ReplaceDocument(SceneDocument.CreateEmpty());
        return Ok(SceneSessionActionIds.New, "New scene.");
    }

    private AgentCommandResult DoOpen(AgentCommand command)
    {
        if (string.IsNullOrWhiteSpace(command.Path))
            return Fail(SceneSessionActionIds.Open, "path required.", "badPath");
        var doc = SceneSerializer.Load(command.Path);
        ReplaceDocument(doc, command.Path);
        FitRequested?.Invoke();
        return Ok(SceneSessionActionIds.Open, $"Opened {Path.GetFileName(command.Path)}.");
    }

    private AgentCommandResult DoSave(AgentCommand command)
    {
        var path = command.Path ?? _path;
        if (string.IsNullOrWhiteSpace(path))
            return Fail(SceneSessionActionIds.Save, "path required.", "badPath");
        SceneSerializer.Save(_document, path);
        _path = path;
        RaiseChanged("save");
        return Ok(SceneSessionActionIds.Save, $"Saved {Path.GetFileName(path)}.");
    }

    private AgentCommandResult DoImportMesh(AgentCommand command)
    {
        if (string.IsNullOrWhiteSpace(command.Path))
            return Fail(SceneSessionActionIds.ImportMesh, "path required.", "badPath");
        if (!File.Exists(command.Path))
            return Fail(SceneSessionActionIds.ImportMesh, "file not found.", "missingFile");

        EditableMesh editable;
        try
        {
            editable = AssimpMeshImporter.ImportEditable(command.Path, new MeshImportOptions
            {
                TargetLengthMeters = command.Distance is > 0f ? command.Distance : null,
                CenterAtOrigin = true,
                LongestAxisToPositiveZ = command.Distance is > 0f,
                PreTransformVertices = true,
            });
        }
        catch (Exception ex)
        {
            return Fail(SceneSessionActionIds.ImportMesh, ex.Message, "importFailed");
        }

        var name = string.IsNullOrWhiteSpace(command.Name)
            ? Path.GetFileNameWithoutExtension(command.Path)
            : command.Name!;
        var mesh = new MeshNode
        {
            Name = name,
            ParentId = ResolveParent(command.ParentId),
            Primitive = MeshPrimitiveKind.Box,
            Transform = new SceneTransform
            {
                Position = [command.X ?? 0f, command.Y ?? 0f, command.Z ?? 0f],
            },
        };
        MeshEditBake.WriteBaked(mesh, editable);
        _document.Nodes.Add(mesh);
        _document.SelectionId = mesh.Id;
        _evaluator.NotifyNodeChanged(mesh);
        RaiseChanged("importmesh");
        return Ok(
            SceneSessionActionIds.ImportMesh,
            $"Imported {name} ({editable.VertexCount} verts / {editable.TriangleCount} tris).",
            mesh.Id.ToString());
    }

    private AgentCommandResult DoImportTriangles(AgentCommand command)
    {
        if (!TryResolveTriangleSoup(command, out var verts, out var indices, out var nameHint, out var error))
            return Fail(SceneSessionActionIds.ImportTriangles, error, "badSoup");

        EditableMesh editable;
        try
        {
            var positions = new Vector3[verts.Length / 3];
            for (var i = 0; i < positions.Length; i++)
                positions[i] = new Vector3(verts[i * 3], verts[i * 3 + 1], verts[i * 3 + 2]);
            editable = new EditableMesh(positions, indices);
            FrameEditableMesh(editable, command.Distance is > 0f ? command.Distance : null);
        }
        catch (Exception ex)
        {
            return Fail(SceneSessionActionIds.ImportTriangles, ex.Message, "importFailed");
        }

        var name = string.IsNullOrWhiteSpace(command.Name)
            ? (string.IsNullOrWhiteSpace(nameHint) ? "Triangles" : nameHint!)
            : command.Name!;
        var mesh = new MeshNode
        {
            Name = name,
            ParentId = ResolveParent(command.ParentId),
            Primitive = MeshPrimitiveKind.Box,
            Transform = new SceneTransform
            {
                Position = [command.X ?? 0f, command.Y ?? 0f, command.Z ?? 0f],
            },
        };
        MeshEditBake.WriteBaked(mesh, editable);
        _document.Nodes.Add(mesh);
        _document.SelectionId = mesh.Id;
        _evaluator.NotifyNodeChanged(mesh);
        RaiseChanged("importtriangles");
        return Ok(
            SceneSessionActionIds.ImportTriangles,
            $"Imported {name} ({editable.VertexCount} verts / {editable.TriangleCount} tris).",
            mesh.Id.ToString());
    }

    private AgentCommandResult DoDescribeScene()
    {
        var byKind = _document.Nodes
            .GroupBy(NodeKindLabel)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);

        string? selectionName = null;
        if (_document.SelectionId is { } sid && _document.Find(sid) is { } sel)
            selectionName = sel.Name;

        string? cameraName = null;
        if (_document.ActiveCameraId is { } cid && _document.Find(cid) is { } cam)
            cameraName = cam.Name;

        var roots = _document.Roots()
            .Select(n => new { id = n.Id.ToString(), name = n.Name, kind = NodeKindLabel(n) })
            .ToList();

        var nodes = _document.Nodes
            .Select(n => new
            {
                id = n.Id.ToString(),
                name = n.Name,
                kind = NodeKindLabel(n),
                parentId = n.ParentId?.ToString(),
            })
            .ToList();

        var payload = new
        {
            name = _document.Name,
            unitScaleMeters = _document.UnitScaleMeters,
            nodeCount = _document.Nodes.Count,
            duration = _document.Duration,
            trackCount = _document.Tracks?.Count ?? 0,
            countsByKind = byKind,
            selectionId = _document.SelectionId?.ToString(),
            selectionName,
            activeCameraId = _document.ActiveCameraId?.ToString(),
            activeCameraName = cameraName,
            properties = _document.Properties ?? new Dictionary<string, string>(),
            roots,
            nodes,
            path = _path,
        };

        var json = JsonSerializer.Serialize(payload);
        return Ok(SceneSessionActionIds.DescribeScene, json);
    }

    private AgentCommandResult DoGroundPhrase(AgentCommand command)
    {
        var phrase = command.Phrase ?? command.Get("phrase");
        if (string.IsNullOrWhiteSpace(phrase))
            return Fail(SceneSessionActionIds.GroundPhrase, "phrase required.", "badPhrase");

        var needle = phrase.Trim();
        var hits = _document.Nodes
            .Select(n =>
            {
                var idStr = n.Id.ToString();
                var score = RankPhrase(needle, n.Name, idStr);
                return score <= 0
                    ? null
                    : new { id = idStr, name = n.Name, kind = NodeKindLabel(n), score };
            })
            .Where(h => h is not null)
            .Select(h => h!)
            .OrderByDescending(h => h.score)
            .ThenBy(h => h.name, StringComparer.OrdinalIgnoreCase)
            .Take(12)
            .ToList();

        var select = true;
        if (command.Select is bool typedSelect)
            select = typedSelect;
        else if (command.TryGetBool("select", out var selectFlag))
            select = selectFlag;

        string? bestId = null;
        if (hits.Count > 0)
        {
            bestId = hits[0].id;
            if (select && Guid.TryParse(bestId, out var gid))
            {
                _document.SelectionId = gid;
                RaiseChanged("groundphrase");
            }
        }

        var payload = new
        {
            phrase = needle,
            hitCount = hits.Count,
            selected = select && bestId is not null,
            hits,
        };
        return Ok(SceneSessionActionIds.GroundPhrase, JsonSerializer.Serialize(payload), bestId);
    }

    private AgentCommandResult DoSetSceneProps(AgentCommand command)
    {
        var key = command.Key ?? command.Get("key");
        if (string.IsNullOrWhiteSpace(key))
            return Fail(SceneSessionActionIds.SetSceneProps, "key required.", "badKey");

        var value = command.Value ?? command.Get("value");
        _document.Properties ??= new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrEmpty(value))
        {
            _document.Properties.Remove(key);
            if (_document.Properties.Count == 0)
                _document.Properties = null;
            RaiseChanged("setsceneprops");
            return Ok(SceneSessionActionIds.SetSceneProps, $"Cleared property '{key}'.");
        }

        _document.Properties[key] = value;
        RaiseChanged("setsceneprops");
        return Ok(SceneSessionActionIds.SetSceneProps, $"Set property '{key}'.");
    }

    private AgentCommandResult DoSelect(AgentCommand command)
    {
        if (string.IsNullOrWhiteSpace(command.NodeId))
        {
            _document.SelectionId = null;
            RaiseChanged("select");
            return Ok(SceneSessionActionIds.Select, "Cleared selection.");
        }

        if (!Guid.TryParse(command.NodeId, out var id) || _document.Find(id) is not { } found)
            return Fail(SceneSessionActionIds.Select, "Unknown node.", "badNode");
        _document.SelectionId = found.Id;
        RaiseChanged("select");
        return Ok(SceneSessionActionIds.Select, $"Selected {found.Id}.");
    }

    private AgentCommandResult DoDelete()
    {
        if (_document.SelectionId is not { } id)
            return Fail(SceneSessionActionIds.Delete, "Nothing selected.", "noSelection");
        if (_document.Find(id) is { } found && IsStageInternal(found))
            return Fail(SceneSessionActionIds.Delete, "Linked model parts stay in the CAD file. Delete the model to unlink it.", "readOnly");
        if (_document.IsStage && _document.FindModel(id) is { } model)
        {
            foreach (var entityId in model.EntityIds.ToList())
            {
                var node = _document.Find(entityId);
                if (node is not null)
                    _document.Nodes.Remove(node);
            }

            if (_document.Find(model.GroupId) is { } group)
                _document.Nodes.Remove(group);
            _document.Models?.Remove(model);
            _document.SelectionId = null;
            _evaluator.InvalidateAll();
            RaiseChanged("delete");
            return Ok(SceneSessionActionIds.Delete, "Deleted " + model.Name + ".");
        }

        if (!_document.TryRemove(id))
            return Fail(SceneSessionActionIds.Delete, "Not found.", "badNode");
        _evaluator.InvalidateAll();
        RaiseChanged("delete");
        return Ok(SceneSessionActionIds.Delete, "Deleted.");
    }

    private AgentCommandResult DoSetVisible(AgentCommand command)
    {
        if (!TryResolveNode(command, out var node, out var fail))
            return fail!;
        node = ResolveStagePlacement(node);

        var raw = Param(command, "visible");
        var visible = string.IsNullOrWhiteSpace(raw) ? !node.Visible : ParseFlag(raw);
        node.Visible = visible;
        _evaluator.InvalidateAll();
        RaiseChanged("setvisible");
        return Ok(SceneSessionActionIds.SetVisible, visible ? $"Shown {node.Name}." : $"Hidden {node.Name}.", node.Id.ToString());
    }

    private AgentCommandResult DoRename(AgentCommand command)
    {
        if (!TryResolveNode(command, out var node, out var fail))
            return fail!;
        if (IsStageInternal(node))
            return Fail(SceneSessionActionIds.Rename, "Linked model parts are read-only. Rename the model or edit the CAD file.", "readOnly");
        var name = command.Name ?? Param(command, "name");
        if (string.IsNullOrWhiteSpace(name))
            return Fail(SceneSessionActionIds.Rename, "name required.", "badName");
        node.Name = name.Trim();
        RaiseChanged("rename");
        return Ok(SceneSessionActionIds.Rename, $"Renamed to {node.Name}.", node.Id.ToString());
    }

    private AgentCommandResult DoReparent(AgentCommand command)
    {
        if (!TryResolveNode(command, out var node, out var fail))
            return fail!;
        if (IsStageInternal(node))
            return Fail(SceneSessionActionIds.Reparent, "Linked model parts stay inside the model.", "readOnly");

        Guid? parentId = null;
        var rawParent = command.ParentId ?? Param(command, "parentId");
        if (!string.IsNullOrWhiteSpace(rawParent))
        {
            if (!Guid.TryParse(rawParent, out var parsed) || _document.Find(parsed) is null)
                return Fail(SceneSessionActionIds.Reparent, "Unknown parent.", "badParent");
            parentId = parsed;
        }

        if (parentId == node.Id || IsDescendant(parentId, node.Id))
            return Fail(SceneSessionActionIds.Reparent, "Cannot parent a node under itself.", "cycle");

        node.ParentId = parentId ?? _document.Roots().OfType<GroupNode>().FirstOrDefault()?.Id;
        _evaluator.InvalidateAll();
        RaiseChanged("reparent");
        return Ok(SceneSessionActionIds.Reparent, $"Moved {node.Name}.", node.Id.ToString());
    }

    private AgentCommandResult DoIsolate(AgentCommand command)
    {
        if (!TryResolveNode(command, out var node, out var fail))
            return fail!;

        var keep = new HashSet<Guid> { node.Id };
        CollectDescendants(node.Id, keep);
        CollectAncestors(node, keep);
        foreach (var candidate in _document.Nodes)
        {
            if (candidate is LightNode or CameraNode)
                continue;
            candidate.Visible = keep.Contains(candidate.Id);
        }

        _evaluator.InvalidateAll();
        RaiseChanged("isolate");
        return Ok(SceneSessionActionIds.Isolate, $"Isolated {node.Name}.", node.Id.ToString());
    }

    private AgentCommandResult DoShowAll()
    {
        foreach (var node in _document.Nodes)
            node.Visible = true;
        _evaluator.InvalidateAll();
        RaiseChanged("showall");
        return Ok(SceneSessionActionIds.ShowAll, "Shown all.");
    }

    private AgentCommandResult DoAddGroup(AgentCommand command)
    {
        var parent = ResolveParent(command.ParentId);
        var group = new GroupNode
        {
            Name = string.IsNullOrWhiteSpace(command.Name) ? "Group" : command.Name.Trim(),
            ParentId = parent,
        };
        _document.Nodes.Add(group);
        if (_document.SelectionId is { } selected && _document.Find(selected) is { } node && node.Id != group.Id)
            node.ParentId = group.Id;
        _document.SelectionId = group.Id;
        _evaluator.InvalidateAll();
        RaiseChanged("addgroup");
        return Ok(SceneSessionActionIds.AddGroup, $"Added {group.Name}.", group.Id.ToString());
    }

    private bool TryResolveNode(AgentCommand command, out SceneNode node, out AgentCommandResult? fail)
    {
        node = null!;
        fail = null;
        Guid? id = null;
        if (!string.IsNullOrWhiteSpace(command.NodeId) && Guid.TryParse(command.NodeId, out var parsed))
            id = parsed;
        else
            id = _document.SelectionId;

        if (id is not { } nodeId || _document.Find(nodeId) is not { } found)
        {
            fail = Fail(command.ActionId ?? "", "Unknown node.", "badNode");
            return false;
        }

        node = found;
        return true;
    }

    private bool IsStageInternal(SceneNode node)
    {
        if (!_document.IsStage)
            return false;
        if (node is EmitterNode)
            return false;
        var model = _document.FindModelForNode(node.Id);
        return model is not null && node.Id != model.GroupId;
    }

    private SceneNode ResolveStagePlacement(SceneNode node)
    {
        if (!_document.IsStage)
            return node;
        if (node is EmitterNode)
            return node;
        var model = _document.FindModel(node.Id) ?? _document.FindModelForNode(node.Id);
        return model is not null && _document.Find(model.GroupId) is { } group ? group : node;
    }

    private static string? Param(AgentCommand command, string key) =>
        command.Params.TryGetValue(key, out var value) ? value : null;

    private static bool ParseFlag(string raw) =>
        raw.Equals("1", StringComparison.OrdinalIgnoreCase)
        || raw.Equals("true", StringComparison.OrdinalIgnoreCase)
        || raw.Equals("yes", StringComparison.OrdinalIgnoreCase)
        || raw.Equals("on", StringComparison.OrdinalIgnoreCase);

    private bool IsDescendant(Guid? candidate, Guid ancestor)
    {
        var current = candidate;
        for (var guard = 0; current is { } id && guard < 64; guard++)
        {
            if (id == ancestor)
                return true;
            current = _document.Find(id)?.ParentId;
        }

        return false;
    }

    private void CollectDescendants(Guid id, HashSet<Guid> into)
    {
        foreach (var child in _document.ChildrenOf(id))
        {
            if (into.Add(child.Id))
                CollectDescendants(child.Id, into);
        }
    }

    private void CollectAncestors(SceneNode node, HashSet<Guid> into)
    {
        var current = node.ParentId;
        for (var guard = 0; current is { } id && guard < 64; guard++)
        {
            into.Add(id);
            current = _document.Find(id)?.ParentId;
        }
    }

    private AgentCommandResult DoAddLight(AgentCommand command)
    {
        var kind = ParseLightKind(command.LightKind);
        var parent = ResolveParent(command.ParentId);
        var light = new LightNode
        {
            Name = string.IsNullOrWhiteSpace(command.Name) ? $"{kind} Light" : command.Name!,
            ParentId = parent,
            LightKind = kind,
            Intensity = command.Intensity ?? 1.5f,
            Transform = new SceneTransform
            {
                Position =
                [
                    command.X ?? 2f,
                    command.Y ?? 3f,
                    command.Z ?? 2f,
                ],
            },
        };
        _document.Nodes.Add(light);
        _document.SelectionId = light.Id;
        _evaluator.NotifyNodeChanged(light);
        RaiseChanged("addlight");
        return Ok(SceneSessionActionIds.AddLight, $"Added {kind}.", light.Id.ToString());
    }

    private AgentCommandResult DoAddCamera(AgentCommand command)
    {
        var cam = new CameraNode
        {
            Name = string.IsNullOrWhiteSpace(command.Name) ? "Camera" : command.Name!,
            ParentId = ResolveParent(command.ParentId),
            Transform = new SceneTransform
            {
                Position = [command.X ?? 4f, command.Y ?? 3f, command.Z ?? 6f],
            },
        };
        _document.Nodes.Add(cam);
        _document.ActiveCameraId ??= cam.Id;
        _document.SelectionId = cam.Id;
        _evaluator.NotifyNodeChanged(cam);
        RaiseChanged("addcamera");
        return Ok(SceneSessionActionIds.AddCamera, "Added camera.", cam.Id.ToString());
    }

    private AgentCommandResult DoAddMesh(AgentCommand command)
    {
        var primitive = Enum.TryParse<MeshPrimitiveKind>(command.Primitive, ignoreCase: true, out var p)
            ? p
            : MeshPrimitiveKind.Box;
        var mesh = new MeshNode
        {
            Name = string.IsNullOrWhiteSpace(command.Name) ? primitive.ToString() : command.Name!,
            ParentId = ResolveParent(command.ParentId),
            Primitive = primitive,
            Segments = command.Segments ?? 16,
            Transform = new SceneTransform
            {
                Position = [command.X ?? 0f, command.Y ?? 0.5f, command.Z ?? 0f],
            },
        };
        _document.Nodes.Add(mesh);
        _document.SelectionId = mesh.Id;
        _evaluator.NotifyNodeChanged(mesh);
        RaiseChanged("addmesh");
        return Ok(SceneSessionActionIds.AddMesh, $"Added {primitive}.", mesh.Id.ToString());
    }

    private AgentCommandResult DoAddMaterial(AgentCommand command)
    {
        var mat = new MaterialNode
        {
            Name = string.IsNullOrWhiteSpace(command.Name) ? "Material" : command.Name!,
            ParentId = ResolveParent(command.ParentId),
        };
        if (!string.IsNullOrWhiteSpace(command.MaterialColor)
            && command.MaterialColor!.StartsWith('#')
            && command.MaterialColor.Length >= 7)
        {
            mat.Color =
            [
                Convert.ToInt32(command.MaterialColor[1..3], 16) / 255f,
                Convert.ToInt32(command.MaterialColor[3..5], 16) / 255f,
                Convert.ToInt32(command.MaterialColor[5..7], 16) / 255f,
            ];
        }

        _document.Nodes.Add(mat);
        _document.SelectionId = mat.Id;
        _evaluator.NotifyNodeChanged(mat);
        RaiseChanged("addmaterial");
        return Ok(SceneSessionActionIds.AddMaterial, "Added material.", mat.Id.ToString());
    }

    private AgentCommandResult DoAddGenerator(AgentCommand command)
    {
        var kind = Enum.TryParse<GeneratorKind>(command.GeneratorKind, ignoreCase: true, out var g)
            ? g
            : GeneratorKind.Cloner;
        if (kind == GeneratorKind.Boole)
            return DoAddBoole(command);

        Guid? sourceId = null;
        if (!string.IsNullOrWhiteSpace(command.SourceId) && Guid.TryParse(command.SourceId, out var sid))
            sourceId = sid;
        else if (_document.SelectionId is { } sel && _document.Find(sel) is MeshNode)
            sourceId = sel;

        var gen = new GeneratorNode
        {
            Name = kind == GeneratorKind.Cloner ? "Array" : kind.ToString(),
            ParentId = ResolveParent(command.ParentId),
            Generator = kind,
            SourceId = sourceId,
            Count = command.Count ?? 3,
            Axis = command.Axis ?? "x",
        };
        _document.Nodes.Add(gen);
        _document.SelectionId = gen.Id;
        _evaluator.InvalidateMesh();
        RaiseChanged("addgenerator");
        return Ok(SceneSessionActionIds.AddGenerator, $"Added {kind}.", gen.Id.ToString());
    }

    private AgentCommandResult DoAddBoole(AgentCommand command)
    {
        Guid? targetId = ParseGuid(command.TargetId) ?? ParseGuid(command.SourceId);
        Guid? cutterId = ParseGuid(command.CutterId);
        if (targetId is null && _document.SelectionId is { } sel && _document.Find(sel) is MeshNode)
            targetId = sel;
        if (cutterId is null)
        {
            cutterId = _document.Nodes.OfType<MeshNode>()
                .Select(m => m.Id)
                .FirstOrDefault(id => id != targetId);
            if (cutterId == Guid.Empty)
                cutterId = null;
        }

        var booleanKind = Enum.TryParse<BooleanKind>(command.BooleanKind, ignoreCase: true, out var bk)
            ? bk
            : BooleanKind.Difference;

        var gen = new GeneratorNode
        {
            Name = $"Boolean {booleanKind}",
            ParentId = ResolveParent(command.ParentId),
            Generator = GeneratorKind.Boole,
            TargetId = targetId,
            CutterId = cutterId,
            SourceId = targetId,
            BooleanKind = booleanKind,
        };
        _document.Nodes.Add(gen);
        _document.SelectionId = gen.Id;
        _evaluator.InvalidateMesh();
        RaiseChanged("addboole");
        return Ok(SceneSessionActionIds.AddBoole, $"Added Boolean {booleanKind}.", gen.Id.ToString());
    }

    private AgentCommandResult DoSetBoole(AgentCommand command)
    {
        if (!TryGetSelectedOrNode(command.NodeId, out var node) || node is not GeneratorNode { Generator: GeneratorKind.Boole } gen)
            return Fail(SceneSessionActionIds.SetBoole, "Select a Boolean generator.", "badNode");
        if (!string.IsNullOrWhiteSpace(command.BooleanKind)
            && Enum.TryParse<BooleanKind>(command.BooleanKind, ignoreCase: true, out var bk))
            gen.BooleanKind = bk;
        if (ParseGuid(command.TargetId) is { } tid)
            gen.TargetId = tid;
        if (ParseGuid(command.CutterId) is { } cid)
            gen.CutterId = cid;
        _evaluator.InvalidateMesh();
        RaiseChanged("setboole");
        return Ok(SceneSessionActionIds.SetBoole, "Boolean updated.", gen.Id.ToString());
    }

    private AgentCommandResult DoAddModifier(AgentCommand command)
    {
        var kind = Enum.TryParse<ModifierKind>(command.ModifierKind, ignoreCase: true, out var m)
            ? m
            : ModifierKind.Weld;
        Guid? inputId = ParseGuid(command.InputId);
        if (inputId is null && _document.SelectionId is { } sel)
            inputId = sel;

        var mod = new ModifierNode
        {
            Name = kind.ToString(),
            ParentId = ResolveParent(command.ParentId),
            Modifier = kind,
            InputId = inputId,
            Distance = command.Distance ?? (kind is ModifierKind.Extrude or ModifierKind.Bevel ? 0.2f : 0.001f),
            Levels = command.Count ?? 1,
        };
        _document.Nodes.Add(mod);
        _document.SelectionId = mod.Id;
        _evaluator.InvalidateMesh();
        RaiseChanged("addmodifier");
        return Ok(SceneSessionActionIds.AddModifier, $"Added {kind}.", mod.Id.ToString());
    }

    private static Guid? ParseGuid(string? raw) =>
        !string.IsNullOrWhiteSpace(raw) && Guid.TryParse(raw, out var id) ? id : null;

    private AgentCommandResult DoSetLight(AgentCommand command)
    {
        if (!TryGetSelectedOrNode(command.NodeId, out var node, remapPlacement: false) || node is not LightNode light)
            return Fail(SceneSessionActionIds.SetLight, "Select a light.", "badNode");
        if (IsStageInternal(light))
            return Fail(SceneSessionActionIds.SetLight, "Ship and station lamps use model state in the scene.", "readOnly");
        if (!string.IsNullOrWhiteSpace(command.LightKind))
            light.LightKind = ParseLightKind(command.LightKind);
        if (command.Intensity is { } intensity)
            light.Intensity = intensity;
        if (!string.IsNullOrWhiteSpace(command.Name))
            light.Name = command.Name!;
        _evaluator.NotifyNodeChanged(light);
        RaiseChanged("setlight");
        return Ok(SceneSessionActionIds.SetLight, "Light updated.", light.Id.ToString());
    }

    private AgentCommandResult DoSetTransform(AgentCommand command)
    {
        if (!TryGetSelectedOrNode(command.NodeId, out var node) || node is null)
            return Fail(SceneSessionActionIds.SetTransform, "Select a node.", "badNode");
        node = ResolveStagePlacement(node);
        if (command.X is { } x) node.Transform.Position[0] = x;
        if (command.Y is { } y) node.Transform.Position[1] = y;
        if (command.Z is { } z) node.Transform.Position[2] = z;
        if (command.Rx is { } rx) node.Transform.RotationDeg[0] = rx;
        if (command.Ry is { } ry) node.Transform.RotationDeg[1] = ry;
        if (command.Rz is { } rz) node.Transform.RotationDeg[2] = rz;
        if (TryReadScale(command, "sx", out var sx)) node.Transform.Scale[0] = sx;
        if (TryReadScale(command, "sy", out var sy)) node.Transform.Scale[1] = sy;
        if (TryReadScale(command, "sz", out var sz)) node.Transform.Scale[2] = sz;
        _evaluator.NotifyNodeChanged(node);
        RaiseChanged("settransform");
        return Ok(SceneSessionActionIds.SetTransform, "Transform updated.", node.Id.ToString());
    }

    private AgentCommandResult DoSetKeyframe(AgentCommand command)
    {
        if (!TryGetSelectedOrNode(command.NodeId, out var node) || node is null)
            return Fail(SceneSessionActionIds.SetKeyframe, "Select a node.", "badNode");
        node = ResolveStagePlacement(node);
        if (!TryReadTime(command, out var time))
            return Fail(SceneSessionActionIds.SetKeyframe, "time required.", "badArgs");

        var channel = (command.Get("channel") ?? command.Key ?? "position").Trim().ToLowerInvariant();
        var key = new SceneKeyframe { Time = time };
        switch (channel)
        {
            case "position":
            case "rotation":
            case "scale":
                key.Vector =
                [
                    command.X ?? ReadFloat(command, "x") ?? node.Transform.Position[0],
                    command.Y ?? ReadFloat(command, "y") ?? node.Transform.Position[1],
                    command.Z ?? ReadFloat(command, "z") ?? node.Transform.Position[2],
                ];
                if (channel == "rotation")
                {
                    key.Vector =
                    [
                        command.Rx ?? ReadFloat(command, "rx") ?? node.Transform.RotationDeg[0],
                        command.Ry ?? ReadFloat(command, "ry") ?? node.Transform.RotationDeg[1],
                        command.Rz ?? ReadFloat(command, "rz") ?? node.Transform.RotationDeg[2],
                    ];
                }
                else if (channel == "scale")
                {
                    key.Vector =
                    [
                        ReadFloat(command, "sx") ?? node.Transform.Scale[0],
                        ReadFloat(command, "sy") ?? node.Transform.Scale[1],
                        ReadFloat(command, "sz") ?? node.Transform.Scale[2],
                    ];
                }
                break;
            case "visible":
            case "intensity":
            case "fov":
            case "roughness":
            case "follow":
            case "state":
                if (!TryReadScalar(command, out var scalar))
                    return Fail(SceneSessionActionIds.SetKeyframe, "value required.", "badArgs");
                key.Scalar = scalar;
                break;
            default:
                return Fail(SceneSessionActionIds.SetKeyframe, $"Unknown channel '{channel}'.", "badArgs");
        }

        var stateId = command.Get("stateId") ?? command.Name;
        if (channel == "state" && string.IsNullOrWhiteSpace(stateId))
            return Fail(SceneSessionActionIds.SetKeyframe, "stateId required.", "badArgs");

        _document.Tracks ??= [];
        var track = _document.Tracks.FirstOrDefault(candidate =>
            candidate.NodeId == node.Id
            && string.Equals(candidate.Channel, channel, StringComparison.OrdinalIgnoreCase)
            && (channel != "state" || string.Equals(candidate.StateId, stateId, StringComparison.OrdinalIgnoreCase)));
        if (track is null)
        {
            track = new SceneTrack { NodeId = node.Id, Channel = channel, StateId = channel == "state" ? stateId : null };
            _document.Tracks.Add(track);
        }

        var existing = track.Keys.FindIndex(candidate => System.Math.Abs(candidate.Time - time) < 0.0001f);
        if (existing >= 0)
            track.Keys[existing] = key;
        else
            track.Keys.Add(key);

        _document.Duration = System.Math.Max(_document.Duration, SceneTimeEvaluator.Duration(_document));
        RaiseChanged("setkeyframe");
        return Ok(SceneSessionActionIds.SetKeyframe, $"Keyed {node.Name} {channel} at {time:0.###}s.", node.Id.ToString());
    }

    private AgentCommandResult DoSetTime(AgentCommand command)
    {
        if (!TryReadTime(command, out var time))
            return Fail(SceneSessionActionIds.SetTime, "time required.", "badArgs");
        SceneTimeEvaluator.Evaluate(_document, time);
        CurrentTime = time;
        InvalidateAfterTime();
        RaiseChanged("settime");
        return Ok(SceneSessionActionIds.SetTime, $"t = {time:0.###}s");
    }

    private void InvalidateAfterTime()
    {
        var impact = SceneTimeEvaluator.Classify(_document);
        if (impact.HasFlag(SceneTimeImpact.Mesh))
        {
            _evaluator.InvalidateAll();
            return;
        }

        if (impact.HasFlag(SceneTimeImpact.World) || impact == SceneTimeImpact.None)
            _evaluator.InvalidateWorlds();
        if (impact.HasFlag(SceneTimeImpact.Look))
            _evaluator.InvalidateLook();
    }

    private static bool TryReadTime(AgentCommand command, out float time)
    {
        time = 0f;
        if (command.TryGetDouble("time", out var parsed))
        {
            time = (float)parsed;
            return true;
        }

        if (command.Distance is { } distance)
        {
            time = distance;
            return true;
        }

        return false;
    }

    private static float? ReadFloat(AgentCommand command, string key) =>
        command.TryGetDouble(key, out var value) ? (float)value : null;

    private static bool TryReadScale(AgentCommand command, string key, out float value)
    {
        value = 0;
        var raw = command.Get(key);
        return raw is not null
            && float.TryParse(raw, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out value)
            && value > 0;
    }

    private static bool TryReadScalar(AgentCommand command, out float scalar)
    {
        scalar = 0f;
        if (command.Intensity is { } intensity)
        {
            scalar = intensity;
            return true;
        }

        if (!string.IsNullOrWhiteSpace(command.Value)
            && float.TryParse(command.Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out scalar))
            return true;

        if (command.TryGetDouble("value", out var parsed))
        {
            scalar = (float)parsed;
            return true;
        }

        return false;
    }


    private AgentCommandResult DoMatchViewport(AgentCommand command)
    {
        CameraNode? cam = null;
        if (!string.IsNullOrWhiteSpace(command.NodeId) && Guid.TryParse(command.NodeId, out var nid))
            cam = _document.Find(nid) as CameraNode;
        cam ??= _document.ActiveCameraId is { } aid ? _document.Find(aid) as CameraNode : null;
        cam ??= _document.SelectionId is { } sid ? _document.Find(sid) as CameraNode : null;
        if (cam is null)
            return Fail(SceneSessionActionIds.MatchViewport, "Camera node required.", "badNode");

        if (command.X is not float x || command.Y is not float y || command.Z is not float z)
            return Fail(SceneSessionActionIds.MatchViewport, "Viewport eye (x,y,z) required.", "badArgs");

        cam.Transform.Position = [x, y, z];
        if (command.Rx is float tx && command.Ry is float ty && command.Rz is float tz)
            cam.Target = [tx, ty, tz];
        if (command.Distance is float fov && fov is > 1f and < 170f)
            cam.FovDeg = fov;

        var eye = new System.Numerics.Vector3(x, y, z);
        var target = new System.Numerics.Vector3(cam.Target[0], cam.Target[1], cam.Target[2]);
        var forward = target - eye;
        if (forward.LengthSquared() > 1e-8f)
        {
            forward = System.Numerics.Vector3.Normalize(forward);
            var yaw = MathF.Atan2(forward.X, forward.Z) * (180f / MathF.PI);
            var pitch = MathF.Asin(System.Math.Clamp(forward.Y, -1f, 1f)) * (180f / MathF.PI);
            cam.Transform.RotationDeg = [-pitch, yaw, 0f];
        }

        _document.ActiveCameraId = cam.Id;
        _document.SelectionId = cam.Id;
        _evaluator.NotifyNodeChanged(cam);
        RaiseChanged("matchviewport");
        return Ok(SceneSessionActionIds.MatchViewport, "Camera matched viewport.", cam.Id.ToString());
    }

    private AgentCommandResult DoSetMeshMaterial(AgentCommand command)
    {
        if (!Guid.TryParse(command.NodeId, out var meshId) || _document.Find(meshId) is not MeshNode mesh)
            return Fail(SceneSessionActionIds.SetMeshMaterial, "Mesh nodeId required.", "badNode");
        var matRaw = command.TargetId ?? command.Get("materialId");
        if (string.IsNullOrWhiteSpace(matRaw) || !Guid.TryParse(matRaw, out var matId)
            || _document.Find(matId) is not MaterialNode)
            return Fail(SceneSessionActionIds.SetMeshMaterial, "materialId / targetId must be a MaterialNode.", "badMaterial");
        mesh.MaterialId = matId;
        _evaluator.NotifyNodeChanged(mesh);
        RaiseChanged("setmeshmaterial");
        return Ok(SceneSessionActionIds.SetMeshMaterial, "Material bound.", mesh.Id.ToString());
    }

    private AgentCommandResult DoEnsureStudioLights()
    {
        var lights = _document.Nodes.OfType<LightNode>().ToList();
        void Add(string name, LightKind kind, float intensity, float x, float y, float z, float rx, float ry, float rz)
        {
            if (lights.Any(l => l.Name.Contains(name, StringComparison.OrdinalIgnoreCase)))
                return;
            var light = new LightNode
            {
                Name = name,
                LightKind = kind,
                Intensity = intensity,
                Transform = new SceneTransform
                {
                    Position = [x, y, z],
                    RotationDeg = [rx, ry, rz],
                },
            };
            _document.Nodes.Add(light);
        }

        var (center, span) = SceneLightBounds();
        var lift = System.Math.Max(span * 0.9f, 0.35f);
        var key = System.Math.Max(6f, span * span * 0.07f);
        Add("Key", LightKind.Spot, key, center.X + span * 1.1f, center.Y + lift, center.Z + span * 1.2f, 40f, -35f, 0f);
        Add("Fill", LightKind.Omni, key * 0.45f, center.X - span * 1.2f, center.Y + lift * 0.6f, center.Z - span, 0f, 0f, 0f);
        Add("Rim", LightKind.Infinite, 1.2f, 0f, 0f, 0f, -55f, 30f, 0f);
        RaiseChanged("ensurestudiolights");
        return Ok(SceneSessionActionIds.EnsureStudioLights, "Studio lights ensured.");
    }

    private (Vector3 Center, float Span) SceneLightBounds()
    {
        var min = new Vector3(float.PositiveInfinity);
        var max = new Vector3(float.NegativeInfinity);
        var any = false;
        foreach (var mesh in _document.Nodes.OfType<MeshNode>())
        {
            if (mesh.Vertices is not { Length: >= 3 } vertices)
                continue;
            for (var i = 0; i + 2 < vertices.Length; i += 3)
            {
                var point = new Vector3(vertices[i], vertices[i + 1], vertices[i + 2]);
                min = Vector3.Min(min, point);
                max = Vector3.Max(max, point);
                any = true;
            }
        }

        if (!any)
            return (Vector3.Zero, 2f);
        var size = max - min;
        return ((min + max) * 0.5f, System.Math.Max(size.Length() * 0.5f, 0.2f));
    }

    private AgentCommandResult DoOpenShadeRender(AgentCommand command)
    {
        _ = command;
        OpenShadeRenderRequested?.Invoke();
        return Ok(SceneSessionActionIds.OpenShadeRender, "Open shaded render requested.");
    }

    private AgentCommandResult DoSaveRenderPng(AgentCommand command)
    {
        SaveRenderPngRequested?.Invoke(command.Path);
        return Ok(SceneSessionActionIds.SaveRenderPng, command.Path ?? "Save render PNG requested.");
    }

    private AgentCommandResult DoAddEffector(AgentCommand command)
    {
        var kind = Enum.TryParse<EffectorKind>(command.Get("effectorKind") ?? command.ModifierKind, ignoreCase: true, out var parsed)
            ? parsed
            : EffectorKind.Plain;
        Guid? parentId = ParseGuid(command.ParentId);
        if (parentId is null && _document.SelectionId is { } sel)
        {
            var selected = _document.Find(sel);
            parentId = selected is GeneratorNode { Generator: GeneratorKind.Cloner }
                ? selected.Id
                : selected?.ParentId;
        }

        parentId ??= ResolveParent(command.ParentId);
        var effector = new EffectorNode
        {
            Name = string.IsNullOrWhiteSpace(command.Name) ? $"{kind} Effector" : command.Name!,
            ParentId = parentId,
            Effector = kind,
            Position = kind == EffectorKind.Random ? [0.6f, 0.3f, 0.6f] : [0f, 0.4f, 0f],
            RotationDeg = kind == EffectorKind.Step ? [0f, 45f, 0f] : [0f, 0f, 0f],
            Scale = kind == EffectorKind.Step ? [1.4f, 1.4f, 1.4f] : [1f, 1f, 1f],
        };
        _document.Nodes.Add(effector);
        _document.SelectionId = effector.Id;
        _evaluator.InvalidateAll();
        RaiseChanged("addeffector");
        return Ok(SceneSessionActionIds.AddEffector, $"Added {kind} effector.", effector.Id.ToString());
    }

    private AgentCommandResult DoSetEffector(AgentCommand command)
    {
        if (!TryGetSelectedOrNode(command.NodeId, out var node) || node is not EffectorNode effector)
            return Fail(SceneSessionActionIds.SetEffector, "Select an effector.", "badNode");
        if (Enum.TryParse<EffectorKind>(command.Get("effectorKind") ?? command.ModifierKind, ignoreCase: true, out var kind))
            effector.Effector = kind;
        if (command.Distance is { } strength)
            effector.Strength = strength;
        if (command.X is { } x) effector.Position[0] = x;
        if (command.Y is { } y) effector.Position[1] = y;
        if (command.Z is { } z) effector.Position[2] = z;
        if (command.Rx is { } rx) effector.RotationDeg[0] = rx;
        if (command.Ry is { } ry) effector.RotationDeg[1] = ry;
        if (command.Rz is { } rz) effector.RotationDeg[2] = rz;
        if (command.Count is { } seed)
            effector.Seed = seed;
        _evaluator.InvalidateAll();
        RaiseChanged("seteffector");
        return Ok(SceneSessionActionIds.SetEffector, "Effector updated.", effector.Id.ToString());
    }

    private AgentCommandResult DoAddSpline(AgentCommand command)
    {
        var spline = new SplineNode
        {
            Name = string.IsNullOrWhiteSpace(command.Name) ? "Spline" : command.Name!,
            ParentId = ResolveParent(command.ParentId),
            Points = [[-4f, 0f, 0f], [0f, 0f, 3f], [4f, 0f, 0f]],
        };
        _document.Nodes.Add(spline);
        _document.SelectionId = spline.Id;
        _evaluator.InvalidateAll();
        RaiseChanged("addspline");
        return Ok(SceneSessionActionIds.AddSpline, "Added spline.", spline.Id.ToString());
    }

    private AgentCommandResult DoAddEmitter(AgentCommand command)
    {
        var kind = ParseEmitterKind(command.LightKind);
        var parent = ResolveParent(command.ParentId);
        var emitter = new EmitterNode
        {
            Name = string.IsNullOrWhiteSpace(command.Name)
                ? kind == EmitterKind.Glow ? "Glow" : "Engine Burn"
                : command.Name!,
            ParentId = parent,
            EmitterKind = kind,
            Intensity = command.Intensity ?? 1f,
            Seed = HashCode.Combine(command.Name, command.X, command.Z),
            Transform = new SceneTransform
            {
                Position = [command.X ?? 0f, command.Y ?? 0f, command.Z ?? 0f],
            },
        };
        _document.Nodes.Add(emitter);
        _document.SelectionId = emitter.Id;
        _evaluator.NotifyNodeChanged(emitter);
        RaiseChanged("addemitter");
        return Ok(SceneSessionActionIds.AddEmitter, $"Added {emitter.Name}.", emitter.Id.ToString());
    }

    private AgentCommandResult DoSetEmitter(AgentCommand command)
    {
        if (!TryGetSelectedOrNode(command.NodeId, out var node, remapPlacement: false) || node is not EmitterNode emitter)
            return Fail(SceneSessionActionIds.SetEmitter, "Select an emitter.", "badNode");
        if (!string.IsNullOrWhiteSpace(command.LightKind))
            emitter.EmitterKind = ParseEmitterKind(command.LightKind);
        if (command.Intensity is { } intensity)
            emitter.Intensity = intensity;
        if (!string.IsNullOrWhiteSpace(command.Name))
            emitter.Name = command.Name!;
        _evaluator.NotifyNodeChanged(emitter);
        RaiseChanged("setemitter");
        return Ok(SceneSessionActionIds.SetEmitter, "Emitter updated.", emitter.Id.ToString());
    }

    private static EmitterKind ParseEmitterKind(string? kind) =>
        string.Equals(kind, "glow", StringComparison.OrdinalIgnoreCase)
            ? EmitterKind.Glow
            : EmitterKind.EngineBurn;

    private AgentCommandResult DoSetSpline(AgentCommand command)
    {
        if (!TryGetSelectedOrNode(command.NodeId, out var node) || node is not SplineNode spline)
            return Fail(SceneSessionActionIds.SetSpline, "Select a spline.", "badNode");
        if (command.Get("points") is { Length: > 0 } raw)
        {
            var parsed = ParsePoints(raw);
            if (parsed.Count >= 2)
                spline.Points = parsed;
        }

        if (command.TryGetBool("visible", out var closed) || command.TryGetBool("closed", out closed))
            spline.Closed = closed;
        if (command.TryGetBool("smooth", out var smooth))
            spline.Smooth = smooth;
        _evaluator.InvalidateAll();
        RaiseChanged("setspline");
        return Ok(SceneSessionActionIds.SetSpline, "Spline updated.", spline.Id.ToString());
    }

    private AgentCommandResult DoSetFollow(AgentCommand command)
    {
        if (!TryGetSelectedOrNode(command.NodeId, out var node) || node is null)
            return Fail(SceneSessionActionIds.SetFollow, "Select a node.", "badNode");
        if (ParseGuid(command.TargetId) is { } splineId && _document.Find(splineId) is SplineNode)
            node.FollowSplineId = splineId;
        else if (node.FollowSplineId is null)
        {
            var spline = _document.Nodes.OfType<SplineNode>().FirstOrDefault();
            if (spline is null)
                return Fail(SceneSessionActionIds.SetFollow, "Add a spline first.", "noSpline");
            node.FollowSplineId = spline.Id;
        }

        if (command.Distance is { } offset)
            node.FollowOffset = System.Math.Clamp(offset, 0f, 1f);
        if (command.TryGetBool("visible", out var align) || command.TryGetBool("align", out align))
            node.FollowAlign = align;
        ApplyFollowRail(node, command);
        ApplyFollowLookAt(node, command);
        _evaluator.InvalidateAll();
        RaiseChanged("setfollow");
        return Ok(SceneSessionActionIds.SetFollow, "Follow updated.", node.Id.ToString());
    }

    private void ApplyFollowRail(SceneNode node, AgentCommand command)
    {
        var raw = command.Get("rail") ?? command.SourceId;
        if (string.IsNullOrWhiteSpace(raw))
            return;
        if (raw.Equals("none", StringComparison.OrdinalIgnoreCase))
        {
            node.FollowRailSplineId = null;
            return;
        }

        if (ParseGuid(raw) is { } railId && _document.Find(railId) is SplineNode)
            node.FollowRailSplineId = railId;
    }

    private void ApplyFollowLookAt(SceneNode node, AgentCommand command)
    {
        if (node is not CameraNode camera)
            return;
        var raw = command.Get("lookAt");
        if (string.IsNullOrWhiteSpace(raw))
            return;
        if (raw.Equals("none", StringComparison.OrdinalIgnoreCase))
        {
            camera.FollowLookAtId = null;
            return;
        }

        if (ParseGuid(raw) is { } lookAtId && _document.Find(lookAtId) is not null)
            camera.FollowLookAtId = lookAtId;
    }

    private AgentCommandResult DoExportVideo(AgentCommand command)
    {
        var fps = command.Count is > 0 ? command.Count.Value : 24;
        var path = command.Path ?? "";
        var spec = $"{path}|{fps}";
        if (global::Avalonia.Threading.Dispatcher.UIThread.CheckAccess())
            ExportVideoRequested?.Invoke(spec);
        else
            global::Avalonia.Threading.Dispatcher.UIThread.Post(() => ExportVideoRequested?.Invoke(spec));
        return Ok(SceneSessionActionIds.ExportVideo, "Video export requested.");
    }

    private static List<float[]> ParsePoints(string raw)
    {
        var values = raw.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var points = new List<float[]>();
        for (var i = 0; i + 2 < values.Length; i += 3)
        {
            if (float.TryParse(values[i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var x)
                && float.TryParse(values[i + 1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var y)
                && float.TryParse(values[i + 2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var z))
            {
                points.Add([x, y, z]);
            }
        }

        return points;
    }

    private AgentCommandResult DoSetActiveCamera(AgentCommand command)
    {
        if (!Guid.TryParse(command.NodeId, out var id) || _document.Find(id) is not CameraNode)
            return Fail(SceneSessionActionIds.SetActiveCamera, "Camera node required.", "badNode");
        _document.ActiveCameraId = id;
        RaiseChanged("setactivecamera");
        LookThroughRequested?.Invoke();
        return Ok(SceneSessionActionIds.SetActiveCamera, "Active camera set.", id.ToString());
    }

    private AgentCommandResult DoSetEditMode(AgentCommand command)
    {
        if (!Enum.TryParse<SceneEditMode>(command.EditMode, ignoreCase: true, out var mode))
            return Fail(SceneSessionActionIds.SetEditMode, "editMode required.", "badMode");

        if (mode is SceneEditMode.Point or SceneEditMode.Edge or SceneEditMode.Polygon)
        {
            var target = ResolveEditTarget(command.NodeId);
            if (target is null)
                return Fail(SceneSessionActionIds.SetEditMode, "Select a mesh first.", "noSelection");
            if (!MeshEditBake.MakeEditable(_document, _evaluator, target.Value))
                return Fail(SceneSessionActionIds.SetEditMode, "Could not make editable.", "badNode");
            _document.Edit.EditMeshId = target;
            _document.SelectionId = target;
        }

        _document.Edit.Mode = mode;
        if (mode == SceneEditMode.Object)
            _document.Edit.ClearComponents();
        RaiseChanged("seteditmode");
        return Ok(SceneSessionActionIds.SetEditMode, $"Edit mode {mode}.");
    }

    private AgentCommandResult DoSetDisplayMode(AgentCommand command)
    {
        if (!Enum.TryParse<SceneDisplayMode>(command.DisplayMode, ignoreCase: true, out var mode))
            return Fail(SceneSessionActionIds.SetDisplayMode, "displayMode required.", "badMode");
        _document.Edit.DisplayMode = mode;
        RaiseChanged("setdisplaymode");
        return Ok(SceneSessionActionIds.SetDisplayMode, $"Display {mode}.");
    }

    private AgentCommandResult DoMakeEditable(AgentCommand command)
    {
        var id = ResolveEditTarget(command.NodeId);
        if (id is null)
            return Fail(SceneSessionActionIds.MakeEditable, "Select a mesh or generator.", "noSelection");
        if (!MeshEditBake.MakeEditable(_document, _evaluator, id.Value))
            return Fail(SceneSessionActionIds.MakeEditable, "Could not bake.", "badNode");
        RaiseChanged("makeeditable");
        return Ok(SceneSessionActionIds.MakeEditable, "Made editable.", _document.SelectionId?.ToString());
    }

    private AgentCommandResult DoSelectComponents(AgentCommand command)
    {
        var edit = _document.Edit;
        if (edit.Mode == SceneEditMode.Object)
            return Fail(SceneSessionActionIds.SelectComponents, "Not in component mode.", "badMode");

        var additive = command.Additive == true;
        if (!additive)
            edit.ClearComponents();

        if (string.IsNullOrWhiteSpace(command.Indices))
        {
            RaiseChanged("selectcomponents");
            return Ok(SceneSessionActionIds.SelectComponents, "Cleared components.");
        }

        if (edit.EditMeshId is null && _document.SelectionId is { } sel)
            edit.EditMeshId = sel;

        foreach (var token in command.Indices.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (edit.Mode == SceneEditMode.Edge && token.Contains('-', StringComparison.Ordinal))
            {
                var parts = token.Split('-', 2);
                if (int.TryParse(parts[0], out var a) && int.TryParse(parts[1], out var b))
                {
                    var key = a < b ? (a, b) : (b, a);
                    edit.SelectedEdges.Add(key);
                }
            }
            else if (int.TryParse(token, out var idx))
            {
                if (edit.Mode == SceneEditMode.Point)
                    edit.SelectedVertices.Add(idx);
                else if (edit.Mode == SceneEditMode.Polygon)
                    edit.SelectedFaces.Add(idx);
            }
        }

        RaiseChanged("selectcomponents");
        return Ok(SceneSessionActionIds.SelectComponents, $"Selected {edit.SelectionCount} components.");
    }

    private AgentCommandResult DoMoveSelection(AgentCommand command)
    {
        var delta = new System.Numerics.Vector3(command.X ?? 0, command.Y ?? 0, command.Z ?? 0);
        if (delta == System.Numerics.Vector3.Zero)
            return Ok(SceneSessionActionIds.MoveSelection, "No delta.");

        var edit = _document.Edit;
        if (edit.Mode == SceneEditMode.Object)
        {
            if (!TryGetSelectedOrNode(command.NodeId, out var node) || node is null)
                return Fail(SceneSessionActionIds.MoveSelection, "Select a node.", "noSelection");
            node = ResolveStagePlacement(node);
            node.Transform.Position[0] += delta.X;
            node.Transform.Position[1] += delta.Y;
            node.Transform.Position[2] += delta.Z;
            _evaluator.NotifyNodeChanged(node);
            RaiseChanged("moveselection");
            return Ok(SceneSessionActionIds.MoveSelection, "Moved object.", node.Id.ToString());
        }

        if (!TryGetEditableMesh(out var meshNode, out var mesh))
            return Fail(SceneSessionActionIds.MoveSelection, "No editable mesh.", "noMesh");

        var updated = edit.Mode switch
        {
            SceneEditMode.Point => MeshComponentOps.MoveVertices(mesh, edit.SelectedVertices, delta),
            SceneEditMode.Edge => MeshComponentOps.MoveEdges(mesh, edit.SelectedEdges, delta),
            SceneEditMode.Polygon => MeshComponentOps.MoveFaces(mesh, edit.SelectedFaces, delta),
            _ => mesh,
        };
        MeshEditBake.WriteBaked(meshNode, updated);
        _evaluator.NotifyNodeChanged(meshNode);
        RaiseChanged("moveselection");
        return Ok(SceneSessionActionIds.MoveSelection, "Moved selection.", meshNode.Id.ToString());
    }

    private AgentCommandResult DoMeshEdit(AgentCommand command)
    {
        if (!Enum.TryParse<ModifierKind>(command.ModifierKind, ignoreCase: true, out var kind))
            return Fail(SceneSessionActionIds.MeshEdit, "modifierKind required.", "badKind");

        var edit = _document.Edit;
        if (edit.Mode == SceneEditMode.Object)
        {
            return DoAddModifier(command);
        }

        if (!TryGetEditableMesh(out var meshNode, out var mesh))
            return Fail(SceneSessionActionIds.MeshEdit, "Make editable first.", "noMesh");

        var distance = command.Distance ?? 0.2f;
        EditableMesh updated = kind switch
        {
            ModifierKind.Extrude when edit.Mode == SceneEditMode.Polygon && edit.SelectedFaces.Count > 0 =>
                MeshComponentOps.ExtrudeFaces(mesh, edit.SelectedFaces, distance),
            ModifierKind.Inset when edit.Mode == SceneEditMode.Polygon && edit.SelectedFaces.Count > 0 =>
                MeshComponentOps.InsetFaces(mesh, edit.SelectedFaces, distance),
            ModifierKind.Bevel when edit.Mode == SceneEditMode.Edge && edit.SelectedEdges.Count > 0 =>
                MeshComponentOps.BevelEdges(mesh, edit.SelectedEdges, distance),
            ModifierKind.Dissolve when edit.Mode == SceneEditMode.Polygon =>
                MeshComponentOps.DissolveFaces(mesh, edit.SelectedFaces),
            ModifierKind.Dissolve when edit.Mode == SceneEditMode.Edge =>
                MeshComponentOps.DissolveEdges(mesh, edit.SelectedEdges),
            ModifierKind.Knife =>
                MeshComponentOps.Knife(mesh, new System.Numerics.Plane(System.Numerics.Vector3.UnitY, 0)),
            ModifierKind.Bridge =>
                MeshComponentOps.BridgeSelectedEdges(mesh, edit.SelectedEdges.ToList()),
            ModifierKind.Weld =>
                MeshWeld.Apply(mesh, new WeldOptions(
                    command.Distance ?? 0.001f,
                    Scope: edit.SelectedVertices.Count > 0
                        ? WeldScope.SelectedVertices
                        : WeldScope.EntireMesh),
                    edit.SelectedVertices.Count > 0 ? edit.SelectedVertices : null),
            ModifierKind.Optimize => MeshOptimize.Apply(mesh).Mesh,
            ModifierKind.Subdivision => MeshShaping.Subdivide(mesh, command.Count ?? 1),
            ModifierKind.Extrude => MeshShaping.Extrude(mesh, distance),
            ModifierKind.Bevel => MeshShaping.BevelLite(mesh, distance),
            _ => mesh.Clone(),
        };

        MeshEditBake.WriteBaked(meshNode, updated);
        edit.ClearComponents();
        _evaluator.NotifyNodeChanged(meshNode);
        RaiseChanged("meshedit");
        return Ok(SceneSessionActionIds.MeshEdit, $"Applied {kind}.", meshNode.Id.ToString());
    }

    private Guid? ResolveEditTarget(string? nodeId)
    {
        if (!string.IsNullOrWhiteSpace(nodeId) && Guid.TryParse(nodeId, out var id))
            return id;
        if (_document.Edit.EditMeshId is { } eid)
            return eid;
        return _document.SelectionId;
    }

    private bool TryGetEditableMesh(out MeshNode meshNode, out EditableMesh mesh)
    {
        meshNode = null!;
        mesh = null!;
        var id = _document.Edit.EditMeshId ?? _document.SelectionId;
        if (id is null || _document.Find(id.Value) is not MeshNode node)
            return false;
        if (node.Vertices is null || node.Indices is null)
        {
            if (!MeshEditBake.MakeEditable(_document, _evaluator, node.Id))
                return false;
        }

        meshNode = node;
        mesh = MeshEditBake.ReadBakedOrTessellate(node);
        return true;
    }

    private Guid? ResolveParent(string? parentId)
    {
        if (!string.IsNullOrWhiteSpace(parentId) && Guid.TryParse(parentId, out var pid))
            return pid;
        return _document.Roots().FirstOrDefault()?.Id;
    }

    private bool TryGetSelectedOrNode(string? nodeId, out SceneNode? node, bool remapPlacement = true)
    {
        node = null;
        if (!string.IsNullOrWhiteSpace(nodeId) && Guid.TryParse(nodeId, out var id))
        {
            node = _document.Find(id);
            if (node is not null && remapPlacement)
                node = ResolveStagePlacement(node);
            return node is not null;
        }

        if (_document.SelectionId is { } sel)
        {
            node = _document.Find(sel);
            if (node is not null && remapPlacement)
                node = ResolveStagePlacement(node);
            return node is not null;
        }

        return false;
    }

    private static LightKind ParseLightKind(string? raw) =>
        Enum.TryParse<LightKind>(raw, ignoreCase: true, out var kind) ? kind : LightKind.Omni;

    private static string NodeKindLabel(SceneNode n) => n switch
    {
        GroupNode => "group",
        MeshNode => "mesh",
        GeneratorNode => "generator",
        ModifierNode => "modifier",
        MaterialNode => "material",
        LightNode => "light",
        CameraNode => "camera",
        NullNode => "null",
        EffectorNode => "effector",
        SplineNode => "spline",
        _ => "node",
    };

    private static int RankPhrase(string phrase, string name, string id)
    {
        if (string.Equals(name, phrase, StringComparison.OrdinalIgnoreCase))
            return 100;
        if (string.Equals(id, phrase, StringComparison.OrdinalIgnoreCase))
            return 95;
        if (name.Contains(phrase, StringComparison.OrdinalIgnoreCase))
            return 70;
        if (id.Contains(phrase, StringComparison.OrdinalIgnoreCase))
            return 60;
        return 0;
    }

    private static bool TryResolveTriangleSoup(
        AgentCommand command,
        out float[] vertices,
        out int[] indices,
        out string? nameHint,
        out string error)
    {
        vertices = [];
        indices = [];
        nameHint = null;
        error = "";

        float[]? verts = null;
        int[]? inds = null;

        if (!string.IsNullOrWhiteSpace(command.Path))
        {
            if (!File.Exists(command.Path))
            {
                error = "file not found.";
                return false;
            }

            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(command.Path));
                var root = doc.RootElement;
                verts = ReadFloatArray(root, "vertices");
                inds = ReadIntArray(root, "indices");
                if (root.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String)
                    nameHint = nameEl.GetString();
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        verts ??= ParseFloatList(command.Vertices ?? command.Get("vertices"));
        inds ??= ParseIntList(command.Indices ?? command.Get("indices"));

        if (verts is null || verts.Length < 9 || verts.Length % 3 != 0)
        {
            error = "vertices required (xyz triples, at least 3).";
            return false;
        }

        if (inds is null || inds.Length < 3 || inds.Length % 3 != 0)
        {
            error = "indices required (triangle triples).";
            return false;
        }

        var max = verts.Length / 3;
        foreach (var i in inds)
        {
            if (i < 0 || i >= max)
            {
                error = $"index {i} out of range (0..{max - 1}).";
                return false;
            }
        }

        vertices = verts;
        indices = inds;
        return true;
    }

    private static float[]? ParseFloatList(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;
        raw = raw.Trim();
        if (raw.StartsWith('['))
        {
            try
            {
                return JsonSerializer.Deserialize<float[]>(raw);
            }
            catch
            {
                return null;
            }
        }

        var parts = raw.Split([',', ' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        var list = new float[parts.Length];
        for (var i = 0; i < parts.Length; i++)
        {
            if (!float.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out list[i]))
                return null;
        }

        return list;
    }

    private static int[]? ParseIntList(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;
        raw = raw.Trim();
        if (raw.StartsWith('['))
        {
            try
            {
                return JsonSerializer.Deserialize<int[]>(raw);
            }
            catch
            {
                return null;
            }
        }

        var parts = raw.Split([',', ' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        var list = new int[parts.Length];
        for (var i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out list[i]))
                return null;
        }

        return list;
    }

    private static float[]? ReadFloatArray(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var el) || el.ValueKind != JsonValueKind.Array)
            return null;
        var list = new float[el.GetArrayLength()];
        var i = 0;
        foreach (var item in el.EnumerateArray())
        {
            if (item.ValueKind is not (JsonValueKind.Number))
                return null;
            list[i++] = item.GetSingle();
        }

        return list;
    }

    private static int[]? ReadIntArray(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var el) || el.ValueKind != JsonValueKind.Array)
            return null;
        var list = new int[el.GetArrayLength()];
        var i = 0;
        foreach (var item in el.EnumerateArray())
        {
            if (item.ValueKind is not JsonValueKind.Number)
                return null;
            list[i++] = item.GetInt32();
        }

        return list;
    }

    private static void FrameEditableMesh(EditableMesh editable, float? targetLengthMeters)
    {
        if (editable.VertexCount == 0)
            return;

        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        for (var i = 0; i < editable.VertexCount; i++)
        {
            var v = editable.Vertices[i];
            min = Vector3.Min(min, v);
            max = Vector3.Max(max, v);
        }

        var size = max - min;
        var longest = MathF.Max(size.X, MathF.Max(size.Y, size.Z));
        if (longest < 1e-6f)
            return;

        var center = (min + max) * 0.5f;
        editable.Transform(Matrix4x4.CreateTranslation(-center));
        if (targetLengthMeters is > 0f)
            editable.Transform(Matrix4x4.CreateScale(targetLengthMeters.Value / longest));
    }

    private void RaiseChanged(string reason)
    {
        void Raise()
        {
            Revision++;
            LastChangeReason = reason;
            if (!IsTimeTick)
                _document.InvalidateLookups();
            DocumentChanged?.Invoke();
            if (_subscribed)
            {
                Changed?.Invoke(new AgentChangedEvent
                {
                    Reason = reason,
                    DocumentName = _document.Name,
                    NodeCount = _document.Nodes.Count,
                });
            }
        }

        if (global::Avalonia.Threading.Dispatcher.UIThread.CheckAccess())
            Raise();
        else
            global::Avalonia.Threading.Dispatcher.UIThread.Post(Raise);
    }

    private static AgentCommandResult Ok(string actionId, string message, string? nodeId = null) => new()
    {
        Ok = true,
        ActionId = actionId,
        Message = message,
        NodeId = nodeId,
    };

    private static AgentCommandResult Fail(string actionId, string message, string code) => new()
    {
        Ok = false,
        ActionId = actionId,
        Message = message,
        ErrorCode = code,
    };
}
