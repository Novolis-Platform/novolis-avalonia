using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Novolis.Visual.Definitions;
using Novolis.Visual.Materials;
using Novolis.Avalonia.Agent;
using Novolis.Avalonia.GraphicalProfile;
using Profile = Novolis.Avalonia.GraphicalProfile.GraphicalProfile;
using ProfileBinding = Novolis.Avalonia.GraphicalProfile.GraphicalProfileBinding;

namespace Novolis.Avalonia.AssetStudio;

/// <summary>
/// Friendly grouped control surface for material graphs and instances.
/// </summary>
public sealed class AssetStudioMaterialInspectorPanel : AssetStudioPanel
{
    private readonly StackPanel _content;
    private readonly Dictionary<string, Slider> _sliders = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TextBox> _values = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Border> _swatches = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Slider[]> _colors = new(StringComparer.Ordinal);
    private TextBox? _name;
    private MaterialGraph? _graph;
    private MaterialInstance? _instance;
    private bool _syncing;

    public AssetStudioMaterialInspectorPanel()
        : base(
            "Look Controls",
            CreateContent(out var content),
            "assetstudio.panel.material-inspector")
    {
        _content = content;
    }

    public event EventHandler<AssetStudioMaterialParameterChangedEventArgs>?
        ParameterChanged;

    public event EventHandler<string>? ResetRequested;

    public event EventHandler<string>? NameChanged;

    public event EventHandler? DuplicateRequested;

    public MaterialGraph? Graph => _graph;

    public MaterialInstance? Instance => _instance;

    public void SetMaterial(
        MaterialGraph? graph,
        MaterialInstance? instance = null)
    {
        _graph = graph;
        _instance = graph is null
            ? null
            : instance ?? new MaterialInstance(
                graph.MaterialId + ".instance",
                graph);
        _content.Children.Clear();
        _sliders.Clear();
        _values.Clear();
        _swatches.Clear();
        _colors.Clear();
        _name = null;
        if (_graph is null)
        {
            _content.Children.Add(
                CreateMutedText("Select a stock or coating to edit its finish."));
            return;
        }

        var kind = _graph.Tags.Contains("coating", StringComparer.OrdinalIgnoreCase)
            ? "Coating"
            : _graph.Tags.Contains("stock", StringComparer.OrdinalIgnoreCase)
                ? "Stock"
                : "Material";
        var header = new TextBlock
        {
            Text = kind,
            FontWeight = FontWeight.SemiBold,
            Margin = new Thickness(0, 0, 0, 2),
        };
        ProfileBinding.Bind(
            header,
            TextBlock.ForegroundProperty,
            Profile.TextResourceKey);
        var name = new TextBox
        {
            Text = _graph.DisplayName,
            Margin = new Thickness(0, 0, 0, 4),
        };
        ProfileBinding.Bind(
            name,
            TextBox.BackgroundProperty,
            Profile.RaisedResourceKey);
        ProfileBinding.Bind(
            name,
            TextBox.ForegroundProperty,
            Profile.TextResourceKey);
        ProfileBinding.Bind(
            name,
            TextBox.BorderBrushProperty,
            Profile.BorderResourceKey);
        name.SetValue(
            AutomationProperties.NameProperty,
            "Look name");
        name.SetValue(
            AutomationProperties.AutomationIdProperty,
            "assetstudio.material.name");
        AgentProperties.SetId(name, "assetstudio.material.name");
        _name = name;
        void CommitName()
        {
            var next = name.Text?.Trim();
            if (!string.IsNullOrWhiteSpace(next) &&
                !string.Equals(next, _graph.DisplayName, StringComparison.Ordinal))
            {
                NameChanged?.Invoke(this, next);
            }
        }

        name.LostFocus += (_, _) => CommitName();
        name.KeyDown += (_, args) =>
        {
            if (args.Key == global::Avalonia.Input.Key.Enter)
            {
                CommitName();
                args.Handled = true;
            }
        };
        var duplicate = new Button
        {
            Content = "Duplicate as new look",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(0, 0, 0, 6),
        };
        ProfileBinding.Bind(
            duplicate,
            Button.BackgroundProperty,
            Profile.RaisedResourceKey);
        ProfileBinding.Bind(
            duplicate,
            Button.ForegroundProperty,
            Profile.TextResourceKey);
        duplicate.SetValue(
            AutomationProperties.AutomationIdProperty,
            "assetstudio.material.duplicate");
        duplicate.Click += (_, _) => DuplicateRequested?.Invoke(this, EventArgs.Empty);
        var identity = CreateMutedText(_graph.MaterialId);
        _content.Children.Add(header);
        _content.Children.Add(name);
        _content.Children.Add(duplicate);
        _content.Children.Add(identity);

        var parameters = _graph.Parameters;
        if (parameters.Length == 0)
        {
            _content.Children.Add(
                CreateMutedText("This look has no exposed finish controls."));
            return;
        }

        foreach (var group in parameters
                     .GroupBy(
                         parameter => parameter.Editor.Group ?? "Material",
                         StringComparer.OrdinalIgnoreCase)
                     .OrderBy(group => GroupOrder(group.Key))
                     .ThenBy(group => group.Key, StringComparer.OrdinalIgnoreCase))
        {
            var groupTitle = new TextBlock
            {
                Text = group.Key,
                FontWeight = FontWeight.SemiBold,
                Margin = new Thickness(0, 8, 0, 4),
            };
            ProfileBinding.Bind(
                groupTitle,
                TextBlock.ForegroundProperty,
                Profile.AccentResourceKey);
            _content.Children.Add(groupTitle);
            foreach (var parameter in group.OrderBy(item => ParameterOrder(item.Id)))
            {
                _content.Children.Add(CreateEditor(parameter));
            }
        }
    }

    /// <summary>
    /// Updates existing controls in place when the same look is still open.
    /// </summary>
    public bool TryRefresh(
        MaterialGraph? graph,
        MaterialInstance? instance = null)
    {
        if (graph is null ||
            _graph is null ||
            !string.Equals(graph.MaterialId, _graph.MaterialId, StringComparison.OrdinalIgnoreCase) ||
            graph.Parameters.Length != _graph.Parameters.Length ||
            graph.Parameters.Any(parameter => _graph.FindParameter(parameter.Id) is null))
        {
            return false;
        }

        _graph = graph;
        _instance = instance ?? new MaterialInstance(
            graph.MaterialId + ".instance",
            graph);
        _syncing = true;
        try
        {
            RefreshName(graph.DisplayName);
            foreach (var parameter in graph.Parameters)
            {
                RefreshParameter(parameter);
            }
        }
        finally
        {
            _syncing = false;
        }

        return true;
    }

    private void RefreshName(string displayName)
    {
        if (_name is not null && !_name.IsFocused)
        {
            _name.Text = displayName;
        }
    }

    private void RefreshParameter(MaterialParameterDefinition parameter)
    {
        var resolved = _instance?.Resolve(parameter.Id) ?? parameter.DefaultValue;
        RefreshScalar(parameter.Id, resolved);
        RefreshText(parameter.Id, resolved);
        if (resolved is ColorValue color)
        {
            RefreshColor(parameter.Id, color);
        }
    }

    private void RefreshScalar(string parameterId, VisualValue resolved)
    {
        if (resolved is not ScalarValue scalar ||
            !_sliders.TryGetValue(parameterId, out var slider))
        {
            return;
        }

        slider.Value = global::System.Math.Clamp(
            scalar.Value,
            slider.Minimum,
            slider.Maximum);
    }

    private void RefreshText(string parameterId, VisualValue resolved)
    {
        if (_values.TryGetValue(parameterId, out var box) && !box.IsFocused)
        {
            box.Text = FormatValue(resolved);
        }
    }

    private void RefreshColor(string parameterId, ColorValue color)
    {
        if (_swatches.TryGetValue(parameterId, out var swatch))
        {
            swatch.Background = new SolidColorBrush(ToAvaloniaColor(color));
        }

        if (_colors.TryGetValue(parameterId, out var channels))
        {
            channels[0].Value = color.Red;
            channels[1].Value = color.Green;
            channels[2].Value = color.Blue;
        }
    }

    private Control CreateEditor(MaterialParameterDefinition parameter)
    {
        var resolved = _instance?.Resolve(parameter.Id) ?? parameter.DefaultValue;
        var isOverride = _instance?.Overrides.ContainsKey(parameter.Id) == true;
        var showOverrideState = _instance?.Overrides.Count > 0;
        var label = new TextBlock
        {
            Text = parameter.Editor.DisplayName ?? parameter.Name,
            FontWeight = FontWeight.SemiBold,
        };
        ToolTip.SetTip(
            label,
            parameter.Editor.Description ?? parameter.Name);
        ProfileBinding.Bind(
            label,
            TextBlock.ForegroundProperty,
            Profile.TextResourceKey);

        Control heading;
        if (showOverrideState)
        {
            var state = new TextBlock
            {
                Text = isOverride ? "OVERRIDE" : "INHERITED",
                FontSize = 10,
                HorizontalAlignment = HorizontalAlignment.Right,
            };
            ProfileBinding.Bind(
                state,
                TextBlock.ForegroundProperty,
                isOverride
                    ? Profile.AccentResourceKey
                    : Profile.MutedResourceKey);
            heading = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,Auto"),
                Children = { label, state },
            };
            Grid.SetColumn(state, 1);
        }
        else
        {
            heading = label;
        }

        var editor = CreateValueEditor(parameter, resolved);
        var reset = new Button
        {
            Content = "Reset",
            Padding = new Thickness(6, 2),
            HorizontalAlignment = HorizontalAlignment.Right,
            IsEnabled = isOverride,
        };
        ProfileBinding.Bind(
            reset,
            Button.BackgroundProperty,
            Profile.RaisedResourceKey);
        ProfileBinding.Bind(
            reset,
            Button.ForegroundProperty,
            Profile.TextResourceKey);
        ProfileBinding.Bind(
            reset,
            Button.BorderBrushProperty,
            Profile.BorderResourceKey);
        reset.Click += (_, _) => ResetRequested?.Invoke(this, parameter.Id);

        var editorRow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            Children = { editor, reset },
        };
        Grid.SetColumn(reset, 1);
        var card = new Border
        {
            Padding = new Thickness(8),
            Margin = new Thickness(0, 2),
            Child = new StackPanel
            {
                Spacing = 4,
                Children = { heading, editorRow },
            },
        };
        ProfileBinding.Bind(
            card,
            Border.BackgroundProperty,
            Profile.RaisedResourceKey);
        ProfileBinding.Bind(
            card,
            Border.BorderBrushProperty,
            Profile.BorderResourceKey);
        card.BorderThickness = new Thickness(1);
        return card;
    }

    private Control CreateValueEditor(
        MaterialParameterDefinition parameter,
        VisualValue resolved)
    {
        if (string.Equals(parameter.Id, "pattern", StringComparison.OrdinalIgnoreCase) &&
            resolved is ScalarValue patternScalar)
        {
            return CreatePatternEditor(parameter, patternScalar);
        }

        if (resolved is ScalarValue scalar &&
            parameter.Editor.Control is
                VisualParameterControlKind.Slider or
                VisualParameterControlKind.Automatic)
        {
            var minimum = parameter.Editor.Minimum ??
                          global::System.Math.Min(0d, scalar.Value);
            var maximum = parameter.Editor.Maximum ??
                          global::System.Math.Max(1d, scalar.Value);
            if (maximum <= minimum)
            {
                maximum = minimum + 1d;
            }

            var slider = new Slider
            {
                Minimum = minimum,
                Maximum = maximum,
                Value = global::System.Math.Clamp(
                    scalar.Value,
                    minimum,
                    maximum),
                TickFrequency = parameter.Editor.Step ?? 0.01,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Center,
            };
            slider.SetValue(
                AutomationProperties.NameProperty,
                parameter.Editor.DisplayName ?? parameter.Name);
            slider.SetValue(
                AutomationProperties.AutomationIdProperty,
                $"assetstudio.material.parameter.{parameter.Id}.slider");
            AgentProperties.SetId(slider, $"assetstudio.material.parameter.{parameter.Id}.slider");
            _sliders[parameter.Id] = slider;

            var number = CreateTextEditor(
                parameter,
                resolved,
                FormatValue(resolved));
            void CommitSlider()
            {
                if (_syncing)
                {
                    return;
                }

                ParameterChanged?.Invoke(
                    this,
                    new AssetStudioMaterialParameterChangedEventArgs(
                        parameter.Id,
                        new ScalarValue(slider.Value, scalar.Unit)));
            }

            slider.PropertyChanged += (_, args) =>
            {
                if (args.Property == Slider.ValueProperty)
                {
                    CommitSlider();
                }
            };
            var grid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,Auto"),
                Children = { slider, number },
            };
            Grid.SetColumn(number, 1);
            return grid;
        }

        if (resolved is BooleanValue boolean)
        {
            var toggle = new CheckBox
            {
                IsChecked = boolean.Value,
                Content = boolean.Value ? "Enabled" : "Disabled",
                HorizontalAlignment = HorizontalAlignment.Left,
            };
            toggle.SetValue(
                AutomationProperties.NameProperty,
                parameter.Editor.DisplayName ?? parameter.Name);
            toggle.SetValue(
                AutomationProperties.AutomationIdProperty,
                $"assetstudio.material.parameter.{parameter.Id}");
            void CommitToggle(bool value)
            {
                toggle.Content = value ? "Enabled" : "Disabled";
                ParameterChanged?.Invoke(
                    this,
                    new AssetStudioMaterialParameterChangedEventArgs(
                        parameter.Id,
                        new BooleanValue(value)));
            }

            toggle.IsCheckedChanged += (_, _) =>
                CommitToggle(toggle.IsChecked == true);
            return toggle;
        }

        if (resolved is ColorValue color)
        {
            var swatch = new Border
            {
                Width = 32,
                Height = 26,
                CornerRadius = new CornerRadius(3),
                Background = new SolidColorBrush(ToAvaloniaColor(color)),
                VerticalAlignment = VerticalAlignment.Center,
            };
            ToolTip.SetTip(
                swatch,
                "Linear red, green, and blue from 0 to 1.");
            _swatches[parameter.Id] = swatch;
            var red = CreateColorChannel(parameter, color, 0, "R");
            var green = CreateColorChannel(parameter, color, 1, "G");
            var blue = CreateColorChannel(parameter, color, 2, "B");
            _colors[parameter.Id] = [red, green, blue];
            var text = CreateTextEditor(
                parameter,
                resolved,
                FormatValue(resolved));
            var channels = new StackPanel
            {
                Spacing = 2,
                Children = { red, green, blue, text },
            };
            var grid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*"),
                ColumnSpacing = 8,
                Children = { swatch, channels },
            };
            Grid.SetColumn(channels, 1);
            return grid;
        }

        if (IsMapParameter(parameter.Id))
        {
            return CreateMapEditor(parameter, resolved);
        }

        return CreateTextEditor(parameter, resolved, FormatValue(resolved));
    }

    private Control CreatePatternEditor(
        MaterialParameterDefinition parameter,
        ScalarValue scalar)
    {
        var names = new[] { "None", "Noise", "Weave", "Cells", "Brush", "Brick" };
        var combo = new ComboBox
        {
            ItemsSource = names,
            SelectedIndex = global::System.Math.Clamp((int)global::System.Math.Round(scalar.Value), 0, names.Length - 1),
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        combo.SetValue(
            AutomationProperties.NameProperty,
            parameter.Editor.DisplayName ?? parameter.Name);
        combo.SetValue(
            AutomationProperties.AutomationIdProperty,
            $"assetstudio.material.parameter.{parameter.Id}");
        AgentProperties.SetId(combo, $"assetstudio.material.parameter.{parameter.Id}");
        combo.SelectionChanged += (_, _) =>
        {
            if (_syncing || combo.SelectedIndex < 0)
            {
                return;
            }

            ParameterChanged?.Invoke(
                this,
                new AssetStudioMaterialParameterChangedEventArgs(
                    parameter.Id,
                    new ScalarValue(combo.SelectedIndex, scalar.Unit)));
        };
        return combo;
    }

    private Control CreateMapEditor(
        MaterialParameterDefinition parameter,
        VisualValue resolved)
    {
        var text = CreateTextEditor(parameter, resolved, FormatValue(resolved));
        var browse = new Button
        {
            Content = "Browse…",
            Padding = new Thickness(8, 4),
            Margin = new Thickness(6, 0, 0, 0),
        };
        ProfileBinding.Bind(browse, Button.BackgroundProperty, Profile.RaisedResourceKey);
        ProfileBinding.Bind(browse, Button.ForegroundProperty, Profile.TextResourceKey);
        browse.SetValue(
            AutomationProperties.AutomationIdProperty,
            $"assetstudio.material.parameter.{parameter.Id}.browse");
        AgentProperties.SetId(browse, $"assetstudio.material.parameter.{parameter.Id}.browse");
        browse.Click += async (_, _) =>
        {
            var top = TopLevel.GetTopLevel(this);
            if (top?.StorageProvider is not { } storage)
            {
                return;
            }

            var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                AllowMultiple = false,
                FileTypeFilter =
                [
                    new FilePickerFileType("Images")
                    {
                        Patterns = ["*.png", "*.jpg", "*.jpeg", "*.tif", "*.tiff", "*.webp", "*.bmp"],
                    },
                ],
            });
            var file = files.FirstOrDefault();
            if (file is null)
            {
                return;
            }

            var path = file.Path.LocalPath;
            if (_values.TryGetValue(parameter.Id, out var box))
            {
                box.Text = path;
            }

            ParameterChanged?.Invoke(
                this,
                new AssetStudioMaterialParameterChangedEventArgs(
                    parameter.Id,
                    new TextValue(path)));
        };

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            Children = { text, browse },
        };
        Grid.SetColumn(browse, 1);
        return grid;
    }

    private static bool IsMapParameter(string id) =>
        id is "albedo-map" or "bump-map" or "normal-map";

    private TextBox CreateTextEditor(
        MaterialParameterDefinition parameter,
        VisualValue template,
        string text)
    {
        var value = new TextBox
        {
            Text = text,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        ProfileBinding.Bind(
            value,
            TextBox.BackgroundProperty,
            Profile.RaisedResourceKey);
        ProfileBinding.Bind(
            value,
            TextBox.ForegroundProperty,
            Profile.TextResourceKey);
        ProfileBinding.Bind(
            value,
            TextBox.BorderBrushProperty,
            Profile.BorderResourceKey);
        value.SetValue(
            AutomationProperties.NameProperty,
            parameter.Editor.DisplayName ?? parameter.Name);
        value.SetValue(
            AutomationProperties.AutomationIdProperty,
            $"assetstudio.material.parameter.{parameter.Id}");
        AgentProperties.SetId(value, $"assetstudio.material.parameter.{parameter.Id}");
        _values[parameter.Id] = value;
        void Commit()
        {
            if (AssetStudioVisualValueParser.TryParse(template, value.Text, out var parsed))
            {
                ParameterChanged?.Invoke(
                    this,
                    new AssetStudioMaterialParameterChangedEventArgs(
                        parameter.Id,
                        parsed));
            }
        }

        value.KeyDown += (_, args) =>
        {
            if (args.Key == global::Avalonia.Input.Key.Enter)
            {
                Commit();
                args.Handled = true;
            }
        };
        value.LostFocus += (_, _) => Commit();
        return value;
    }

    private Slider CreateColorChannel(
        MaterialParameterDefinition parameter,
        ColorValue color,
        int channel,
        string label)
    {
        var slider = new Slider
        {
            Minimum = 0,
            Maximum = 1,
            Value = channel switch
            {
                0 => color.Red,
                1 => color.Green,
                _ => color.Blue,
            },
            TickFrequency = 0.01,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        slider.SetValue(
            AutomationProperties.NameProperty,
            $"{parameter.Editor.DisplayName ?? parameter.Name} {label}");
        slider.SetValue(
            AutomationProperties.AutomationIdProperty,
            $"assetstudio.material.parameter.{parameter.Id}.{label.ToLowerInvariant()}");
        AgentProperties.SetId(slider, $"assetstudio.material.parameter.{parameter.Id}.{label.ToLowerInvariant()}");
        slider.PropertyChanged += (_, args) =>
        {
            if (_syncing ||
                args.Property != Slider.ValueProperty ||
                !_colors.TryGetValue(parameter.Id, out var channels))
            {
                return;
            }

            ParameterChanged?.Invoke(
                this,
                new AssetStudioMaterialParameterChangedEventArgs(
                    parameter.Id,
                    new ColorValue(
                        channels[0].Value,
                        channels[1].Value,
                        channels[2].Value,
                        color.Alpha,
                        color.ColorSpace)));
        };
        return slider;
    }

    private static Control CreateContent(out StackPanel content)
    {
        content = new StackPanel
        {
            Spacing = 2,
        };
        content.SetValue(
            AutomationProperties.NameProperty,
            "Material exposed parameter inspector");
        content.SetValue(
            AutomationProperties.AutomationIdProperty,
            "assetstudio.material.inspector");
        return new ScrollViewer
        {
            Content = content,
            VerticalScrollBarVisibility =
                global::Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
        };
    }

    private static int GroupOrder(string group) =>
        group switch
        {
            "Surface" => 0,
            "Color" => 1,
            "Emission" => 2,
            "Finish" => 3,
            "Maps" => 4,
            "Optics" => 5,
            _ => 6,
        };

    private static int ParameterOrder(string id) =>
        id switch
        {
            "base-color" => 0,
            "emission-color" => 1,
            "emission-strength" => 2,
            "roughness" => 3,
            "metallic" => 4,
            "sheen" => 5,
            "anisotropy" => 6,
            "alpha" => 7,
            "clearcoat" => 8,
            "coat-thickness-mm" => 9,
            "grain-mm" => 10,
            "relief-mm" => 11,
            "transmission" => 12,
            "ior" => 13,
            "absorption" => 14,
            "pattern" => 15,
            "pattern-scale-mm" => 16,
            "pattern-contrast" => 17,
            "pattern-color" => 18,
            "albedo-map" => 19,
            "bump-map" => 20,
            "normal-map" => 21,
            _ => 30,
        };

    private static TextBlock CreateMutedText(string text)
    {
        var result = new TextBlock
        {
            Text = text,
            TextWrapping = TextWrapping.Wrap,
        };
        ProfileBinding.Bind(
            result,
            TextBlock.ForegroundProperty,
            Profile.MutedResourceKey);
        return result;
    }

    private static string FormatValue(VisualValue value) =>
        value switch
        {
            ScalarValue scalar =>
                scalar.Value.ToString(
                    "0.###",
                    System.Globalization.CultureInfo.InvariantCulture),
            IntegerValue integer => integer.Value.ToString(
                System.Globalization.CultureInfo.InvariantCulture),
            BooleanValue boolean => boolean.Value ? "true" : "false",
            TextValue text => text.Value,
            ColorValue color =>
                string.Join(
                    ",",
                    color.Red.ToString(
                        "0.###",
                        System.Globalization.CultureInfo.InvariantCulture),
                    color.Green.ToString(
                        "0.###",
                        System.Globalization.CultureInfo.InvariantCulture),
                    color.Blue.ToString(
                        "0.###",
                        System.Globalization.CultureInfo.InvariantCulture),
                    color.Alpha.ToString(
                        "0.###",
                        System.Globalization.CultureInfo.InvariantCulture)),
            _ => value.Kind.ToString(),
        };

    private static global::Avalonia.Media.Color ToAvaloniaColor(
        ColorValue color) =>
        global::Avalonia.Media.Color.FromArgb(
            (byte)global::System.Math.Clamp(
                (int)global::System.Math.Round(color.Alpha * 255d),
                0,
                255),
            (byte)global::System.Math.Clamp(
                (int)global::System.Math.Round(color.Red * 255d),
                0,
                255),
            (byte)global::System.Math.Clamp(
                (int)global::System.Math.Round(color.Green * 255d),
                0,
                255),
            (byte)global::System.Math.Clamp(
                (int)global::System.Math.Round(color.Blue * 255d),
                0,
                255));

}
