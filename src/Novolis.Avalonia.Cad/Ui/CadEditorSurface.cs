using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Novolis.Avalonia.Cad.Commands;
using Novolis.Avalonia.Cad.Core;
using Novolis.Cad.Evaluation;
using Novolis.Avalonia.Cad.Services;
using Novolis.Avalonia.Raylib;
using Novolis.Cad.Primitives;

namespace Novolis.Avalonia.Cad.Ui;

/// <summary>
/// Viewport host: CAD plan (2D), Modeling draft 3D (shaded or wire), Preview (Raylib shaded).
/// </summary>
public sealed class CadEditorSurface : Panel
{
    private readonly CadEditorSettings _settings;

    public CadEditorSurface(
        CadDocumentSession session,
        CadEditorSettings settings,
        CadCommandBus bus,
        CadCommandDispatcher dispatcher,
        CadToolController tools,
        CadModelRenderer modelRenderer)
    {
        Session = session;
        _settings = settings;
        CommandDispatcher = dispatcher;
        Tools = tools;
        ModelRenderer = modelRenderer;
        Bus = bus;
        Evaluator = new CadModelEvaluator();

        WorkspaceBar = new CadWorkspaceBar();
        SelectionModeBar = new CadSelectionModeBar();
        ToolStrip = new CadToolStrip();
        SceneTree = new CadSceneTree(session);
        ClassificationPanel = new CadClassificationPanel(session);
        FeatureTimeline = new CadFeatureTimeline(session);
        PropertyPanel = new CadPropertyPanel(session);

        DraftViewport = new CadDraftViewport(session, settings, dispatcher, bus, tools);
        Draft3DViewport = new CadDraft3DViewport(session, settings, dispatcher, bus, tools);
        ModelHost = new RaylibHostControl { Focusable = true };
        modelRenderer.Bind(ModelHost);
        modelRenderer.Evaluator = Evaluator;
        BindWalkaboutInput();
        session.Changed += () =>
        {
            if (!session.LastChangeWasSelection)
                ModelRenderer.Evaluator?.Invalidate();
        };
        session.Visibility.Changed += RefreshForVisibilityChange;

        Children.Add(DraftViewport);
        Children.Add(Draft3DViewport);
        Children.Add(ModelHost);

        WorkspaceBar.WorkspaceChanged += SetWorkspace;
        SelectionModeBar.SelectionModeChanged += mode =>
        {
            Session.SetSelectionMode(mode);
            SelectionMode = mode;
            SelectionModeChanged?.Invoke(mode);
            Draft3DViewport.Refresh();
        };
        ToolStrip.ToolRequested += id => ToolRequested?.Invoke(id);
        SceneTree.RenameRequested += () => PropertyPanel.FocusName();
        FeatureTimeline.FeatureSelected += id =>
        {
            PropertyPanel.Refresh();
            var entity = session.Document.Entities.FirstOrDefault(candidate => candidate.Id == id);
            if (entity is null)
                return;
            DraftViewport.Frame(entity);
            Draft3DViewport.Frame(entity);
        };
        SceneTree.EntitiesSelected += ids =>
        {
            PropertyPanel.Refresh();
            if (ids.Count == 0)
                return;
            if (ids.Count == 1)
            {
                var entity = session.Document.Entities.FirstOrDefault(candidate => candidate.Id == ids[0]);
                if (entity is null)
                    return;
                DraftViewport.Frame(entity);
                Draft3DViewport.Frame(entity);
                return;
            }

            DraftViewport.Frame(ids);
            Draft3DViewport.Frame(ids);
        };

        ApplyWorkspace(CadWorkspaceMapping.Parse(settings.Settings.ViewMode));
    }

    public CadDocumentSession Session { get; }

    public CadCommandBus Bus { get; }

    public CadCommandDispatcher CommandDispatcher { get; }

    public CadToolController Tools { get; }

    public CadModelRenderer ModelRenderer { get; }

    public CadModelEvaluator Evaluator { get; }

    public CadDraftViewport DraftViewport { get; }

    /// <summary>Avalonia-native 3D drafting (box grid, snap, axis lock) — not Raylib.</summary>
    public CadDraft3DViewport Draft3DViewport { get; }

    public RaylibHostControl ModelHost { get; }

    public CadWorkspaceBar WorkspaceBar { get; }

    public CadSelectionModeBar SelectionModeBar { get; }

    public CadToolStrip ToolStrip { get; }

    public CadSceneTree SceneTree { get; }

    public CadClassificationPanel ClassificationPanel { get; }

    public CadFeatureTimeline FeatureTimeline { get; }

    public CadPropertyPanel PropertyPanel { get; }

    public CadWorkspace Workspace { get; private set; } = CadWorkspace.Cad;

    public CadSelectionMode SelectionMode { get; private set; } = CadSelectionMode.Object;

    public CadViewMode ViewMode => CadWorkspaceMapping.ToViewMode(Workspace);

    public event Action? ViewModeChanged;

    public event Action<CadWorkspace>? WorkspaceChanged;

    public event Action<CadSelectionMode>? SelectionModeChanged;

    public event Action<string>? ToolRequested;

    public void SetWorkspace(CadWorkspace workspace)
    {
        if (Workspace == workspace)
            return;
        ApplyWorkspace(workspace);
        WorkspaceChanged?.Invoke(workspace);
        ViewModeChanged?.Invoke();
    }

    public void SetViewMode(CadViewMode mode) =>
        SetWorkspace(CadWorkspaceMapping.FromViewMode(mode));

    public void SetSelectionMode(CadSelectionMode mode)
    {
        Session.SetSelectionMode(mode);
        SelectionModeBar.SelectionMode = mode;
        SelectionMode = mode;
        Draft3DViewport.Refresh();
    }

    public void Fit()
    {
        switch (Workspace)
        {
            case CadWorkspace.Cad:
                DraftViewport.Fit();
                break;
            case CadWorkspace.Modeling:
                Draft3DViewport.Fit();
                break;
            default:
                ModelRenderer.Fit();
                break;
        }
    }

    public void SetStandardView(CadStandardView view) => Draft3DViewport.SetStandardView(view);

    public void SetDisplayMode(CadDraftDisplayMode mode)
    {
        Draft3DViewport.SetDisplayMode(mode);
    }

    public void SetPaneDisplayMode(int pane, CadDraftDisplayMode mode)
    {
        Draft3DViewport.SetPaneDisplayMode(pane, mode);
    }

    public void SetDraft3DLayout(CadDraft3DLayout layout) => Draft3DViewport.SetDraft3DLayout(layout);

    public void ToggleDraft3DLayout() => Draft3DViewport.ToggleDraft3DLayout();

    public void FrameSelection()
    {
        var ids = Session.FrameIds;
        if (ids.Count == 0)
        {
            Fit();
            return;
        }

        DraftViewport.Frame(ids);
        Draft3DViewport.Frame(ids);
        if (Workspace == CadWorkspace.Preview)
            ModelRenderer.Fit();
    }

    private void ApplyWorkspace(CadWorkspace workspace)
    {
        Workspace = workspace;
        _settings.Settings.ViewMode = CadWorkspaceMapping.ToStorage(workspace);
        WorkspaceBar.Workspace = workspace;
        SelectionModeBar.Workspace = workspace;
        ToolStrip.Workspace = workspace;
        SceneTree.Workspace = workspace;
        PropertyPanel.Workspace = workspace;
        SelectionMode = Session.SelectionMode;
        SelectionModeBar.SelectionMode = Session.SelectionMode;
        ModelRenderer.Workspace = workspace;

        DraftViewport.IsVisible = workspace == CadWorkspace.Cad;
        Draft3DViewport.IsVisible = workspace == CadWorkspace.Modeling;
        ModelHost.IsVisible = workspace == CadWorkspace.Preview;

        if (workspace == CadWorkspace.Preview)
        {
            ModelHost.SetHostActive(true);
            ModelHost.EnsureHostStarted();
            Evaluator.Invalidate();
            Evaluator.Evaluate(Session.Document);
            ModelHost.Focus();
        }
        else
        {
            ModelHost.SetHostActive(false);
            if (workspace == CadWorkspace.Modeling)
                Draft3DViewport.Refresh();
        }
    }

    private void RefreshForVisibilityChange()
    {
        SceneTree.Refresh();
        DraftViewport.InvalidateVisual();
        Draft3DViewport.RefreshAfterVisibilityChange();
    }

    Point? _modelPointer;

    void BindWalkaboutInput()
    {
        ModelHost.PointerPressed += OnModelPointerPressed;
        ModelHost.PointerMoved += OnModelPointerMoved;
        ModelHost.PointerReleased += OnModelPointerReleased;
        ModelHost.PointerWheelChanged += OnModelWheel;
        ModelHost.KeyDown += OnModelKeyDown;
        ModelHost.KeyUp += OnModelKeyUp;
        ModelHost.LostFocus += (_, _) => ModelRenderer.Walk.ClearKeys();
    }

    void OnModelPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (Workspace != CadWorkspace.Preview)
            return;
        _modelPointer = e.GetPosition(ModelHost);
        ModelHost.Focus();
        e.Pointer.Capture(ModelHost);
    }

    void OnModelPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_modelPointer is null || Workspace != CadWorkspace.Preview)
            return;
        var point = e.GetPosition(ModelHost);
        ModelRenderer.OrbitDrag((float)(point.X - _modelPointer.Value.X), (float)(point.Y - _modelPointer.Value.Y));
        _modelPointer = point;
    }

    void OnModelPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        _modelPointer = null;
        e.Pointer.Capture(null);
    }

    void OnModelWheel(object? sender, PointerWheelEventArgs e)
    {
        if (Workspace != CadWorkspace.Preview)
            return;
        ModelRenderer.Zoom((float)e.Delta.Y);
        e.Handled = true;
    }

    void OnModelKeyDown(object? sender, KeyEventArgs e) => SetWalkKey(e, down: true);

    void OnModelKeyUp(object? sender, KeyEventArgs e) => SetWalkKey(e, down: false);

    void SetWalkKey(KeyEventArgs e, bool down)
    {
        if (!ModelRenderer.Walkabout || Workspace != CadWorkspace.Preview)
            return;
        var key = WalkKey(e);
        if (key is null)
            return;
        ModelRenderer.Walk.SetKey(key, down);
        e.Handled = true;
    }

    static string? WalkKey(KeyEventArgs e) =>
        e.Key switch
        {
            Key.W => "W",
            Key.A => "A",
            Key.S => "S",
            Key.D => "D",
            Key.Q => "Q",
            Key.E => "E",
            Key.C => "C",
            Key.Space => "Space",
            Key.LeftShift or Key.RightShift => "Shift",
            _ => null,
        };
}
