using System.Numerics;

namespace Novolis.Avalonia.Cad.Services;

/// <summary>First-person walk camera for the Raylib walkabout viewport.</summary>
public sealed class CadWalkCamera
{
    readonly HashSet<string> _held = new(StringComparer.OrdinalIgnoreCase);

    public const float EyeHeightMeters = 1.8f;

    public Vector3 Eye { get; set; } = new(0f, EyeHeightMeters, 0f);

    public float Yaw { get; set; }

    public float Pitch { get; set; }

    public float Speed { get; set; } = 4.2f;

    public float FieldOfViewDegrees { get; set; } = 60f;

    public Vector3 Forward
    {
        get
        {
            var cosPitch = MathF.Cos(Pitch);
            return Vector3.Normalize(new Vector3(
                -MathF.Sin(Yaw) * cosPitch,
                -MathF.Sin(Pitch),
                -MathF.Cos(Yaw) * cosPitch));
        }
    }

    public Vector3 Target => Eye + Forward;

    public void Look(float dx, float dy)
    {
        Yaw += dx * 0.0055f;
        Pitch = System.Math.Clamp(Pitch + dy * 0.0055f, -1.45f, 1.45f);
    }

    public void SetKey(string key, bool down)
    {
        if (string.IsNullOrWhiteSpace(key))
            return;
        if (down)
            _held.Add(key);
        else
            _held.Remove(key);
    }

    public void ClearKeys() => _held.Clear();

    public void Tick(float deltaSeconds)
    {
        var step = Speed * (_held.Contains("Shift") ? 3.2f : 1f) * System.Math.Max(deltaSeconds, 0.001f);
        var planar = new Vector3(-MathF.Sin(Yaw), 0f, -MathF.Cos(Yaw));
        var right = new Vector3(-planar.Z, 0f, planar.X);
        if (_held.Contains("W"))
            Eye += planar * step;
        if (_held.Contains("S"))
            Eye -= planar * step;
        if (_held.Contains("D"))
            Eye += right * step;
        if (_held.Contains("A"))
            Eye -= right * step;
        if (_held.Contains("Space") || _held.Contains("E"))
            Eye += Vector3.UnitY * step;
        if (_held.Contains("C") || _held.Contains("Q"))
            Eye -= Vector3.UnitY * step;
    }

    public void Place(Vector3 min, Vector3 max, Vector3 center)
    {
        var span = System.Math.Max(2f, (max - min).Length() * 0.12f);
        Eye = new Vector3(center.X, min.Y + 1.65f, max.Z + span);
        LookAt(center + new Vector3(0f, 1.2f, 0f));
        Speed = System.Math.Clamp((max - min).Length() * 0.08f, 2.4f, 18f);
    }

    public void PlaceFromEye(Vector3 eye, Vector3 target)
    {
        Eye = eye;
        LookAt(target);
    }

    /// <summary>Stand 1.80 m above the origin and look along CAD forward (+Z).</summary>
    public void PlaceAtOrigin()
    {
        Eye = new Vector3(0f, EyeHeightMeters, 0f);
        Yaw = MathF.PI;
        Pitch = 0f;
    }

    public void LookAt(Vector3 target)
    {
        var look = target - Eye;
        var length = look.Length();
        if (length < 1e-4f)
            return;
        look /= length;
        Yaw = MathF.Atan2(-look.X, -look.Z);
        Pitch = MathF.Asin(System.Math.Clamp(-look.Y, -1f, 1f));
    }
}
