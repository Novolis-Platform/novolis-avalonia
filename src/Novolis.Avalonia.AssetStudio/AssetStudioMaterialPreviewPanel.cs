using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Novolis.Visual.Assets;
using Novolis.Visual.Compile;
using Novolis.Visual.Definitions;
using Novolis.Visual.Materials;
using Novolis.Avalonia.GraphicalProfile;
using Profile = Novolis.Avalonia.GraphicalProfile.GraphicalProfile;
using ProfileBinding = Novolis.Avalonia.GraphicalProfile.GraphicalProfileBinding;

namespace Novolis.Avalonia.AssetStudio;

/// <summary>
/// Material preview viewport status and preview-shape selector.
/// </summary>
public sealed class AssetStudioMaterialPreviewPanel : AssetStudioPanel
{
    private readonly TextBlock _summary;
    private readonly Image _image;
    private readonly ComboBox _shape;
    private readonly ComboBox _target;
    private AssetRecipe? _asset;
    private AssetInstance? _assetInstance;
    private VisualIR? _compilation;
    private int _renderVersion;
    private float _yaw = 0.72f;
    private float _pitch = 0.38f;
    private float _distance = 2.55f;
    private Point? _drag;
    private Bitmap? _bitmap;
    private string? _lastPreviewKey;
    private bool _renderRunning;
    private VisualIR? _pendingCompilation;
    private string? _pendingKey;

    public AssetStudioMaterialPreviewPanel()
        : base(
            "Material Preview",
            CreateContent(out var summary, out var image, out var shape, out var target),
            "assetstudio.panel.material-preview")
    {
        _summary = summary;
        _image = image;
        _shape = shape;
        _target = target;
        _image.PointerPressed += OnPreviewPointerPressed;
        _image.PointerMoved += OnPreviewPointerMoved;
        _image.PointerReleased += OnPreviewPointerReleased;
        _image.PointerWheelChanged += OnPreviewPointerWheel;
    }

    public ComboBox ShapeSelector => _shape;

    public void PreferShape(string shape)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(shape);
        if (_shape.Items.OfType<string>().Contains(shape))
        {
            _shape.SelectedItem = shape;
        }
    }

    public ComboBox TargetSelector => _target;

    /// <summary>Rendered image control shown in the primary viewport.</summary>
    public Image PreviewImage => _image;

    /// <summary>Current human-readable preview status.</summary>
    public string Summary => _summary.Text ?? string.Empty;

    public void SetMaterial(
        MaterialGraph? graph,
        VisualIR? compilation = null)
    {
        _asset = null;
        _assetInstance = null;
        SetPreview(graph, compilation);
    }

    /// <summary>
    /// Shows an assembled no-code asset in the viewport while retaining the
    /// selected material as its active surface.
    /// </summary>
    public void SetAsset(
        AssetRecipe? asset,
        AssetInstance? instance,
        MaterialGraph? graph,
        VisualIR? compilation = null)
    {
        _asset = asset;
        _assetInstance = instance;
        SetPreview(graph, compilation);
    }

    private void SetPreview(MaterialGraph? graph, VisualIR? compilation)
    {
        if (graph is null && _asset is null)
        {
            ShowIdlePreviewPrompt();
            return;
        }

        _summary.Text = BuildPreviewSummary(graph, compilation);
        if (!IsSupportedPreviewTarget(out var target))
        {
            AppendUnsupportedTargetMessage();
            HidePreviewImage();
            return;
        }

        _compilation = compilation;
        if (compilation is null)
        {
            HidePreviewImage();
            return;
        }

        if (!TryAppendCompileBlockMessage(compilation))
        {
            HidePreviewImage();
            return;
        }

        SchedulePreviewRender(compilation);
    }

    void ShowIdlePreviewPrompt()
    {
        _summary.Text = "Select a material to preview it on a sphere or coating-over-stock coupon.";
        HidePreviewImage();
    }

    void HidePreviewImage()
    {
        _image.Source = null;
        _image.IsVisible = false;
        _bitmap?.Dispose();
        _bitmap = null;
        _lastPreviewKey = null;
    }

    string BuildPreviewSummary(MaterialGraph? graph, VisualIR? compilation)
    {
        var target = _target.SelectedItem?.ToString() ?? "Raylib";
        var compileStatus = DescribeCompileStatus(compilation);
        var shape = _shape.SelectedItem?.ToString() ?? "Material Sphere";
        return _asset is { } asset
            ? $"{asset.DisplayName} · {shape} · {target} · {compileStatus}\nDrag to orbit · wheel to zoom"
            : $"{graph!.DisplayName} · {shape} · {target} · {compileStatus}\nDrag to orbit · wheel to zoom";
    }

    static string DescribeCompileStatus(VisualIR? compilation) =>
        compilation is null
            ? "not compiled"
            : compilation.Success
                ? "compile ready"
                : compilation.IsValid
                    ? "compile approximate"
                    : "compile needs attention";

    bool IsSupportedPreviewTarget(out string target)
    {
        target = _target.SelectedItem?.ToString() ?? "Raylib";
        return target is "Raylib" or "CPU Reference" or "Path Trace" or "Deterministic Path Trace";
    }

    void AppendUnsupportedTargetMessage() =>
        _summary.Text += "\nUnsupported · this target has no registered execution path.";

    bool TryAppendCompileBlockMessage(VisualIR compilation)
    {
        if (compilation.IsValid)
            return true;
        var errors = string.Join(
            " · ",
            compilation.Diagnostics
                .Where(diagnostic => diagnostic.Severity == VisualDiagnosticSeverity.Error)
                .Select(diagnostic => $"{diagnostic.Code}: {diagnostic.Message}")
                .Take(3));
        _summary.Text += string.IsNullOrWhiteSpace(errors)
            ? "\nPreview blocked · compile has errors."
            : $"\nPreview blocked · {errors}";
        return false;
    }

    void SchedulePreviewRender(VisualIR compilation)
    {
        var key = PreviewKey(compilation);
        if (key == _lastPreviewKey && _image.IsVisible && !_renderRunning)
        {
            return;
        }

        _pendingCompilation = compilation;
        _pendingKey = key;
        if (_renderRunning)
        {
            return;
        }

        StartPreviewRender();
    }

    void StartPreviewRender()
    {
        if (_pendingCompilation is not { } compilation)
        {
            return;
        }

        _renderRunning = true;
        var version = ++_renderVersion;
        var target = _target.SelectedItem?.ToString() ?? "Raylib";
        if (!(_summary.Text ?? string.Empty).Contains("Rendering ", StringComparison.Ordinal))
        {
            _summary.Text += target == "Raylib"
                ? "\nRendering Raylib preview…"
                : "\nRendering path-trace preview…";
        }

        var shape = _shape.SelectedItem?.ToString() ?? "Material Sphere";
        var assetSnapshot = _asset;
        var instanceSnapshot = _assetInstance;
        var yaw = _yaw;
        var pitch = _pitch;
        var distance = _distance;
        _pendingCompilation = null;
        var renderedKey = string.Join(
            '|',
            compilation.Success,
            compilation.IsValid,
            compilation.Fingerprint,
            shape,
            target,
            yaw.ToString("0.###"),
            pitch.ToString("0.###"),
            distance.ToString("0.###"),
            assetSnapshot?.AssetId ?? string.Empty);
        _ = Task.Run(() => RunPreviewRender(
                compilation,
                shape,
                target,
                assetSnapshot,
                instanceSnapshot,
                yaw,
                pitch,
                distance))
            .ContinueWith(
                task => ApplyPreviewRenderResult(task, version, renderedKey),
                TaskScheduler.Default);
    }

    string PreviewKey(VisualIR compilation)
    {
        var shape = _shape.SelectedItem?.ToString() ?? "Material Sphere";
        var target = _target.SelectedItem?.ToString() ?? "Raylib";
        return string.Join(
            '|',
            compilation.Success,
            compilation.IsValid,
            compilation.Fingerprint,
            shape,
            target,
            _yaw.ToString("0.###"),
            _pitch.ToString("0.###"),
            _distance.ToString("0.###"),
            _asset?.AssetId ?? string.Empty);
    }

    object RunPreviewRender(
        VisualIR compilation,
        string shape,
        string target,
        AssetRecipe? assetSnapshot,
        AssetInstance? instanceSnapshot,
        float yaw,
        float pitch,
        float distance)
    {
        try
        {
            if (target == "Raylib")
            {
                return assetSnapshot is null
                    ? AssetStudioRaylibPreviewRenderer.Render(
                        compilation,
                        shape,
                        width: 720,
                        height: 540,
                        yaw: yaw,
                        pitch: pitch,
                        distance: distance)
                    : AssetStudioRaylibPreviewRenderer.RenderAsset(
                        compilation,
                        assetSnapshot,
                        width: 640,
                        height: 480);
            }

            return assetSnapshot is null
                ? AssetStudioActualPreviewRenderer.Render(compilation, shape, width: 480, height: 360)
                : AssetStudioActualPreviewRenderer.RenderAsset(
                    compilation,
                    assetSnapshot,
                    instanceSnapshot,
                    width: 480,
                    height: 360);
        }
        catch (Exception exception)
        {
            return exception;
        }
    }

    void ApplyPreviewRenderResult(Task<object> task, int version, string renderedKey) =>
        Dispatcher.UIThread.Post(() => CompletePreviewRender(task, version, renderedKey));

    void CompletePreviewRender(Task<object> task, int version, string renderedKey)
    {
        _renderRunning = false;
        if (version != _renderVersion)
        {
            if (_pendingCompilation is not null)
            {
                StartPreviewRender();
            }

            return;
        }

        if (task.Result is Exception exception)
        {
            HidePreviewImage();
            _summary.Text += $"\nThumbnail unavailable · {exception.GetBaseException().Message}";
            if (_pendingCompilation is not null)
            {
                StartPreviewRender();
            }

            return;
        }

        var png = (byte[])task.Result;
        using var stream = new MemoryStream(png, writable: false);
        var next = new Bitmap(stream);
        var previous = _bitmap;
        _bitmap = next;
        _image.Source = next;
        _image.IsVisible = true;
        previous?.Dispose();
        _lastPreviewKey = renderedKey;
        var lines = (_summary.Text ?? string.Empty)
            .Split('\n')
            .Where(line =>
                !line.StartsWith("Rendering path-trace preview", StringComparison.Ordinal) &&
                !line.StartsWith("Rendering Raylib preview", StringComparison.Ordinal))
            .ToArray();
        _summary.Text = string.Join('\n', lines);
        if (_pendingCompilation is { } pending && PreviewKey(pending) != _lastPreviewKey)
        {
            StartPreviewRender();
        }
        else
        {
            _pendingCompilation = null;
            _pendingKey = null;
        }
    }

    void OnPreviewPointerPressed(object? sender, PointerPressedEventArgs args)
    {
        _drag = args.GetPosition(_image);
        args.Pointer.Capture(_image);
    }

    void OnPreviewPointerMoved(object? sender, PointerEventArgs args)
    {
        if (_drag is not { } start || _compilation is null)
        {
            return;
        }

        var point = args.GetPosition(_image);
        var dx = (float)(point.X - start.X);
        var dy = (float)(point.Y - start.Y);
        if (System.Math.Abs(dx) < 1f && System.Math.Abs(dy) < 1f)
        {
            return;
        }

        _yaw += dx * 0.01f;
        _pitch = System.Math.Clamp(_pitch + dy * 0.01f, -1.2f, 1.2f);
        _drag = point;
        SchedulePreviewRender(_compilation);
    }

    void OnPreviewPointerReleased(object? sender, PointerReleasedEventArgs args)
    {
        _drag = null;
        args.Pointer.Capture(null);
    }

    void OnPreviewPointerWheel(object? sender, PointerWheelEventArgs args)
    {
        if (_compilation is null)
        {
            return;
        }

        _distance = System.Math.Clamp(
            _distance - (float)args.Delta.Y * 0.18f,
            1.2f,
            6f);
        SchedulePreviewRender(_compilation);
        args.Handled = true;
    }

    private static Control CreateContent(
        out TextBlock summary,
        out Image image,
        out ComboBox shape,
        out ComboBox target)
    {
        shape = new ComboBox
        {
            ItemsSource = new[]
            {
                "Material Sphere",
                "Coating over Stock",
                "Flat Strip",
            },
            SelectedIndex = 0,
            MinWidth = 140,
        };
        target = new ComboBox
        {
            ItemsSource = new[]
            {
                "Raylib",
                "Path Trace",
                "CPU Reference",
                "Raster / HDR (Unsupported)",
                "Bake (Unsupported)",
            },
            SelectedIndex = 0,
            MinWidth = 140,
        };
        summary = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 36,
            VerticalAlignment = VerticalAlignment.Center,
        };
        ProfileBinding.Bind(
            summary,
            TextBlock.ForegroundProperty,
            Profile.TextResourceKey);
        summary.SetValue(
            AutomationProperties.NameProperty,
            "Material preview summary");
        summary.SetValue(
            AutomationProperties.AutomationIdProperty,
            "assetstudio.material-preview.summary");
        image = new Image
        {
            Stretch = global::Avalonia.Media.Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            IsVisible = false,
        };
        image.SetValue(
            AutomationProperties.NameProperty,
            "Asset Studio material thumbnail");
        image.SetValue(
            AutomationProperties.AutomationIdProperty,
            "assetstudio.material-preview.image");
        var selectors = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children =
            {
                new TextBlock { Text = "Shape" },
                shape,
                new TextBlock { Text = "Target" },
                target,
            },
        };
        foreach (var text in selectors.Children.OfType<TextBlock>())
        {
            ProfileBinding.Bind(
                text,
                TextBlock.ForegroundProperty,
                Profile.MutedResourceKey);
        }

        var viewport = new Border
        {
            Height = 480,
            Padding = new Thickness(8),
            Child = image,
        };
        ProfileBinding.Bind(
            viewport,
            Border.BackgroundProperty,
            Profile.RaisedResourceKey);
        ProfileBinding.Bind(
            viewport,
            Border.BorderBrushProperty,
            Profile.BorderResourceKey);
        viewport.BorderThickness = new Thickness(1);

        return new StackPanel
        {
            Spacing = 8,
            Children =
            {
                selectors,
                viewport,
                new Border
                {
                    Padding = new Thickness(12),
                    Child = summary,
                },
            },
        };
    }
}
