using System.Numerics;
using Novolis.Cad.Query;

namespace Novolis.Avalonia.Cad.Services;

/// <summary>First-person walk camera for the Raylib walkabout viewport.</summary>
public sealed class CadWalkCamera
{
    readonly HashSet<string> _held = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> _pressed = new(StringComparer.OrdinalIgnoreCase);
    readonly object _gate = new();

    public const float EyeHeightMeters = 1.8f;

    public float EyeHeight { get; set; } = EyeHeightMeters;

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
        lock (_gate)
        {
            if (down)
            {
                _held.Add(key);
                _pressed.Add(key);
            }
            else
                _held.Remove(key);
        }
    }

    public void ClearKeys()
    {
        lock (_gate)
        {
            _held.Clear();
            _pressed.Clear();
        }
    }

    public void Tick(float deltaSeconds)
    {
        bool shift, w, a, s, d, up, down;
        lock (_gate)
        {
            shift = Held("Shift");
            w = Held("W");
            a = Held("A");
            s = Held("S");
            d = Held("D");
            up = Held("Space") || Held("E");
            down = Held("C") || Held("Q");
            _pressed.Clear();
        }

        var step = Speed * (shift ? 3.2f : 1f) * System.Math.Max(deltaSeconds, 0.001f);
        var planar = new Vector3(-MathF.Sin(Yaw), 0f, -MathF.Cos(Yaw));
        var right = new Vector3(planar.Z, 0f, -planar.X);
        if (w)
            Eye += planar * step;
        if (s)
            Eye -= planar * step;
        if (d)
            Eye += right * step;
        if (a)
            Eye -= right * step;
        if (up)
            Eye += Vector3.UnitY * step;
        if (down)
            Eye -= Vector3.UnitY * step;
    }

    bool Held(string key) => _held.Contains(key) || _pressed.Contains(key);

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
        Eye = new Vector3(0f, EyeHeight, 0f);
        Yaw = MathF.PI;
        Pitch = 0f;
    }

    /// <summary>Stand 1.80 m above a clear floor near the origin and look forward.</summary>
    public void PlaceClear(IReadOnlyList<CadTourSolid> solids)
    {
        Eye = CadWalkSpawn.Find(solids);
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
