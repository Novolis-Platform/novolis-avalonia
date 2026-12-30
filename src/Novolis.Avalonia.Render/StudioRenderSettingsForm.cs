using Avalonia.Controls;
using Avalonia.Layout;
using Novolis.Avalonia.Agent;
using Profile = Novolis.Avalonia.GraphicalProfile.GraphicalProfile;

namespace Novolis.Avalonia.Render;

/// <summary>Cinema 4D-style render settings: output, save, camera, antialiasing, and engine quality.</summary>
public sealed class StudioRenderSettingsForm : StackPanel
{
    readonly StudioRenderIds _ids;
    readonly ComboBox _engine;
    readonly ComboBox _preset;
    readonly TextBox _width;
    readonly TextBox _height;
    readonly CheckBox _lockRatio;
    readonly ComboBox _format;
    readonly ComboBox _camera;
    readonly ComboBox _antialias;
    readonly CheckBox _alpha;
    readonly CheckBox _transparent;
    readonly CheckBox _ao;
    readonly TextBox _ambient;
    readonly CheckBox _autoSave;
    readonly ComboBox _frameMode;
    readonly TextBox _frameStart;
    readonly TextBox _frameEnd;
    readonly TextBox _fps;
    readonly TextBox _samples;
    readonly TextBox _bounces;
    readonly TextBox _noise;
    readonly ComboBox _device;
    readonly CheckBox _denoise;
    readonly TextBox _pathSamples;
    readonly Control _cyclesBlock;
    readonly Control _pathBlock;
    bool _applying;

    public StudioRenderSettingsForm(StudioRenderSettings settings, StudioRenderIds ids, IReadOnlyList<string>? cameras = null)
    {
        _ids = ids;
        Spacing = 6;
        _engine = Combo(ids.Engine, StudioRenderSettings.EngineLabels, StudioRenderSettings.EngineLabel(settings.Engine));
        _preset = Combo(ids.Preset, StudioRenderSettings.PresetLabels, settings.Preset);
        (_width, _height, _lockRatio, _format) = CreateOutputFields(settings, ids);
        _camera = CreateCameraBox(settings, ids, cameras);
        (_antialias, _alpha, _transparent, _ao, _ambient, _autoSave) = CreateLookFields(settings, ids);
        (_frameMode, _frameStart, _frameEnd, _fps) = CreateFrameFields(settings, ids);
        (_samples, _bounces, _noise, _device, _denoise, _pathSamples) = CreateQualityFields(settings, ids);
        _cyclesBlock = Block(Label("Samples"), _samples, Label("Bounces"), _bounces, Label("Noise threshold"), _noise, Label("Device"), _device, _denoise);
        _pathBlock = Block(Label("Path-trace samples"), _pathSamples);
        AddOutputRows();
        AddFrameRows();
        Children.Add(_cyclesBlock);
        Children.Add(_pathBlock);
        _engine.SelectionChanged += (_, _) => RefreshEngine();
        _preset.SelectionChanged += (_, _) => ApplySelectedPreset();
        RefreshEngine();
    }

    static (TextBox Width, TextBox Height, CheckBox LockRatio, ComboBox Format) CreateOutputFields(StudioRenderSettings settings, StudioRenderIds ids) =>
        (Field(ids.Width, settings.Width.ToString()), Field(ids.Height, settings.Height.ToString()), Check(ids.LockRatio, "Lock ratio to current view", settings.LockRatio), Combo(ids.Format, ["png", "jpeg"], settings.Format));

    static ComboBox CreateCameraBox(StudioRenderSettings settings, StudioRenderIds ids, IReadOnlyList<string>? cameras)
    {
        var cameraItems = new List<string> { "Editor camera" };
        if (cameras is not null)
            cameraItems.AddRange(cameras.Where(name => !string.IsNullOrWhiteSpace(name)));
        var selectedCamera = string.IsNullOrWhiteSpace(settings.Camera) ? "Editor camera" : settings.Camera;
        return Combo(ids.Camera, cameraItems.ToArray(), selectedCamera);
    }

    static (ComboBox Antialias, CheckBox Alpha, CheckBox Transparent, CheckBox Ao, TextBox Ambient, CheckBox AutoSave) CreateLookFields(StudioRenderSettings settings, StudioRenderIds ids) =>
        (Combo(ids.Antialias, ["none", "geometry", "best"], settings.Antialias), Check(ids.Alpha, "Alpha channel", settings.Alpha), Check(ids.Transparent, "Transparent background", settings.TransparentBackground), Check(ids.AmbientOcclusion, "Ambient occlusion", settings.AmbientOcclusion), Field(ids.Ambient, settings.AmbientStrength.ToString(System.Globalization.CultureInfo.InvariantCulture)), Check(ids.AutoSave, "Save immediately", settings.AutoSave));

    static (ComboBox FrameMode, TextBox FrameStart, TextBox FrameEnd, TextBox Fps) CreateFrameFields(StudioRenderSettings settings, StudioRenderIds ids) =>
        (Combo(ids.FrameMode, ["current", "all"], settings.FrameMode), Field(ids.Prefix + ".frameStart", settings.FrameStart.ToString()), Field(ids.Prefix + ".frameEnd", settings.FrameEnd.ToString()), Field(ids.Prefix + ".fps", settings.Fps.ToString()));

    static (TextBox Samples, TextBox Bounces, TextBox Noise, ComboBox Device, CheckBox Denoise, TextBox PathSamples) CreateQualityFields(StudioRenderSettings settings, StudioRenderIds ids) =>
        (Field(ids.Samples, settings.Samples.ToString()), Field(ids.Bounces, settings.Bounces.ToString()), Field(ids.Noise, settings.NoiseThreshold.ToString(System.Globalization.CultureInfo.InvariantCulture)), Combo(ids.Device, ["auto", "cpu", "optix", "hybrid"], settings.Device), Check(ids.Denoise, "GPU denoise", settings.GpuDenoise), Field(ids.PathSamples, settings.PathTraceSamples.ToString()));

    void AddOutputRows()
    {
        Children.Add(Label("Engine"));
        Children.Add(_engine);
        Children.Add(Label("Quality preset"));
        Children.Add(_preset);
        Children.Add(Label("Camera"));
        Children.Add(_camera);
        Children.Add(Label("Width"));
        Children.Add(_width);
        Children.Add(Label("Height"));
        Children.Add(_height);
        Children.Add(_lockRatio);
        Children.Add(Label("Format"));
        Children.Add(_format);
        Children.Add(Label("Anti-aliasing"));
        Children.Add(_antialias);
        Children.Add(_alpha);
        Children.Add(_transparent);
        Children.Add(_ao);
        Children.Add(Label("Ambient strength"));
        Children.Add(_ambient);
        Children.Add(_autoSave);
    }

    void AddFrameRows()
    {
        Children.Add(Label("Frame"));
        Children.Add(_frameMode);
        Children.Add(Label("From"));
        Children.Add(_frameStart);
        Children.Add(Label("To"));
        Children.Add(_frameEnd);
        Children.Add(Label("FPS"));
        Children.Add(_fps);
    }

    public void WriteTo(StudioRenderSettings settings)
    {
        WriteEngine(settings);
        WriteOutput(settings);
        WriteQuality(settings);
        settings.Normalize();
    }

    void WriteEngine(StudioRenderSettings settings)
    {
        settings.Engine = StudioRenderSettings.NormalizeEngine(Selected(_engine, "Raylib"));
        settings.Preset = Selected(_preset, "hero");
        settings.Device = Selected(_device, "auto");
        settings.GpuDenoise = _denoise.IsChecked == true;
        settings.Camera = Selected(_camera, "Editor camera") is "Editor camera" ? "" : Selected(_camera, "");
    }

    void WriteOutput(StudioRenderSettings settings)
    {
        WriteLook(settings);
        WriteFrame(settings);
        settings.Width = ParseInt(_width.Text, settings.Width);
        settings.Height = ParseInt(_height.Text, settings.Height);
        settings.AmbientStrength = ParseDouble(_ambient.Text, settings.AmbientStrength);
    }

    void WriteLook(StudioRenderSettings settings)
    {
        settings.LockRatio = _lockRatio.IsChecked == true;
        settings.Format = Selected(_format, "png");
        settings.Antialias = Selected(_antialias, "best");
        settings.Alpha = _alpha.IsChecked == true;
        settings.TransparentBackground = _transparent.IsChecked == true;
        settings.AmbientOcclusion = _ao.IsChecked == true;
        settings.AutoSave = _autoSave.IsChecked == true;
    }

    void WriteFrame(StudioRenderSettings settings)
    {
        settings.FrameMode = Selected(_frameMode, "current");
        settings.FrameStart = ParseInt(_frameStart.Text, settings.FrameStart);
        settings.FrameEnd = ParseInt(_frameEnd.Text, settings.FrameEnd);
        settings.Fps = ParseInt(_fps.Text, settings.Fps);
    }

    void WriteQuality(StudioRenderSettings settings)
    {
        settings.Samples = ParseInt(_samples.Text, settings.Samples);
        settings.Bounces = ParseInt(_bounces.Text, settings.Bounces);
        settings.NoiseThreshold = ParseDouble(_noise.Text, settings.NoiseThreshold);
        settings.PathTraceSamples = ParseInt(_pathSamples.Text, settings.PathTraceSamples);
    }

    void ApplySelectedPreset()
    {
        if (_applying)
            return;
        var preset = Selected(_preset, "hero");
        var mapped = new StudioRenderSettings();
        mapped.ApplyPreset(preset);
        _applying = true;
        ApplyMappedSize(mapped);
        ApplyMappedQuality(mapped);
        _applying = false;
    }

    void ApplyMappedSize(StudioRenderSettings mapped)
    {
        _width.Text = mapped.Width.ToString();
        _height.Text = mapped.Height.ToString();
        _antialias.SelectedItem = mapped.Antialias;
    }

    void ApplyMappedQuality(StudioRenderSettings mapped)
    {
        _samples.Text = mapped.Samples.ToString();
        _bounces.Text = mapped.Bounces.ToString();
        _noise.Text = mapped.NoiseThreshold.ToString(System.Globalization.CultureInfo.InvariantCulture);
        _denoise.IsChecked = mapped.GpuDenoise;
        _pathSamples.Text = mapped.PathTraceSamples.ToString();
    }

    void RefreshEngine()
    {
        var engine = StudioRenderSettings.NormalizeEngine(Selected(_engine, "Raylib"));
        _cyclesBlock.IsVisible = engine == "cycles";
        _pathBlock.IsVisible = StudioRenderSettings.IsPathTrace(engine);
    }

    static StackPanel Block(params Control[] children)
    {
        var panel = new StackPanel { Spacing = 6 };
        foreach (var child in children)
            panel.Children.Add(child);
        return panel;
    }

    static TextBlock Label(string text) => new()
    {
        Text = text,
        Foreground = Profile.TextBrush,
    };

    static CheckBox Check(string id, string text, bool value)
    {
        var box = new CheckBox
        {
            Content = text,
            IsChecked = value,
            Foreground = Profile.TextBrush,
        };
        AgentProperties.SetId(box, id);
        return box;
    }

    static ComboBox Combo(string id, string[] items, string selected)
    {
        var box = new ComboBox
        {
            ItemsSource = items,
            SelectedItem = items.Contains(selected) ? selected : items[0],
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        AgentProperties.SetId(box, id);
        return box;
    }

    static TextBox Field(string id, string text)
    {
        var box = new TextBox { Text = text };
        AgentProperties.SetId(box, id);
        return box;
    }

    static string Selected(ComboBox box, string fallback) =>
        box.SelectedItem?.ToString() ?? fallback;

    static int ParseInt(string? text, int fallback) =>
        int.TryParse(text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var value)
            ? value
            : fallback;

    static double ParseDouble(string? text, double fallback) =>
        double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var value)
            ? value
            : fallback;
}
