using System.Runtime.CompilerServices;
using Novolis.Cad.Hierarchy;
using Novolis.Cad.Primitives;
using Novolis.Cad.Visibility;

namespace Novolis.Avalonia.Cad.Core;

public sealed class CadDocumentSession
{
    private readonly CadEditorSettings _settings;
    private readonly CadHierarchyRegistry _plainHierarchy = new();
    private readonly ConditionalWeakTable<CadDocument, Dictionary<Guid, bool>> _objectVisibility = new();
    private bool _attachingDocument;


    public CadDocument Document { get; private set; } = new();

    public bool IsDirty { get; private set; }

    private Guid? _selectedId;

    public Guid? SelectedId
    {
        get => _selectedId;
        set
        {
            _selectedId = value;
            if (value is null)
            {
                ClearSelectionIds();
                return;
            }

            if (SelectedGroupName is null && _selectedLookup.Contains(value.Value))
                return;

            ClearSelectionIds();
            AddSelectionId(value.Value);
        }
    }

    /// <summary>Ordered multi-selection (Connect, Bridge). First entry mirrors <see cref="SelectedId"/> when set.</summary>
    public List<Guid> SelectedIds { get; } = [];

    /// <summary>Object, Point, Edge, or Face picking in Draft 3D.</summary>
    public CadSelectionMode SelectionMode { get; private set; } = CadSelectionMode.Object;

    /// <summary>Picked faces, edges, or points. Empty in Object mode.</summary>
    public List<CadComponentPick> SelectedComponents { get; } = [];

    public CadComponentPick? SelectedComponent =>
        SelectedComponents.Count > 0 ? SelectedComponents[^1] : null;

    /// <summary>Group row selected in Objects. Members highlight in the viewport.</summary>
    public string? SelectedGroupName { get; private set; }

    /// <summary>Member ids of <see cref="SelectedGroupName"/>.</summary>
    public List<Guid> SelectedGroupIds { get; } = [];

    private readonly HashSet<Guid> _selectedLookup = [];

    public bool IsSelected(Guid id) => _selectedLookup.Contains(id);

    public IReadOnlyList<Guid> FrameIds =>
        SelectedGroupIds.Count > 0
            ? SelectedGroupIds
            : SelectedIds.Count > 0
                ? SelectedIds
                : SelectedId is { } id ? [id] : [];

    /// <summary>Optional semantic assembly/part hierarchy for the active document.</summary>
    public CadHierarchyRegistry? Hierarchy { get; private set; }

    /// <summary>Visibility state for the active semantic hierarchy.</summary>
    public HierarchyVisibilityService Visibility { get; } = new();

    public string WorkspacePath => _settings.WorkspacePath;

    /// <summary>Active document path (may differ from the default workspace file).</summary>
    public string DocumentPath { get; private set; }

    public event Action? Changed;

    private readonly Stack<WorkingSetFrame> _workingSets = new();

    public bool InWorkingSet => _workingSets.Count > 0;

    public bool ObjectsIsolated => Visibility.HasEntityRevealFilter;

    public Guid? SoloLayerId { get; private set; }

    public int WorkingSetDepth => _workingSets.Count;

    public CadDocument? ParentDocument => _workingSets.Count == 0 ? null : _workingSets.Peek().Document;

    public string? ParentPath => _workingSets.Count == 0 ? null : _workingSets.Peek().Path;

    public float? SliceTopY
    {
        get => _settings.Settings.SliceTopY;
        set
        {
            _settings.Settings.SliceTopY = value;
            Notify();
        }
    }

    public CadDocumentSession(CadEditorSettings settings)
    {
        _settings = settings;
        DocumentPath = settings.DocumentPath;
        Visibility.Changed += Notify;
    }

    public void OpenOrCreateDefault()
    {
        _settings.Load();
        Directory.CreateDirectory(_settings.WorkspacePath);
        var preferred = _settings.Settings.LastDocumentPath;
        var path = !string.IsNullOrWhiteSpace(preferred) && File.Exists(preferred)
            ? preferred!
            : _settings.DocumentPath;
        var legacy = Path.Combine(_settings.WorkspacePath, "draft.json");
        if (File.Exists(path))
        {
            OpenFromPath(path);
            return;
        }

        if (File.Exists(legacy))
        {
            // Prefer new path; leave legacy file in place.
            Document = CreateStarter();
            CadMaterialLibrary.Bind(Document, null);
            BindDocumentHierarchy();
            ShowFullModel();
            DocumentPath = _settings.DocumentPath;
            Save();
            return;
        }

        Document = CreateStarter();
        CadMaterialLibrary.Bind(Document, null);
        BindDocumentHierarchy();
        ShowFullModel();
        DocumentPath = _settings.DocumentPath;
        Save();
    }

    public void NewDocument()
    {
        LeaveWorkingSet(saveIfDirty: true);
        Document = CreateStarter();
        CadMaterialLibrary.Bind(Document, null);
        BindDocumentHierarchy();
        ApplyStackedPlanElevation();
        ShowFullModel();
        DocumentPath = _settings.DocumentPath;
        SelectedId = null;
        ClearSelectionIds();
        IsDirty = true;
        Notify();
    }

    /// <summary>Starts an unsaved empty document without restoring the last file.</summary>
    public void OpenEmpty()
    {
        _settings.Load();
        LeaveWorkingSet(saveIfDirty: false);
        Document = CreateStarter();
        CadMaterialLibrary.Bind(Document, null);
        BindDocumentHierarchy();
        ApplyStackedPlanElevation();
        ShowFullModel();
        DocumentPath = string.Empty;
        SelectedId = null;
        ClearSelectionIds();
        IsDirty = false;
        Notify();
    }

    public void OpenFromPath(string path)
    {
        AttachOpenDocument(path, ReadOpenDocument(path));
    }

    internal static CadDocument ReadOpenDocument(string path)
    {
        var document = CadDocumentFile.Open(path);
        if (CadDocumentResolve.HasInserts(document))
            CadInsertDisplay.Expand(document, path);
        CadVec.EnsureDefaultLayer(document);
        return document;
    }

    private (CadDocument Document, CadHierarchyNode Model)? _preparedObjects;

    internal CadHierarchyNode BuildObjectsModel(CadDocument document)
    {
        if (_preparedObjects is { } prepared && ReferenceEquals(prepared.Document, document))
        {
            _preparedObjects = null;
            return prepared.Model;
        }

        return CadDocumentHierarchy.Build(document);
    }

    internal void AttachOpenDocument(string path, CadDocument document, CadHierarchyNode? objects = null,
        CadHierarchyRegistry? hierarchy = null, IReadOnlyList<Guid>? selection = null)
    {
        LeaveWorkingSet(saveIfDirty: true);
        _preparedObjects = objects is null ? null : (document, objects);
        Document = document;
        DocumentPath = path;
        _settings.Settings.LastDocumentPath = path;
        _settings.RememberRecentDocument(path);
        ClearSelectionIds();
        foreach (var id in selection ?? [])
            AddSelectionId(id);
        _selectedId = SelectedIds.Count > 0 ? SelectedIds[0] : null;
        _attachingDocument = true;
        try
        {
            IsDirty = false;
            ApplyStackedPlanElevation();
            ShowFullModel();
            BindDocumentHierarchy(hierarchy);
        }
        finally { _attachingDocument = false; }
        Notify();
    }

    /// <summary>Binds semantic hierarchy and visibility to the current document.</summary>
    public void BindHierarchy(CadHierarchyRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        Hierarchy = registry;
        Visibility.BindHierarchy(registry, Document);
    }

    /// <summary>Whole-document replace (generator policy). Clears selection; optional dirty flag.</summary>
    public void ReplaceDocument(CadDocument document, bool markDirty = true)
    {
        ArgumentNullException.ThrowIfNull(document);
        LeaveWorkingSet(saveIfDirty: false);
        Document = document;
        CadMaterialLibrary.For(Document);
        CadVec.EnsureDefaultLayer(Document);
        SelectedId = null;
        ClearSelectionIds();
        BindDocumentHierarchy();
        ApplyStackedPlanElevation();
        ShowFullModel();
        IsDirty = markDirty;
        Notify();
    }

    public void IsolateSelection(bool local = true)
    {
        if (SelectedGroupIds.Count == 0 && SelectedIds.Count == 0 && SelectedId is null)
            throw new InvalidOperationException("Select an assembly, part, or space member first.");
        var seeds = SelectedGroupIds.Count > 0
            ? SelectedGroupIds.ToArray()
            : SelectedIds.Count > 0 ? SelectedIds.ToArray() : [SelectedId!.Value];
        EnterWorkingSet(seeds, local, spaceName: null, related: true);
    }

    public void IsolateSpace(string? spaceName = null, bool local = true)
    {
        var name = string.IsNullOrWhiteSpace(spaceName) ? SpaceNameOfSelection() : spaceName.Trim();
        if (string.IsNullOrWhiteSpace(name))
            throw new InvalidOperationException("Select a space or a member of a named space first.");

        var space = CadClassificationAxes.FindManagedSpace(Document, name);
        if (space is null)
        {
            var spaces = CadClassification.SpacesNamed(Document, name);
            if (spaces.Count == 0)
                throw new InvalidOperationException($"No space named '{name}'.");
            if (spaces.Count > 1)
                throw new InvalidOperationException($"Space name '{name}' is ambiguous.");
            space = spaces[0];
        }

        var ids = CadClassification.ContentsOfSpace(Document, space);
        EnterWorkingSet(ids, local, name, related: false);
        BoundIsolatedSpaceOverhead();
        Notify();
    }

    /// <summary>Leave the isolation without writing it back to the parent document.</summary>
    public void DiscardWorkingSet()
    {
        if (_workingSets.Count == 0)
            throw new InvalidOperationException("No isolation is open.");

        var frame = _workingSets.Pop();
        Document = frame.Document;
        DocumentPath = frame.Path;
        CadVec.EnsureDefaultLayer(Document);
        SelectedId = null;
        ClearSelectionIds();
        BindDocumentHierarchy();
        _settings.Settings.SliceTopY = frame.SliceTopY;
        if (InWorkingSet)
        {
            ApplyWorkingSetElevation();
            BoundIsolatedSpaceOverhead();
        }
        else
            ApplyStackedPlanElevation();
        IsDirty = frame.Dirty;
        Notify();
    }

    public void CommitWorkingSet(bool restoreParent = true)
    {
        if (_workingSets.Count == 0)
            throw new InvalidOperationException("No isolation is open.");

        var frame = _workingSets.Peek();
        CadWorkFrame.Commit(frame.Document, Document);
        if (!restoreParent)
        {
            IsDirty = true;
            Notify();
            return;
        }

        _workingSets.Pop();
        Document = frame.Document;
        DocumentPath = frame.Path;
        CadVec.EnsureDefaultLayer(Document);
        SelectedId = null;
        ClearSelectionIds();
        BindDocumentHierarchy();
        _settings.Settings.SliceTopY = frame.SliceTopY;
        if (InWorkingSet)
        {
            ApplyWorkingSetElevation();
            BoundIsolatedSpaceOverhead();
        }
        else
            ApplyStackedPlanElevation();
        IsDirty = true;
        Notify();
    }

    public void SetWorkingSpaceMode(bool local)
    {
        if (!InWorkingSet)
            throw new InvalidOperationException("Local and document space apply to an isolation.");
        CadWorkFrame.SetMode(Document, local);
        ApplyWorkingSetElevation();
        BoundIsolatedSpaceOverhead();
        IsDirty = true;
        Notify();
    }

    /// <summary>Add the parent solids the open isolation stands on, without leaving the parent document.</summary>
    public int IncludeSupports()
    {
        if (_workingSets.Count == 0)
            throw new InvalidOperationException("No isolation is open.");

        var added = CadWorkFrame.IncludeSupports(_workingSets.Peek().Document, Document);
        if (added == 0)
            throw new InvalidOperationException("No supporting solids to add.");

        BindDocumentHierarchy();
        ApplyWorkingSetElevation();
        IsDirty = true;
        Notify();
        return added;
    }

    public void Save() => SaveTo(DocumentPath);

    public void SaveTo(string path)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        if (InWorkingSet)
        {
            var root = RootFrame();
            var parentPath = Path.GetFullPath(root.Path);
            var requested = Path.GetFullPath(path);
            if (string.Equals(parentPath, requested, StringComparison.OrdinalIgnoreCase))
            {
                FlushWorkingSetsToRoot();
                SaveDocument(root.Document, parentPath);
                _settings.Settings.LastDocumentPath = parentPath;
                _settings.RememberRecentDocument(parentPath);
                IsDirty = false;
                Notify();
                return;
            }

            SaveDocument(Document, requested);
            IsDirty = false;
            Notify();
            return;
        }

        SaveDocument(Document, path);
        DocumentPath = path;
        _settings.Settings.LastDocumentPath = path;
        _settings.RememberRecentDocument(path);
        IsDirty = false;
        Notify();
    }

    public void MarkDirty()
    {
        IsDirty = true;
        Document.ModifiedAt = DateTime.UtcNow.ToString("O");
        Notify();
    }

    public void IsolateObjects()
    {
        var seeds = SelectedGroupIds.Count > 0
            ? SelectedGroupIds.ToArray()
            : SelectedIds.Count > 0 ? SelectedIds.ToArray() : SelectedId is { } id ? [id] : [];
        if (seeds.Length == 0)
            throw new InvalidOperationException("Select the objects that should stay visible.");

        var ids = CadWorkFrame.Expand(Document, seeds, related: true);
        Visibility.SetEntityRevealFilter(ids);
    }

    /// <summary>Temporarily shows only the supplied Objects tree membership, without changing selection.</summary>
    internal bool IsolateObjectMembers(IEnumerable<Guid> members)
    {
        var ids = members.ToHashSet();
        ids.IntersectWith(Document.Entities.Select(entity => entity.Id));
        if (ids.Count == 0)
            return false;

        Visibility.SetEntityRevealFilter(ids);
        return true;
    }

    public void EndIsolateObjects()
    {
        Visibility.ClearEntityRevealFilter();
    }

    internal bool IsObjectVisibleInView(CadEntity entity) =>
        _objectVisibility.TryGetValue(Document, out var overrides) && overrides.TryGetValue(entity.Id, out var visible)
            ? visible : entity.Visible;

    internal long ObjectVisibilityRevision { get; private set; }

    internal void SetObjectsVisibleInView(IEnumerable<Guid> members, bool visible)
    {
        var overrides = _objectVisibility.GetOrCreateValue(Document);
        foreach (var id in members)
            overrides[id] = visible;
        ObjectVisibilityRevision++;
        Notify();
    }

    public void SetSoloLayer(Guid? layerId)
    {
        SoloLayerId = layerId;
        Notify();
    }

    public bool IsLayerVisible(CadEntity entity)
    {
        if (entity.LayerId is not { } layerId)
            return SoloLayerId is null;
        if (SoloLayerId is { } solo && solo != layerId)
            return false;
        var layer = Document.Layers.FirstOrDefault(candidate => candidate.Id == layerId);
        return layer is null || layer.Visible;
    }

    public bool IsLayerLocked(CadEntity entity)
    {
        if (entity.LayerId is not { } layerId)
            return false;
        return Document.Layers.FirstOrDefault(candidate => candidate.Id == layerId)?.Locked == true;
    }

    public void ReloadReferences()
    {
        if (string.IsNullOrWhiteSpace(DocumentPath))
            throw new InvalidOperationException("Save the document before reloading references.");
        if (!CadDocumentResolve.HasInserts(Document) && !CadInsertDisplay.IsExpanded(Document))
            throw new InvalidOperationException("This document has no referenced CADJSON files.");
        CadInsertDisplay.Expand(Document, DocumentPath);
        BindDocumentHierarchy();
        Notify();
    }

    public string? ReferencePathOfSelection()
    {
        var entity = SelectedEntity;
        if (entity is null)
            return null;
        var insert = CadInsert.Is(entity)
            ? entity
            : Document.Entities.FirstOrDefault(candidate =>
                CadInsert.Is(candidate) && CadInsertDisplay.MembersOf(Document, candidate.Id).Contains(entity.Id));
        if (insert?.Source is null || string.IsNullOrWhiteSpace(DocumentPath))
            return null;
        return CadInsert.ResolvePath(DocumentPath, insert.Source);
    }

    /// <summary>Place a live CADJSON reference. The parent file keeps the insert.</summary>
    public void InsertReference(string unitPath, string name, float x, float y, float z, float yawDegrees = 0f)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(unitPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (string.IsNullOrWhiteSpace(DocumentPath))
            throw new InvalidOperationException("Save the document before inserting a reference.");
        CadInsertDisplay.Place(Document, DocumentPath, unitPath, name, new System.Numerics.Vector3(x, y, z), yawDegrees * (MathF.PI / 180f));
        CadVec.EnsureDefaultLayer(Document);
        BindDocumentHierarchy();
        IsDirty = true;
        Notify();
    }

    /// <summary>Write the selection to a sibling CADJSON file and replace it with a live insert.</summary>
    public string IsolateAsFile(string? fileName = null)
    {
        if (string.IsNullOrWhiteSpace(DocumentPath))
            throw new InvalidOperationException("Save the document before isolating a selection as a file.");
        var seeds = SelectedGroupIds.Count > 0
            ? SelectedGroupIds.ToArray()
            : SelectedIds.Count > 0 ? SelectedIds.ToArray() : SelectedId is { } id ? [id] : [];
        if (seeds.Length == 0)
            throw new InvalidOperationException("Select the objects to isolate as a file.");

        var ids = CadWorkFrame.Expand(Document, seeds, related: true);
        if (ids.Any(entityId => CadInsertDisplay.IsMember(Document, entityId)))
            throw new InvalidOperationException("Open the referenced file to edit referenced objects.");

        var selected = Document.Entities.Where(entity => ids.Contains(entity.Id) && !CadInsert.Is(entity)).ToList();
        if (selected.Count == 0)
            throw new InvalidOperationException("Select ordinary objects to isolate as a file.");

        var stem = string.IsNullOrWhiteSpace(fileName)
            ? SanitizeFileStem(SelectedEntity?.Name ?? selected[0].Name ?? "part")
            : SanitizeFileStem(fileName);
        var directory = Path.GetDirectoryName(Path.GetFullPath(DocumentPath))!;
        var unitPath = UniquePath(directory, stem);
        var unit = CadDocumentFile.Clone(Document);
        unit.Name = Path.GetFileNameWithoutExtension(unitPath);
        unit.Entities = unit.Entities.Where(entity => ids.Contains(entity.Id) && !CadInsert.Is(entity)).ToList();
        unit.Definitions = null;
        unit.Instances = null;
        CadDocumentFile.Save(unit, unitPath);

        Document.Entities.RemoveAll(entity => ids.Contains(entity.Id));
        var insert = CadInsertDisplay.Place(
            Document,
            DocumentPath,
            unitPath,
            Path.GetFileNameWithoutExtension(unitPath),
            System.Numerics.Vector3.Zero);
        CadVec.EnsureDefaultLayer(Document);
        BindDocumentHierarchy();
        SelectEntities([insert.Id]);
        IsDirty = true;
        Notify();
        return unitPath;
    }

    /// <summary>Copy a unit document into this session as ordinary named entities.</summary>
    public void InsertUnit(string unitPath, string name, float x, float y, float z, float yawDegrees = 0f)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(unitPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (!File.Exists(unitPath))
            throw new InvalidOperationException($"Insert source not found: {Path.GetFullPath(unitPath)}");

        var child = CadDocumentFile.Open(unitPath);
        if (CadDocumentResolve.HasInserts(child))
            CadDocumentResolve.Resolve(child, unitPath);
        CadDocumentMerge.Merge(
            Document,
            child,
            new CadTransform
            {
                Center = [x, y, z],
                RotationY = yawDegrees * (MathF.PI / 180f),
            },
            name);
        CadVec.EnsureDefaultLayer(Document);
        BindDocumentHierarchy();
        IsDirty = true;
        Notify();
    }

    public bool LastChangeWasSelection { get; private set; }

    public void Notify()
    {
        if (_attachingDocument)
            return;
        LastChangeWasSelection = false;
        Changed?.Invoke();
    }

    public void NotifySelection()
    {
        LastChangeWasSelection = true;
        try
        {
            Changed?.Invoke();
        }
        finally
        {
            LastChangeWasSelection = false;
        }
    }

    public void SetSelection(Guid? id, bool additive = false)
    {
        if (!additive)
        {
            ClearSelectionIds();
            SelectedComponents.Clear();
        }

        if (id is { } g)
            AddSelectionId(g);
        SelectedId = id;

        NotifySelection();
    }

    public void SetSelectionMode(CadSelectionMode mode)
    {
        if (SelectionMode == mode)
            return;
        SelectionMode = mode;
        SelectedComponents.Clear();
        NotifySelection();
    }

    public void SetComponents(IReadOnlyList<CadComponentPick> picks, bool additive = false)
    {
        ArgumentNullException.ThrowIfNull(picks);
        if (!additive)
        {
            ClearSelectionIds();
            SelectedComponents.Clear();
        }

        foreach (var pick in picks)
        {
            var existing = SelectedComponents.FindIndex(candidate => candidate.SameAs(pick));
            if (additive && existing >= 0)
            {
                SelectedComponents.RemoveAt(existing);
                continue;
            }

            if (existing < 0)
                SelectedComponents.Add(pick);
            AddSelectionId(pick.EntityId);
        }

        if (SelectedComponents.Count == 0 && !additive)
            SelectedId = null;
        else if (SelectedComponents.Count > 0)
            _selectedId = SelectedComponents[^1].EntityId;
        else
            SelectedId = SelectedIds.Count > 0 ? SelectedIds[0] : null;

        NotifySelection();
    }

    public CadEntity? SelectedEntity =>
        SelectedId is { } id ? Document.Entities.FirstOrDefault(e => e.Id == id) : null;

    private void ClearHierarchyBinding()
    {
        while (Visibility.IsolationActive)
            Visibility.EndIsolation();

        Visibility.ClearAllOverrides(recordUndo: false);
        Hierarchy = null;
        Visibility.BindHierarchy(_plainHierarchy, Document);
    }

    private void BindDocumentHierarchy(CadHierarchyRegistry? prepared = null)
    {
        while (Visibility.IsolationActive)
            Visibility.EndIsolation();

        Visibility.ClearAllOverrides(recordUndo: false);
        var registry = prepared ?? CadHierarchyRegistry.FromDocument(Document);
        if (registry.Assemblies.Count == 0 && registry.Parts.Count == 0)
        {
            Hierarchy = null;
            Visibility.BindHierarchy(_plainHierarchy, Document);
            return;
        }

        BindHierarchy(registry);
    }

    private void ShowFullModel() => _settings.Settings.SliceTopY = null;

    private void ApplyStackedPlanElevation()
    {
        if (CadVec.LooksLikeStackedDocument(Document)
            && CadDocumentHierarchy.LevelFloorElevation(Document) is { } floor)
        {
            _settings.Settings.DrawElevation = floor;
            _settings.Settings.IsolateLevel = false;
            return;
        }

        _settings.Settings.DrawElevation = 0f;
        _settings.Settings.IsolateLevel = false;
    }

    private void ApplyWorkingSetElevation()
    {
        if (CadDocumentHierarchy.LevelFloorElevation(Document) is { } floor)
        {
            _settings.Settings.DrawElevation = floor;
            return;
        }

        if (CadWorkFrame.IsLocal(Document))
            _settings.Settings.DrawElevation = 0f;
    }

    public void SelectEntities(IEnumerable<Guid> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        ClearSelectionIds();
        foreach (var id in ids)
            AddSelectionId(id);

        SelectedId = SelectedIds.Count > 0 ? SelectedIds[0] : null;
        SelectedComponents.Clear();
        NotifySelection();
    }

    public void SelectGroup(string name, IEnumerable<Guid> ids)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(ids);
        ClearSelectionIds();
        SelectedGroupName = name;
        foreach (var id in ids)
        {
            if (_selectedLookup.Add(id))
                SelectedGroupIds.Add(id);
        }

        _selectedId = null;
        SelectedComponents.Clear();
        NotifySelection();
    }

    private void ClearSelectionIds()
    {
        SelectedIds.Clear();
        SelectedGroupIds.Clear();
        SelectedGroupName = null;
        SelectedComponents.Clear();
        _selectedLookup.Clear();
    }

    private void AddSelectionId(Guid id)
    {
        if (_selectedLookup.Add(id))
            SelectedIds.Add(id);
    }

    private void EnterWorkingSet(IEnumerable<Guid> seeds, bool local, string? spaceName, bool related)
    {
        var parentLibrary = CadMaterialLibrary.For(Document);
        var isolated = CadWorkFrame.Isolate(Document, seeds, spaceName ?? SelectedEntity?.Name, local, origin: null, spaceName, related);
        _workingSets.Push(new WorkingSetFrame(Document, DocumentPath, IsDirty, SliceTopY));
        Document = isolated;
        BindWorkingSetLooks(parentLibrary);
        CadVec.EnsureDefaultLayer(Document);
        CadInsertDisplay.Adopt(Document);
        if (CadDocumentResolve.HasInserts(Document)
            && Document.Entities.All(entity => CadInsert.Is(entity) || !CadInsertDisplay.IsMember(Document, entity.Id))
            && !string.IsNullOrWhiteSpace(DocumentPath))
        {
            CadInsertDisplay.Expand(Document, DocumentPath);
        }
        SelectedId = null;
        ClearSelectionIds();
        BindDocumentHierarchy();
        ApplyWorkingSetElevation();
        IsDirty = true;
        Notify();
    }

    private void LeaveWorkingSet(bool saveIfDirty)
    {
        while (_workingSets.Count > 0)
        {
            if (saveIfDirty && IsDirty)
                CommitWorkingSet();
            else
                DiscardWorkingSet();
        }
    }

    private void BindWorkingSetLooks(CadMaterialLibrary parentLibrary)
    {
        if (!string.IsNullOrWhiteSpace(DocumentPath))
        {
            CadMaterialLibrary.BindFromFile(Document, DocumentPath);
            CadLayersSidecar.BindFromFile(Document, DocumentPath);
            return;
        }

        var library = CadMaterialLibrary.Bind(Document, parentLibrary.Shapes);
        library.SidecarPath = parentLibrary.SidecarPath;
    }

    private WorkingSetFrame RootFrame()
    {
        var frames = _workingSets.ToArray();
        return frames[^1];
    }

    private void FlushWorkingSetsToRoot()
    {
        var frames = _workingSets.ToArray();
        CadWorkFrame.Commit(frames[0].Document, Document);
        for (var i = 0; i < frames.Length - 1; i++)
            CadWorkFrame.Commit(frames[i + 1].Document, frames[i].Document);
    }

    private void BoundIsolatedSpaceOverhead()
    {
        var name = CadWorkFrame.SpaceOf(Document);
        if (string.IsNullOrWhiteSpace(name))
            return;
        var spaces = CadClassification.SpacesNamed(Document, name);
        if (spaces.Count != 1)
            return;
        if (CadWorkFrame.TryCeilingY(spaces[0], out var ceiling))
            _settings.Settings.SliceTopY = ceiling;
    }

    private sealed record WorkingSetFrame(CadDocument Document, string Path, bool Dirty, float? SliceTopY);

    public string? SelectedSpaceName => SpaceNameOfSelection();

    private string? SpaceNameOfSelection()
    {
        var entity = SelectedEntity;
        if (entity is null)
            return null;
        if (string.Equals(entity.Kind, "space", StringComparison.OrdinalIgnoreCase))
            return entity.Name;
        if (entity.SpaceIds is not { Count: > 0 })
            return null;
        var space = Document.Entities.FirstOrDefault(candidate => candidate.Id == entity.SpaceIds[0]);
        return space?.Name;
    }

    private static void SaveDocument(CadDocument document, string path)
    {
        document.CreatedAt ??= DateTime.UtcNow.ToString("O");
        CadVec.EnsureDefaultLayer(document);
        CadDocumentFile.Save(document, path);
    }

    private static string SanitizeFileStem(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var stem = new string(name.Trim().Select(ch => invalid.Contains(ch) ? '-' : ch).ToArray()).Trim('-', ' ');
        return string.IsNullOrWhiteSpace(stem) ? "part" : stem;
    }

    private static string UniquePath(string directory, string stem)
    {
        var path = Path.Combine(directory, stem + ".cadjson");
        var n = 2;
        while (File.Exists(path))
        {
            path = Path.Combine(directory, $"{stem}-{n}.cadjson");
            n++;
        }

        return path;
    }

    public static CadDocument CreateStarter()
    {
        var layerId = Guid.Parse("a0000000-0000-4000-8000-000000000001");
        var now = DateTime.UtcNow.ToString("O");
        var doc = new CadDocument
        {
            Name = "Untitled",
            CreatedAt = now,
            ModifiedAt = now,
            Layers =
            [
                new CadLayer
                {
                    Id = layerId,
                    Name = "0",
                    Visible = true,
                    Color = [0.8f, 0.8f, 0.8f],
                },
            ],
        };
        return doc;
    }
}
