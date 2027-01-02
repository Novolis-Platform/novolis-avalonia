using Avalonia.Controls;
using Avalonia.Threading;
using Novolis.Avalonia.Cad.Commands;
using Novolis.Avalonia.Cad.Core;
using Novolis.Avalonia.Cad.Services;
using Novolis.Avalonia.Cad.Ui;
using Novolis.Avalonia.Raylib;
using Novolis.Cad.Drawing;
using Novolis.Cad.Hierarchy;
using Novolis.Cad.Primitives;
using Novolis.Cad.Query;
using Novolis.Modeling;

namespace Novolis.Avalonia.Cad.Session;

/// <summary>
/// Single CAD executor shared by UI and HTTP/TCP. File opens and reloads can use <see cref="ExecuteAsync"/>.
/// </summary>
public sealed class CadSessionService : ICadSession
{
    private readonly CadDocumentSession _document;
    private readonly CadEditorSettings _settings;
    private readonly CadCommandBus _bus;
    private readonly CadCommandDispatcher _dispatcher;
    private readonly List<string> _recentExports = [];
    private readonly Dictionary<string, Func<CadCommandDto, CadCommandResultDto>> _extra = new(StringComparer.OrdinalIgnoreCase);
    private CadLastActionDto? _lastAction;
    private bool _subscribed;

    public CadSessionService(
        CadDocumentSession document,
        CadEditorSettings settings,
        CadCommandBus bus,
        CadCommandDispatcher dispatcher)
    {
        _document = document;
        _settings = settings;
        _bus = bus;
        _dispatcher = dispatcher;
        RegisterDrawingAction();
        _document.Changed += () => RaiseChanged("document");
        _bus.Changed += () => RaiseChanged("commandBus");
        _dispatcher.ToolChanged += () => RaiseChanged("tool");
        _dispatcher.FitRequested += () => FitHandler?.Invoke();
        _dispatcher.SaveRequested += () => Execute(new CadCommandDto { ActionId = CadSessionActionIds.Save });
        _dispatcher.ElevationChanged += () => RaiseChanged("elevation");
        _dispatcher.SessionExecute = cmd =>
        {
            if (string.Equals(cmd.ActionId, CadSessionActionIds.RunCommand, StringComparison.OrdinalIgnoreCase))
                return Fail(CadSessionActionIds.RunCommand, "Nested runcommand is not allowed.", "nestedRun");
            return Execute(cmd);
        };
    }

    public CadDocumentSession Document => _document;

    public CadEditorSettings Settings => _settings;

    public CadCommandBus Bus => _bus;

    public CadCommandDispatcher Dispatcher => _dispatcher;

    /// <summary>Last in-memory scene from <c>bridgescene</c>.</summary>
    public SceneDocument? LastBridgedScene { get; private set; }

    /// <summary>Raised when <c>bridgescene</c> succeeds — App should load into Scene session.</summary>
    public event Action<SceneDocument>? SceneBridged;

    /// <summary>App-level Draft2D/Draft3D/Model/Stage switch (Cad Studio 3D host).</summary>
    public event Action<string>? StudioWorkspaceRequested;

    /// <summary>Host hook for Raylib / Scene / CPU / Vulkan stills that need a live viewport.</summary>
    public Func<CadCommandDto, CadCommandResultDto>? RenderStillHook { get; set; }

    /// <summary>Optional exterior renderer owned by this CAD session.</summary>
    public CadExteriorHooks? ExteriorHooks
    {
        get => _exteriorHooks;
        set
        {
            _exteriorHooks = value;
            if (_editor is not null)
                _editor.ModelRenderer.ExteriorHooks = value;
        }
    }

    private CadExteriorHooks? _exteriorHooks;

    public CadEditorSurface? Editor
    {
        get => _editor;
        set
        {
            if (_editor is not null)
                _editor.ToolRequested -= OnEditorTool;
            _editor = value;
            if (_editor is not null)
            {
                _editor.ModelRenderer.ExteriorHooks = _exteriorHooks;
                _editor.ToolRequested += OnEditorTool;
                _editor.Tools.SessionExecute = Execute;
                _editor.PropertyPanel.SessionService = this;
                _editor.SceneTree.SessionService = this;
                _editor.ClassificationPanel.SessionService = this;
                _editor.DraftViewport.SessionService = this;
                _editor.Draft3DViewport.SessionService = this;
            }
        }
    }

    private CadEditorSurface? _editor;

    private void OnEditorTool(string toolId) =>
        Execute(new CadCommandDto { ActionId = toolId });

    public CadPreviewControl? Preview { get; set; }

    /// <summary>When set, used instead of <see cref="Editor"/> draft viewport.</summary>
    public Control? PlanViewportControl { get; set; }

    /// <summary>When set, used instead of <see cref="Editor"/> / <see cref="Preview"/> host.</summary>
    public RaylibHostControl? ModelHostControl { get; set; }

    public RaylibHostControl? ModelHost => ModelHostControl ?? Editor?.ModelHost ?? Preview?.Host;

    public Control? PlanViewport => PlanViewportControl ?? Editor?.DraftViewport;

    public string? ExportRoot { get; set; }

    public string AppId { get; set; } = "novolis.cad";

    public string AppTitle { get; set; } = "Novolis CAD";

    public Action? FitHandler { get; set; }

    public Func<CadCommandDto, Task<CadCommandResultDto>>? AsyncExportHook { get; set; }

    public event Action<CadChangedEventDto>? Changed;

    public event Action<CadActionResultEventDto>? ActionResult;

    public void RegisterAction(string actionId, Func<CadCommandDto, CadCommandResultDto> handler) =>
        _extra[actionId] = handler;

    /// <summary>Registers a hierarchy-driven drawing manifest action for this session.</summary>
    public void RegisterDrawingAction(string actionId = CadSessionActionIds.DrawSubject)
    {
        if (string.IsNullOrWhiteSpace(actionId))
            throw new ArgumentException("Action id required.", nameof(actionId));

        RegisterAction(actionId, command => DrawSubject(actionId, command));
    }

    /// <summary>Removes an optional action previously registered by a mode.</summary>
    public bool RemoveAction(string actionId) => _extra.Remove(actionId);

    public CadHelloResponseDto Hello() => new()
    {
        AppId = AppId,
        AppTitle = AppTitle,
        ProcessId = Environment.ProcessId,
    };

    public CadActionsResponseDto Actions() => new() { Actions = BuildActions() };

    public CadSnapshotDto Snapshot() => BuildSnapshot();

    public void Subscribe() => _subscribed = true;

    public CadCommandResultDto Execute(CadCommandDto command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return InvokeOnUi(() => ExecuteCore(command));
    }

    private long _fileLoadRequest;

    public Task<CadCommandResultDto> ExecuteAsync(CadCommandDto command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return InvokeOnUiAsync(() => ExecuteAsyncCore(command));
    }

    private async Task<CadCommandResultDto> ExecuteAsyncCore(CadCommandDto command)
    {
        var id = command.ActionId?.Trim().ToLowerInvariant() ?? "";
        if (id is not (CadSessionActionIds.Open or CadSessionActionIds.Reload) || _extra.ContainsKey(id))
            return ExecuteCore(command);

        var ticket = Interlocked.Increment(ref _fileLoadRequest);
        var reload = id == CadSessionActionIds.Reload;
        var path = reload ? _document.DocumentPath : command.Path;
        if (string.IsNullOrWhiteSpace(path))
            return PublishResult(Fail(id, "No CAD file path supplied.", "badPath"));
        var original = _document.Document;
        var revision = original.ModifiedAt;
        var originalPath = _document.DocumentPath;
        var wasDirty = _document.IsDirty;
        try
        {
            var prepared = await Task.Run(() =>
            {
                var document = CadDocumentSession.ReadOpenDocument(path);
                return (Document: document, Objects: CadDocumentHierarchy.Build(document),
                    Hierarchy: CadHierarchyRegistry.FromDocument(document),
                    EntityIds: reload ? document.Entities.Select(entity => entity.Id).ToHashSet() : null);
            });
            if (ticket != Interlocked.Read(ref _fileLoadRequest) || !ReferenceEquals(original, _document.Document)
                || original.ModifiedAt != revision || originalPath != _document.DocumentPath || wasDirty != _document.IsDirty)
                return Fail(id, "The active document changed while loading. The loaded file was not applied.", "superseded");

            var keep = prepared.EntityIds is { } existing ? _document.SelectedIds.Where(existing.Contains).ToArray() : [];
            _document.AttachOpenDocument(path, prepared.Document, prepared.Objects, prepared.Hierarchy, keep);
            _bus.Clear();
            if (!reload)
                _settings.Save();
            return PublishResult(Ok(id, $"{(reload ? "Reloaded" : "Opened")} {Path.GetFileName(path)}."));
        }
        catch (Exception ex)
        {
            if (ticket != Interlocked.Read(ref _fileLoadRequest))
                return Fail(id, "A newer file load replaced this request.", "superseded");
            return PublishResult(Fail(id, ex.Message, ex is FileNotFoundException or DirectoryNotFoundException ? "badPath" : "exception"));
        }
    }

    private CadCommandResultDto ExecuteCore(CadCommandDto command)
    {
        var id = command.ActionId?.Trim() ?? "";
        CadCommandResultDto result;
        try
        {
            result = Dispatch(id, command);
        }
        catch (Exception ex)
        {
            result = Fail(id, ex.Message, "exception");
        }

        return PublishResult(result);
    }

    private CadCommandResultDto PublishResult(CadCommandResultDto result)
    {
        _lastAction = new CadLastActionDto
        {
            ActionId = result.ActionId,
            Ok = result.Ok,
            Message = result.Message,
            ErrorCode = result.ErrorCode,
        };
        result.Snapshot ??= BuildSnapshot();
        if (_subscribed)
        {
            ActionResult?.Invoke(new CadActionResultEventDto
            {
                ActionId = result.ActionId,
                Ok = result.Ok,
                Message = result.Message,
                ErrorCode = result.ErrorCode,
                Snapshot = result.Snapshot,
            });
        }

        RaiseChanged("command");
        return result;
    }

    private CadCommandResultDto Dispatch(string id, CadCommandDto command)
    {
        if (_extra.TryGetValue(id, out var extra))
            return extra(command);

        return id.ToLowerInvariant() switch
        {
            CadSessionActionIds.New => Do(id, () =>
            {
                _document.NewDocument();
                _bus.Clear();
                return "New document.";
            }),
            CadSessionActionIds.Open => Open(command),
            CadSessionActionIds.Reload => Reload(),
            CadSessionActionIds.Save => Save(command),
            CadSessionActionIds.Undo => Do(id, () =>
            {
                _bus.Undo();
                return "Undo.";
            }),
            CadSessionActionIds.Redo => Do(id, () =>
            {
                _bus.Redo();
                return "Redo.";
            }),
            CadSessionActionIds.DeleteSelection => DeleteSelection(),
            CadSessionActionIds.Select => Select(command),
            CadSessionActionIds.Fit => Do(id, () =>
            {
                if (FitHandler is not null)
                    FitHandler();
                else
                    Editor?.Fit();
                return "Fit.";
            }),
            CadSessionActionIds.SetTool => SetTool(command),
            CadSessionActionIds.SetViewMode => SetViewMode(command),
            CadSessionActionIds.SetWorkspace => SetWorkspace(command),
            CadSessionActionIds.SetSelectionMode => SetSelectionMode(command),
            CadSessionActionIds.SetElevation => SetElevation(command),
            CadSessionActionIds.SetSnap => SetSnap(command),
            CadSessionActionIds.SetGrid => SetGrid(command),
            CadSessionActionIds.SetAxisLock => SetAxisLock(command),
            CadSessionActionIds.RunCommand => RunCommand(command),
            CadSessionActionIds.ExportPlanPng => ExportPlan(command),
            CadSessionActionIds.ExportModelPng or CadSessionActionIds.ExportPreviewPng => ExportModel(command),
            CadSessionActionIds.ExportViewTour => ExportTour(command),
            CadSessionActionIds.ExportPhys => ExportPhys(command),
            CadSessionActionIds.Boolean => ActBoolean(command),
            CadSessionActionIds.Symmetry => ActSymmetry(command),
            CadSessionActionIds.Clone => ActClone(command),
            CadSessionActionIds.Instance => ActInstance(command),
            CadSessionActionIds.Connect => ActConnect(command),
            CadSessionActionIds.Split => ActSplit(command),
            CadSessionActionIds.Group => CadHierarchyActions.Group(_bus, _document, command),
            CadSessionActionIds.Ungroup => CadHierarchyActions.Ungroup(_bus, _document, command),
            CadSessionActionIds.Reparent => CadHierarchyActions.Reparent(_bus, _document, command),
            CadSessionActionIds.Reorder => CadHierarchyActions.Reorder(_bus, _document, command),
            CadSessionActionIds.MoveOut => CadHierarchyActions.MoveOut(_bus, _document, command),
            CadSessionActionIds.SelectChildren => CadHierarchyActions.SelectChildren(_document, command),
            CadSessionActionIds.MeshFromSolid => ActMeshFromSolid(command),
            CadSessionActionIds.Weld => ActWeld(command),
            CadSessionActionIds.Optimize => ActOptimize(command),
            CadSessionActionIds.Bridge => ActBridge(command),
            CadSessionActionIds.AddMaterial => ActMaterial(command),
            CadSessionActionIds.AddLight => ActLight(command),
            CadSessionActionIds.AddCamera => ActCamera(command),
            CadSessionActionIds.SetStudioWorkspace => ActSetStudioWorkspace(command),
            CadSessionActionIds.ExportScene => CadDraftingActions.ExportScene(_document, command),
            CadSessionActionIds.BridgeScene => ActBridgeScene(command),
            CadSessionActionIds.SetMaterial => CadDraftingActions.SetMaterial(_bus, _document, command),
            CadSessionActionIds.ListMaterials => CadDraftingActions.ListMaterials(_document),
            CadSessionActionIds.SetMaterialFinish => CadDraftingActions.SetMaterialFinish(_bus, _document, command),
            CadSessionActionIds.Paint => CadDraftingActions.Paint(_bus, _document, command),
            CadSessionActionIds.Decal => CadDraftingActions.Decal(_bus, _document, command),
            CadSessionActionIds.Looks => CadDraftingActions.Looks(_document, command),
            CadSessionActionIds.SetWallSide => CadDraftingActions.SetWallSide(_bus, _document, command),
            CadSessionActionIds.AddWall => CadDraftingActions.AddWall(_bus, command),
            CadSessionActionIds.ExtrudeProfile => CadFeatureActions.Extrude(_bus, _document, command),
            CadSessionActionIds.AddSketch => CadFeatureActions.AddSketch(_bus, _document, command),
            CadSessionActionIds.ExtrudeCut => CadFeatureActions.Extrude(_bus, _document, WithMode(command, "cut")),
            CadSessionActionIds.Revolve => CadFeatureActions.Revolve(_bus, _document, command),
            CadSessionActionIds.Hole => CadFeatureActions.Hole(_bus, _document, command),
            CadSessionActionIds.Fillet => CadFeatureActions.Fillet(_bus, _document, command),
            CadSessionActionIds.Chamfer => CadFeatureActions.Chamfer(_bus, _document, command),
            CadSessionActionIds.Sweep => CadFeatureActions.Sweep(_bus, _document, command),
            CadSessionActionIds.Loft => CadFeatureActions.Loft(_bus, _document, command),
            CadSessionActionIds.Shell => CadFeatureActions.Shell(_bus, _document, command),
            CadSessionActionIds.SetFeatureSize => CadFeatureActions.SetFeatureSize(_bus, _document, command),
            CadSessionActionIds.SolveSketch => CadFeatureActions.SolveSketch(_document, command),
            CadSessionActionIds.AddMannequin => CadMannequinActions.Add(_bus, _document, command),
            CadSessionActionIds.PoseMannequin => CadMannequinActions.Pose(_document, command),
            CadSessionActionIds.RigMannequin => CadMannequinActions.Rig(_document, command),
            CadSessionActionIds.AddDimension => CadDraftingActions.AddDimension(_bus, command),
            CadSessionActionIds.AddLine => AttachSketch(CadDraftingActions.AddLine(_bus, command)),
            CadSessionActionIds.AddCircle => AttachSketch(CadDraftingActions.AddCircle(_bus, command)),
            CadSessionActionIds.AddRect => AttachSketch(CadDraftingActions.AddRect(_bus, command)),
            CadSessionActionIds.AddSpline => AttachSketch(CadDraftingActions.AddSpline(_bus, command)),
            CadSessionActionIds.AddPolyline => AttachSketch(CadPrimitiveActions.AddPolyline(_bus, _document, command)),
            CadSessionActionIds.AddArc => AttachSketch(CadPrimitiveActions.AddArc(_bus, _document, command)),
            CadSessionActionIds.AddBox => CadDraftingActions.AddBox(_bus, _document, command),
            CadSessionActionIds.AddCylinder => CadPrimitiveActions.AddCylinder(_bus, _document, command),
            CadSessionActionIds.AddSphere => CadPrimitiveActions.AddSphere(_bus, _document, command),
            CadSessionActionIds.AddCone => CadPrimitiveActions.AddCone(_bus, _document, command),
            CadSessionActionIds.AddTube => CadPrimitiveActions.AddTube(_bus, _document, command),
            CadSessionActionIds.AddWedge => CadPrimitiveActions.AddWedge(_bus, _document, command),
            CadSessionActionIds.Copy => CadTransformActions.Copy(_bus, _document, command),
            CadSessionActionIds.Rotate => CadTransformActions.Rotate(_bus, _document, command),
            CadSessionActionIds.Scale => CadTransformActions.Scale(_bus, _document, command),
            CadSessionActionIds.PolarArray => CadTransformActions.PolarArray(_bus, _document, command),
            CadSessionActionIds.Offset => CadModify2dActions.Offset(_bus, _document, command),
            CadSessionActionIds.Trim => CadModify2dActions.Trim(_bus, _document, command),
            CadSessionActionIds.Extend => CadModify2dActions.Extend(_bus, _document, command),
            CadSessionActionIds.IsolateSubgraph => IsolateSubgraph(command),
            CadSessionActionIds.IsolateSpace => IsolateSpace(command),
            CadSessionActionIds.IsolateObjects => IsolateObjects(command),
            CadSessionActionIds.EndIsolateObjects => EndIsolateObjects(command),
            CadSessionActionIds.IsolateAsFile => IsolateAsFile(command),
            CadSessionActionIds.InsertReference => InsertReference(command),
            CadSessionActionIds.OpenReference => OpenReference(),
            CadSessionActionIds.ReloadReferences => ReloadReferences(),
            CadSessionActionIds.CommitWorkingSet => CommitWorkingSet(),
            CadSessionActionIds.SetWorkingSpace => SetWorkingSpace(command),
            CadSessionActionIds.LeaveWorkingSet => LeaveWorkingSet(),
            CadSessionActionIds.IncludeSupport => IncludeSupport(),
            CadSessionActionIds.Move => CadMoveAlignActions.Move(_bus, _document, command),
            CadSessionActionIds.Align => CadMoveAlignActions.Align(_bus, _document, command),
            CadSessionActionIds.SetLayerVisible => CadClassificationActions.SetLayerVisible(_document, command),
            CadSessionActionIds.SetLayerLocked => CadClassificationActions.SetLayerLocked(_document, command),
            CadSessionActionIds.SoloLayer => CadClassificationActions.SoloLayer(_document, command),
            CadSessionActionIds.AddLayer => CadClassificationActions.AddLayer(_document, command),
            CadSessionActionIds.SelectLayer => CadClassificationActions.SelectLayer(_document, command),
            CadSessionActionIds.SelectSpace => CadClassificationActions.SelectSpace(_document, command),
            CadSessionActionIds.SelectTag => CadClassificationActions.SelectTag(_document, command),
            CadSessionActionIds.FrameSelection => FrameSelection(),
            CadSessionActionIds.Rename => CadObjectActions.Rename(_bus, _document, command),
            CadSessionActionIds.Hide => CadObjectActions.SetVisible(_bus, _document, command, visible: false),
            CadSessionActionIds.Show => CadObjectActions.SetVisible(_bus, _document, command, visible: true),
            CadSessionActionIds.SetLayer => CadObjectActions.SetLayer(_bus, _document, command),
            CadSessionActionIds.SetTags => CadObjectActions.SetTags(_bus, _document, command),
            CadSessionActionIds.SetSpace => CadObjectActions.SetSpace(_bus, _document, command),
            CadSessionActionIds.RefreshMembership => CadClassificationActions.RefreshMembership(_document),
            CadSessionActionIds.SetLevel => CadObjectActions.SetLevel(_bus, _document, command),
            CadSessionActionIds.SetPose => CadObjectActions.SetPose(_bus, _document, command),
            CadSessionActionIds.SetCylinderNormal => CadObjectActions.SetCylinderNormal(_bus, _document, command),
            CadSessionActionIds.SetStandardView => SetStandardView(command),
            CadSessionActionIds.SetDisplayMode => SetDisplayMode(command),
            CadSessionActionIds.SetDraft3DLayout => SetDraft3DLayout(command),
            CadSessionActionIds.Measure => CadExchangeActions.Measure(_document),
            CadSessionActionIds.ExportStl => CadExchangeActions.ExportStl(_document, command),
            CadSessionActionIds.ExportObj => CadExchangeActions.ExportObj(_document, command),
            CadSessionActionIds.ExportStep => CadExchangeActions.ExportStep(_document, command),
            CadSessionActionIds.ExportDxf => CadExchangeActions.ExportDxf(_document, command),
            CadSessionActionIds.ImportDxf => ImportDxf(command),
            CadSessionActionIds.ImportStl => ImportMesh(CadSessionActionIds.ImportStl, command),
            CadSessionActionIds.ImportObj => ImportMesh(CadSessionActionIds.ImportObj, command),
            CadSessionActionIds.ImportStep => ImportMesh(CadSessionActionIds.ImportStep, command),
            CadSessionActionIds.ExportShadedPng => CadExchangeActions.ExportShadedPng(_document, command),
            CadSessionActionIds.ExportContactSheet => CadExchangeActions.ExportContactSheet(_document, command),
            CadSessionActionIds.ExportSvg => CadExchangeActions.ExportSvg(_document, command),
            CadSessionActionIds.ExportCycles => CadExchangeActions.ExportCycles(_document, command),
            CadSessionActionIds.RenderStill => RenderStill(command),
            CadSessionActionIds.SetIsolateLevel => SetIsolateLevel(command),
            CadSessionActionIds.Slope => SlopeSelection(),
            CadSessionActionIds.Column => ColumnSelection(),
            CadSessionActionIds.SetSliceTop => SetSliceTop(command),
            CadSessionActionIds.RenderCurrentView => RenderCurrentView(command),
            CadSessionActionIds.SetOrbit => SetOrbit(command),
            CadSessionActionIds.SetState => SetState(command),
            CadSessionActionIds.SetPreviewCamera => SetPreviewCamera(command),
            _ => Fail(id, $"Unknown action '{id}'.", "unknownAction"),
        };
    }

    private CadCommandResultDto AttachSketch(CadCommandResultDto result)
    {
        if (!result.Ok || _document.SelectedId is not { } id)
            return result;
        var entity = _document.Document.Entities.FirstOrDefault(e => e.Id == id);
        if (entity is not null)
            CadFeatureActions.AttachToActiveSketch(_document, entity);
        return result;
    }

    private static CadCommandDto WithMode(CadCommandDto command, string mode)
    {
        command.Mode = mode;
        return command;
    }

    private CadCommandResultDto ActSetStudioWorkspace(CadCommandDto command)
    {
        var raw = command.Workspace
                  ?? command.Kind
                  ?? (command.Properties is not null
                      && command.Properties.TryGetValue("workspace", out var w) ? w : null);
        if (string.IsNullOrWhiteSpace(raw))
            return Fail(CadSessionActionIds.SetStudioWorkspace, "workspace required (draft2d|draft3d|model|stage|rendering|simulation). walkabout enables Raylib walkabout rendering.", "badWorkspace");

        var key = raw.Trim().ToLowerInvariant() switch
        {
            "draft2d" or "draft_2d" or "2d" or "cad" or "plan" => "draft2d",
            "draft3d" or "draft_3d" or "3d" or "modeling" or "preview" => "draft3d",
            "walkabout" or "walk" => "walkabout",
            "model" or "mesh" => "model",
            "stage" or "stage/render" => "stage",
            "rendering" or "render" => "rendering",
            "simulation" or "simulate" or "validate" => "simulation",
            "ship" or "shipdesign" or "ship-designer" => "draft3d",
            _ => null,
        };
        if (key is null)
            return Fail(CadSessionActionIds.SetStudioWorkspace, $"Unknown workspace '{raw}'.", "badWorkspace");

        StudioWorkspaceRequested?.Invoke(key);
        return Ok(CadSessionActionIds.SetStudioWorkspace, $"Studio workspace → {key}.");
    }

    private CadCommandResultDto ActBridgeScene(CadCommandDto command)
    {
        var (result, scene) = CadDraftingActions.BridgeScene(_document, command);
        if (result.Ok)
        {
            LastBridgedScene = scene;
            SceneBridged?.Invoke(scene);
        }

        return result;
    }

    private CadCommandResultDto Open(CadCommandDto command)
    {
        if (string.IsNullOrWhiteSpace(command.Path) || !File.Exists(command.Path))
            return Fail(CadSessionActionIds.Open, "path required / missing.", "badPath");
        _document.OpenFromPath(command.Path);
        _bus.Clear();
        _settings.Save();
        return Ok(CadSessionActionIds.Open, $"Opened {Path.GetFileName(command.Path)}.");
    }

    private CadCommandResultDto Reload()
    {
        var path = _document.DocumentPath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return Fail(CadSessionActionIds.Reload, "No open CAD file to reload.", "badPath");

        var selected = _document.SelectedIds.Count > 0
            ? _document.SelectedIds.ToArray()
            : _document.SelectedId is { } id ? [id] : [];
        _document.OpenFromPath(path);
        _bus.Clear();
        var keep = selected.Where(item => _document.Document.Entities.Any(entity => entity.Id == item)).ToArray();
        if (keep.Length > 0)
            _document.SelectEntities(keep);
        return Ok(CadSessionActionIds.Reload, $"Reloaded {Path.GetFileName(path)}.");
    }

    private CadCommandResultDto SetState(CadCommandDto command)
    {
        var channel = command.Prompt ?? command.Kind;
        if (string.IsNullOrWhiteSpace(channel))
            return Fail(CadSessionActionIds.SetState, "State channel id required.", "badArgs");
        if (!TryStateValue(command, out var value))
            return Fail(CadSessionActionIds.SetState, "State value required.", "badArgs");
        try
        {
            _bus.Execute(new SetCadStateCommand(channel, value));
            return Ok(CadSessionActionIds.SetState, $"Set {channel} to {value:0.###}.");
        }
        catch (Exception ex) when (ex is InvalidOperationException or InvalidDataException)
        {
            return Fail(CadSessionActionIds.SetState, ex.Message, "badState");
        }
    }

    private CadCommandResultDto SetPreviewCamera(CadCommandDto command)
    {
        if (Editor is null)
            return Fail(CadSessionActionIds.SetPreviewCamera, "No Draft 3D viewport is attached.", "noEditor");
        var orbit = Editor.Draft3DViewport.Orbit;
        if (TryOrbitValue(command, "yaw", out var yaw))
            orbit.Yaw = yaw;
        if (TryOrbitValue(command, "pitch", out var pitch))
            orbit.Pitch = pitch;
        if (TryOrbitValue(command, "distance", out var distance))
            orbit.Distance = System.Math.Clamp(distance, orbit.MinDistance, orbit.MaxDistance);
        if (TryOrbitValue(command, "fov", out var fov) && fov > 1f)
            orbit.FieldOfViewDegrees = fov;
        if (TryOrbitValue(command, "tx", out var tx)
            && TryOrbitValue(command, "ty", out var ty)
            && TryOrbitValue(command, "tz", out var tz))
            orbit.SnapTarget(new System.Numerics.Vector3(tx, ty, tz));
        Editor.Draft3DViewport.Refresh();
        return Ok(CadSessionActionIds.SetPreviewCamera, "Preview camera updated.");
    }

    private static bool TryStateValue(CadCommandDto command, out float value)
    {
        value = 0f;
        if (command.Properties is not null
            && command.Properties.TryGetValue("value", out var raw)
            && float.TryParse(raw, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out value))
            return true;
        if (command.Elevation is { } elevation)
        {
            value = elevation;
            return true;
        }

        return false;
    }

    private CadCommandResultDto Save(CadCommandDto command)
    {
        var path = string.IsNullOrWhiteSpace(command.Path) ? _document.DocumentPath : command.Path!;
        if (string.IsNullOrWhiteSpace(path))
            return Fail(CadSessionActionIds.Save, "path required / missing.", "badPath");
        _document.SaveTo(path);
        _settings.Save();
        return Ok(CadSessionActionIds.Save, $"Saved {Path.GetFileName(path)}.");
    }

    private CadCommandResultDto DeleteSelection()
    {
        var ids = CadObjectActions.Selection(_document, new CadCommandDto());
        if (ids.Count == 0)
            return Fail(CadSessionActionIds.DeleteSelection, "Nothing selected.", "noSelection");
        _bus.Execute(new DeleteEntitiesCommand(ids));
        return Ok(CadSessionActionIds.DeleteSelection, ids.Count == 1 ? "Deleted." : $"Deleted {ids.Count}.");
    }

    private CadCommandResultDto IsolateSubgraph(CadCommandDto command)
    {
        var local = !string.Equals(command.Mode, "document", StringComparison.OrdinalIgnoreCase);
        _document.IsolateSelection(local);
        FitHandler?.Invoke();
        Editor?.Fit();
        return Ok(CadSessionActionIds.IsolateSubgraph, WorkingSetMessage());
    }

    private CadCommandResultDto IsolateSpace(CadCommandDto command)
    {
        var local = !string.Equals(command.Mode, "document", StringComparison.OrdinalIgnoreCase);
        var space = command.Kind
                    ?? command.Prompt
                    ?? (command.Properties is not null && command.Properties.TryGetValue("space", out var named) ? named : null);
        _document.IsolateSpace(space, local);
        FitHandler?.Invoke();
        Editor?.Fit();
        return Ok(CadSessionActionIds.IsolateSpace, WorkingSetMessage());
    }

    private CadCommandResultDto IsolateObjects(CadCommandDto command)
    {
        if (command.MemberIds is { } members)
        {
            return _document.IsolateObjectMembers(members)
                ? Ok(CadSessionActionIds.IsolateObjects, "Hid other objects in the viewport. Restore visibility to show them again.")
                : Fail(CadSessionActionIds.IsolateObjects, "No objects in this branch can be shown.", "noSelection");
        }

        _document.IsolateObjects();
        FitHandler?.Invoke();
        Editor?.Fit();
        return Ok(CadSessionActionIds.IsolateObjects, "Isolated the selected objects. End isolate to show the rest.");
    }

    private CadCommandResultDto EndIsolateObjects(CadCommandDto command)
    {
        if (!_document.ObjectsIsolated)
            return Fail(CadSessionActionIds.EndIsolateObjects, "No object isolation is active.", "noIsolation");
        _document.EndIsolateObjects();
        if (!string.Equals(command.Mode, "keep-view", StringComparison.OrdinalIgnoreCase))
        {
            FitHandler?.Invoke();
            Editor?.Fit();
        }
        return Ok(CadSessionActionIds.EndIsolateObjects, "Ended object isolation.");
    }

    private CadCommandResultDto IsolateAsFile(CadCommandDto command)
    {
        var path = _document.IsolateAsFile(command.Path ?? command.Prompt ?? command.Kind);
        FitHandler?.Invoke();
        Editor?.Fit();
        return Ok(CadSessionActionIds.IsolateAsFile, $"Isolated as file {Path.GetFileName(path)}.", [path]);
    }

    private CadCommandResultDto InsertReference(CadCommandDto command)
    {
        if (string.IsNullOrWhiteSpace(command.Path) || !File.Exists(command.Path))
            return Fail(CadSessionActionIds.InsertReference, "path required / missing.", "badPath");
        var name = command.Prompt ?? command.Kind ?? Path.GetFileNameWithoutExtension(command.Path);
        var x = command.Center is { Length: >= 1 } ? command.Center[0] : 0f;
        var y = command.Center is { Length: >= 2 } ? command.Center[1] : 0f;
        var z = command.Center is { Length: >= 3 } ? command.Center[2] : 0f;
        _document.InsertReference(command.Path, name, x, y, z);
        return Ok(CadSessionActionIds.InsertReference, $"Inserted reference {name}.");
    }

    private CadCommandResultDto OpenReference()
    {
        var path = _document.ReferencePathOfSelection();
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return Fail(CadSessionActionIds.OpenReference, "Select a referenced CADJSON insert.", "noReference");
        return Ok(CadSessionActionIds.OpenReference, path, [path]);
    }

    private CadCommandResultDto ReloadReferences()
    {
        _document.ReloadReferences();
        return Ok(CadSessionActionIds.ReloadReferences, "Reloaded referenced CADJSON files.");
    }

    private CadCommandResultDto CommitWorkingSet()
    {
        _document.CommitWorkingSet();
        FitHandler?.Invoke();
        Editor?.Fit();
        return Ok(CadSessionActionIds.CommitWorkingSet, "Applied the isolation to the model.");
    }

    private CadCommandResultDto SetWorkingSpace(CadCommandDto command)
    {
        var mode = (command.Mode ?? command.Kind ?? "local").Trim().ToLowerInvariant();
        var local = mode is not ("document" or "global");
        _document.SetWorkingSpaceMode(local);
        return Ok(CadSessionActionIds.SetWorkingSpace, WorkingSetMessage());
    }

    private CadCommandResultDto LeaveWorkingSet()
    {
        if (!_document.InWorkingSet)
            return Fail(CadSessionActionIds.LeaveWorkingSet, "No isolation is open.", "noWorkingSet");
        _document.DiscardWorkingSet();
        FitHandler?.Invoke();
        Editor?.Fit();
        return Ok(CadSessionActionIds.LeaveWorkingSet, "Left isolation without applying edits.");
    }

    private CadCommandResultDto IncludeSupport()
    {
        if (!_document.InWorkingSet)
            return Fail(CadSessionActionIds.IncludeSupport, "No isolation is open.", "noWorkingSet");
        try
        {
            var added = _document.IncludeSupports();
            FitHandler?.Invoke();
            Editor?.Fit();
            return Ok(CadSessionActionIds.IncludeSupport, $"Added {added} supporting solid{(added == 1 ? "" : "s")}. {WorkingSetMessage()}");
        }
        catch (InvalidOperationException ex)
        {
            return Fail(CadSessionActionIds.IncludeSupport, ex.Message, "noSupport");
        }
    }

    private CadCommandResultDto SlopeSelection()
    {
        var ids = _document.SelectedIds.Count > 0
            ? _document.SelectedIds.ToArray()
            : _document.SelectedId is { } id ? [id] : [];
        if (ids.Length == 0)
            return Fail(CadSessionActionIds.Slope, "Select one or more solids to slope.", "noSelection");
        try
        {
            var host = CadSolidReshape.Slope(_document.Document, ids);
            _document.SetSelection(host);
            _document.MarkDirty();
            Editor?.Fit();
            return Ok(CadSessionActionIds.Slope, "Sloped the selected solids.");
        }
        catch (InvalidOperationException ex)
        {
            return Fail(CadSessionActionIds.Slope, ex.Message, "badSelection");
        }
    }

    private CadCommandResultDto ColumnSelection()
    {
        if (_document.SelectedId is not { } id)
            return Fail(CadSessionActionIds.Column, "Select a solid to turn into a column.", "noSelection");
        try
        {
            CadSolidReshape.Column(_document.Document, id);
            _document.MarkDirty();
            Editor?.Fit();
            return Ok(CadSessionActionIds.Column, "Turned the selected solid into a column.");
        }
        catch (InvalidOperationException ex)
        {
            return Fail(CadSessionActionIds.Column, ex.Message, "badSelection");
        }
    }

    private CadCommandResultDto SetSliceTop(CadCommandDto command)
    {
        if (command.Snap == false || string.Equals(command.Mode, "off", StringComparison.OrdinalIgnoreCase))
        {
            _document.SliceTopY = null;
            Editor?.Draft3DViewport.RefreshAfterVisibilityChange();
            return Ok(CadSessionActionIds.SetSliceTop, "Slice top off.");
        }

        var elevation = command.Elevation
                        ?? SliceElevationForView(_document.Document)
                        ?? (_settings.Settings.DrawElevation + 2.4f);
        _document.SliceTopY = elevation;
        Editor?.Draft3DViewport.RefreshAfterVisibilityChange();
        return Ok(CadSessionActionIds.SetSliceTop, $"Sliced top at {elevation:0.###} m.");
    }

    private static float? SliceElevationForView(CadDocument document)
    {
        return CadDocumentHierarchy.SliceElevation(document)
               ?? CadDocumentHierarchy.SliceThroughModel(document);
    }

    private CadCommandResultDto RenderCurrentView(CadCommandDto command)
    {
        var viewport = Editor?.Draft3DViewport;
        if (viewport is null)
            return Fail(CadSessionActionIds.RenderCurrentView, "No Draft 3D viewport.", "noViewport");

        var path = command.Path;
        if (string.IsNullOrWhiteSpace(path))
        {
            var root = Path.GetDirectoryName(_document.DocumentPath) ?? _settings.WorkspacePath;
            path = CadViewportExporter.AllocatePath(root, "current-view");
        }

        var ok = InvokeOnUi(() => CadViewportExporter.TryExportPlanPng(viewport, path!));
        return ok
            ? Ok(CadSessionActionIds.RenderCurrentView, path!, [path!])
            : Fail(CadSessionActionIds.RenderCurrentView, "Could not capture the current view.", "capture");
    }

    private CadCommandResultDto SetStandardView(CadCommandDto command)
    {
        var name = command.Kind ?? command.Mode ?? command.Prompt;
        if (!CadDraft3DViewport.TryParseStandardView(name, out var view))
            return Fail(CadSessionActionIds.SetStandardView, "Use iso, top, bottom, front, back, left, or right.", "badArgs");
        if (Editor is null)
            return Fail(CadSessionActionIds.SetStandardView, "No Draft 3D viewport is attached.", "noEditor");
        Editor.SetStandardView(view);
        return Ok(CadSessionActionIds.SetStandardView, $"View {view}.");
    }

    private CadCommandResultDto SetOrbit(CadCommandDto command)
    {
        if (Editor is null)
            return Fail(CadSessionActionIds.SetOrbit, "No Draft 3D viewport is attached.", "noEditor");
        if (!TryOrbitValue(command, "yaw", out var yaw) || !TryOrbitValue(command, "pitch", out var pitch))
            return Fail(CadSessionActionIds.SetOrbit, "Provide yaw and pitch in radians.", "badArgs");
        Editor.Draft3DViewport.SetOrbit(yaw, pitch);
        return Ok(CadSessionActionIds.SetOrbit, $"Orbit yaw {yaw:0.###} pitch {pitch:0.###}.");
    }

    private static bool TryOrbitValue(CadCommandDto command, string key, out float value)
    {
        value = 0f;
        return command.Properties is not null
               && command.Properties.TryGetValue(key, out var raw)
               && float.TryParse(raw, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out value);
    }

    private CadCommandResultDto SetDisplayMode(CadCommandDto command)
    {
        var name = command.Kind ?? command.Mode ?? command.Prompt;
        if (!CadDraftDisplayModeParser.TryParse(name, out var mode))
            return Fail(CadSessionActionIds.SetDisplayMode, "Use wire, hidden, simple, shaded, or shadededges.", "badArgs");
        if (command.Properties is not null
            && command.Properties.TryGetValue("pane", out var paneRaw)
            && int.TryParse(paneRaw, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var pane))
        {
            Editor?.SetPaneDisplayMode(pane, mode);
            return Ok(CadSessionActionIds.SetDisplayMode, $"Display {CadDraftDisplayModeParser.ToStorage(mode)} in view {pane}.");
        }

        _settings.Settings.DisplayMode = CadDraftDisplayModeParser.ToStorage(mode);
        Editor?.SetDisplayMode(mode);
        return Ok(CadSessionActionIds.SetDisplayMode, $"Display {CadDraftDisplayModeParser.ToStorage(mode)}.");
    }

    private CadCommandResultDto SetDraft3DLayout(CadCommandDto command)
    {
        var name = command.Kind ?? command.Mode ?? command.Prompt;
        if (!CadDraft3DLayoutParser.TryParse(name, out var layout))
            return Fail(CadSessionActionIds.SetDraft3DLayout, "Use single or quad.", "badArgs");
        if (Editor is null)
            return Fail(CadSessionActionIds.SetDraft3DLayout, "No Draft 3D viewport is attached.", "noEditor");
        Editor.SetDraft3DLayout(layout);
        return Ok(CadSessionActionIds.SetDraft3DLayout, $"Layout {CadDraft3DLayoutParser.ToStorage(layout)}.");
    }

    private CadCommandResultDto RenderStill(CadCommandDto command)
    {
        var engine = (command.Kind ?? command.Tool ?? "software").Trim().ToLowerInvariant();
        if (engine is "raylib" or "model" or "scene" or "opengl" or "cpu" or "ilgpu" or "vulkan" or "scene-raylib" or "cycles")
        {
            if (RenderStillHook is not null)
                return RenderStillHook(command);
            if (engine is "raylib" or "model")
            {
                command.Kind ??= "model";
                var result = ExportModel(command);
                return result.Ok
                    ? Ok(CadSessionActionIds.RenderStill, result.Message, result.Paths)
                    : Fail(CadSessionActionIds.RenderStill, result.Message ?? "Raylib still failed.", result.ErrorCode ?? "raylib");
            }

            if (engine is "cycles")
                return CadExchangeActions.RenderStill(_document, command);

            return Fail(CadSessionActionIds.RenderStill, "Stage host required for Scene stills.", "noHost");
        }

        return CadExchangeActions.RenderStill(_document, command);
    }

    private CadCommandResultDto SetIsolateLevel(CadCommandDto command)
    {
        if (command.Snap is not { } isolate)
            return Fail(CadSessionActionIds.SetIsolateLevel, "snap true or false required.", "badArgs");
        _settings.Settings.IsolateLevel = isolate;
        Editor?.Fit();
        return Ok(CadSessionActionIds.SetIsolateLevel, isolate ? "Isolate level on." : "Isolate level off.");
    }

    private CadCommandResultDto ImportDxf(CadCommandDto command)
    {
        var result = CadExchangeActions.ImportDxf(_document, command);
        if (result.Ok)
        {
            FitHandler?.Invoke();
            Editor?.Fit();
        }

        return result;
    }

    private CadCommandResultDto ImportMesh(string actionId, CadCommandDto command)
    {
        var result = actionId switch
        {
            CadSessionActionIds.ImportStl => CadExchangeActions.ImportStl(_document, command),
            CadSessionActionIds.ImportObj => CadExchangeActions.ImportObj(_document, command),
            _ => CadExchangeActions.ImportStep(_document, command),
        };
        if (result.Ok)
        {
            FitHandler?.Invoke();
            Editor?.Fit();
        }

        return result;
    }

    private CadCommandResultDto FrameSelection()
    {
        if (Editor is not null)
            Editor.FrameSelection();
        else
            FitHandler?.Invoke();
        return Ok(CadSessionActionIds.FrameSelection, "Framed the selection.");
    }

    private string WorkingSetMessage()
    {
        var mode = CadWorkFrame.IsLocal(_document.Document) ? "local" : "document";
        var origin = CadWorkFrame.OriginOf(_document.Document);
        var space = CadWorkFrame.SpaceOf(_document.Document);
        var spaceText = string.IsNullOrWhiteSpace(space) ? "" : $" space {space}";
        return $"Isolation {_document.Document.Entities.Count} entities{spaceText} in {mode} space, origin {origin[0]:0.###},{origin[1]:0.###},{origin[2]:0.###}.";
    }

    private CadCommandResultDto Select(CadCommandDto command)
    {
        var additive = command.Properties is not null
                       && command.Properties.TryGetValue("additive", out var a)
                       && string.Equals(a, "true", StringComparison.OrdinalIgnoreCase);
        if (command.MemberIds is { Length: > 0 })
        {
            _document.SelectEntities(command.MemberIds);
            return Ok(CadSessionActionIds.Select, $"Selected {command.MemberIds.Length}.");
        }

        if (command.EntityId is null)
        {
            var name = (command.Prompt ?? command.Kind ?? "").Trim();
            if (name.Length > 0)
            {
                var matches = _document.Document.Entities
                    .Where(entity => string.Equals(entity.Name, name, StringComparison.OrdinalIgnoreCase))
                    .ToList();
                if (matches.Count == 0)
                    return Fail(CadSessionActionIds.Select, $"No object named '{name}'.", "badName");
                if (matches.Count > 1)
                    return Fail(CadSessionActionIds.Select, $"Object name '{name}' is ambiguous.", "ambiguousName");
                _document.SetSelection(matches[0].Id, additive);
                return Ok(CadSessionActionIds.Select, $"Selected {matches[0].Name}.");
            }
        }

        _document.SetSelection(command.EntityId, additive);
        return Ok(CadSessionActionIds.Select, command.EntityId is null ? "Cleared selection." : $"Selected {command.EntityId}.");
    }

    private CadCommandResultDto SetTool(CadCommandDto command)
    {
        var tool = (command.Tool ?? "").Trim().ToLowerInvariant();
        var kind = tool switch
        {
            "line" => CadToolKind.Line,
            "circle" => CadToolKind.Circle,
            "rect" or "rectangle" => CadToolKind.Rect,
            "spline" => CadToolKind.Spline,
            "polyline" or "pline" => CadToolKind.Polyline,
            "arc" => CadToolKind.Arc,
            "wall" => CadToolKind.Wall,
            "dimension" or "dim" => CadToolKind.Dimension,
            "select" or "" => CadToolKind.Select,
            "move" => CadToolKind.Move,
            _ => (CadToolKind?)null,
        };
        if (kind is null)
            return Fail(CadSessionActionIds.SetTool, $"Unknown tool '{command.Tool}'.", "badTool");
        _dispatcher.EnterTool(kind.Value);
        return Ok(CadSessionActionIds.SetTool, $"Tool {kind}.");
    }

    private CadCommandResultDto SetViewMode(CadCommandDto command)
    {
        // Legacy draft/model + new workspace names
        var workspace = CadWorkspaceMapping.Parse(command.Workspace ?? command.ViewMode);
        return ApplyWorkspace(CadSessionActionIds.SetViewMode, workspace);
    }

    private CadCommandResultDto SetWorkspace(CadCommandDto command)
    {
        var workspace = CadWorkspaceMapping.Parse(command.Workspace ?? command.ViewMode);
        return ApplyWorkspace(CadSessionActionIds.SetWorkspace, workspace);
    }

    private CadCommandResultDto ApplyWorkspace(string actionId, CadWorkspace workspace)
    {
        if (Editor is not null)
        {
            Editor.SetWorkspace(workspace);
            if (Editor.ModelRenderer is not null)
                Editor.ModelRenderer.Workspace = workspace;
        }
        else
            _settings.Settings.ViewMode = CadWorkspaceMapping.ToStorage(workspace);
        return Ok(actionId, $"Workspace {CadWorkspaceMapping.ToDisplay(workspace)}.");
    }

    private CadCommandResultDto SetSelectionMode(CadCommandDto command)
    {
        var mode = ParseSelectionMode(command.SelectionMode);
        _document.SetSelectionMode(mode);
        if (Editor is not null)
            Editor.SetSelectionMode(mode);
        return Ok(CadSessionActionIds.SetSelectionMode, $"Selection {mode}.");
    }

    private static CadSelectionMode ParseSelectionMode(string? raw) =>
        (raw ?? "object").Trim().ToLowerInvariant() switch
        {
            "body" => CadSelectionMode.Body,
            "sketch" or "sketchelement" => CadSelectionMode.SketchElement,
            "island" or "meshisland" => CadSelectionMode.MeshIsland,
            "face" or "polygon" => CadSelectionMode.Face,
            "edge" => CadSelectionMode.Edge,
            "vertex" or "point" => CadSelectionMode.Vertex,
            "material" or "materialslot" => CadSelectionMode.MaterialSlot,
            "light" => CadSelectionMode.Light,
            "camera" => CadSelectionMode.Camera,
            _ => CadSelectionMode.Object,
        };

    private CadCommandResultDto ActBoolean(CadCommandDto command)
    {
        var target = command.TargetId ?? command.EntityId ?? _document.SelectedId;
        var cutter = command.CutterId
                     ?? (_document.SelectedIds.Count >= 2 ? _document.SelectedIds[1] : (Guid?)null);
        if (target is null || cutter is null)
            return Fail(CadSessionActionIds.Boolean, "Need targetId and cutterId (or two selected).", "badArgs");
        var id = CadModelingActions.AddBoolean(_bus, target.Value, cutter.Value, command.Operation ?? "subtract");
        return Ok(CadSessionActionIds.Boolean, $"Boolean {id}.");
    }

    private CadCommandResultDto ActSymmetry(CadCommandDto command)
    {
        var source = command.SourceId ?? command.EntityId ?? _document.SelectedId;
        if (source is null)
            return Fail(CadSessionActionIds.Symmetry, "Need source selection.", "noSelection");
        var id = CadModelingActions.AddSymmetry(_bus, source.Value, merge: command.MergeAtPlane ?? true);
        return Ok(CadSessionActionIds.Symmetry, $"Symmetry {id}.");
    }

    private CadCommandResultDto ActClone(CadCommandDto command)
    {
        var source = command.SourceId ?? command.EntityId ?? _document.SelectedId;
        if (source is null)
            return Fail(CadSessionActionIds.Clone, "Need source selection.", "noSelection");
        var realization = command.Realization ?? "instances";
        if (command.Axis is { Length: >= 3 } && command.StepRadians is { } step)
        {
            var count = command.Counts is { Length: >= 1 } ? command.Counts[0] : 6;
            var id = CadModelingActions.AddRadialClone(_bus, source.Value, count, command.Axis, step, realization);
            return Ok(CadSessionActionIds.Clone, $"Radial cloner {id}.");
        }

        var counts = command.Counts is { Length: >= 3 } ? command.Counts : [3, 1, 1];
        var spacing = command.Spacing is { Length: >= 3 } ? command.Spacing : [1f, 0f, 0f];
        var linearId = CadModelingActions.AddClone(_bus, source.Value, counts, spacing, realization);
        return Ok(CadSessionActionIds.Clone, $"Cloner {linearId}.");
    }

    private CadCommandResultDto ActInstance(CadCommandDto command)
    {
        var prototype = command.PrototypeId ?? command.SourceId ?? command.EntityId ?? _document.SelectedId;
        if (prototype is null)
            return Fail(CadSessionActionIds.Instance, "Need prototype selection.", "noSelection");
        CadTransform? xf = null;
        if (command.Center is { Length: >= 3 })
            xf = new CadTransform { Center = command.Center };
        var id = CadModelingActions.AddInstance(_bus, prototype.Value, xf);
        return Ok(CadSessionActionIds.Instance, $"Instance {id}.");
    }

    private CadCommandResultDto ActConnect(CadCommandDto command)
    {
        var members = command.MemberIds is { Length: > 0 }
            ? command.MemberIds
            : _document.SelectedIds.ToArray();
        if (members.Length < 1 && _document.SelectedId is { } one)
            members = [one];
        if (members.Length < 1)
            return Fail(CadSessionActionIds.Connect, "Need member ids.", "noSelection");
        var id = CadModelingActions.AddConnect(_bus, _document, members, command.Mode ?? "group");
        return Ok(CadSessionActionIds.Connect, $"Connect {id}.");
    }

    private CadCommandResultDto ActSplit(CadCommandDto command)
    {
        var source = command.SourceId ?? command.EntityId ?? _document.SelectedId;
        if (source is null)
            return Fail(CadSessionActionIds.Split, "Need source selection.", "noSelection");
        var id = CadModelingActions.AddSplit(_bus, source.Value);
        return Ok(CadSessionActionIds.Split, $"Split {id}.");
    }

    private CadCommandResultDto ActMeshFromSolid(CadCommandDto command)
    {
        var source = command.SourceId ?? command.EntityId ?? _document.SelectedId;
        if (source is null)
            return Fail(CadSessionActionIds.MeshFromSolid, "Need CAD solid selection.", "noSelection");
        var id = CadModelingActions.AddMeshFromSolid(_bus, source.Value, command.LinkMode ?? "linked");
        return Ok(CadSessionActionIds.MeshFromSolid, $"MeshFromSolid {id}.");
    }

    private CadCommandResultDto ActWeld(CadCommandDto command)
    {
        var input = command.SourceId ?? command.EntityId ?? _document.SelectedId;
        if (input is null)
            return Fail(CadSessionActionIds.Weld, "Need mesh input.", "noSelection");
        var id = CadModelingActions.AddWeld(_bus, input.Value, command.Tolerance ?? 1e-4f);
        return Ok(CadSessionActionIds.Weld, $"Weld {id}.");
    }

    private CadCommandResultDto ActOptimize(CadCommandDto command)
    {
        var input = command.SourceId ?? command.EntityId ?? _document.SelectedId;
        if (input is null)
            return Fail(CadSessionActionIds.Optimize, "Need mesh input.", "noSelection");
        var id = CadModelingActions.AddOptimize(_bus, input.Value);
        return Ok(CadSessionActionIds.Optimize, $"Optimize {id}.");
    }

    private CadCommandResultDto ActBridge(CadCommandDto command)
    {
        var input = command.SourceId ?? command.EntityId ?? _document.SelectedId;
        if (input is null)
            return Fail(CadSessionActionIds.Bridge, "Need mesh input.", "noSelection");
        var id = CadModelingActions.AddBridge(_bus, input.Value);
        return Ok(CadSessionActionIds.Bridge, $"Bridge {id}.");
    }

    private CadCommandResultDto ActMaterial(CadCommandDto command)
    {
        var id = CadModelingActions.AddMaterial(_bus, command.EntityId ?? _document.SelectedId);
        return Ok(CadSessionActionIds.AddMaterial, $"Material {id}.");
    }

    private CadCommandResultDto ActLight(CadCommandDto command)
    {
        var id = CadModelingActions.AddLight(_bus, command.EntityId);
        return Ok(CadSessionActionIds.AddLight, $"Light {id}.");
    }

    private CadCommandResultDto ActCamera(CadCommandDto command)
    {
        var id = CadModelingActions.AddCamera(_bus, command.EntityId ?? _document.SelectedId);
        return Ok(CadSessionActionIds.AddCamera, $"Camera {id}.");
    }

    private CadCommandResultDto SetElevation(CadCommandDto command)
    {
        if (command.Elevation is not { } y)
            return Fail(CadSessionActionIds.SetElevation, "elevation required.", "badElevation");
        _settings.Settings.DrawElevation = y;
        return Ok(CadSessionActionIds.SetElevation, $"Elevation {y}.");
    }

    private CadCommandResultDto SetSnap(CadCommandDto command)
    {
        if (command.Snap is not { } snap)
            return Fail(CadSessionActionIds.SetSnap, "snap required.", "badSnap");
        _settings.Settings.SnapToGrid = snap;
        return Ok(CadSessionActionIds.SetSnap, snap ? "Snap on." : "Snap off.");
    }

    private CadCommandResultDto SetGrid(CadCommandDto command)
    {
        if (command.GridStep is not { } step || step <= 0)
            return Fail(CadSessionActionIds.SetGrid, "gridStep required.", "badGrid");
        _settings.Settings.GridStep = step;
        return Ok(CadSessionActionIds.SetGrid, $"Grid {step}.");
    }

    private CadCommandResultDto SetAxisLock(CadCommandDto command)
    {
        var raw = command.Kind
                  ?? command.Tool
                  ?? (command.Properties is not null
                      && command.Properties.TryGetValue("axis", out var a) ? a : null)
                  ?? "none";
        var axis = raw.Trim().ToLowerInvariant() switch
        {
            "x" or "lockx" => "x",
            "y" or "locky" => "y",
            "z" or "lockz" => "z",
            "none" or "off" or "" => "none",
            _ => null,
        };
        if (axis is null)
            return Fail(CadSessionActionIds.SetAxisLock, "axis must be none|x|y|z.", "badAxis");
        _settings.Settings.AxisLock = axis;
        return Ok(CadSessionActionIds.SetAxisLock, $"Axis lock → {axis}.");
    }

    private CadCommandResultDto RunCommand(CadCommandDto command)
    {
        if (string.IsNullOrWhiteSpace(command.Prompt))
            return Fail(CadSessionActionIds.RunCommand, "prompt required.", "badPrompt");
        var msg = _dispatcher.TryDispatch(command.Prompt);
        // CadCommandDispatcher: null = success; non-null = error / usage message.
        if (msg is null)
            return Ok(CadSessionActionIds.RunCommand, _dispatcher.LastReport ?? "OK.");
        return Fail(CadSessionActionIds.RunCommand, msg, "dispatchFailed");
    }

    private CadCommandResultDto ExportPlan(CadCommandDto command)
    {
        var root = ResolveExportRoot(command);
        var path = string.IsNullOrWhiteSpace(command.Path)
            ? CadViewportExporter.AllocatePath(root, command.Kind ?? "plan")
            : command.Path!;
        if (PlanViewport is null)
            return Fail(CadSessionActionIds.ExportPlanPng, "No plan viewport.", "noPlan");
        var ok = InvokeOnUi(() =>
        {
            if (PlanViewport.IsVisible
                && PlanViewport.Bounds.Width >= 2 && PlanViewport.Bounds.Height >= 2
                && CadViewportExporter.TryExportPlanPng(PlanViewport, path))
                return true;
            CadPreview.WritePng(
                _document.Document,
                path,
                new CadView().Orbit(0f).Elevation(89f));
            return File.Exists(path);
        });
        if (!ok)
            return Fail(CadSessionActionIds.ExportPlanPng, "Plan PNG failed.", "exportFailed");
        RememberExport(path);
        return Ok(CadSessionActionIds.ExportPlanPng, path, [path]);
    }

    private CadCommandResultDto ExportModel(CadCommandDto command)
    {
        var host = ModelHost;
        if (host is null)
            return Fail(command.ActionId, "No Raylib host.", "noHost");
        var root = ResolveExportRoot(command);
        var path = string.IsNullOrWhiteSpace(command.Path)
            ? CadViewportExporter.AllocatePath(root, command.Kind ?? "model")
            : command.Path!;
        var okPath = WaitForUiTask(InvokeOnUiAsync(() => CadViewportExporter.ExportModelPngAsync(host, path)));
        if (okPath is null)
            return Fail(command.ActionId, "Model PNG failed.", "exportFailed");
        RememberExport(okPath);
        return Ok(command.ActionId, okPath, [okPath]);
    }

    private CadCommandResultDto ExportTour(CadCommandDto command)
    {
        if (AsyncExportHook is not null)
            return WaitForUiTask(AsyncExportHook(command));
        return Fail(CadSessionActionIds.ExportViewTour, "No view tour hook registered.", "noTour");
    }

    private CadCommandResultDto ExportPhys(CadCommandDto command)
    {
        var path = string.IsNullOrWhiteSpace(command.Path)
            ? _settings.PhysDocumentPath
            : command.Path!;
        CadViewportExporter.ExportPhys(_document.Document, path, Path.GetFileName(_document.DocumentPath));
        RememberExport(path);
        return Ok(CadSessionActionIds.ExportPhys, path, [path]);
    }

    private CadCommandResultDto DrawSubject(string actionId, CadCommandDto command)
    {
        var subjectId = command.SubjectId;
        if (string.IsNullOrWhiteSpace(subjectId))
            subjectId = CommandArgument(command, "subjectId");
        if (string.IsNullOrWhiteSpace(subjectId))
            return Fail(actionId, "subjectId required.", "badSubject");
        if (_document.Hierarchy is not { } hierarchy)
            return Fail(actionId, "A semantic hierarchy must be bound before drawing.", "noHierarchy");

        var request = new DrawingRequest(
            subjectId,
            [new DrawingViewDefinition(
                "plan",
                DrawingViewKind.Orthographic,
                StandardViewOrientation.PlanSternLeft,
                Title: "Plan")],
            new DrawingReferenceSet(DrawingReferenceFlags.None),
            new DimensionPolicy(),
            DrawingNumber: CommandArgument(command, "drawingNumber"),
            Title: _document.Document.Name);
        var result = UniversalDrawingEngine.Render(request, _document.Document, hierarchy);

        var root = ResolveDrawingExportRoot(command);
        Directory.CreateDirectory(root);
        var requestedName = string.IsNullOrWhiteSpace(command.Path)
            ? $"{FileNameStem(subjectId)}.drawing.manifest.json"
            : Path.GetFileName(command.Path);
        var path = Path.Combine(root, requestedName);
        File.WriteAllText(path, UniversalDrawingEngine.RenderManifestJson(result.Manifest));
        RememberExport(path);

        return result.Manifest.Ok
            ? Ok(actionId, path, [path])
            : new CadCommandResultDto
            {
                Ok = false,
                ActionId = actionId,
                Message = $"Drawing manifest written with diagnostics: {path}",
                ErrorCode = "drawingFailed",
                Paths = [path],
            };
    }

    private string ResolveExportRoot(CadCommandDto command) =>
        !string.IsNullOrWhiteSpace(command.ExportRoot)
            ? command.ExportRoot!
            : ExportRoot ?? Path.Combine(_settings.DataRoot, "exports");

    private string ResolveDrawingExportRoot(CadCommandDto command) =>
        !string.IsNullOrWhiteSpace(command.ExportRoot)
            ? command.ExportRoot!
            : ExportRoot ?? _document.WorkspacePath;

    private void RememberExport(string path)
    {
        _recentExports.Insert(0, path);
        while (_recentExports.Count > 12)
            _recentExports.RemoveAt(_recentExports.Count - 1);
    }

    private CadActionDto[] BuildActions() =>
    [
        A(CadSessionActionIds.New, "New", true),
        A(CadSessionActionIds.Open, "Open", true),
        A(CadSessionActionIds.Reload, "Reload open CAD file", !string.IsNullOrWhiteSpace(_document.DocumentPath), "No open file"),
        A(CadSessionActionIds.Save, "Save", true),
        A(CadSessionActionIds.Undo, "Undo", _bus.CanUndo, _bus.CanUndo ? null : "Nothing to undo"),
        A(CadSessionActionIds.Redo, "Redo", _bus.CanRedo, _bus.CanRedo ? null : "Nothing to redo"),
        A(CadSessionActionIds.DeleteSelection, "Delete selection",
            _document.SelectedId is not null || _document.SelectedIds.Count > 0 || _document.SelectedGroupIds.Count > 0, "Nothing selected"),
        A(CadSessionActionIds.Select, "Select entity", true),
        A(CadSessionActionIds.Fit, "Fit", true),
        A(CadSessionActionIds.SetTool, "Set tool", true),
        A(CadSessionActionIds.SetViewMode, "Set view mode", true),
        A(CadSessionActionIds.SetWorkspace, "Set workspace", true),
        A(CadSessionActionIds.SetSelectionMode, "Set selection mode", true),
        A(CadSessionActionIds.SetElevation, "Set elevation", true),
        A(CadSessionActionIds.SetSnap, "Set snap", true),
        A(CadSessionActionIds.SetGrid, "Set grid step", true),
        A(CadSessionActionIds.SetAxisLock, "Lock move to axis (none|x|y|z)", true),
        A(CadSessionActionIds.RunCommand, "Run command DSL", true),
        A(CadSessionActionIds.ExportPlanPng, "Export plan PNG", PlanViewport is not null, "No plan viewport"),
        A(CadSessionActionIds.ExportModelPng, "Export model PNG", ModelHost is not null, "No model host"),
        A(CadSessionActionIds.ExportPreviewPng, "Export preview PNG", ModelHost is not null, "No preview host"),
        A(CadSessionActionIds.ExportViewTour, "Export view tour", AsyncExportHook is not null || ModelHost is not null, "No tour"),
        A(CadSessionActionIds.ExportPhys, "Export phys", true),
        A(CadSessionActionIds.Boolean, "Boolean", true),
        A(CadSessionActionIds.Symmetry, "Symmetry", true),
        A(CadSessionActionIds.Clone, "Cloner", true),
        A(CadSessionActionIds.Instance, "Instance", true),
        A(CadSessionActionIds.Connect, "Connect", true),
        A(CadSessionActionIds.Split, "Split", true),
        A(CadSessionActionIds.Group, "Group", true),
        A(CadSessionActionIds.Ungroup, "Ungroup", true),
        A(CadSessionActionIds.Reparent, "Move under parent", true),
        A(CadSessionActionIds.Reorder, "Reorder in hierarchy", true),
        A(CadSessionActionIds.MoveOut, "Move out of parent", true),
        A(CadSessionActionIds.SelectChildren, "Select with children", true),
        A(CadSessionActionIds.MeshFromSolid, "Mesh From Solid", true),
        A(CadSessionActionIds.Weld, "Weld", true),
        A(CadSessionActionIds.Optimize, "Optimize", true),
        A(CadSessionActionIds.Bridge, "Bridge", true),
        A(CadSessionActionIds.AddMaterial, "Add material", true),
        A(CadSessionActionIds.AddLight, "Add light", true),
        A(CadSessionActionIds.AddCamera, "Add camera", true),
        A(CadSessionActionIds.SetStudioWorkspace, "Set studio view (draft2d|draft3d|model|stage|rendering|simulation) or walkabout rendering", true),
        A(CadSessionActionIds.ExportScene, "Export .nov3djson", true),
        A(CadSessionActionIds.BridgeScene, "Bridge to Scene (in-memory)", true),
        A(CadSessionActionIds.SetMaterial, "Set material on selection", _document.SelectedId is not null, "Nothing selected"),
        A(CadSessionActionIds.ListMaterials, "List material library", true),
        A(CadSessionActionIds.SetMaterialFinish, "Set material finish on selection", _document.SelectedId is not null, "Nothing selected"),
        A(CadSessionActionIds.Paint, "Paint the selection or one named face", _document.SelectedId is not null, "Nothing selected"),
        A(CadSessionActionIds.Decal, "Place a layered decal on a named face", _document.SelectedId is not null, "Nothing selected"),
        A(CadSessionActionIds.Looks, "Report material, coating, and face decals", _document.SelectedId is not null, "Nothing selected"),
        A(CadSessionActionIds.SetWallSide, "Set wall side shape", _document.SelectedId is not null, "Nothing selected"),
        A(CadSessionActionIds.AddWall, "Add wall", true),
        A(CadSessionActionIds.ExtrudeProfile, "Extrude profile", true),
        A(CadSessionActionIds.AddDimension, "Add dimension", true),
        A(CadSessionActionIds.AddLine, "Add line", true),
        A(CadSessionActionIds.AddCircle, "Add circle", true),
        A(CadSessionActionIds.AddRect, "Add rect", true),
        A(CadSessionActionIds.AddSpline, "Add spline", true),
        A(CadSessionActionIds.AddPolyline, "Add polyline", true),
        A(CadSessionActionIds.AddArc, "Add arc", true),
        A(CadSessionActionIds.AddBox, "Add box", true),
        A(CadSessionActionIds.AddCylinder, "Add cylinder", true),
        A(CadSessionActionIds.AddSphere, "Add sphere", true),
        A(CadSessionActionIds.AddCone, "Add cone", true),
        A(CadSessionActionIds.AddTube, "Add tube", true),
        A(CadSessionActionIds.AddWedge, "Add wedge", true),
        A(CadSessionActionIds.Copy, "Copy selection",
            _document.SelectedId is not null || _document.SelectedIds.Count > 0, "Nothing selected"),
        A(CadSessionActionIds.Rotate, "Rotate selection",
            _document.SelectedId is not null || _document.SelectedIds.Count > 0, "Nothing selected"),
        A(CadSessionActionIds.Scale, "Scale selection",
            _document.SelectedId is not null || _document.SelectedIds.Count > 0, "Nothing selected"),
        A(CadSessionActionIds.PolarArray, "Polar array",
            _document.SelectedId is not null, "Nothing selected"),
        A(CadSessionActionIds.Offset, "Offset curve",
            _document.SelectedId is not null, "Nothing selected"),
        A(CadSessionActionIds.Trim, "Trim line",
            _document.SelectedIds.Count >= 2, "Select two lines"),
        A(CadSessionActionIds.Extend, "Extend line",
            _document.SelectedIds.Count >= 2, "Select two lines"),
        A(CadSessionActionIds.AddSketch, "Add sketch", true),
        A(CadSessionActionIds.ExtrudeCut, "Cut extrude", true),
        A(CadSessionActionIds.Revolve, "Revolve", true),
        A(CadSessionActionIds.Hole, "Hole", true),
        A(CadSessionActionIds.Fillet, "Fillet", true),
        A(CadSessionActionIds.Chamfer, "Chamfer", true),
        A(CadSessionActionIds.Sweep, "Sweep", true),
        A(CadSessionActionIds.Loft, "Loft", true),
        A(CadSessionActionIds.Shell, "Shell", true),
        A(CadSessionActionIds.SetFeatureSize, "Set feature size", _document.SelectedId is not null, "Nothing selected"),
        A(CadSessionActionIds.SolveSketch, "Solve sketch", true),
        A(CadSessionActionIds.AddMannequin, "Add mannequin", true),
        A(CadSessionActionIds.PoseMannequin, "Pose mannequin", true),
        A(CadSessionActionIds.RigMannequin, "Rig mannequin", true),
        A(CadSessionActionIds.IsolateSubgraph, "Isolate subgraph for editing", _document.SelectedId is not null || _document.SelectedGroupIds.Count > 0, "Select a subgraph"),
        A(CadSessionActionIds.IsolateSpace, "Isolate space for editing",
            !string.IsNullOrWhiteSpace(_document.SelectedSpaceName),
            "Select a space or a member of a named space"),
        A(CadSessionActionIds.IsolateObjects, "Isolate objects in the view",
            _document.SelectedId is not null || _document.SelectedIds.Count > 0, "Select objects"),
        A(CadSessionActionIds.EndIsolateObjects, "End object isolation", _document.ObjectsIsolated, "No object isolation"),
        A(CadSessionActionIds.IsolateAsFile, "Isolate selection as a referenced CADJSON file",
            _document.SelectedId is not null || _document.SelectedIds.Count > 0, "Select objects"),
        A(CadSessionActionIds.InsertReference, "Insert a live CADJSON reference", true),
        A(CadSessionActionIds.OpenReference, "Open the selected CADJSON reference for edit",
            _document.SelectedId is not null, "Select a reference"),
        A(CadSessionActionIds.ReloadReferences, "Reload referenced CADJSON files", true),
        A(CadSessionActionIds.Move, "Move selection by dx,dy,dz meters",
            _document.SelectedId is not null || _document.SelectedIds.Count > 0, "Nothing selected"),
        A(CadSessionActionIds.Align, "Align selection to a point or destination object",
            _document.SelectedId is not null || _document.SelectedIds.Count > 0, "Nothing selected"),
        A(CadSessionActionIds.SetLayerVisible, "Show or hide a layer", true),
        A(CadSessionActionIds.SetLayerLocked, "Lock or unlock a layer", true),
        A(CadSessionActionIds.SoloLayer, "Solo a layer", true),
        A(CadSessionActionIds.AddLayer, "Add a layer", true),
        A(CadSessionActionIds.SelectLayer, "Select objects on a layer", true),
        A(CadSessionActionIds.SelectSpace, "Select a space and its contents", true),
        A(CadSessionActionIds.SelectTag, "Select objects with a tag", true),
        A(CadSessionActionIds.Slope, "Slope selection", _document.SelectedId is not null || _document.SelectedIds.Count > 0, "Select solids"),
        A(CadSessionActionIds.Column, "Column selection", _document.SelectedId is not null, "Select a solid"),
        A(CadSessionActionIds.SetSliceTop, "Slice top", true),
        A(CadSessionActionIds.RenderCurrentView, "Render current view", true),
        A(CadSessionActionIds.SetOrbit, "Set Draft 3D orbit yaw and pitch", true),
        A(CadSessionActionIds.SetState, "Set a CAD state channel on the document", true),
        A(CadSessionActionIds.SetPreviewCamera, "Set Draft 3D preview camera", true),
        A(CadSessionActionIds.CommitWorkingSet, "Apply isolation to the model", _document.InWorkingSet, "No isolation"),
        A(CadSessionActionIds.SetWorkingSpace, "Set isolation space (local|document)", _document.InWorkingSet, "No isolation"),
        A(CadSessionActionIds.LeaveWorkingSet, "Leave isolation", _document.InWorkingSet, "No isolation"),
        A(CadSessionActionIds.IncludeSupport, "Include support", _document.InWorkingSet, "No isolation"),
        A(CadSessionActionIds.FrameSelection, "Frame selection",
            _document.SelectedId is not null || _document.SelectedIds.Count > 0 || _document.SelectedGroupIds.Count > 0, "Nothing selected"),
        A(CadSessionActionIds.Rename, "Rename selection",
            _document.SelectedId is not null || _document.SelectedIds.Count > 0 || _document.SelectedGroupIds.Count > 0, "Nothing selected"),
        A(CadSessionActionIds.Hide, "Hide selection",
            _document.SelectedId is not null || _document.SelectedIds.Count > 0 || _document.SelectedGroupIds.Count > 0, "Nothing selected"),
        A(CadSessionActionIds.Show, "Show selection",
            _document.SelectedId is not null || _document.SelectedIds.Count > 0 || _document.SelectedGroupIds.Count > 0, "Nothing selected"),
        A(CadSessionActionIds.SetLayer, "Set layer on selection",
            _document.SelectedId is not null || _document.SelectedIds.Count > 0 || _document.SelectedGroupIds.Count > 0, "Nothing selected"),
        A(CadSessionActionIds.SetTags, "Set tags on selection",
            _document.SelectedId is not null || _document.SelectedIds.Count > 0 || _document.SelectedGroupIds.Count > 0, "Nothing selected"),
        A(CadSessionActionIds.SetSpace, "Set space on selection",
            _document.SelectedId is not null || _document.SelectedIds.Count > 0 || _document.SelectedGroupIds.Count > 0, "Nothing selected"),
        A(CadSessionActionIds.RefreshMembership, "Refresh cached space membership from volumes", true),
        A(CadSessionActionIds.SetLevel, "Set level on selection",
            _document.SelectedId is not null || _document.SelectedIds.Count > 0 || _document.SelectedGroupIds.Count > 0, "Nothing selected"),
        A(CadSessionActionIds.SetPose, "Set placement of selection",
            _document.SelectedId is not null, "Nothing selected"),
        A(CadSessionActionIds.SetCylinderNormal, "Set cylinder axis",
            _document.SelectedEntity?.Kind == "cylinder", "Select a cylinder"),
        A(CadSessionActionIds.SetStandardView, "Set standard view (iso|top|bottom|front|back|left|right)", true),
        A(CadSessionActionIds.SetDisplayMode, "Set Draft 3D display (wire|hidden|simple|shaded|shadededges); properties.pane selects one view", true),
        A(CadSessionActionIds.SetDraft3DLayout, "Set Draft 3D layout (single|quad)", true),
        A(CadSessionActionIds.Measure, "Measure selection size or center distance",
            _document.SelectedId is not null || _document.SelectedIds.Count > 0 || _document.SelectedGroupIds.Count > 0, "Nothing selected"),
        A(CadSessionActionIds.ExportStl, "Export STL", true),
        A(CadSessionActionIds.ExportObj, "Export OBJ", true),
        A(CadSessionActionIds.ExportStep, "Export STEP", true),
        A(CadSessionActionIds.ExportDxf, "Export DXF", true),
        A(CadSessionActionIds.ImportDxf, "Import DXF", true),
        A(CadSessionActionIds.ImportStl, "Import STL", true),
        A(CadSessionActionIds.ImportObj, "Import OBJ", true),
        A(CadSessionActionIds.ImportStep, "Import STEP", true),
        A(CadSessionActionIds.ExportShadedPng, "Export shaded PNG", true),
        A(CadSessionActionIds.ExportContactSheet, "Export contact sheet PNG", true),
        A(CadSessionActionIds.ExportSvg, "Export shaded SVG", true),
        A(CadSessionActionIds.ExportCycles, "Export Cycles stills", true),
        A(CadSessionActionIds.RenderStill, "Render selection or document (software|silk|cycles|raylib|scene|cpu|vulkan)", true),
        A(CadSessionActionIds.SetIsolateLevel, "Isolate plan to the current level", true),
        .._extra.Keys.Select(k => A(k, k, true)),
    ];

    private CadSnapshotDto BuildSnapshot()
    {
        var workspace = Editor?.Workspace
                        ?? CadWorkspaceMapping.Parse(_settings.Settings.ViewMode);
        return new()
        {
            DocumentName = _document.Document.Name,
            DocumentPath = _document.DocumentPath,
            Dirty = _document.IsDirty,
            WorkingSet = _document.InWorkingSet,
            WorkingSpace = _document.InWorkingSet ? CadWorkFrame.ModeOf(_document.Document) : "document",
            WorkingOrigin = _document.InWorkingSet ? CadWorkFrame.OriginOf(_document.Document) : [0f, 0f, 0f],
            EntityCount = _document.Document.Entities.Count,
            SelectedId = _document.SelectedId,
            SelectedIds = _document.SelectedIds.ToArray(),
            ActiveTool = _dispatcher.ActiveTool.ToString().ToLowerInvariant(),
            ViewMode = CadWorkspaceMapping.ToStorage(workspace),
            Workspace = CadWorkspaceMapping.ToStorage(workspace),
            SelectionMode = _document.SelectionMode.ToString().ToLowerInvariant(),
            SelectedFace = _document.SelectedComponent is { Kind: CadComponentKind.Face } face ? face.FaceName : null,
            SelectedEdge = _document.SelectedComponent is { Kind: CadComponentKind.Edge } ? "edge" : null,
            SelectedPoint = _document.SelectedComponent is { Kind: CadComponentKind.Vertex } point
                ? $"{point.Point.X:0.###},{point.Point.Y:0.###},{point.Point.Z:0.###}"
                : null,
            DrawElevation = _settings.Settings.DrawElevation,
            DisplayUnit = _settings.Settings.DisplayUnit,
            SnapToGrid = _settings.Settings.SnapToGrid,
            GridStep = _settings.Settings.GridStep,
            AxisLock = _settings.Settings.AxisLock,
            LastAction = _lastAction,
            RecentExportPaths = _recentExports.ToArray(),
            Actions = BuildActions(),
        };
    }

    private void RaiseChanged(string reason)
    {
        if (!_subscribed && Changed is null)
            return;
        Changed?.Invoke(new CadChangedEventDto { Reason = reason, Snapshot = BuildSnapshot() });
    }

    private static CadActionDto A(string id, string label, bool enabled, string? disabled = null) => new()
    {
        Id = id,
        Label = label,
        Enabled = enabled,
        DisabledReason = enabled ? null : disabled,
    };

    private static string? CommandArgument(CadCommandDto command, string name)
    {
        if (command.Properties is null)
            return null;
        foreach (var (key, value) in command.Properties)
        {
            if (string.Equals(key, name, StringComparison.OrdinalIgnoreCase))
                return value;
        }

        return null;
    }

    private static string FileNameStem(string subjectId)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var stem = new string(subjectId
            .Select(c => invalid.Contains(c) ? '-' : c)
            .ToArray())
            .Trim()
            .Trim('.');
        return string.IsNullOrWhiteSpace(stem) ? "subject" : stem;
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

    private static CadCommandResultDto Do(string id, Func<string> body) => Ok(id, body());

    private static T InvokeOnUi<T>(Func<T> body)
    {
        // Headless / unit tests have no Avalonia application — run inline.
        if (global::Avalonia.Application.Current is null)
            return body();
        if (global::Avalonia.Threading.Dispatcher.UIThread.CheckAccess())
            return body();
        return global::Avalonia.Threading.Dispatcher.UIThread.Invoke(body);
    }

    private static T WaitForUiTask<T>(Task<T> task)
    {
        if (task.IsCompleted
            || global::Avalonia.Application.Current is null
            || !global::Avalonia.Threading.Dispatcher.UIThread.CheckAccess())
            return task.GetAwaiter().GetResult();

        var frame = new global::Avalonia.Threading.DispatcherFrame();
        task.ContinueWith(_ => frame.Continue = false, TaskScheduler.Default);
        global::Avalonia.Threading.Dispatcher.UIThread.PushFrame(frame);
        return task.GetAwaiter().GetResult();
    }

    private static Task<T> InvokeOnUiAsync<T>(Func<Task<T>> body)
    {
        if (global::Avalonia.Application.Current is null)
            return body();
        if (global::Avalonia.Threading.Dispatcher.UIThread.CheckAccess())
            return body();
        var tcs = new TaskCompletionSource<T>();
        _ = global::Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(async () =>
        {
            try { tcs.SetResult(await body().ConfigureAwait(true)); }
            catch (Exception ex) { tcs.SetException(ex); }
        });
        return tcs.Task;
    }
}
