using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Numerics;
using Novolis.Raylib.Scene;
using Novolis.Visual.Assets;
using Novolis.Visual.Baking;
using Novolis.Visual.Compile;
using Novolis.Visual.Definitions;
using Novolis.Visual.Materials;

namespace Novolis.Avalonia.AssetStudio;

/// <summary>
/// Default Asset Studio preview: standard Raylib GPU scene shading of the
/// evaluated look graph.
/// </summary>
internal static class AssetStudioRaylibPreviewRenderer
{
    private const int DefaultWidth = 640;
    private const int DefaultHeight = 480;
    private static readonly object ThreadGate = new();
    private static readonly BlockingCollection<Action> RenderJobs = [];
    private static Thread? RenderThread;
    private static GpuSceneRenderer? CachedRenderer;
    private static string? CachedKey;
    private static int CachedWidth;
    private static int CachedHeight;

    public static byte[] Render(
        VisualIR compilation,
        string shape,
        int width = DefaultWidth,
        int height = DefaultHeight,
        float yaw = 0.72f,
        float pitch = 0.38f,
        float distance = 2.55f)
    {
        var material = AssetStudioMaterialEvaluation.Evaluate(compilation);
        var scene = BuildScene(material, shape);
        return RenderScene(scene, width, height, yaw, pitch, distance);
    }

    public static byte[] RenderAsset(
        VisualIR compilation,
        AssetRecipe asset,
        int width = DefaultWidth,
        int height = DefaultHeight)
    {
        ArgumentNullException.ThrowIfNull(asset);
        return Render(compilation, "Material Sphere", width, height);
    }

    public static SceneMaterial ToSceneMaterial(MaterialValue material) =>
        ToSceneMaterial(material, AssetStudioLookMapBaker.TryWriteMaps(material));

    public static SceneMaterial ToSceneMaterial(
        MaterialValue material,
        AssetStudioLookMapBaker.LookMaps maps)
    {
        ArgumentNullException.ThrowIfNull(material);
        return new SceneMaterial
        {
            Metallic = (float)material.Metallic,
            Roughness = (float)material.Roughness,
            Emission = (float)material.EmissionStrength,
            EmissionColor = new Vector3(
                (float)material.EmissionColor.Red,
                (float)material.EmissionColor.Green,
                (float)material.EmissionColor.Blue),
            Coat = (float)material.Clearcoat,
            Sheen = (float)material.Sheen,
            GrainMm = (float)material.GrainMm,
            ReliefMm = (float)material.ReliefMm,
            Transmission = (float)material.Transmission,
            Ior = (float)material.Ior,
            Alpha = (float)material.Alpha,
            Anisotropy = (float)material.Anisotropy,
            Absorption = (float)material.Absorption,
            Texture = maps.Albedo,
            BumpTexture = maps.Bump,
            NormalTexture = maps.Normal,
        };
    }

    public static Vector3 ToColor(MaterialValue material) =>
        new(
            (float)material.BaseColor.Red,
            (float)material.BaseColor.Green,
            (float)material.BaseColor.Blue);

    private static SceneDocument BuildScene(MaterialValue material, string shape)
    {
        var parts = new List<ScenePart>
        {
            ScenePrimitives.Ground(6f, new Vector3(0.22f, 0.23f, 0.25f)),
            Translate(
                ScenePrimitives.Box(
                    new Vector3(2.6f, 1.7f, 0.05f),
                    new Vector3(0.78f, 0.32f, 0.14f)),
                new Vector3(0f, 0.85f, -1.2f)),
        };
        var useStrip = shape.Contains("Strip", StringComparison.OrdinalIgnoreCase);
        var useCoupon = shape.Contains("Coating", StringComparison.OrdinalIgnoreCase);
        if (useCoupon)
        {
            var stock = AssetStudioMaterialEvaluation.EvaluateGraph(
                CadLookCatalog.Find("cad.stock.hull-steel")
                ?? throw new InvalidOperationException(
                    "Hull-steel stock is required for the coating coupon."));
            parts.Add(Translate(ScenePrimitives.Box(
                new Vector3(1.35f, 0.08f, 0.9f),
                ToColor(stock),
                ToSceneMaterial(stock)), new Vector3(0f, 0.04f, 0f)));
            parts.Add(Translate(ScenePrimitives.Box(
                new Vector3(1.15f, 0.02f, 0.72f),
                ToColor(material),
                ToSceneMaterial(material)), new Vector3(0f, 0.09f, 0f)));
        }
        else if (useStrip)
        {
            parts.Add(Translate(ScenePrimitives.Box(
                new Vector3(1.6f, 0.08f, 0.95f),
                ToColor(material),
                ToSceneMaterial(material)), new Vector3(0f, 0.04f, 0f)));
        }
        else
        {
            parts.Add(Sphere(
                0.72f,
                new Vector3(0f, 0.72f, 0f),
                ToColor(material),
                ToSceneMaterial(material)));
        }

        return new SceneDocument
        {
            Parts = parts,
            Lights =
            [
                new SceneLight(new Vector3(2.4f, 3.4f, 1.8f), new Vector3(0f, 0.6f, 0f), 90f),
                new SceneLight(new Vector3(-2.2f, 2.2f, -1.4f), new Vector3(0f, 0.5f, 0f), 35f, new Vector3(0.75f, 0.82f, 1f)),
            ],
        };
    }

    private static byte[] RenderScene(
        SceneDocument scene,
        int width,
        int height,
        float yaw,
        float pitch,
        float distance)
    {
        width = System.Math.Max(64, width);
        height = System.Math.Max(64, height);
        var folder = Path.Combine(Path.GetTempPath(), "novolis-assetstudio-raylib");
        Directory.CreateDirectory(folder);
        var pixels = new byte[checked(width * height * 4)];
        var target = new Vector3(0f, 0.55f, 0f);
        pitch = System.Math.Clamp(pitch, -1.2f, 1.2f);
        distance = System.Math.Clamp(distance, 1.2f, 6f);
        var eye = target + new Vector3(
            distance * MathF.Cos(pitch) * MathF.Sin(yaw),
            distance * MathF.Sin(pitch),
            distance * MathF.Cos(pitch) * MathF.Cos(yaw));
        RunOnRenderThread(() =>
        {
            var key = SceneKey(scene, width, height);
            try
            {
                if (CachedRenderer is null ||
                    CachedKey != key ||
                    CachedWidth != width ||
                    CachedHeight != height)
                {
                    CachedRenderer?.Dispose();
                    CachedRenderer = new GpuSceneRenderer(scene, folder, width, height);
                    CachedKey = key;
                    CachedWidth = width;
                    CachedHeight = height;
                }

                CachedRenderer.Draw(new SceneCamera("preview", eye, target), pixels);
            }
            catch
            {
                CachedRenderer?.Dispose();
                CachedRenderer = null;
                CachedKey = null;
                throw;
            }
        });

        return EncodePng(pixels, width, height);
    }

    private static void RunOnRenderThread(Action work)
    {
        EnsureRenderThread();
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        RenderJobs.Add(() =>
        {
            try
            {
                work();
                done.SetResult();
            }
            catch (Exception exception)
            {
                done.SetException(exception);
            }
        });
        done.Task.GetAwaiter().GetResult();
    }

    private static void EnsureRenderThread()
    {
        lock (ThreadGate)
        {
            if (RenderThread is not null)
            {
                return;
            }

            RenderThread = new Thread(() =>
            {
                foreach (var job in RenderJobs.GetConsumingEnumerable())
                {
                    job();
                }
            })
            {
                IsBackground = true,
                Name = "AssetStudioRaylibPreview",
            };
            RenderThread.Start();
        }
    }

    private static byte[] EncodePng(byte[] bottomUp, int width, int height)
    {
        var stride = width * 4;
        var converted = ImmutableArray.CreateBuilder<VisualRgba32>(width * height);
        for (var y = height - 1; y >= 0; y--)
        {
            var row = y * stride;
            for (var x = 0; x < width; x++)
            {
                var i = row + x * 4;
                converted.Add(new VisualRgba32(bottomUp[i], bottomUp[i + 1], bottomUp[i + 2], bottomUp[i + 3]));
            }
        }

        return new VisualBakeImage
        {
            Width = width,
            Height = height,
            Pixels = converted.ToImmutable(),
        }.ToPng();
    }

    private static ScenePart Translate(ScenePart part, Vector3 offset) =>
        new()
        {
            Vertices = part.Vertices.Select(vertex => vertex + offset).ToArray(),
            Indices = part.Indices,
            Color = part.Color,
            Material = part.Material,
            Normals = part.Normals,
        };

    private static SceneMaterial WithSphereUv(SceneMaterial material, List<Vector2> uvs)
    {
        if (material.Uv is not null ||
            (material.Texture is null &&
             material.BumpTexture is null &&
             material.NormalTexture is null))
        {
            return material;
        }

        return new SceneMaterial
        {
            Metallic = material.Metallic,
            Roughness = material.Roughness,
            Emission = material.Emission,
            EmissionColor = material.EmissionColor,
            Coat = material.Coat,
            Sheen = material.Sheen,
            GrainMm = material.GrainMm,
            ReliefMm = material.ReliefMm,
            Transmission = material.Transmission,
            Ior = material.Ior,
            Alpha = material.Alpha,
            Anisotropy = material.Anisotropy,
            Absorption = material.Absorption,
            Texture = material.Texture,
            BumpTexture = material.BumpTexture,
            NormalTexture = material.NormalTexture,
            Uv = uvs.ToArray(),
            UvSpace = material.UvSpace,
            Mipmaps = material.Mipmaps,
            Surface = material.Surface,
        };
    }

    private static string SceneKey(SceneDocument scene, int width, int height)
    {
        var key = new System.Text.StringBuilder();
        key.Append(width).Append('x').Append(height);
        foreach (var part in scene.Parts)
        {
            key.Append('|').Append(part.Vertices.Length)
                .Append(',').Append(part.Indices.Length)
                .Append(',').Append(part.Color.X.ToString("0.###"))
                .Append(',').Append(part.Color.Y.ToString("0.###"))
                .Append(',').Append(part.Color.Z.ToString("0.###"))
                .Append(',').Append(part.Material.Metallic.ToString("0.###"))
                .Append(',').Append(part.Material.Roughness.ToString("0.###"))
                .Append(',').Append(part.Material.Emission.ToString("0.###"))
                .Append(',').Append(part.Material.EmissionColor.X.ToString("0.###"))
                .Append(',').Append(part.Material.EmissionColor.Y.ToString("0.###"))
                .Append(',').Append(part.Material.EmissionColor.Z.ToString("0.###"))
                .Append(',').Append(part.Material.ReliefMm.ToString("0.###"))
                .Append(',').Append(part.Material.Texture)
                .Append(',').Append(part.Material.BumpTexture)
                .Append(',').Append(part.Material.NormalTexture)
                .Append(',').Append(part.Material.Uv?.Length ?? 0);
            if (part.Vertices.Length > 0)
            {
                var first = part.Vertices[0];
                var last = part.Vertices[^1];
                key.Append(',').Append(first.X.ToString("0.###"))
                    .Append(',').Append(first.Y.ToString("0.###"))
                    .Append(',').Append(first.Z.ToString("0.###"))
                    .Append(',').Append(last.X.ToString("0.###"))
                    .Append(',').Append(last.Y.ToString("0.###"))
                    .Append(',').Append(last.Z.ToString("0.###"));
            }
        }

        return key.ToString();
    }

    private static ScenePart Sphere(
        float radius,
        Vector3 center,
        Vector3 color,
        SceneMaterial material)
    {
        const int slices = 96;
        const int stacks = 64;
        var vertices = new List<Vector3>();
        var normals = new List<Vector3>();
        var uvs = new List<Vector2>();
        var indices = new List<int>();
        for (var stack = 0; stack <= stacks; stack++)
        {
            var v = stack / (float)stacks;
            var phi = v * MathF.PI;
            for (var slice = 0; slice <= slices; slice++)
            {
                var u = slice / (float)slices;
                var theta = u * MathF.PI * 2f;
                var normal = new Vector3(
                    MathF.Sin(phi) * MathF.Cos(theta),
                    MathF.Cos(phi),
                    MathF.Sin(phi) * MathF.Sin(theta));
                vertices.Add(center + normal * radius);
                normals.Add(normal);
                uvs.Add(new Vector2(u, v));
            }
        }

        for (var stack = 0; stack < stacks; stack++)
        {
            for (var slice = 0; slice < slices; slice++)
            {
                var a = stack * (slices + 1) + slice;
                var b = a + slices + 1;
                indices.Add(a);
                indices.Add(b);
                indices.Add(a + 1);
                indices.Add(a + 1);
                indices.Add(b);
                indices.Add(b + 1);
            }
        }

        return new ScenePart
        {
            Vertices = vertices.ToArray(),
            Indices = indices.ToArray(),
            Color = color,
            Material = WithSphereUv(material, uvs),
            Normals = normals.ToArray(),
        };
    }
}
