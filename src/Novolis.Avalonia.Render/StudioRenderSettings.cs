using System.Text.Json;
using System.Text.Json.Serialization;

namespace Novolis.Avalonia.Render;

/// <summary>Persisted renderer settings shared by CAD Studio and 4D Studio.</summary>
public class StudioRenderSettings
{
    static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
    };

    public string Engine { get; set; } = "raylib";
    public string Preset { get; set; } = "hero";
    public int Width { get; set; } = 3840;
    public int Height { get; set; } = 2160;
    public int Samples { get; set; } = 128;
    public int Bounces { get; set; } = 8;
    public double NoiseThreshold { get; set; } = 0.015;
    public string Device { get; set; } = "auto";
    public bool GpuDenoise { get; set; } = true;
    public int PathTraceSamples { get; set; } = 48;
    public int RaylibScale { get; set; } = 1;
    public bool LockRatio { get; set; } = true;
    public string Format { get; set; } = "png";
    public string Camera { get; set; } = "";
    public string Antialias { get; set; } = "best";
    public bool Alpha { get; set; }
    public bool TransparentBackground { get; set; }
    public bool AmbientOcclusion { get; set; } = true;
    public double AmbientStrength { get; set; } = 1;
    public bool AutoSave { get; set; }
    public string SavePath { get; set; } = "";
    public string FrameMode { get; set; } = "current";
    public int FrameStart { get; set; }
    public int FrameEnd { get; set; } = 24;
    public int Fps { get; set; } = 24;

    public static StudioRenderSettings Load(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                var loaded = JsonSerializer.Deserialize<StudioRenderSettings>(File.ReadAllText(path), Json);
                if (loaded is not null)
                {
                    loaded.Normalize();
                    return loaded;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
        }

        var settings = new StudioRenderSettings();
        settings.ApplyPreset("hero");
        settings.Engine = "raylib";
        return settings;
    }

    public void Save(string path)
    {
        Normalize();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(this, Json));
    }

    public void ApplyPreset(string preset)
    {
        Preset = NormalizePreset(preset);
        var mapped = QualityFor(Preset);
        Width = mapped.Width;
        Height = mapped.Height;
        Samples = mapped.Samples;
        Bounces = mapped.Bounces;
        NoiseThreshold = mapped.Noise;
        GpuDenoise = mapped.Denoise;
        PathTraceSamples = PathTraceSamplesFor(Preset);
        RaylibScale = Width <= 1920 ? 2 : 1;
        Antialias = Preset is "preview" ? "geometry" : "best";
    }

    public static int PathTraceSamplesFor(string preset) => NormalizePreset(preset) switch
    {
        "preview" => 8,
        "interactive" => 16,
        "standard" => 32,
        "cinematic" => 48,
        _ => 64,
    };

    public void Normalize()
    {
        NormalizeNames();
        NormalizeSize();
        NormalizeQuality();
        Camera ??= "";
        SavePath ??= "";
    }

    void NormalizeNames()
    {
        Engine = NormalizeEngine(Engine);
        Preset = NormalizePreset(Preset);
        Device = NormalizeDevice(Device);
        Format = NormalizeFormat(Format);
        Antialias = NormalizeAntialias(Antialias);
        FrameMode = NormalizeFrameMode(FrameMode);
    }

    void NormalizeSize()
    {
        Width = Math.Clamp(Width, 64, 7680);
        Height = Math.Clamp(Height, 64, 4320);
        RaylibScale = Width <= 1920 ? 2 : 1;
        FrameStart = Math.Max(0, FrameStart);
        FrameEnd = Math.Max(FrameStart, FrameEnd);
        Fps = Math.Clamp(Fps, 1, 120);
    }

    void NormalizeQuality()
    {
        Samples = Math.Clamp(Samples, 1, 4096);
        Bounces = Math.Clamp(Bounces, 1, 32);
        PathTraceSamples = Math.Clamp(PathTraceSamples, 1, 1024);
        if (!double.IsFinite(NoiseThreshold))
            NoiseThreshold = 0.04;
        NoiseThreshold = Math.Clamp(NoiseThreshold, 0, 1);
        if (!double.IsFinite(AmbientStrength))
            AmbientStrength = 1;
        AmbientStrength = Math.Clamp(AmbientStrength, 0, 4);
    }

    public (int Width, int Height) CurrentViewSize(double viewportAspect)
    {
        Normalize();
        if (!LockRatio)
            return (Width, Height);
        var aspect = double.IsFinite(viewportAspect) && viewportAspect > 0.1 ? viewportAspect : Width / (double)Height;
        var height = Height;
        var width = Math.Max(64, (int)Math.Round(height * aspect));
        return (width, height);
    }

    public int EffectiveSamples => Antialias switch
    {
        "none" => 1,
        "geometry" => Math.Max(1, Samples / 2),
        _ => Samples,
    };

    public int EffectivePathTraceSamples => Antialias switch
    {
        "none" => 1,
        "geometry" => Math.Max(1, PathTraceSamples / 2),
        _ => PathTraceSamples,
    };

    public static readonly string[] EngineLabels =
    [
        "Raylib",
        "Cycles",
        "CPU ray tracer",
        "ILGPU ray tracer",
        "Vulkan",
    ];

    public static readonly string[] PresetLabels = ["preview", "interactive", "standard", "cinematic", "hero"];

    public static string EngineLabel(string? engine) =>
        NormalizeEngine(engine) switch
        {
            "cycles" => "Cycles",
            "cpu" => "CPU ray tracer",
            "ilgpu" => "ILGPU ray tracer",
            "vulkan" => "Vulkan",
            _ => "Raylib",
        };

    public static bool IsPathTrace(string? engine) =>
        NormalizeEngine(engine) is "cpu" or "ilgpu" or "vulkan";

    public static string NormalizeEngine(string? engine) =>
        (engine ?? "").Trim().ToLowerInvariant() switch
        {
            "cycles" => "cycles",
            "cpu" or "cpu ray tracer" => "cpu",
            "ilgpu" or "ilgpu ray tracer" => "ilgpu",
            "vulkan" => "vulkan",
            _ => "raylib",
        };

    public static string NormalizePreset(string? preset) =>
        (preset ?? "").Trim().ToLowerInvariant() switch
        {
            "preview" => "preview",
            "interactive" => "interactive",
            "standard" => "standard",
            "cinematic" => "cinematic",
            _ => "hero",
        };

    public static string NormalizeDevice(string? device) =>
        (device ?? "").Trim().ToLowerInvariant() switch
        {
            "cpu" => "cpu",
            "optix" => "optix",
            "hybrid" => "hybrid",
            _ => "auto",
        };

    public static string NormalizeFormat(string? format) =>
        (format ?? "").Trim().ToLowerInvariant() switch
        {
            "jpg" or "jpeg" => "jpeg",
            _ => "png",
        };

    public static string NormalizeAntialias(string? antialias) =>
        (antialias ?? "").Trim().ToLowerInvariant() switch
        {
            "none" => "none",
            "geometry" => "geometry",
            _ => "best",
        };

    public static string NormalizeFrameMode(string? mode) =>
        (mode ?? "").Trim().ToLowerInvariant() switch
        {
            "all" or "range" => "all",
            _ => "current",
        };

    void ApplyAntialias()
    {
        if (Antialias == "none")
            PathTraceSamples = Math.Max(1, PathTraceSamples);
    }

    static (int Width, int Height, int Samples, int Bounces, double Noise, bool Denoise) QualityFor(string preset) =>
        NormalizePreset(preset) switch
        {
            "preview" => (768, 432, 6, 5, 0.1, true),
            "interactive" => (1280, 720, 12, 5, 0.075, true),
            "standard" => (1600, 900, 26, 5, 0.04, true),
            "cinematic" => (1920, 1080, 64, 7, 0.025, true),
            _ => (3840, 2160, 128, 8, 0.015, true),
        };
}
