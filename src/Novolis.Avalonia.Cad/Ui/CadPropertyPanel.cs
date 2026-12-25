using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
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
    private CadWorkspace _workspace = CadWorkspace.Cad;

    public CadPropertyPanel(CadDocumentSession session)
    {
        _document = session;
        Content = new StackPanel
        {
            Margin = new Thickness(8),
            Spacing = 8,
            Children = { _title, _body },
        };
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

    public void Refresh()
    {
        _body.Children.Clear();
        var entity = _document.SelectedEntity;
        if (entity is null)
        {
            _title.Text = CadWorkspaceMapping.ToDisplay(_workspace);
            _body.Children.Add(new TextBlock
            {
                Text = _workspace switch
                {
                    CadWorkspace.Modeling => "Select a mesh or Mesh From Solid adapter.\nModifiers: Weld, Optimize, Bridge.",
                    CadWorkspace.Preview => "Select geometry, material, light, or camera.",
                    _ => "Select an object, body, or sketch element.\nGenerators: Boolean, Symmetry, Array, Connect, Split.",
                },
                TextWrapping = TextWrapping.Wrap,
                Opacity = 0.85,
                FontSize = 12,
            });
            AddWorkingSetInfo();
            return;
        }

        var cat = CadSceneGraph.Classify(entity);
        _title.Text = entity.Name ?? entity.Kind;
        _body.Children.Add(Info(
            $"Kind: {entity.Kind}\nCategory: {cat}\nId: {entity.Id}" +
            (entity.ParentId is { } p ? $"\nParent: {p}" : "") +
            WorkspaceHint(entity, cat)));
        AddWorkingSetInfo(entity);

        var materialBox = new TextBox { Text = entity.Material ?? "", PlaceholderText = "Material name" };
        var applyMat = new Button { Content = "Apply material", HorizontalAlignment = HorizontalAlignment.Stretch };
        applyMat.Click += (_, _) =>
        {
            _session?.Execute(new CadCommandDto
            {
                ActionId = CadSessionActionIds.SetMaterial,
                EntityId = entity.Id,
                Kind = materialBox.Text,
            });
            Refresh();
        };
        _body.Children.Add(new TextBlock { Text = "Material", FontSize = 11, Opacity = 0.7 });
        _body.Children.Add(materialBox);
        _body.Children.Add(applyMat);
        AddSizeEditors(entity);

        if (entity.Kind.Equals("wall", StringComparison.OrdinalIgnoreCase))
        {
            var sideA = new TextBox
            {
                Text = entity.Sides?.A?.ShapeId?.ToString() ?? "",
                PlaceholderText = "Side A shape Guid",
            };
            var sideB = new TextBox
            {
                Text = entity.Sides?.B?.ShapeId?.ToString() ?? "",
                PlaceholderText = "Side B shape Guid",
            };
            var applySides = new Button { Content = "Apply wall sides", HorizontalAlignment = HorizontalAlignment.Stretch };
            applySides.Click += (_, _) =>
            {
                if (_session is null)
                    return;
                if (!string.IsNullOrWhiteSpace(sideA.Text))
                {
                    _session.Execute(new CadCommandDto
                    {
                        ActionId = CadSessionActionIds.SetWallSide,
                        EntityId = entity.Id,
                        Properties = new Dictionary<string, string>
                        {
                            ["side"] = "A",
                            ["shapeId"] = sideA.Text.Trim(),
                        },
                    });
                }

                if (!string.IsNullOrWhiteSpace(sideB.Text))
                {
                    _session.Execute(new CadCommandDto
                    {
                        ActionId = CadSessionActionIds.SetWallSide,
                        EntityId = entity.Id,
                        Properties = new Dictionary<string, string>
                        {
                            ["side"] = "B",
                            ["shapeId"] = sideB.Text.Trim(),
                        },
                    });
                }

                Refresh();
            };
            _body.Children.Add(new TextBlock { Text = "Wall sides", FontSize = 11, Opacity = 0.7 });
            _body.Children.Add(sideA);
            _body.Children.Add(sideB);
            _body.Children.Add(applySides);
        }
    }

    private void AddSizeEditors(CadEntity entity)
    {
        void Field(string label, string field, float value)
        {
            var box = new TextBox { Text = value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) };
            var apply = new Button { Content = $"Apply {label}", HorizontalAlignment = HorizontalAlignment.Stretch };
            apply.Click += (_, _) =>
            {
                _session?.Execute(new CadCommandDto
                {
                    ActionId = CadSessionActionIds.SetFeatureSize,
                    EntityId = entity.Id,
                    Properties = new Dictionary<string, string>
                    {
                        ["field"] = field,
                        ["value"] = box.Text ?? "",
                    },
                });
                Refresh();
            };
            _body.Children.Add(new TextBlock { Text = label, FontSize = 11, Opacity = 0.7 });
            _body.Children.Add(box);
            _body.Children.Add(apply);
        }

        var kind = entity.Kind.ToLowerInvariant();
        if (kind is "box" or "wedge" && entity.HalfExtents is { Length: >= 3 })
        {
            Field("Width", "width", entity.HalfExtents[0] * 2f);
            Field("Height", "boxheight", entity.HalfExtents[1] * 2f);
            Field("Depth", "boxdepth", entity.HalfExtents[2] * 2f);
        }
        else if (kind is "cylinder" or "hole")
        {
            Field("Diameter", "diameter", entity.Radius * 2f);
            Field(kind is "hole" ? "Depth" : "Height", "height", entity.Height);
        }
        else if (kind is "sphere" or "fillet")
            Field("Radius", "radius", entity.Radius);
        else if (kind is "extrude")
            Field("Depth", "height", entity.Height);
        else if (kind is "chamfer")
            Field("Distance", "thickness", entity.Thickness);
        else if (kind is "dimension" && entity.Value > 0f)
            Field("Value", "value", entity.Value);
        else if (kind is "sketch")
        {
            var status = CadSketchSolver.Status(_document.Document, entity.Id);
            _body.Children.Add(Info(status.FullyDefined
                ? "Sketch fully defined."
                : $"Sketch under-defined ({status.RemainingDof} DOF)."));
        }
    }

    private void AddWorkingSetInfo(CadEntity? entity = null)
    {
        if (!_document.InWorkingSet && entity is null)
            return;

        var lines = new List<string>();
        if (_document.InWorkingSet)
        {
            var origin = CadWorkFrame.OriginOf(_document.Document);
            var space = CadWorkFrame.SpaceOf(_document.Document);
            lines.Add($"Working set: {_document.Document.Entities.Count} entities");
            lines.Add($"Space mode: {CadWorkFrame.ModeOf(_document.Document)}");
            if (!string.IsNullOrWhiteSpace(space))
                lines.Add($"Named space: {space}");
            lines.Add($"Origin: {origin[0]:0.###}, {origin[1]:0.###}, {origin[2]:0.###}");
        }

        if (entity is not null && CadWorkFrame.TryPose(entity, out var pose))
        {
            lines.Add($"Local: {pose[0]:0.###}, {pose[1]:0.###}, {pose[2]:0.###}");
            var documentPose = CadWorkFrame.DocumentPose(_document.Document, pose);
            lines.Add($"Document: {documentPose[0]:0.###}, {documentPose[1]:0.###}, {documentPose[2]:0.###}");
        }

        if (entity?.Tags is { Count: > 0 })
            lines.Add("Tags: " + string.Join(", ", entity.Tags));
        if (entity?.SpaceIds is { Count: > 0 })
        {
            var names = entity.SpaceIds
                .Select(id => _document.Document.Entities.FirstOrDefault(candidate => candidate.Id == id)?.Name ?? id.ToString("N"))
                .ToArray();
            if (!_document.InWorkingSet || names.Length > 0)
                lines.Add("Spaces: " + string.Join(", ", names));
        }

        if (lines.Count > 0)
            _body.Children.Add(Info(string.Join("\n", lines)));
    }

    private static TextBlock Info(string text) => new()
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        Opacity = 0.85,
        FontSize = 12,
    };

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
