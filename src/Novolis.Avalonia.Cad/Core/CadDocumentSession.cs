using Novolis.Cad.Hierarchy;
using Novolis.Cad.Primitives;
using Novolis.Cad.Visibility;

namespace Novolis.Avalonia.Cad.Core;

public sealed class CadDocumentSession
{
    private readonly CadEditorSettings _settings;
    private readonly CadHierarchyRegistry _plainHierarchy = new();


    public CadDocument Document { get; private set; } = new();

    public bool IsDirty { get; private set; }

    public Guid? SelectedId { get; set; }

    /// <summary>Ordered multi-selection (Connect, Bridge). First entry mirrors <see cref="SelectedId"/> when set.</summary>
    public List<Guid> SelectedIds { get; } = [];

    /// <summary>Optional semantic assembly/part hierarchy for the active document.</summary>
    public CadHierarchyRegistry? Hierarchy { get; private set; }

    /// <summary>Visibility state for the active semantic hierarchy.</summary>
    public HierarchyVisibilityService Visibility { get; } = new();

    public string WorkspacePath => _settings.WorkspacePath;

    /// <summary>Active document path (may differ from the default workspace file).</summary>
    public string DocumentPath { get; private set; }

    public event Action? Changed;

    private CadDocument? _parentDocument;
    private string? _parentPath;
    private bool _parentDirty;

    public bool InWorkingSet => _parentDocument is not null;

    public CadDocument? ParentDocument => _parentDocument;

    public string? ParentPath => _parentPath;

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
            DocumentPath = _settings.DocumentPath;
            Save();
            return;
        }

        Document = CreateStarter();
        CadMaterialLibrary.Bind(Document, null);
        BindDocumentHierarchy();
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
        DocumentPath = _settings.DocumentPath;
        SelectedId = null;
        SelectedIds.Clear();
        IsDirty = true;
        Notify();
    }

    public void OpenFromPath(string path)
    {
        LeaveWorkingSet(saveIfDirty: true);
        Document = CadDocumentFile.Open(path);
        CadVec.EnsureDefaultLayer(Document);
        BindDocumentHierarchy();
        ApplyStackedPlanElevation();
        DocumentPath = path;
        _settings.Settings.LastDocumentPath = path;
        SelectedId = null;
        SelectedIds.Clear();
        IsDirty = false;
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
        SelectedIds.Clear();
        BindDocumentHierarchy();
        ApplyStackedPlanElevation();
        IsDirty = markDirty;
        Notify();
    }

    public void IsolateSelection(bool local = true)
    {
        if (SelectedIds.Count == 0 && SelectedId is null)
            throw new InvalidOperationException("Select an assembly, part, or space member first.");
        if (InWorkingSet)
            throw new InvalidOperationException("Commit the current working set before isolating another subgraph.");

        var seeds = SelectedIds.Count > 0 ? SelectedIds.ToArray() : [SelectedId!.Value];
        EnterWorkingSet(seeds, local, spaceName: null, related: true);
    }

    public void IsolateSpace(string? spaceName = null, bool local = true)
    {
        if (InWorkingSet)
            throw new InvalidOperationException("Commit the current working set before isolating a space.");

        var name = string.IsNullOrWhiteSpace(spaceName) ? SpaceNameOfSelection() : spaceName.Trim();
        if (string.IsNullOrWhiteSpace(name))
            throw new InvalidOperationException("Select a space or a member of a named space first.");

        var spaces = CadClassification.SpacesNamed(Document, name);
        if (spaces.Count == 0)
            throw new InvalidOperationException($"No space named '{name}'.");
        if (spaces.Count > 1)
            throw new InvalidOperationException($"Space name '{name}' is ambiguous.");

        var ids = CadClassificationQuery.SelectIds(Document, new CadClassificationFilter { IncludeSpaceNames = [name] });
        ids.Add(spaces[0].Id);
        EnterWorkingSet(ids, local, name, related: false);
    }

    /// <summary>Leave the working set without writing it back to the parent document.</summary>
    public void DiscardWorkingSet()
    {
        if (_parentDocument is null)
            throw new InvalidOperationException("No isolated working set is open.");

        Document = _parentDocument;
        DocumentPath = _parentPath ?? DocumentPath;
        ClearWorkingSet();
        CadVec.EnsureDefaultLayer(Document);
        SelectedId = null;
        SelectedIds.Clear();
        BindDocumentHierarchy();
        ApplyStackedPlanElevation();
        IsDirty = _parentDirty;
        Notify();
    }

    public void CommitWorkingSet(bool restoreParent = true)
    {
        if (_parentDocument is null)
            throw new InvalidOperationException("No isolated working set is open.");

        CadWorkFrame.Commit(_parentDocument, Document);
        if (!restoreParent)
        {
            IsDirty = true;
            Notify();
            return;
        }

        Document = _parentDocument;
        DocumentPath = _parentPath ?? DocumentPath;
        ClearWorkingSet();
        CadVec.EnsureDefaultLayer(Document);
        SelectedId = null;
        SelectedIds.Clear();
        BindDocumentHierarchy();
        ApplyStackedPlanElevation();
        IsDirty = true;
        Notify();
    }

    public void SetWorkingSpaceMode(bool local)
    {
        if (!InWorkingSet)
            throw new InvalidOperationException("Local and document space apply to an isolated working set.");
        CadWorkFrame.SetMode(Document, local);
        ApplyWorkingSetElevation();
        IsDirty = true;
        Notify();
    }

    public void Save() => SaveTo(DocumentPath);

    public void SaveTo(string path)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        if (InWorkingSet)
        {
            var parentPath = Path.GetFullPath(_parentPath ?? DocumentPath);
            var requested = Path.GetFullPath(path);
            if (string.Equals(parentPath, requested, StringComparison.OrdinalIgnoreCase))
            {
                CommitWorkingSet(restoreParent: false);
                SaveDocument(_parentDocument!, parentPath);
                DocumentPath = parentPath;
                _settings.Settings.LastDocumentPath = parentPath;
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
        IsDirty = false;
        Notify();
    }

    public void MarkDirty()
    {
        IsDirty = true;
        Notify();
    }

    public void Notify() => Changed?.Invoke();

    public void SetSelection(Guid? id, bool additive = false)
    {
        if (!additive)
            SelectedIds.Clear();
        SelectedId = id;
        if (id is { } g)
        {
            if (!SelectedIds.Contains(g))
                SelectedIds.Add(g);
        }

        Notify();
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

    private void BindDocumentHierarchy()
    {
        while (Visibility.IsolationActive)
            Visibility.EndIsolation();

        Visibility.ClearAllOverrides(recordUndo: false);
        var registry = CadHierarchyRegistry.FromDocument(Document);
        if (registry.Assemblies.Count == 0 && registry.Parts.Count == 0)
        {
            Hierarchy = null;
            Visibility.BindHierarchy(_plainHierarchy, Document);
            return;
        }

        BindHierarchy(registry);
    }

    private void ApplyStackedPlanElevation()
    {
        if (CadVec.LooksLikeStackedDocument(Document)
            && CadDocumentHierarchy.LevelFloorElevation(Document) is { } floor)
        {
            _settings.Settings.DrawElevation = floor;
            _settings.Settings.IsolateLevel = true;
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
        SelectedIds.Clear();
        foreach (var id in ids)
        {
            if (SelectedIds.Contains(id))
                continue;
            SelectedIds.Add(id);
        }

        SelectedId = SelectedIds.Count > 0 ? SelectedIds[0] : null;
    }

    private void EnterWorkingSet(IEnumerable<Guid> seeds, bool local, string? spaceName, bool related)
    {
        var isolated = CadWorkFrame.Isolate(Document, seeds, spaceName ?? SelectedEntity?.Name, local, origin: null, spaceName, related);
        _parentDirty = IsDirty;
        _parentDocument = Document;
        _parentPath = DocumentPath;
        Document = isolated;
        CadVec.EnsureDefaultLayer(Document);
        SelectedId = null;
        SelectedIds.Clear();
        BindDocumentHierarchy();
        ApplyWorkingSetElevation();
        IsDirty = true;
        Notify();
    }

    private void LeaveWorkingSet(bool saveIfDirty)
    {
        if (_parentDocument is null)
            return;
        if (saveIfDirty && IsDirty)
        {
            CadWorkFrame.Commit(_parentDocument, Document);
            SaveDocument(_parentDocument, _parentPath ?? DocumentPath);
        }

        Document = _parentDocument;
        DocumentPath = _parentPath ?? DocumentPath;
        ClearWorkingSet();
        ApplyStackedPlanElevation();
    }

    private void ClearWorkingSet()
    {
        _parentDocument = null;
        _parentPath = null;
    }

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

    public static CadDocument CreateStarter()
    {
        var layerId = Guid.Parse("a0000000-0000-4000-8000-000000000001");
        var now = DateTime.UtcNow.ToString("O");
        var doc = new CadDocument
        {
            Name = "Starter sketch",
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

        doc.Entities.Add(new CadEntity
        {
            Name = "Baseline",
            Kind = "line",
            LayerId = layerId,
            A = CadVec.Xz(0, -2),
            B = CadVec.Xz(0, 2),
            Color = [0.7f, 0.75f, 0.9f],
            Style = new CadStyle { Linetype = "Continuous", LineWeightMm = 0.25f },
        });
        doc.Entities.Add(new CadEntity
        {
            Name = "Origin circle",
            Kind = "circle",
            LayerId = layerId,
            Center = CadVec.Xz(0, 0),
            Radius = 1f,
            Normal = [0f, 1f, 0f],
            Color = [0.55f, 0.8f, 0.7f],
        });
        return doc;
    }
}
