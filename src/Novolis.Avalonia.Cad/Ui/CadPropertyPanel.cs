using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Novolis.Avalonia.Cad.Core;
using Novolis.Avalonia.Cad.Scene;
using Novolis.Avalonia.Cad.Session;
using Novolis.Cad.Primitives;

namespace Novolis.Avalonia.Cad.Ui;

/// <summary>Workspace-aware property editor; mutations go through session Execute.</summary>
public sealed class CadPropertyPanel : UserControl
{
    private readonly CadDocumentSession _document;
    private CadSessionService? _session;
    private readonly TextBlock _title = new() { FontWeight = FontWeight.SemiBold, FontSize = 14 };
    private readonly StackPanel _body = new() { Spacing = 6 };
    private readonly ScrollViewer _scroll;
    private CadWorkspace _workspace = CadWorkspace.Cad;
    private TextBox? _nameBox;
    private bool _editing;
    private bool _binding;

    public CadPropertyPanel(CadDocumentSession session)
    {
        _document = session;
        _scroll = new ScrollViewer
        {
            Content = new StackPanel
            {
                Margin = new Thickness(8),
                Spacing = 8,
                Children = { _title, _body },
            },
        };
        Content = _scroll;
        _document.Changed += Refresh;
        Refresh();
    }

    public CadSessionService? SessionService
    {
        get => _session;
        set => _session = value;
    }

    public CadWorkspace Workspace
    {
        get => _workspace;
        set
        {
            _workspace = value;
            Refresh();
        }
    }

    public void FocusName()
    {
        Refresh();
        _nameBox?.Focus();
        _nameBox?.SelectAll();
    }

    public void Refresh()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(Refresh);
            return;
        }

        if (_editing)
            return;

        _binding = true;
        try
        {
            Rebuild();
        }
        finally
        {
            _binding = false;
        }
    }

    private void Rebuild()
    {
        _body.Children.Clear();
        _nameBox = null;
        var selected = SelectedEntities();
        if (selected.Count == 0)
        {
            _title.Text = "";
            _title.IsVisible = false;
            _body.Children.Add(Hint(_workspace switch
            {
                CadWorkspace.Modeling => "Select an object in the viewport or Objects.",
                CadWorkspace.Preview => "Select geometry, material, light, or camera.",
                _ => "Select an object in the viewport or Objects.",
            }));
            AddDocumentDefaults();
            AddWorkingSetInfo();
            return;
        }

        if (selected.Count > 1)
        {
            _title.IsVisible = true;
            _title.Text = $"{selected.Count} objects";
            _body.Children.Add(Hint("Shared fields. Mixed values stay blank until you type a replacement."));
            AddNameEditor(selected);
            AddClassificationEditors(selected);
            AddMaterialEditor(selected);
            AddWorkingSetInfo();
            return;
        }

        var entity = selected[0];
        var cat = CadSceneGraph.Classify(entity);
        _title.IsVisible = true;
        _title.Text = entity.Name ?? entity.Kind;
        _body.Children.Add(Hint(entity.Kind + WorkspaceHint(entity, cat)));
        AddNameEditor(selected);
        AddClassificationEditors(selected);
        AddPoseEditor(entity);
        AddMaterialEditor(selected);
        AddSizeEditors(entity);

        if (entity.Kind.Equals("wall", StringComparison.OrdinalIgnoreCase))
            AddWallEditors(entity);

        var details = new StackPanel { Spacing = 4 };
        details.Children.Add(Hint(
            $"Kind: {entity.Kind}\nCategory: {cat}\nId: {entity.Id}" +
            (entity.ParentId is { } parent ? $"\nParent: {parent}" : "")));
        _body.Children.Add(new Expander
        {
            Header = "Details",
            IsExpanded = false,
            Content = details,
        });
        AddWorkingSetInfo(entity);
    }

    private List<CadEntity> SelectedEntities()
    {
        var ids = _document.SelectedIds.Count > 0
            ? _document.SelectedIds
            : _document.SelectedId is { } id ? [id] : [];
        return ids
            .Select(id => _document.Document.Entities.FirstOrDefault(entity => entity.Id == id))
            .Where(entity => entity is not null)
            .Cast<CadEntity>()
            .ToList();
    }

    private void AddDocumentDefaults()
    {
        _body.Children.Add(Label("Document"));
        _body.Children.Add(Hint(
            $"{_document.Document.Name}\n{_document.Document.Entities.Count} objects\n{_document.Document.Layers.Count} layers"));
    }

    private void AddNameEditor(IReadOnlyList<CadEntity> selected)
    {
        var shared = Shared(selected, entity => entity.Name ?? "");
        _nameBox = Field(shared ?? "");
        _nameBox.PlaceholderText = shared is null ? "Mixed names" : "Name";
        BindApply(_nameBox, text =>
        {
            if (string.IsNullOrWhiteSpace(text))
                return;
            Execute(CadSessionActionIds.Rename, prompt: text);
        });
        _body.Children.Add(Label("Name"));
        _body.Children.Add(_nameBox);
    }

    private void AddClassificationEditors(IReadOnlyList<CadEntity> selected)
    {
        var layerName = Shared(selected, LayerNameOf);
        var layer = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = LayerChoices(),
            SelectedItem = layerName ?? (selected.Count == 1 ? "None" : null),
            PlaceholderText = layerName is null ? "Mixed" : null,
        };
        layer.SelectionChanged += (_, _) =>
        {
            if (_editing || _binding || layer.SelectedItem is not string name)
                return;
            Execute(CadSessionActionIds.SetLayer, kind: name == "None" ? "none" : name);
        };
        _body.Children.Add(Label("Layer"));
        _body.Children.Add(layer);

        var spaceName = Shared(selected, SpaceNameOf);
        var space = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = SpaceChoices(),
            SelectedItem = spaceName ?? (selected.Count == 1 ? "None" : null),
            PlaceholderText = spaceName is null ? "Mixed" : null,
        };
        space.SelectionChanged += (_, _) =>
        {
            if (_editing || _binding || space.SelectedItem is not string name)
                return;
            Execute(CadSessionActionIds.SetSpace, kind: name == "None" ? "none" : name);
        };
        _body.Children.Add(Label("Space"));
        _body.Children.Add(space);

        var tags = Shared(selected, entity => entity.Tags is { Count: > 0 } ? string.Join(", ", entity.Tags) : "");
        var tagBox = Field(tags ?? "");
        tagBox.PlaceholderText = tags is null ? "Mixed tags" : "tag, tag";
        BindApply(tagBox, text => Execute(CadSessionActionIds.SetTags, prompt: text));
        _body.Children.Add(Label("Tags"));
        _body.Children.Add(tagBox);

        var level = Shared(selected, entity => entity.Level.ToString(CultureInfo.InvariantCulture));
        var levelBox = Field(level ?? "");
        levelBox.PlaceholderText = level is null ? "Mixed" : "Level";
        BindApply(levelBox, text => Execute(CadSessionActionIds.SetLevel, kind: text));
        _body.Children.Add(Label("Level"));
        _body.Children.Add(levelBox);

        var visible = selected.All(entity => entity.Visible);
        var hidden = selected.All(entity => !entity.Visible);
        var vis = new CheckBox
        {
            Content = "Visible",
            IsChecked = visible ? true : hidden ? false : null,
            IsThreeState = !visible && !hidden,
        };
        vis.IsCheckedChanged += (_, _) =>
        {
            if (_editing || _binding)
                return;
            Execute(vis.IsChecked == true ? CadSessionActionIds.Show : CadSessionActionIds.Hide);
        };
        _body.Children.Add(vis);
    }

    private void AddPoseEditor(CadEntity entity)
    {
        if (!CadWorkFrame.TryPose(entity, out var pose))
            return;

        _body.Children.Add(Label("Placement (m)"));
        var x = Field(pose[0].ToString("0.###", CultureInfo.InvariantCulture));
        var y = Field(pose[1].ToString("0.###", CultureInfo.InvariantCulture));
        var z = Field(pose[2].ToString("0.###", CultureInfo.InvariantCulture));
        void ApplyPose()
        {
            Execute(CadSessionActionIds.SetPose, properties: new Dictionary<string, string>
            {
                ["x"] = x.Text ?? "",
                ["y"] = y.Text ?? "",
                ["z"] = z.Text ?? "",
            });
        }

        BindApply(x, _ => ApplyPose());
        BindApply(y, _ => ApplyPose());
        BindApply(z, _ => ApplyPose());
        _body.Children.Add(AxisRow("X", x));
        _body.Children.Add(AxisRow("Y", y));
        _body.Children.Add(AxisRow("Z", z));

        if (_document.InWorkingSet)
        {
            var documentPose = CadWorkFrame.DocumentPose(_document.Document, pose);
            _body.Children.Add(Hint(
                $"Document: {documentPose[0]:0.###}, {documentPose[1]:0.###}, {documentPose[2]:0.###}"));
        }
    }

    private void AddMaterialEditor(IReadOnlyList<CadEntity> selected)
    {
        var material = Shared(selected, entity => entity.Material ?? "");
        var box = Field(material ?? "");
        box.PlaceholderText = material is null ? "Mixed materials" : "Material name";
        BindApply(box, text => Execute(CadSessionActionIds.SetMaterial, kind: text));
        _body.Children.Add(Label("Material"));
        _body.Children.Add(box);
    }

    private void AddSizeEditors(CadEntity entity)
    {
        void Size(string label, string field, float value)
        {
            var box = Field(value.ToString("0.###", CultureInfo.InvariantCulture));
            BindApply(box, text => Execute(
                CadSessionActionIds.SetFeatureSize,
                properties: new Dictionary<string, string>
                {
                    ["field"] = field,
                    ["value"] = text,
                }));
            _body.Children.Add(Label(label));
            _body.Children.Add(box);
        }

        var kind = entity.Kind.ToLowerInvariant();
        if (kind is "box" or "wedge" && entity.HalfExtents is { Length: >= 3 })
        {
            Size("Width", "width", entity.HalfExtents[0] * 2f);
            Size("Height", "boxheight", entity.HalfExtents[1] * 2f);
            Size("Depth", "boxdepth", entity.HalfExtents[2] * 2f);
        }
        else if (kind is "cylinder" or "hole")
        {
            Size("Diameter", "diameter", entity.Radius * 2f);
            Size(kind is "hole" ? "Depth" : "Height", "height", entity.Height);
        }
        else if (kind is "sphere" or "fillet")
            Size("Radius", "radius", entity.Radius);
        else if (kind is "extrude")
            Size("Depth", "height", entity.Height);
        else if (kind is "chamfer")
            Size("Distance", "thickness", entity.Thickness);
        else if (kind is "dimension" && entity.Value > 0f)
            Size("Value", "value", entity.Value);
        else if (kind is "sketch")
        {
            var status = CadSketchSolver.Status(_document.Document, entity.Id);
            _body.Children.Add(Hint(status.FullyDefined
                ? "Sketch fully defined."
                : $"Sketch under-defined ({status.RemainingDof} DOF)."));
        }
    }

    private void AddWallEditors(CadEntity entity)
    {
        var sideA = Field(entity.Sides?.A?.ShapeId?.ToString() ?? "");
        var sideB = Field(entity.Sides?.B?.ShapeId?.ToString() ?? "");
        sideA.PlaceholderText = "Side A shape Guid";
        sideB.PlaceholderText = "Side B shape Guid";
        BindApply(sideA, text =>
        {
            if (string.IsNullOrWhiteSpace(text))
                return;
            Execute(CadSessionActionIds.SetWallSide, properties: new Dictionary<string, string>
            {
                ["side"] = "A",
                ["shapeId"] = text.Trim(),
            });
        });
        BindApply(sideB, text =>
        {
            if (string.IsNullOrWhiteSpace(text))
                return;
            Execute(CadSessionActionIds.SetWallSide, properties: new Dictionary<string, string>
            {
                ["side"] = "B",
                ["shapeId"] = text.Trim(),
            });
        });
        _body.Children.Add(Label("Wall sides"));
        _body.Children.Add(sideA);
        _body.Children.Add(sideB);
    }

    private void AddWorkingSetInfo(CadEntity? entity = null)
    {
        if (!_document.InWorkingSet)
            return;

        var origin = CadWorkFrame.OriginOf(_document.Document);
        var space = CadWorkFrame.SpaceOf(_document.Document);
        var lines = new List<string>
        {
            $"Working set: {_document.Document.Entities.Count} entities",
            $"Space mode: {CadWorkFrame.ModeOf(_document.Document)}",
        };
        if (!string.IsNullOrWhiteSpace(space))
            lines.Add($"Named space: {space}");
        lines.Add($"Origin: {origin[0]:0.###}, {origin[1]:0.###}, {origin[2]:0.###}");
        _body.Children.Add(Hint(string.Join("\n", lines)));
        _ = entity;
    }

    private void Execute(
        string actionId,
        string? kind = null,
        string? prompt = null,
        Dictionary<string, string>? properties = null)
    {
        if (_session is null)
            return;
        _editing = true;
        try
        {
            var result = _session.Execute(new CadCommandDto
            {
                ActionId = actionId,
                Kind = kind,
                Prompt = prompt,
                Properties = properties,
            });
            if (!result.Ok)
                return;
        }
        finally
        {
            _editing = false;
        }

        Refresh();
    }

    private void BindApply(TextBox box, Action<string> apply)
    {
        box.GotFocus += (_, _) => _editing = true;
        box.LostFocus += (_, _) =>
        {
            _editing = false;
            apply(box.Text ?? "");
        };
        box.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter)
                return;
            _editing = false;
            apply(box.Text ?? "");
            e.Handled = true;
        };
    }

    private List<string> LayerChoices()
    {
        var names = new List<string> { "None" };
        names.AddRange(_document.Document.Layers.Select(layer => layer.Name).Where(name => !string.IsNullOrWhiteSpace(name)));
        return names;
    }

    private List<string> SpaceChoices()
    {
        var names = new List<string> { "None" };
        names.AddRange(CadDocumentHierarchy.Spaces(_document.Document).Select(node => node.Name));
        return names;
    }

    private string LayerNameOf(CadEntity entity)
    {
        if (entity.LayerId is not { } id)
            return "None";
        return _document.Document.Layers.FirstOrDefault(layer => layer.Id == id)?.Name ?? "None";
    }

    private string SpaceNameOf(CadEntity entity)
    {
        if (entity.SpaceIds is not { Count: > 0 })
            return "None";
        return _document.Document.Entities.FirstOrDefault(candidate => candidate.Id == entity.SpaceIds[0])?.Name ?? "None";
    }

    private static string? Shared(IReadOnlyList<CadEntity> entities, Func<CadEntity, string> read)
    {
        if (entities.Count == 0)
            return "";
        var first = read(entities[0]);
        return entities.All(entity => string.Equals(read(entity), first, StringComparison.Ordinal))
            ? first
            : null;
    }

    private static TextBox Field(string text) => new() { Text = text };

    private static TextBlock Label(string text) => new()
    {
        Text = text,
        FontSize = 11,
        Opacity = 0.7,
    };

    private static TextBlock Hint(string text) => new()
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        Opacity = 0.85,
        FontSize = 12,
    };

    private static Control AxisRow(string axis, TextBox box)
    {
        var row = new DockPanel();
        var label = new TextBlock
        {
            Text = axis,
            Width = 18,
            VerticalAlignment = VerticalAlignment.Center,
            Opacity = 0.7,
        };
        DockPanel.SetDock(label, Dock.Left);
        row.Children.Add(label);
        row.Children.Add(box);
        return row;
    }

    private string WorkspaceHint(CadEntity entity, CadSceneNodeCategory cat) =>
        _workspace switch
        {
            CadWorkspace.Modeling when cat is CadSceneNodeCategory.Geometry or CadSceneNodeCategory.Generator =>
                "\nCAD source — add Mesh From Solid to edit polygons.",
            CadWorkspace.Cad when cat is CadSceneNodeCategory.MeshModifier =>
                "\nMesh modifier — switch to Modeling to edit.",
            CadWorkspace.Preview when entity.Kind.Equals("light", StringComparison.OrdinalIgnoreCase) =>
                $"\nIntensity: {entity.Intensity}\nType: {entity.LightType ?? "point"}",
            _ => "",
        };
}
