using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Novolis.Agent.Core;
using Novolis.Agent.Surface;
using Novolis.Avalonia.Modeling.Services;
using Novolis.Avalonia.Modeling.Session;
using Novolis.Modeling;

namespace Novolis.Avalonia.Modeling.Ui;

public sealed class PropertyInspectorControl : UserControl
{
    private readonly SceneSessionService _session;
    private readonly bool _staging;
    private readonly StackPanel _body = new() { Margin = new Thickness(8), Spacing = 6 };
    private bool _suppress;

    public PropertyInspectorControl(SceneSessionService session, bool staging = false)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _staging = staging;
        Content = new DockPanel
        {
            Children =
            {
                new TextBlock
                {
                    Text = "Properties",
                    FontWeight = FontWeight.SemiBold,
                    Margin = new Thickness(8, 8, 8, 4),
                    [DockPanel.DockProperty] = Dock.Top,
                },
                new ScrollViewer { Content = _body },
            },
        };
        _session.DocumentChanged += Refresh;
        Refresh();
    }

    /// <summary>Main viewport camera — used by Match Viewport.</summary>
    public SceneViewportCamera? ViewportCamera { get; set; }

    /// <summary>Look catalog shown on mesh and material selections.</summary>
    public IReadOnlyList<SceneLookChoice>? LookChoices { get; set; }

    /// <summary>Binds a recipe id to a mesh. Hosts supply the Visual catalog.</summary>
    public Action<Guid, string>? BindLookHandler { get; set; }

    /// <summary>Opens Asset Studio for graph surgery on a recipe id.</summary>
    public Action<string>? OpenLookEditorHandler { get; set; }

    /// <summary>Writes an exposed override onto a material instance.</summary>
    public Action<Guid, string, float>? SetOverrideHandler { get; set; }

    private void MatchViewport(CameraNode cam)
    {
        if (ViewportCamera is null)
        {
            _session.Execute(new AgentCommand
            {
                ActionId = SceneSessionActionIds.MatchViewport,
                NodeId = cam.Id.ToString(),
            });
            return;
        }

        var eye = ViewportCamera.Orbit.BuildEyePosition();
        var target = ViewportCamera.Orbit.Target;
        _session.Execute(new AgentCommand
        {
            ActionId = SceneSessionActionIds.MatchViewport,
            NodeId = cam.Id.ToString(),
            X = eye.X,
            Y = eye.Y,
            Z = eye.Z,
            Rx = target.X,
            Ry = target.Y,
            Rz = target.Z,
            Distance = ViewportCamera.Orbit.FieldOfViewDegrees,
        });

        // Keep shaded preview in sync with the CAD view we just captured.
        SceneRenderActions.SyncOpenPreviewFromMain();
    }

    public void Refresh()
    {
        if (_session.IsTimeTick)
            return;
        _suppress = true;
        _body.Children.Clear();
        if (_session.Document.SelectionId is not { } id || _session.Document.Find(id) is not { } node)
        {
            _body.Children.Add(new TextBlock { Text = "Nothing selected.", Opacity = 0.7 });
            _suppress = false;
            return;
        }

        _body.Children.Add(Label($"Name: {node.Name}"));
        _body.Children.Add(Label($"Kind: {node.GetType().Name}"));
        var readOnlyPart = _staging && IsStageInternal(node);
        if (readOnlyPart)
        {
            var model = _session.Document.FindModelForNode(node.Id);
            _body.Children.Add(Label("Linked model part. Geometry is read-only. Set hatch or lamp state in Model state; the timeline can key that state."));
            if (model is not null && _session.Document.Find(model.GroupId) is { } group)
            {
                _body.Children.Add(Label("Model placement"));
                _body.Children.Add(Label($"Position: {group.Transform.Position[0]:0.###}, {group.Transform.Position[1]:0.###}, {group.Transform.Position[2]:0.###}"));
                _body.Children.Add(Label($"Rotation °: {group.Transform.RotationDeg[0]:0.###}, {group.Transform.RotationDeg[1]:0.###}, {group.Transform.RotationDeg[2]:0.###}"));
                _body.Children.Add(Label($"Scale: {group.Transform.Scale[0]:0.###}, {group.Transform.Scale[1]:0.###}, {group.Transform.Scale[2]:0.###}"));
            }
        }
        else
        {
            _body.Children.Add(Label("Position"));
            _body.Children.Add(NumericRow("X", (decimal)node.Transform.Position[0], v => SetPos(node, 0, (float)v), "scene.pos.x"));
            _body.Children.Add(NumericRow("Y", (decimal)node.Transform.Position[1], v => SetPos(node, 1, (float)v), "scene.pos.y"));
            _body.Children.Add(NumericRow("Z", (decimal)node.Transform.Position[2], v => SetPos(node, 2, (float)v), "scene.pos.z"));
            _body.Children.Add(Label("Rotation °"));
            _body.Children.Add(NumericRow("X", (decimal)node.Transform.RotationDeg[0], v => SetRot(node, 0, (float)v), "scene.rot.x"));
            _body.Children.Add(NumericRow("Y", (decimal)node.Transform.RotationDeg[1], v => SetRot(node, 1, (float)v), "scene.rot.y"));
            _body.Children.Add(NumericRow("Z", (decimal)node.Transform.RotationDeg[2], v => SetRot(node, 2, (float)v), "scene.rot.z"));
            _body.Children.Add(Label("Scale"));
            _body.Children.Add(NumericRow("X", (decimal)node.Transform.Scale[0], v => SetScale(node, 0, (float)v), "scene.scale.x"));
            _body.Children.Add(NumericRow("Y", (decimal)node.Transform.Scale[1], v => SetScale(node, 1, (float)v), "scene.scale.y"));
            _body.Children.Add(NumericRow("Z", (decimal)node.Transform.Scale[2], v => SetScale(node, 2, (float)v), "scene.scale.z"));
        }

        if (node is LightNode light)
        {
            _body.Children.Add(Label($"Light: {light.LightKind}"));
            _body.Children.Add(Label($"Intensity: {light.Intensity:0.##}"));
            _body.Children.Add(Label($"Enabled: {light.Enabled}"));
            if (light.LightKind == LightKind.Spot)
                _body.Children.Add(Label($"Cone: {light.ConeAngleDeg:0.#}° / penumbra {light.PenumbraDeg:0.#}°"));
            if (light.LightKind == LightKind.Area)
                _body.Children.Add(Label($"Area: {light.AreaSize[0]:0.##} × {light.AreaSize[1]:0.##}"));

            if (!readOnlyPart)
                _body.Children.Add(IntensitySlider(light));
        }

        if (node is EmitterNode emitter)
        {
            _body.Children.Add(Label($"Emitter: {emitter.EmitterKind}"));
            _body.Children.Add(Label($"Intensity: {emitter.Intensity:0.##}"));
            _body.Children.Add(Label($"Enabled: {emitter.Enabled}"));
            if (!readOnlyPart)
                _body.Children.Add(EmitterIntensitySlider(emitter));
        }

        if (node is CameraNode cam)
        {
            _body.Children.Add(Label($"FOV: {cam.FovDeg:0.#}°"));
            _body.Children.Add(Label(
                $"Target: {cam.Target[0]:0.###}, {cam.Target[1]:0.###}, {cam.Target[2]:0.###}"));

            var lookThrough = new Button
            {
                Content = "Look Through",
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            ToolTip.SetTip(lookThrough, "Snap the main viewport (and open Render preview) to this camera.");
            lookThrough.Click += (_, _) =>
            {
                _session.Execute(new AgentCommand
                {
                    ActionId = SceneSessionActionIds.SetActiveCamera,
                    NodeId = cam.Id.ToString(),
                });
                SceneRenderActions.SyncOpenPreviewFromActiveCamera();
            };
            _body.Children.Add(lookThrough);

            var match = new Button
            {
                Content = "Capture Viewport → Camera",
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            ToolTip.SetTip(match, "Write the current main viewport view into this camera (eye, target, FOV).");
            match.Click += (_, _) => MatchViewport(cam);
            _body.Children.Add(match);

            _body.Children.Add(Label("Target"));
            _body.Children.Add(NumericRow("Tx", (decimal)cam.Target[0], v => SetTarget(0, (float)v)));
            _body.Children.Add(NumericRow("Ty", (decimal)cam.Target[1], v => SetTarget(1, (float)v)));
            _body.Children.Add(NumericRow("Tz", (decimal)cam.Target[2], v => SetTarget(2, (float)v)));

            void SetTarget(int axis, float value)
            {
                cam.Target[axis] = value;
                _session.Evaluator.NotifyNodeChanged(cam);
                _session.Execute(new AgentCommand
                {
                    ActionId = SceneSessionActionIds.Select,
                    NodeId = cam.Id.ToString(),
                });
            }
        }

        if (node is MeshNode mesh)
        {
            _body.Children.Add(Label($"Primitive: {mesh.Primitive}  size [{mesh.Size[0]:0.##},{mesh.Size[1]:0.##},{mesh.Size[2]:0.##}]"));
            var mats = _session.Document.Nodes.OfType<MaterialNode>().ToList();
            if (mats.Count > 0)
            {
                _body.Children.Add(Label("Material"));
                var combo = new ComboBox
                {
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    ItemsSource = mats.Select(m => m.Name).ToList(),
                    SelectedItem = mats.FirstOrDefault(m => m.Id == mesh.MaterialId)?.Name,
                };
                combo.SelectionChanged += (_, _) =>
                {
                    if (combo.SelectedIndex < 0 || combo.SelectedIndex >= mats.Count)
                        return;
                    _session.Execute(new AgentCommand
                    {
                        ActionId = SceneSessionActionIds.SetMeshMaterial,
                        NodeId = mesh.Id.ToString(),
                        TargetId = mats[combo.SelectedIndex].Id.ToString(),
                    });
                };
                _body.Children.Add(combo);
            }

            _body.Children.Add(NumericRow("Seg", mesh.Segments, v =>
            {
                mesh.Segments = (int)v;
                _session.Evaluator.NotifyNodeChanged(mesh);
                _session.Execute(new AgentCommand { ActionId = SceneSessionActionIds.Select, NodeId = mesh.Id.ToString() });
            }));
            _body.Children.Add(Chrome.Btn("Make Editable", () => _session.Execute(new AgentCommand
            {
                ActionId = SceneSessionActionIds.MakeEditable,
                NodeId = mesh.Id.ToString(),
            })));

            var bound = mesh.MaterialId is Guid materialId
                ? _session.Document.Find(materialId) as MaterialNode
                : null;
            AddLookAssignment(mesh, bound);
        }


        if (node is MaterialNode mat)
        {
            _body.Children.Add(Label($"Color RGB ({mat.Color[0]:0.##},{mat.Color[1]:0.##},{mat.Color[2]:0.##})  rough {mat.Roughness:0.##}"));
            AddMaterialLookFields(mat);
        }

        if (node is GeneratorNode gen)
        {
            _body.Children.Add(Label($"{gen.Generator}"));
            if (gen.Generator == GeneratorKind.Cloner)
            {
                _body.Children.Add(NumericRow("Count", gen.Count, v =>
                {
                    gen.Count = System.Math.Max(1, (int)v);
                    _session.Evaluator.InvalidateAll();
                    _session.Execute(new AgentCommand { ActionId = SceneSessionActionIds.Select, NodeId = gen.Id.ToString() });
                }));
                _body.Children.Add(NumericRow("Ox", gen.Offset.Length > 0 ? (decimal)gen.Offset[0] : 0, v => SetClonerOffset(gen, 0, (float)v)));
                _body.Children.Add(NumericRow("Oy", gen.Offset.Length > 1 ? (decimal)gen.Offset[1] : 0, v => SetClonerOffset(gen, 1, (float)v)));
                _body.Children.Add(NumericRow("Oz", gen.Offset.Length > 2 ? (decimal)gen.Offset[2] : 0, v => SetClonerOffset(gen, 2, (float)v)));
            }
            else
            {
                _body.Children.Add(Label($"count={gen.Count} axis={gen.Axis}"));
            }

            if (gen.Generator == GeneratorKind.Boole)
                _body.Children.Add(Label($"Boolean {gen.BooleanKind} target={gen.TargetId} cutter={gen.CutterId}"));
        }

        if (node is EffectorNode effector)
        {
            _body.Children.Add(Label($"Effector {effector.Effector}"));
            _body.Children.Add(NumericRow("Strength", (decimal)effector.Strength, v => SetEffector(effector, strength: (float)v)));
            _body.Children.Add(NumericRow("Px", (decimal)effector.Position[0], v => SetEffector(effector, x: (float)v)));
            _body.Children.Add(NumericRow("Py", (decimal)effector.Position[1], v => SetEffector(effector, y: (float)v)));
            _body.Children.Add(NumericRow("Pz", (decimal)effector.Position[2], v => SetEffector(effector, z: (float)v)));
            _body.Children.Add(NumericRow("Rx", (decimal)effector.RotationDeg[0], v => SetEffector(effector, rx: (float)v)));
            _body.Children.Add(NumericRow("Ry", (decimal)effector.RotationDeg[1], v => SetEffector(effector, ry: (float)v)));
            _body.Children.Add(NumericRow("Rz", (decimal)effector.RotationDeg[2], v => SetEffector(effector, rz: (float)v)));
            _body.Children.Add(NumericRow("Seed", effector.Seed, v => SetEffector(effector, seed: (int)v)));
        }

        if (node is SplineNode spline)
        {
            _body.Children.Add(Label($"Spline points: {spline.Points.Count}"));
            _body.Children.Add(NumericRow("Closed", spline.Closed ? 1 : 0, v =>
            {
                _session.Execute(new AgentCommand
                {
                    ActionId = SceneSessionActionIds.SetSpline,
                    NodeId = spline.Id.ToString(),
                    Params = { ["closed"] = v >= 0.5m ? "true" : "false" },
                });
            }));
            _body.Children.Add(NumericRow("Smooth", spline.Smooth ? 1 : 0, v =>
            {
                _session.Execute(new AgentCommand
                {
                    ActionId = SceneSessionActionIds.SetSpline,
                    NodeId = spline.Id.ToString(),
                    Params = { ["smooth"] = v >= 0.5m ? "true" : "false" },
                });
            }));
        }

        AddFollowFields(node);

        if (node is ModifierNode mod)
            _body.Children.Add(Label($"{mod.Modifier} tol={mod.Tolerance:0.####} levels={mod.Levels} dist={mod.Distance:0.##}"));

        _suppress = false;
    }

    private void AddLookAssignment(MeshNode mesh, MaterialNode? material)
    {
        if (material?.RecipeId is { Length: > 0 } recipeId)
            _body.Children.Add(Label("Look: " + recipeId));
        else
            _body.Children.Add(Label("Look: none"));

        if (LookChoices is { Count: > 0 } choices && BindLookHandler is not null)
        {
            _body.Children.Add(Label("Assign look"));
            var combo = new ComboBox
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                ItemsSource = choices.Select(choice => choice.DisplayName).ToList(),
                SelectedItem = choices.FirstOrDefault(choice =>
                    string.Equals(choice.RecipeId, material?.RecipeId, StringComparison.OrdinalIgnoreCase))?.DisplayName,
            };
            combo.SelectionChanged += (_, _) =>
            {
                if (combo.SelectedIndex < 0 || combo.SelectedIndex >= choices.Count)
                    return;
                BindLookHandler(mesh.Id, choices[combo.SelectedIndex].RecipeId);
            };
            _body.Children.Add(combo);
        }

        if (material is not null)
            AddMaterialLookFields(material);
    }

    private void AddMaterialLookFields(MaterialNode material)
    {
        if (!string.IsNullOrWhiteSpace(material.RecipeId))
            _body.Children.Add(Label("Recipe: " + material.RecipeId));

        if (OpenLookEditorHandler is not null && !string.IsNullOrWhiteSpace(material.RecipeId))
        {
            _body.Children.Add(Chrome.Btn("Open Asset Studio", () => OpenLookEditorHandler(material.RecipeId!)));
        }

        AddOverrideRow(material, "roughness", material.Roughness);
        AddOverrideRow(material, "metallic", material.Metallic);
        AddOverrideRow(material, "coat", material.Coat);
        AddOverrideRow(material, "sheen", material.Sheen);
        AddOverrideRow(material, "transmission", material.Transmission);
        AddOverrideRow(material, "alpha", material.Alpha);
        AddOverrideRow(material, "reliefMm", material.ReliefMm);
    }

    private void AddOverrideRow(MaterialNode material, string key, float fallback)
    {
        var value = material.Overrides is not null && material.Overrides.TryGetValue(key, out var stored)
            ? stored
            : fallback;
        _body.Children.Add(NumericRow(key, (decimal)value, next =>
        {
            if (SetOverrideHandler is not null)
            {
                SetOverrideHandler(material.Id, key, (float)next);
                return;
            }

            material.Overrides ??= new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
            material.Overrides[key] = (float)next;
            ApplyOverrideScalar(material, key, (float)next);
            _session.Evaluator.NotifyNodeChanged(material);
            _session.Execute(new AgentCommand
            {
                ActionId = SceneSessionActionIds.Select,
                NodeId = material.Id.ToString(),
            });
        }));
    }

    private static void ApplyOverrideScalar(MaterialNode material, string key, float value)
    {
        switch (key)
        {
            case "roughness":
                material.Roughness = value;
                break;
            case "metallic":
                material.Metallic = value;
                break;
            case "coat":
                material.Coat = value;
                break;
            case "sheen":
                material.Sheen = value;
                break;
            case "transmission":
                material.Transmission = value;
                break;
            case "alpha":
                material.Alpha = value;
                break;
            case "reliefMm":
                material.ReliefMm = value;
                break;
        }
    }

    private void SetClonerOffset(GeneratorNode gen, int axis, float value)
    {
        if (gen.Offset.Length < 3)
            gen.Offset = [0, 0, 0];
        gen.Offset[axis] = value;
        _session.Evaluator.InvalidateAll();
        _session.Execute(new AgentCommand { ActionId = SceneSessionActionIds.Select, NodeId = gen.Id.ToString() });
    }

    private void SetEffector(
        EffectorNode effector,
        float? strength = null,
        float? x = null,
        float? y = null,
        float? z = null,
        float? rx = null,
        float? ry = null,
        float? rz = null,
        int? seed = null)
    {
        _session.Execute(new AgentCommand
        {
            ActionId = SceneSessionActionIds.SetEffector,
            NodeId = effector.Id.ToString(),
            Distance = strength,
            X = x,
            Y = y,
            Z = z,
            Rx = rx,
            Ry = ry,
            Rz = rz,
            Count = seed,
        });
    }

    private void AddFollowFields(SceneNode node)
    {
        if (node is SplineNode or EffectorNode or MaterialNode)
            return;

        var splines = _session.Document.Nodes.OfType<SplineNode>().ToList();
        if (splines.Count == 0 && node.FollowSplineId is null)
            return;

        _body.Children.Add(Label("Follow spline"));
        var names = new List<string> { "(none)" };
        names.AddRange(splines.Select(spline => spline.Name));
        var selected = node.FollowSplineId is { } id
            ? splines.FirstOrDefault(spline => spline.Id == id)?.Name ?? "(none)"
            : "(none)";
        var combo = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = names,
            SelectedItem = selected,
        };
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedItem is not string name)
                return;
            if (name == "(none)")
            {
                node.FollowSplineId = null;
                _session.Evaluator.InvalidateAll();
                _session.Execute(new AgentCommand { ActionId = SceneSessionActionIds.Select, NodeId = node.Id.ToString() });
                return;
            }

            var spline = splines.FirstOrDefault(candidate => candidate.Name == name);
            if (spline is null)
                return;
            _session.Execute(new AgentCommand
            {
                ActionId = SceneSessionActionIds.SetFollow,
                NodeId = node.Id.ToString(),
                TargetId = spline.Id.ToString(),
                Distance = node.FollowOffset,
            });
        };
        _body.Children.Add(combo);
        _body.Children.Add(Label("Rail spline"));
        var railSelected = node.FollowRailSplineId is { } railId
            ? splines.FirstOrDefault(spline => spline.Id == railId)?.Name ?? "(none)"
            : "(none)";
        var railCombo = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = names,
            SelectedItem = railSelected,
        };
        railCombo.SelectionChanged += (_, _) =>
        {
            if (railCombo.SelectedItem is not string name)
                return;
            var rail = name == "(none)" ? null : splines.FirstOrDefault(candidate => candidate.Name == name);
            _session.Execute(new AgentCommand
            {
                ActionId = SceneSessionActionIds.SetFollow,
                NodeId = node.Id.ToString(),
                TargetId = node.FollowSplineId?.ToString(),
                Distance = node.FollowOffset,
                Params = { ["rail"] = rail?.Id.ToString() ?? "none" },
            });
        };
        _body.Children.Add(railCombo);
        if (node is CameraNode camera)
        {
            _body.Children.Add(Label("Look at"));
            var lookNames = new List<string> { "(none)" };
            var lookTargets = _session.Document.Nodes
                .Where(candidate => candidate.Id != camera.Id && candidate is not CameraNode and not SplineNode)
                .ToList();
            lookNames.AddRange(lookTargets.Select(candidate => candidate.Name));
            var lookSelected = camera.FollowLookAtId is { } lookId
                ? lookTargets.FirstOrDefault(candidate => candidate.Id == lookId)?.Name ?? "(none)"
                : "(none)";
            var lookCombo = new ComboBox
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                ItemsSource = lookNames,
                SelectedItem = lookSelected,
            };
            lookCombo.SelectionChanged += (_, _) =>
            {
                if (lookCombo.SelectedItem is not string name)
                    return;
                var look = name == "(none)" ? null : lookTargets.FirstOrDefault(candidate => candidate.Name == name);
                _session.Execute(new AgentCommand
                {
                    ActionId = SceneSessionActionIds.SetFollow,
                    NodeId = camera.Id.ToString(),
                    TargetId = camera.FollowSplineId?.ToString(),
                    Distance = camera.FollowOffset,
                    Params = { ["lookAt"] = look?.Id.ToString() ?? "none" },
                });
            };
            _body.Children.Add(lookCombo);
        }

        _body.Children.Add(NumericRow("Offset", (decimal)node.FollowOffset, v =>
        {
            _session.Execute(new AgentCommand
            {
                ActionId = SceneSessionActionIds.SetFollow,
                NodeId = node.Id.ToString(),
                TargetId = node.FollowSplineId?.ToString(),
                Distance = (float)v,
            });
        }));
    }

    private Control EmitterIntensitySlider(EmitterNode emitter)
    {
        var slider = new Slider
        {
            Minimum = 0,
            Maximum = 4,
            Value = emitter.Intensity,
            Width = 180,
        };
        slider.PropertyChanged += (_, e) =>
        {
            if (e.Property != RangeBase.ValueProperty)
                return;
            _session.Execute(new AgentCommand
            {
                ActionId = SceneSessionActionIds.SetEmitter,
                NodeId = emitter.Id.ToString(),
                Intensity = (float)slider.Value,
            });
        };
        return new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children =
            {
                new TextBlock { Text = "Burn", VerticalAlignment = VerticalAlignment.Center, Width = 70 },
                slider,
            },
        };
    }

    private Control IntensitySlider(LightNode light)
    {
        var slider = new Slider
        {
            Minimum = 0,
            Maximum = 10,
            Value = light.Intensity,
            Width = 180,
        };
        slider.PropertyChanged += (_, e) =>
        {
            if (e.Property != RangeBase.ValueProperty)
                return;
            _session.Execute(new AgentCommand
            {
                ActionId = SceneSessionActionIds.SetLight,
                NodeId = light.Id.ToString(),
                Intensity = (float)slider.Value,
            });
        };
        return new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children =
            {
                new TextBlock { Text = "Intensity", VerticalAlignment = VerticalAlignment.Center, Width = 70 },
                slider,
            },
        };
    }

    private static TextBlock Label(string text) => new()
    {
        Text = text,
        FontSize = 12,
        TextWrapping = TextWrapping.Wrap,
    };

    private void SetPos(SceneNode node, int axis, float value)
    {
        if (_suppress)
            return;
        var cmd = new AgentCommand
        {
            ActionId = SceneSessionActionIds.SetTransform,
            NodeId = node.Id.ToString(),
            X = node.Transform.Position[0],
            Y = node.Transform.Position[1],
            Z = node.Transform.Position[2],
        };
        if (axis == 0) cmd.X = value;
        if (axis == 1) cmd.Y = value;
        if (axis == 2) cmd.Z = value;
        _session.Execute(cmd);
    }

    private void SetRot(SceneNode node, int axis, float value)
    {
        if (_suppress)
            return;
        var cmd = new AgentCommand
        {
            ActionId = SceneSessionActionIds.SetTransform,
            NodeId = node.Id.ToString(),
            Rx = node.Transform.RotationDeg[0],
            Ry = node.Transform.RotationDeg[1],
            Rz = node.Transform.RotationDeg[2],
        };
        if (axis == 0) cmd.Rx = value;
        if (axis == 1) cmd.Ry = value;
        if (axis == 2) cmd.Rz = value;
        _session.Execute(cmd);
    }

    private void SetScale(SceneNode node, int axis, float value)
    {
        if (_suppress)
            return;
        var scale = new[] { node.Transform.Scale[0], node.Transform.Scale[1], node.Transform.Scale[2] };
        scale[axis] = value <= 0 ? 0.001f : value;
        _session.Execute(new AgentCommand
        {
            ActionId = SceneSessionActionIds.SetTransform,
            NodeId = node.Id.ToString(),
        }.With("sx", scale[0]).With("sy", scale[1]).With("sz", scale[2]));
    }

    private Control NumericRow(string label, decimal value, Action<decimal> onChanged, string? agentId = null)
    {
        var box = new NumericUpDown
        {
            MinWidth = 148,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Value = value,
            Minimum = decimal.MinValue,
            Maximum = decimal.MaxValue,
            Increment = 0.1m,
            FormatString = "0.###",
            AllowSpin = true,
            ShowButtonSpinner = true,
        };
        if (agentId is not null)
        {
            box.Name = agentId;
            AutomationProperties.SetName(box, agentId);
        }
        box.ValueChanged += (_, _) =>
        {
            if (_suppress)
                return;
            if (box.Value is { } v)
                onChanged(v);
        };
        var row = new DockPanel { LastChildFill = true };
        var caption = new TextBlock
        {
            Text = label,
            Width = 28,
            VerticalAlignment = VerticalAlignment.Center,
            [DockPanel.DockProperty] = Dock.Left,
        };
        row.Children.Add(caption);
        row.Children.Add(box);
        return row;
    }

    private bool IsStageInternal(SceneNode node)
    {
        var model = _session.Document.FindModelForNode(node.Id);
        return model is not null && node.Id != model.GroupId;
    }
}
