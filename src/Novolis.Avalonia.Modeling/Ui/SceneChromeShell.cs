using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Novolis.Agent.Core;
using Novolis.Agent.Surface;
using Novolis.Avalonia.GraphicalProfile;
using Profile = Novolis.Avalonia.GraphicalProfile.GraphicalProfile;
using Novolis.Avalonia.Modeling.Session;
using Novolis.Modeling;

namespace Novolis.Avalonia.Modeling.Ui;

/// <summary>
/// Two-row CAD chrome: file/modes on row 1; Object vs component tools on row 2.
/// Sections are wrapped in labeled group boxes.
/// </summary>
public sealed class SceneChromeShell : UserControl
{
    private readonly SceneSessionService _session;
    private readonly SceneEditorSurface _surface;
    private readonly Panel _contextRow;
    private readonly Control _primitivesGroup;
    private readonly Control _generatorsGroup;
    private readonly Control _lookGroup;
    private readonly Control _meshGroup;
    private readonly Control _row2;
    private SceneEditMode _lastMode = (SceneEditMode)(-1);
    private bool _stagePreview;
    private readonly bool _compactFile;
    private readonly bool _staging;

    public SceneChromeShell(
        SceneEditorSurface surface,
        string? dumpsDirectoryTooltip = null,
        Control? hostTools = null,
        bool compactFile = false,
        bool staging = false)
    {
        _surface = surface ?? throw new ArgumentNullException(nameof(surface));
        _session = surface.Session;
        _compactFile = compactFile;
        _staging = staging;

        _primitivesGroup = Chrome.Group("Primitives", surface.PrimitivePalette);
        _generatorsGroup = Chrome.Group("Generators", surface.GeneratorTools);
        _lookGroup = Chrome.Group("Look", surface.LookTools);
        _meshGroup = Chrome.Group("Mesh", surface.MeshEditTools);

        _contextRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 0,
            Margin = new Thickness(2, 0, 2, 2),
        };

        var row1Children = new List<Control>
        {
            Chrome.Group(_compactFile ? "View" : "File", BuildFileCluster(dumpsDirectoryTooltip)),
        };
        if (!_staging)
            row1Children.Add(Chrome.Group("Edit", surface.EditModeBar));
        row1Children.Add(Chrome.Group("Display", surface.DisplayModeBar));
        row1Children.Add(Chrome.Group("Render", surface.RenderTools));
        row1Children.Add(Chrome.Group("Transform", surface.TransformHud));
        if (hostTools is not null)
            row1Children.Add(Chrome.Group(_staging ? "Stage" : "Scene", hostTools));

        var row1 = BuildRow([.. row1Children]);

        _row2 = new ScrollViewer
        {
            HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            Content = _contextRow,
        };

        Content = new StackPanel
        {
            Spacing = 0,
            Children =
            {
                RowBorder(row1),
                RowBorder(_row2),
            },
        };

        GraphicalProfileBinding.Bind(this, BackgroundProperty, Profile.SurfaceResourceKey);
        _session.DocumentChanged += RefreshContext;
        RefreshContext();
    }

    public void SetStagePreview(bool stage)
    {
        _stagePreview = stage;
        _lastMode = (SceneEditMode)(-1);
        RefreshContext();
    }

    private Control BuildFileCluster(string? dumpsTooltip)
    {
        var dumpAll = Chrome.PrimaryBtn("Dump…", () =>
            SceneFileActions.Dump(this, _session, SceneSessionActionIds.Dump, Notice));
        ToolTip.SetTip(dumpAll,
            string.IsNullOrWhiteSpace(dumpsTooltip)
                ? "Choose a folder, then write viewport/window/scene/mesh artifacts there."
                : $"Choose a folder for dumps.\nDefault (HTTP without path): {dumpsTooltip}");

        var dumpMenu = new Menu
        {
            Background = Brushes.Transparent,
            Padding = new Thickness(0),
        };
        var dumpRoot = new MenuItem
        {
            Header = "▾",
            FontSize = 12,
            Padding = new Thickness(6, 4),
        };
        GraphicalProfileBinding.Bind(dumpRoot, MenuItem.ForegroundProperty, Profile.OnAccentFillResourceKey);
        GraphicalProfileBinding.Bind(dumpRoot, MenuItem.BackgroundProperty, Profile.AccentFillResourceKey);
        ToolTip.SetTip(dumpRoot, "Dump a single artifact type (folder picker).");

        void AddDump(string header, string actionId)
        {
            var item = new MenuItem { Header = header };
            item.Click += (_, _) =>
                SceneFileActions.Dump(this, _session, actionId, Notice);
            dumpRoot.Items.Add(item);
        }

        AddDump("All artifacts…", SceneSessionActionIds.DumpAll);
        AddDump("Viewport PNG…", SceneSessionActionIds.DumpViewport);
        AddDump("Window PNG…", SceneSessionActionIds.DumpWindow);
        AddDump("Scene JSON…", SceneSessionActionIds.DumpScene);
        AddDump("Mesh OBJ…", SceneSessionActionIds.DumpMesh);
        dumpMenu.Items.Add(dumpRoot);

        var cluster = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
        };
        if (!_compactFile)
        {
            cluster.Children.Add(Chrome.Btn("New", () => _session.Execute(new AgentCommand { ActionId = SceneSessionActionIds.New })));
            cluster.Children.Add(Chrome.Btn("Open…", () => SceneFileActions.Open(this, _session, Notice)));
            cluster.Children.Add(Chrome.PrimaryBtn("Save", () => SceneFileActions.Save(this, _session, Notice)));
            cluster.Children.Add(Chrome.Btn("Save As…", () => SceneFileActions.SaveAs(this, _session, Notice)));
            cluster.Children.Add(Chrome.Btn("Import…", () => SceneFileActions.ImportMesh(this, _session, Notice)));
            cluster.Children.Add(dumpAll);
            cluster.Children.Add(dumpMenu);
        }

        cluster.Children.Add(Chrome.PrimaryBtn("Fit", () =>
        {
            _surface.Fit();
            _session.Execute(new AgentCommand { ActionId = SceneSessionActionIds.Fit });
        }));
        cluster.Children.Add(Chrome.Btn("Delete", () => _session.Execute(new AgentCommand { ActionId = SceneSessionActionIds.Delete })));
        return cluster;
    }

    private void Notice(string message) => _surface.StatusBar.SetNotice(message);

    private void RefreshContext()
    {
        var mode = _session.Document.Edit.Mode;
        if (mode == _lastMode && _contextRow.Children.Count > 0)
            return;
        _lastMode = mode;

        _contextRow.Children.Clear();
        if (_stagePreview || _staging)
        {
            _contextRow.Children.Add(_lookGroup);
            return;
        }

        if (mode == SceneEditMode.Object)
        {
            _contextRow.Children.Add(_primitivesGroup);
            _contextRow.Children.Add(_generatorsGroup);
            _contextRow.Children.Add(_lookGroup);
        }
        else
        {
            _contextRow.Children.Add(_meshGroup);
        }
    }

    private static StackPanel BuildRow(params Control[] children)
    {
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 0,
            Margin = new Thickness(2, 0, 2, 0),
        };
        foreach (var child in children)
            row.Children.Add(child);
        return row;
    }

    private static Border RowBorder(Control child)
    {
        var border = new Border
        {
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = child,
        };
        GraphicalProfileBinding.Bind(border, Border.BorderBrushProperty, Profile.BorderResourceKey);
        return border;
    }
}
