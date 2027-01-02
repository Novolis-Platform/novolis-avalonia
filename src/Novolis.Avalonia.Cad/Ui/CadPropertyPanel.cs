using System.Globalization;
using System.Numerics;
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
    private readonly StackPanel _body = new() { Spacing = 4 };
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
                Margin = new Thickness(8, 6, 8, 8),
                Spacing = 6,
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
        catch (Exception ex)
        {
            _body.Children.Add(Hint(ex.Message));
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
        if (_document.SelectedGroupName is { } groupName)
        {
            _title.IsVisible = true;
            _title.Text = groupName;
            _body.Children.Add(Hint($"{_document.SelectedGroupIds.Count} members"));
            AddGroupMaterialReadout();
            AddWorkingSetInfo();
            return;
        }

        if (selected.Count == 0)
        {
            _title.Text = "";
            _title.IsVisible = false;
            _body.Children.Add(Hint(_workspace switch
            {
                CadWorkspace.Modeling => "Select an object, or switch to Point, Edge, or Face.",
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
            AddMaterialEditor(selected);
            AddClassificationEditors(selected);
            AddStateEditors(selected);
            AddWorkingSetInfo();
            return;
        }

        var entity = selected[0];
        var cat = CadSceneGraph.Classify(entity);
        _title.IsVisible = true;
        _title.Text = entity.Name ?? entity.Kind;
        _body.Children.Add(Hint(entity.Kind + WorkspaceHint(entity, cat)));
        if (!string.IsNullOrWhiteSpace(entity.PartName))
            _body.Children.Add(Hint($"Part name: {entity.PartName}"));
        AddComponentEditors();
        AddNameEditor(selected);
        AddSizeEditors(entity);
        AddPoseEditor(entity);
        AddMaterialEditor(selected);
        AddClassificationEditors(selected);
        AddStateEditors(selected);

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

    private void AddComponentEditors()
    {
        if (_document.SelectedComponents.Count == 0)
            return;
        var pick = _document.SelectedComponent!;
        var title = pick.Kind switch
        {
            CadComponentKind.Face => "Face",
            CadComponentKind.Edge => "Edge",
            _ => "Point",
        };
        _body.Children.Add(Hint($"{title}: {pick.Label}"));
        if (pick.Kind == CadComponentKind.Face)
        {
            _body.Children.Add(Hint($"Normal {pick.Normal.X:0.###}, {pick.Normal.Y:0.###}, {pick.Normal.Z:0.###}"));
            _body.Children.Add(Hint("Hole, Paint, and Decal use this face."));
            _body.Children.Add(Hint("Move, Rotate, and Scale edit this face."));
            return;
        }

        if (pick.Kind == CadComponentKind.Edge)
        {
            var length = Vector3.Distance(pick.Point, pick.PointB);
            _body.Children.Add(Hint($"Length {length:0.###} m"));
            _body.Children.Add(Hint("Move, Rotate, and Scale edit this edge."));
            return;
        }

        _body.Children.Add(Hint($"{pick.Point.X:0.###}, {pick.Point.Y:0.###}, {pick.Point.Z:0.###} m"));
        _body.Children.Add(Hint("Move, Rotate, and Scale edit this point."));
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
            $"{_document.Document.Name}\n{_document.Document.Entities.Count} objects · {_document.Document.Layers.Count} layers"));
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
        var parentName = Shared(selected, ParentNameOf);
        _body.Children.Add(Label("Parent"));
        _body.Children.Add(Hint(parentName ?? "Mixed"));

        var layerName = Shared(selected, LayerNameOf);
        var layer = AxisPicker(LayerChoices(), layerName ?? (selected.Count == 1 ? "None" : ""), layerName is null ? "Mixed" : "Type a layer");
        layer.SelectionChanged += (_, _) => ApplyAxisPick(layer, CadSessionActionIds.SetLayer);
        layer.LostFocus += (_, _) => ApplyAxisPick(layer, CadSessionActionIds.SetLayer);
        _body.Children.Add(Label("Layer"));
        _body.Children.Add(layer);

        var spaceNames = Shared(selected, SpaceNamesOf);
        _body.Children.Add(Label("Spaces"));
        _body.Children.Add(Hint(spaceNames ?? "Mixed"));
        var space = AxisPicker(SpaceChoices(), selected.Count == 1 ? SpaceNameOf(selected[0]) : "", "Assign a space");
        space.SelectionChanged += (_, _) => ApplyAxisPick(space, CadSessionActionIds.SetSpace);
        space.LostFocus += (_, _) => ApplyAxisPick(space, CadSessionActionIds.SetSpace);
        _body.Children.Add(space);
        var refresh = new Button
        {
            Content = "Refresh membership",
            FontSize = 11,
            Padding = new Thickness(6, 2),
            HorizontalAlignment = HorizontalAlignment.Left,
            Name = "cad.studio.properties.refreshMembership",
        };
        refresh.Click += (_, _) => Execute(CadSessionActionIds.RefreshMembership);
        _body.Children.Add(refresh);

        _body.Children.Add(Label("Tags"));
        _body.Children.Add(TagChips(selected));
        var tags = Shared(selected, entity => entity.Tags is { Count: > 0 } ? string.Join(", ", DisplayTags(entity)) : "");
        var tagBox = AxisPicker(TagChoices(), "", tags is null ? "Mixed tags" : "Add a tag");
        tagBox.LostFocus += (_, _) =>
        {
            if (_editing || _binding)
                return;
            AddTag(selected, tagBox.Text);
        };
        tagBox.SelectionChanged += (_, _) =>
        {
            if (_editing || _binding)
                return;
            AddTag(selected, tagBox.SelectedItem as string ?? tagBox.Text);
        };
        _body.Children.Add(tagBox);

        if (_workspace != CadWorkspace.Modeling)
        {
            var level = Shared(selected, entity => entity.Level.ToString(CultureInfo.InvariantCulture));
            var levelBox = Field(level ?? "");
            levelBox.PlaceholderText = level is null ? "Mixed" : "Level";
            BindApply(levelBox, text => Execute(CadSessionActionIds.SetLevel, kind: text));
            _body.Children.Add(Label("Level"));
            _body.Children.Add(levelBox);
        }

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
        _body.Children.Add(TripleRow(("X", x), ("Y", y), ("Z", z)));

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
        _body.Children.Add(Label("Material"));
        _body.Children.Add(Hint(string.IsNullOrWhiteSpace(material) ? (material is null ? "Mixed" : "—") : material));
        var coating = selected.Select(entity => entity.Coating ?? (CadCoatingPresets.IsCoating(entity.Material) ? entity.Material : null))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var coatingValue = coating.Length == 1 ? coating[0] : null;
        _body.Children.Add(Label("Coating"));
        _body.Children.Add(Hint(coating.Length > 1 ? "Mixed" : string.IsNullOrWhiteSpace(coatingValue) ? "none" : coatingValue));
    }

    private void AddGroupMaterialReadout()
    {
        var selected = _document.SelectedGroupIds
            .Select(id => _document.Document.Entities.FirstOrDefault(entity => entity.Id == id))
            .Where(entity => entity is not null)
            .Cast<CadEntity>()
            .ToList();
        if (selected.Count == 0)
            return;
        AddMaterialEditor(selected);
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
            var width = Field((entity.HalfExtents[0] * 2f).ToString("0.###", CultureInfo.InvariantCulture));
            var height = Field((entity.HalfExtents[1] * 2f).ToString("0.###", CultureInfo.InvariantCulture));
            var depth = Field((entity.HalfExtents[2] * 2f).ToString("0.###", CultureInfo.InvariantCulture));
            BindApply(width, text => Execute(
                CadSessionActionIds.SetFeatureSize,
                properties: new Dictionary<string, string> { ["field"] = "width", ["value"] = text }));
            BindApply(height, text => Execute(
                CadSessionActionIds.SetFeatureSize,
                properties: new Dictionary<string, string> { ["field"] = "boxheight", ["value"] = text }));
            BindApply(depth, text => Execute(
                CadSessionActionIds.SetFeatureSize,
                properties: new Dictionary<string, string> { ["field"] = "boxdepth", ["value"] = text }));
            _body.Children.Add(Label("Size (m)"));
            _body.Children.Add(TripleRow(("W", width), ("H", height), ("D", depth)));
        }
        else if (kind is "tube")
        {
            Size("Outer diameter", "diameter", entity.Radius * 2f);
            Size("Height", "height", entity.Height);
            _body.Children.Add(Hint($"Inner diameter {entity.RadiusTop * 2f:0.###} m"));
        }
        else if (kind is "cylinder" or "hole")
        {
            Size("Diameter", "diameter", entity.Radius * 2f);
            Size(kind is "hole" ? "Depth" : "Height", "height", entity.Height);
            if (kind is "cylinder")
            {
                var axis = CadCylinderAxis.Of(entity);
                var ax = Field(axis.X.ToString("0.###", CultureInfo.InvariantCulture));
                var ay = Field(axis.Y.ToString("0.###", CultureInfo.InvariantCulture));
                var az = Field(axis.Z.ToString("0.###", CultureInfo.InvariantCulture));
                void ApplyAxis()
                {
                    Execute(CadSessionActionIds.SetCylinderNormal, properties: new Dictionary<string, string>
                    {
                        ["x"] = ax.Text ?? "",
                        ["y"] = ay.Text ?? "",
                        ["z"] = az.Text ?? "",
                    });
                }

                BindApply(ax, _ => ApplyAxis());
                BindApply(ay, _ => ApplyAxis());
                BindApply(az, _ => ApplyAxis());
                _body.Children.Add(Label("Axis"));
                _body.Children.Add(TripleRow(("X", ax), ("Y", ay), ("Z", az)));
            }
        }
        else if (kind is "cone")
        {
            Size("Diameter", "diameter", entity.Radius * 2f);
            Size("Height", "height", entity.Height);
            if (entity.RadiusTop > 0f)
                _body.Children.Add(Hint($"Top diameter {entity.RadiusTop * 2f:0.###} m"));
        }
        else if (kind is "sphere" or "fillet")
            Size("Radius", "radius", entity.Radius);
        else if (kind is "extrude")
            Size("Depth", "height", entity.Height);
        else if (kind is "chamfer")
            Size("Distance", "thickness", entity.Thickness);
        else if (kind is "shell")
            Size("Thickness", "thickness", entity.Thickness);
        else if (kind is "revolve")
            Size("Angle", "height", entity.Height);
        else if (kind is "opening" && CadDoors.TryClearSize(entity, out var clearWidth, out var clearHeight))
        {
            Size("Clear width", "clearwidth", clearWidth);
            Size("Clear height", "clearheight", clearHeight);
        }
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
            $"Isolation: {_document.Document.Entities.Count} entities",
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

    private void AddStateEditors(IReadOnlyList<CadEntity> selected)
    {
        var ids = selected.Select(entity => entity.Id).ToHashSet();
        var channels = CadStates.Discover(_document.Document)
            .Where(channel => channel.EntityId is { } id && ids.Contains(id))
            .Where(channel => channel.Kind is CadStateKind.Open or CadStateKind.Slide or CadStateKind.Travel
                or CadStateKind.Position or CadStateKind.Intensity or CadStateKind.Dim or CadStateKind.Visible
                or CadStateKind.Fill)
            .ToList();
        if (channels.Count == 0)
            return;

        _body.Children.Add(Label("State"));
        foreach (var channel in channels)
        {
            var captured = channel;
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
            var value = new TextBlock
            {
                Text = FormatState(captured),
                Width = 72,
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = 11,
            };
            DockPanel.SetDock(value, Dock.Right);
            var slider = new Slider
            {
                Minimum = captured.Min,
                Maximum = captured.Max,
                Value = captured.Value,
                SmallChange = captured.Unit == CadStateUnit.Flag ? 1 : 1,
            };
            slider.ValueChanged += (_, e) => value.Text = FormatState(captured, (float)e.NewValue);
            slider.PointerReleased += (_, _) =>
            {
                if (_editing || _binding)
                    return;
                Execute(CadSessionActionIds.SetState, prompt: captured.Id, properties: new Dictionary<string, string>
                {
                    ["value"] = slider.Value.ToString("0.###", CultureInfo.InvariantCulture),
                });
            };
            row.Children.Add(value);
            row.Children.Add(slider);
            _body.Children.Add(Hint(StateLabel(captured)));
            _body.Children.Add(row);

            if (captured.Kind is CadStateKind.Open or CadStateKind.Slide)
            {
                var presets = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
                foreach (var (label, amount) in new[] { ("Closed", 0f), ("Half", 50f), ("Open", 100f) })
                {
                    var button = new Button { Content = label, MinHeight = 22, FontSize = 11 };
                    button.Click += (_, _) => Execute(CadSessionActionIds.SetState, prompt: captured.Id, properties: new Dictionary<string, string>
                    {
                        ["value"] = amount.ToString("0.###", CultureInfo.InvariantCulture),
                    });
                    presets.Children.Add(button);
                }

                _body.Children.Add(presets);
            }
        }
    }

    private static string StateLabel(CadStateChannel channel) =>
        channel.Kind switch
        {
            CadStateKind.Open => $"Hatch / door open · leaf {channel.LeafIndex + 1}",
            CadStateKind.Slide => $"Slide · leaf {channel.LeafIndex + 1}",
            CadStateKind.Travel => "Elevator travel",
            CadStateKind.Position => "Assembly position",
            CadStateKind.Intensity => "Light intensity",
            CadStateKind.Dim => "Light dim",
            CadStateKind.Visible => "Visible",
            CadStateKind.Fill => "Space fill",
            _ => channel.Id,
        };

    private static string FormatState(CadStateChannel channel, float? value = null)
    {
        var amount = value ?? channel.Value;
        return channel.Unit switch
        {
            CadStateUnit.Flag => amount >= 0.5f ? "On" : "Off",
            CadStateUnit.Watt => $"{amount:0.#} W",
            CadStateUnit.Meter => $"{amount:0.##} m",
            _ => $"{amount:0.#}%",
        };
    }

    private void ApplyAxisPick(AutoCompleteBox box, string actionId)
    {
        if (_editing || _binding)
            return;
        var name = box.Text?.Trim();
        if (string.IsNullOrWhiteSpace(name) || string.Equals(name, "Mixed", StringComparison.OrdinalIgnoreCase))
            return;
        Execute(actionId, kind: name == "None" ? "none" : name);
    }

    private static AutoCompleteBox AxisPicker(IEnumerable<string> items, string text, string watermark) => new()
    {
        HorizontalAlignment = HorizontalAlignment.Stretch,
        FilterMode = AutoCompleteFilterMode.Contains,
        MinimumPrefixLength = 0,
        ItemsSource = items.ToArray(),
        Text = text,
        PlaceholderText = watermark,
    };

    private List<string> TagChoices()
    {
        var names = new List<string>();
        names.AddRange(CadClassificationAxes.ManagerTags(_document.Document).Select(node => node.Name));
        return names;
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
        names.AddRange(CadClassificationAxes.ManagerSpaces(_document.Document)
            .Select(node => node.Name));
        return names;
    }

    private string LayerNameOf(CadEntity entity)
    {
        if (entity.LayerId is not { } id)
            return "None";
        return _document.Document.Layers.FirstOrDefault(layer => layer.Id == id)?.Name ?? "None";
    }

    private string SpaceNameOf(CadEntity entity) => SpaceNamesOf(entity);

    private string SpaceNamesOf(CadEntity entity)
    {
        var names = CadClassificationAxes.SpaceNamesOf(_document.Document, entity);
        return names.Count == 0 ? "None" : string.Join(", ", names);
    }

    private string ParentNameOf(CadEntity entity)
    {
        if (CadDocumentHierarchy.TryReadRegistry(_document.Document, out var registry))
        {
            var part = registry.Parts.FirstOrDefault(candidate => candidate.EntityId == entity.Id);
            if (part is not null)
            {
                var assembly = registry.Assemblies.FirstOrDefault(candidate =>
                    string.Equals(candidate.Id, part.AssemblyId, StringComparison.OrdinalIgnoreCase));
                if (!string.IsNullOrWhiteSpace(assembly?.DisplayName))
                    return assembly.DisplayName;
            }
        }

        if (CadEntityOwnership.ParentOf(entity) is { } parentId)
            return _document.Document.Entities.FirstOrDefault(candidate => candidate.Id == parentId)?.Name ?? parentId.ToString("N");
        return "None";
    }

    private IReadOnlyList<string> DisplayTags(CadEntity entity) =>
        CadClassificationAxes.HasDeckLayers(_document.Document)
            ? CadClassificationAxes.ClassificationTagsOf(entity)
            : CadClassificationAxes.TagsOf(entity);

    private Control TagChips(IReadOnlyList<CadEntity> selected)
    {
        var wrap = new WrapPanel { Orientation = Orientation.Horizontal };
        var tags = selected
            .SelectMany(DisplayTags)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(tag => CadClassificationAxes.TagFamily(tag), StringComparer.OrdinalIgnoreCase)
            .ThenBy(tag => tag, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (tags.Length == 0)
        {
            wrap.Children.Add(Hint("None"));
            return wrap;
        }

        foreach (var tag in tags)
        {
            var chip = new Button
            {
                Content = tag,
                FontSize = 11,
                Padding = new Thickness(6, 1),
                Margin = new Thickness(0, 0, 4, 4),
                Name = "cad.studio.properties.tag." + tag,
            };
            chip.Click += (_, _) => RemoveTag(selected, tag);
            wrap.Children.Add(chip);
        }

        return wrap;
    }

    private void AddTag(IReadOnlyList<CadEntity> selected, string? tag)
    {
        var name = tag?.Trim();
        if (string.IsNullOrWhiteSpace(name) || string.Equals(name, "Mixed tags", StringComparison.OrdinalIgnoreCase))
            return;
        var existing = selected.SelectMany(entity => entity.Tags ?? []).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (!existing.Contains(name, StringComparer.OrdinalIgnoreCase))
            existing.Add(name);
        Execute(CadSessionActionIds.SetTags, prompt: string.Join(", ", existing));
    }

    private void RemoveTag(IReadOnlyList<CadEntity> selected, string tag)
    {
        var remaining = selected
            .SelectMany(entity => entity.Tags ?? [])
            .Where(existing => !string.Equals(existing, tag, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase);
        Execute(CadSessionActionIds.SetTags, prompt: string.Join(", ", remaining));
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

    private static TextBox Field(string text) => new()
    {
        Text = text,
        MinHeight = 26,
        FontSize = 12,
        Padding = new Thickness(6, 2),
    };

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

    private static Control PairRow((string Label, Control Field) left, (string Label, Control Field) right)
    {
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,*"),
            RowDefinitions = new RowDefinitions("Auto,Auto"),
        };
        AddLabeledCell(grid, 0, left);
        AddLabeledCell(grid, 1, right);
        return grid;
    }

    private static Control TripleRow(
        (string Label, Control Field) a,
        (string Label, Control Field) b,
        (string Label, Control Field) c)
    {
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,*,*"),
            RowDefinitions = new RowDefinitions("Auto,Auto"),
        };
        AddLabeledCell(grid, 0, a);
        AddLabeledCell(grid, 1, b);
        AddLabeledCell(grid, 2, c);
        return grid;
    }

    private static void AddLabeledCell(Grid grid, int column, (string Label, Control Field) cell)
    {
        var stack = new StackPanel
        {
            Spacing = 2,
            Margin = new Thickness(column == 0 ? 0 : 4, 0, 0, 0),
            Children = { Label(cell.Label), cell.Field },
        };
        Grid.SetColumn(stack, column);
        grid.Children.Add(stack);
    }

    private string WorkspaceHint(CadEntity entity, CadSceneNodeCategory cat) =>
        _workspace switch
        {
            CadWorkspace.Modeling when cat is CadSceneNodeCategory.Geometry or CadSceneNodeCategory.Generator =>
                "",
            CadWorkspace.Cad when cat is CadSceneNodeCategory.MeshModifier =>
                "\nMesh modifier — switch to Modeling to edit.",
            CadWorkspace.Preview when entity.Kind.Equals("light", StringComparison.OrdinalIgnoreCase) =>
                $"\nIntensity: {entity.Intensity}\nType: {entity.LightType ?? "point"}",
            _ => "",
        };
}
