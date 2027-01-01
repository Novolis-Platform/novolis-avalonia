using System.Numerics;
using Avalonia.OpenGL;
using Novolis.Cad.Evaluation;
using Novolis.Cad.Primitives;
using Novolis.Cad.Query;
using Novolis.Cad.SceneBridge;
using Novolis.Math.Geometry;
using Novolis.Silk;
using SkiaSharp;

namespace Novolis.Avalonia.Cad.Ui;

/// <summary>Silk OpenGL Draft 3D shade: Lambert fill, optional feature edges, GPU depth.</summary>
internal sealed class CadDraft3DGlGpu : IDisposable
{
    private const string MeshVs = """
        #version 330 core
        layout(location = 0) in vec3 aPos;
        layout(location = 1) in vec3 aNormal;
        layout(location = 2) in vec4 aColor;
        layout(location = 3) in vec2 aUv;
        uniform mat4 uMvp;
        out vec3 vNormal;
        out vec4 vColor;
        out vec2 vUv;
        void main() {
            vNormal = aNormal;
            vColor = aColor;
            vUv = aUv;
            gl_Position = uMvp * vec4(aPos, 1.0);
        }
        """;

    private const string MeshFs = """
        #version 330 core
        in vec3 vNormal;
        in vec4 vColor;
        in vec2 vUv;
        out vec4 FragColor;
        uniform vec3 uLight;
        uniform vec3 uFill;
        uniform float uFillCanvas;
        uniform sampler2D uAtlas;
        uniform float uUseAtlas;
        uniform float uSimple;
        uniform vec3 uSimpleColor;
        void main() {
            if (uFillCanvas > 0.5) {
                FragColor = vec4(vColor.rgb, vColor.a);
                return;
            }
            vec3 n = normalize(vNormal);
            if (!gl_FrontFacing) n = -n;
            float key = max(dot(n, uLight), 0.0);
            if (uSimple > 0.5) {
                float lit = 0.74 + 0.26 * key;
                FragColor = vec4(clamp(uSimpleColor * lit, 0.0, 1.0), 1.0);
                return;
            }
            float fill = max(dot(n, uFill), 0.0);
            float lit = 0.32 + 0.68 * (key * 0.78 + fill * 0.22);
            vec3 shaded = clamp(vColor.rgb * lit, 0.0, 1.0);
            if (uUseAtlas > 0.5) {
                vec3 ink = texture(uAtlas, vUv).rgb;
                vec3 stock = max(vColor.rgb, vec3(1.0 / 255.0));
                shaded = clamp(ink * (shaded / stock), 0.0, 1.0);
            }
            FragColor = vec4(shaded, vColor.a);
        }
        """;

    private const string LineVs = """
        #version 330 core
        layout(location = 0) in vec3 aPos;
        layout(location = 1) in vec4 aColor;
        uniform mat4 uMvp;
        out vec4 vColor;
        void main() {
            vColor = aColor;
            gl_Position = uMvp * vec4(aPos, 1.0);
        }
        """;

    private const string LineFs = """
        #version 330 core
        in vec4 vColor;
        out vec4 FragColor;
        void main() { FragColor = vColor; }
        """;

    private static readonly Vector3 Light = Vector3.Normalize(new Vector3(0.38f, 0.86f, 0.34f));
    private static readonly Vector3 FillLight = Vector3.Normalize(new Vector3(-0.46f, 0.28f, -0.52f));

    private readonly GlCommands _gl;
    private readonly CadModelEvaluator _evaluator = new();
    private readonly uint _meshProgram;
    private readonly uint _lineProgram;
    private readonly uint _meshVao;
    private readonly uint _meshVbo;
    private readonly uint _highlightVao;
    private readonly uint _highlightVbo;
    private readonly uint _lineVao;
    private readonly uint _lineVbo;
    private readonly uint _gridVao;
    private readonly uint _gridVbo;
    private readonly int _uMvpMesh;
    private readonly int _uLight;
    private readonly int _uFill;
    private readonly int _uFillCanvas;
    private readonly int _uAtlas;
    private readonly int _uUseAtlas;
    private readonly int _uSimple;
    private readonly int _uSimpleColor;
    private readonly int _uMvpLine;
    private readonly List<float> _meshFloats = new(262144);
    private readonly List<float> _highlightFloats = new(8192);
    private readonly List<float> _lineFloats = new(65536);
    private readonly List<float> _gridFloats = new(8192);
    private readonly List<PartRange> _parts = [];
    private readonly List<DrawBatch> _batches = [];
    private readonly Dictionary<string, uint> _textures = new(StringComparer.OrdinalIgnoreCase);
    private CadDocument? _document;
    private float? _clipY;
    private int _visibilityStamp;
    private bool _fillCanvas;
    private bool _drawEdges;
    private bool _lightEdges;
    private bool _simpleLook;
    private int _meshVertexCount;
    private int _highlightVertexCount;
    private int _lineVertexCount;
    private int _gridVertexCount;
    private Guid? _hoverId;
    private int _selectionStamp;
    private float _gridElev;
    private float _gridStep;
    private float _orbitDistance;
    private uint _msaaFbo;
    private uint _msaaColor;
    private uint _msaaDepth;
    private int _msaaWidth;
    private int _msaaHeight;
    private bool _msaaReady;
    private bool _disposed;

    public CadDraft3DGlGpu(GlInterface glInterface)
    {
        _gl = GlCommands.FromProcAddress(glInterface.GetProcAddress);
        _meshProgram = _gl.CompileProgram(MeshVs, MeshFs);
        _lineProgram = _gl.CompileProgram(LineVs, LineFs);
        _uMvpMesh = _gl.GetUniformLocation(_meshProgram, "uMvp");
        _uLight = _gl.GetUniformLocation(_meshProgram, "uLight");
        _uFill = _gl.GetUniformLocation(_meshProgram, "uFill");
        _uFillCanvas = _gl.GetUniformLocation(_meshProgram, "uFillCanvas");
        _uAtlas = _gl.GetUniformLocation(_meshProgram, "uAtlas");
        _uUseAtlas = _gl.GetUniformLocation(_meshProgram, "uUseAtlas");
        _uSimple = _gl.GetUniformLocation(_meshProgram, "uSimple");
        _uSimpleColor = _gl.GetUniformLocation(_meshProgram, "uSimpleColor");
        _uMvpLine = _gl.GetUniformLocation(_lineProgram, "uMvp");

        _meshVao = _gl.GenVertexArray();
        _meshVbo = _gl.GenBuffer();
        BindMeshLayout(_meshVao, _meshVbo);
        _highlightVao = _gl.GenVertexArray();
        _highlightVbo = _gl.GenBuffer();
        BindMeshLayout(_highlightVao, _highlightVbo);
        _lineVao = _gl.GenVertexArray();
        _lineVbo = _gl.GenBuffer();
        _gl.BindVertexArray(_lineVao);
        _gl.BindArrayBuffer(_lineVbo);
        const uint lineStride = 7 * sizeof(float);
        _gl.VertexAttribFloat(0, 3, lineStride, 0);
        _gl.VertexAttribFloat(1, 4, lineStride, 3 * sizeof(float));
        _gridVao = _gl.GenVertexArray();
        _gridVbo = _gl.GenBuffer();
        _gl.BindVertexArray(_gridVao);
        _gl.BindArrayBuffer(_gridVbo);
        _gl.VertexAttribFloat(0, 3, lineStride, 0);
        _gl.VertexAttribFloat(1, 4, lineStride, 3 * sizeof(float));
        _gl.BindVertexArray(0);
        _gl.EnableMultisample();
    }

    public void Invalidate()
    {
        _document = null;
        _evaluator.Invalidate();
    }

    public void Render(
        CadDocument document,
        Func<CadEntity, bool> visible,
        Func<Guid, bool> selected,
        Guid? hoverId,
        Func<Guid, bool>? finding,
        Matrix4x4 viewProjection,
        int framebuffer,
        int width,
        int height,
        float? clipY,
        bool fillCanvas,
        bool drawEdges,
        bool lightEdges,
        bool simpleLook,
        bool rebuildScene,
        float gridElev,
        float gridStep,
        float orbitDistance,
        CadDraft3DGlPane[]? panes = null)
    {
        EnsureMsaa(width, height);
        _gl.BindFramebuffer(_msaaReady ? (int)_msaaFbo : framebuffer);
        _gl.Viewport(width, height);
        _gl.DisableScissor();
        _gl.EnableDepthLequal();
        _gl.EnableMultisample();
        _gl.SetCullFace(false);
        _gl.ClearColorDepth(18f / 255f, 22f / 255f, 28f / 255f, 1f);

        var stamp = VisibilityStamp(document, visible);
        var selectionStamp = SelectionStamp(document, selected, hoverId, finding);
        if (rebuildScene
            || !ReferenceEquals(_document, document)
            || _visibilityStamp != stamp
            || !Nullable.Equals(_clipY, clipY)
            || _fillCanvas != fillCanvas
            || _drawEdges != drawEdges
            || _lightEdges != lightEdges
            || _simpleLook != simpleLook
            || _meshVertexCount == 0)
        {
            Rebuild(document, visible, clipY, fillCanvas, drawEdges, lightEdges, simpleLook);
            _document = document;
            _clipY = clipY;
            _visibilityStamp = stamp;
            _fillCanvas = fillCanvas;
            _drawEdges = drawEdges;
            _lightEdges = lightEdges;
            _simpleLook = simpleLook;
            _selectionStamp = int.MinValue;
        }

        if (_selectionStamp != selectionStamp || _hoverId != hoverId)
        {
            RebuildHighlight(selected, hoverId, finding);
            _selectionStamp = selectionStamp;
            _hoverId = hoverId;
        }

        if (panes is { Length: > 0 })
        {
            foreach (var pane in panes)
            {
                var paneWidth = System.Math.Max(1, (int)pane.Width);
                var paneHeight = System.Math.Max(1, (int)pane.Height);
                var paneX = (int)pane.X;
                var paneY = (int)pane.Y;
                EnsureGrid(gridElev, gridStep, pane.OrbitDistance);
                _gl.Viewport(paneX, paneY, paneWidth, paneHeight);
                _gl.EnableScissor(paneX, paneY, paneWidth, paneHeight);
                DrawShaded(pane.ViewProjection, pane.FillCanvas, pane.Simple, pane.DrawEdges, pane.DrawMesh);
            }

            _gl.DisableScissor();
            _gl.Viewport(width, height);
        }
        else
        {
            EnsureGrid(gridElev, gridStep, orbitDistance);
            DrawShaded(viewProjection, fillCanvas, simpleLook, drawEdges, drawMesh: true);
        }

        if (_msaaReady)
            _gl.BlitFramebuffer((int)_msaaFbo, framebuffer, width, height);
        else
            _gl.BindFramebuffer(framebuffer);
    }

    private void EnsureGrid(float gridElev, float gridStep, float orbitDistance)
    {
        if (_gridVertexCount == 0
            || MathF.Abs(_gridElev - gridElev) > 1e-5f
            || MathF.Abs(_gridStep - gridStep) > 1e-5f
            || MathF.Abs(_orbitDistance - orbitDistance) > 1e-4f)
        {
            RebuildGrid(gridElev, gridStep, orbitDistance);
        }
    }

    private void DrawShaded(Matrix4x4 viewProjection, bool fillCanvas, bool simple, bool drawEdges, bool drawMesh)
    {
        if (drawMesh && _meshVertexCount >= 3)
        {
            _gl.UseProgram(_meshProgram);
            _gl.UniformMatrix4(_uMvpMesh, viewProjection);
            _gl.Uniform3(_uLight, Light.X, Light.Y, Light.Z);
            _gl.Uniform3(_uFill, FillLight.X, FillLight.Y, FillLight.Z);
            _gl.Uniform1(_uFillCanvas, fillCanvas ? 1f : 0f);
            _gl.Uniform1(_uSimple, simple ? 1f : 0f);
            _gl.Uniform3(_uSimpleColor, 0.64f, 0.72f, 0.75f);
            _gl.Uniform1(_uAtlas, 0);
            DrawMeshBatches(_meshVao, simple);
        }

        if (drawMesh && _highlightVertexCount >= 3)
        {
            _gl.EnableBlend();
            _gl.UseProgram(_meshProgram);
            _gl.UniformMatrix4(_uMvpMesh, viewProjection);
            _gl.Uniform3(_uLight, Light.X, Light.Y, Light.Z);
            _gl.Uniform3(_uFill, FillLight.X, FillLight.Y, FillLight.Z);
            _gl.Uniform1(_uFillCanvas, 0f);
            _gl.Uniform1(_uSimple, 0f);
            _gl.Uniform1(_uUseAtlas, 0f);
            _gl.BindVertexArray(_highlightVao);
            _gl.DrawTriangles(_highlightVertexCount);
            _gl.DisableBlend();
        }

        if (drawEdges && _lineVertexCount >= 2)
        {
            _gl.EnableBlend();
            _gl.UseProgram(_lineProgram);
            _gl.UniformMatrix4(_uMvpLine, viewProjection);
            _gl.BindVertexArray(_lineVao);
            _gl.DrawLines(_lineVertexCount);
            _gl.DisableBlend();
        }

        if (_gridVertexCount >= 2)
        {
            _gl.EnableBlend();
            _gl.UseProgram(_lineProgram);
            _gl.UniformMatrix4(_uMvpLine, viewProjection);
            _gl.BindVertexArray(_gridVao);
            _gl.DrawLines(_gridVertexCount);
            _gl.DisableBlend();
        }
    }

    public void ReadRgba(Span<byte> rgba, int width, int height) =>
        _gl.ReadRgba(rgba, width, height);

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _gl.DeleteBuffer(_meshVbo);
        _gl.DeleteVertexArray(_meshVao);
        _gl.DeleteBuffer(_highlightVbo);
        _gl.DeleteVertexArray(_highlightVao);
        _gl.DeleteBuffer(_lineVbo);
        _gl.DeleteVertexArray(_lineVao);
        _gl.DeleteBuffer(_gridVbo);
        _gl.DeleteVertexArray(_gridVao);
        ReleaseMsaa();
        ReleaseTextures();
        _gl.DeleteProgram(_meshProgram);
        _gl.DeleteProgram(_lineProgram);
    }

    private void EnsureMsaa(int width, int height)
    {
        if (_msaaReady && _msaaWidth == width && _msaaHeight == height)
            return;

        ReleaseMsaa();
        _msaaWidth = width;
        _msaaHeight = height;
        try
        {
            _msaaFbo = _gl.GenFramebuffer();
            _msaaColor = _gl.GenRenderbuffer();
            _msaaDepth = _gl.GenRenderbuffer();
            _gl.BindRenderbuffer(_msaaColor);
            _gl.RenderbufferStorageMultisampleColor(4, width, height);
            _gl.BindRenderbuffer(_msaaDepth);
            _gl.RenderbufferStorageMultisampleDepth(4, width, height);
            _gl.BindFramebuffer((int)_msaaFbo);
            _gl.FramebufferColorRenderbuffer(_msaaColor);
            _gl.FramebufferDepthRenderbuffer(_msaaDepth);
            _msaaReady = _gl.FramebufferComplete();
            if (!_msaaReady)
                ReleaseMsaa();
        }
        catch
        {
            ReleaseMsaa();
        }
    }

    private void ReleaseMsaa()
    {
        if (_msaaFbo != 0)
            _gl.DeleteFramebuffer(_msaaFbo);
        if (_msaaColor != 0)
            _gl.DeleteRenderbuffer(_msaaColor);
        if (_msaaDepth != 0)
            _gl.DeleteRenderbuffer(_msaaDepth);
        _msaaFbo = 0;
        _msaaColor = 0;
        _msaaDepth = 0;
        _msaaReady = false;
    }

    private void RebuildGrid(float elev, float gridStep, float orbitDistance)
    {
        _gridFloats.Clear();
        var step = MathF.Max(0.05f, gridStep);
        var extent = CadDraft3DBoxGridExtent.Compute(orbitDistance, step);
        for (var x = -extent; x <= extent + 1e-4f; x += step)
        {
            var major = MathF.Abs(x % (step * 5f)) < step * 0.01f || MathF.Abs(x) < 1e-4f;
            AppendGridLine(new Vector3(x, elev, -extent), new Vector3(x, elev, extent), major);
        }

        for (var z = -extent; z <= extent + 1e-4f; z += step)
        {
            var major = MathF.Abs(z % (step * 5f)) < step * 0.01f || MathF.Abs(z) < 1e-4f;
            AppendGridLine(new Vector3(-extent, elev, z), new Vector3(extent, elev, z), major);
        }

        var level = MathF.Max(2f, step * 4f);
        AppendLevelLine(new Vector3(-level, elev, -level), new Vector3(level, elev, -level));
        AppendLevelLine(new Vector3(level, elev, -level), new Vector3(level, elev, level));
        AppendLevelLine(new Vector3(level, elev, level), new Vector3(-level, elev, level));
        AppendLevelLine(new Vector3(-level, elev, level), new Vector3(-level, elev, -level));

        _gridElev = elev;
        _gridStep = gridStep;
        _orbitDistance = orbitDistance;
        _gridVertexCount = _gridFloats.Count / 7;
        Upload(_gridVao, _gridVbo, _gridFloats);
    }

    private void AppendGridLine(Vector3 a, Vector3 b, bool major)
    {
        var alpha = major ? 110f / 255f : 70f / 255f;
        var r = major ? 140f / 255f : 120f / 255f;
        var g = major ? 170f / 255f : 150f / 255f;
        var bl = major ? 190f / 255f : 170f / 255f;
        AppendGridVertex(a, r, g, bl, alpha);
        AppendGridVertex(b, r, g, bl, alpha);
    }

    private void AppendLevelLine(Vector3 a, Vector3 b)
    {
        AppendGridVertex(a, 1f, 180f / 255f, 70f / 255f, 160f / 255f);
        AppendGridVertex(b, 1f, 180f / 255f, 70f / 255f, 160f / 255f);
    }

    private void AppendGridVertex(Vector3 p, float r, float g, float b, float a)
    {
        _gridFloats.Add(p.X);
        _gridFloats.Add(p.Y);
        _gridFloats.Add(p.Z);
        _gridFloats.Add(r);
        _gridFloats.Add(g);
        _gridFloats.Add(b);
        _gridFloats.Add(a);
    }

    private void BindMeshLayout(uint vao, uint vbo)
    {
        _gl.BindVertexArray(vao);
        _gl.BindArrayBuffer(vbo);
        const uint stride = 12 * sizeof(float);
        _gl.VertexAttribFloat(0, 3, stride, 0);
        _gl.VertexAttribFloat(1, 3, stride, 3 * sizeof(float));
        _gl.VertexAttribFloat(2, 4, stride, 6 * sizeof(float));
        _gl.VertexAttribFloat(3, 2, stride, 10 * sizeof(float));
    }

    private void Rebuild(
        CadDocument document,
        Func<CadEntity, bool> visible,
        float? clipY,
        bool fillCanvas,
        bool drawEdges,
        bool lightEdges,
        bool simpleLook)
    {
        _meshFloats.Clear();
        _lineFloats.Clear();
        _parts.Clear();
        _batches.Clear();
        var liveTextures = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var cache = _evaluator.Evaluate(document);
        var consumed = CadConsumedOperands.Collect(document);
        bool Shown(CadEntity entity) =>
            entity.Visible && visible(entity) && !consumed.Contains(entity.Id) && !CadMeshPreview.IsPreviewVolume(entity.Kind);
        var overlaysOnly = CadMeshPreview.ShowsOnlyOverlays(document, Shown);
        var showsLookOverlays = CadMeshPreview.ShowsLookOverlays(document);
        var hullCarriesLook = CadMeshPreview.HullCarriesLook(document);
        foreach (var entity in document.Entities)
        {
            if (!Shown(entity) || CadMeshPreview.SkipDefaultShade(document, entity, overlaysOnly, showsLookOverlays, hullCarriesLook))
                continue;
            if (!TryMesh(cache, entity, out var mesh) || mesh.TriangleCount == 0)
                continue;

            var minY = float.PositiveInfinity;
            foreach (var vertex in mesh.Vertices)
            {
                if (vertex.Y < minY)
                    minY = vertex.Y;
            }

            if (clipY is { } clip && CadMeshSectionClip.Crosses(mesh, clip))
                mesh = CadMeshSectionClip.ClipBelow(mesh, clip);
            else if (clipY is { } hideAbove && mesh.Vertices.Count > 0 && minY > hideAbove)
                continue;
            if (mesh.TriangleCount == 0)
                continue;

            float ar, ag, ab, alpha;
            if (simpleLook)
            {
                ar = 0.64f;
                ag = 0.72f;
                ab = 0.75f;
                alpha = 1f;
            }
            else
            {
                var finish = CadLook.Shade(document, entity, Vector3.UnitY);
                ReadAlbedo(finish.Albedo, out ar, out ag, out ab);
                alpha = System.Math.Clamp(finish.Alpha, 0f, 1f);
            }

            if (fillCanvas)
            {
                ar = 18f / 255f;
                ag = 22f / 255f;
                ab = 28f / 255f;
                alpha = 1f;
            }

            float[][]? uv = null;
            uint texture = 0;
            if (!fillCanvas && !simpleLook)
                TryBakeLook(document, entity, mesh, liveTextures, out uv, out texture);

            var start = _meshFloats.Count / 12;
            AppendMesh(mesh, uv, ar, ag, ab, alpha, _meshFloats);
            var count = _meshFloats.Count / 12 - start;
            if (count >= 3)
            {
                _parts.Add(new PartRange(entity.Id, start, count, ar, ag, ab, alpha, mesh, uv));
                _batches.Add(new DrawBatch(texture, start, count));
            }

            if (drawEdges)
                AppendEdges(mesh, lightEdges, _lineFloats);
        }

        DropUnusedTextures(liveTextures);
        _meshVertexCount = _meshFloats.Count / 12;
        _lineVertexCount = _lineFloats.Count / 7;
        Upload(_meshVao, _meshVbo, _meshFloats);
        Upload(_lineVao, _lineVbo, _lineFloats);
    }

    private void RebuildHighlight(Func<Guid, bool> selected, Guid? hoverId, Func<Guid, bool>? finding)
    {
        _highlightFloats.Clear();
        foreach (var part in _parts)
        {
            ColorMix(part, selected, hoverId, finding, out var r, out var g, out var b, out var mix);
            if (mix <= 0f)
                continue;
            AppendMesh(part.Mesh, part.Uv, r, g, b, System.Math.Max(part.Alpha, 0.85f), _highlightFloats);
        }

        _highlightVertexCount = _highlightFloats.Count / 12;
        Upload(_highlightVao, _highlightVbo, _highlightFloats);
    }

    private static void ColorMix(
        PartRange part,
        Func<Guid, bool> selected,
        Guid? hoverId,
        Func<Guid, bool>? finding,
        out float r,
        out float g,
        out float b,
        out float mix)
    {
        mix = 0f;
        r = part.R;
        g = part.G;
        b = part.B;
        if (finding?.Invoke(part.Id) == true)
        {
            Mix(part, 220f / 255f, 72f / 255f, 72f / 255f, 0.55f, out r, out g, out b);
            mix = 1f;
            return;
        }

        if (selected(part.Id))
        {
            Mix(part, 232f / 255f, 176f / 255f, 72f / 255f, 0.45f, out r, out g, out b);
            mix = 1f;
            return;
        }

        if (hoverId == part.Id)
        {
            Mix(part, 96f / 255f, 168f / 255f, 220f / 255f, 0.40f, out r, out g, out b);
            mix = 1f;
        }
    }

    private static void Mix(PartRange part, float hr, float hg, float hb, float amount, out float r, out float g, out float b)
    {
        r = part.R + (hr - part.R) * amount;
        g = part.G + (hg - part.G) * amount;
        b = part.B + (hb - part.B) * amount;
    }

    private static void AppendMesh(
        EditableMesh mesh,
        float[][]? uv,
        float r,
        float g,
        float b,
        float a,
        List<float> dest)
    {
        var verts = mesh.Vertices;
        var inds = mesh.Indices;
        for (var i = 0; i + 2 < inds.Count; i += 3)
        {
            var pa = verts[inds[i]];
            var pb = verts[inds[i + 1]];
            var pc = verts[inds[i + 2]];
            var normal = Vector3.Cross(pb - pa, pc - pa);
            if (normal.LengthSquared() < 1e-12f)
                continue;
            normal = Vector3.Normalize(normal);
            var ua = 0f;
            var va = 0f;
            var ub = 0f;
            var vb = 0f;
            var uc = 0f;
            var vc = 0f;
            if (uv is not null)
            {
                var ca = CadLookAtlas.CornerUv(uv, inds, verts, i);
                var cb = CadLookAtlas.CornerUv(uv, inds, verts, i + 1);
                var cc = CadLookAtlas.CornerUv(uv, inds, verts, i + 2);
                ua = ca[0];
                va = ca[1];
                ub = cb[0];
                vb = cb[1];
                uc = cc[0];
                vc = cc[1];
            }

            AppendVertex(dest, pa, normal, r, g, b, a, ua, va);
            AppendVertex(dest, pb, normal, r, g, b, a, ub, vb);
            AppendVertex(dest, pc, normal, r, g, b, a, uc, vc);
        }
    }

    private static void AppendVertex(
        List<float> dest,
        Vector3 p,
        Vector3 n,
        float r,
        float g,
        float b,
        float a,
        float u,
        float v)
    {
        dest.Add(p.X);
        dest.Add(p.Y);
        dest.Add(p.Z);
        dest.Add(n.X);
        dest.Add(n.Y);
        dest.Add(n.Z);
        dest.Add(r);
        dest.Add(g);
        dest.Add(b);
        dest.Add(a);
        dest.Add(u);
        dest.Add(v);
    }

    private void DrawMeshBatches(uint vao, bool simple)
    {
        _gl.BindVertexArray(vao);
        _gl.ActiveTexture0();
        foreach (var batch in _batches)
        {
            if (!simple && batch.Texture != 0)
            {
                _gl.BindTexture2D(batch.Texture);
                _gl.Uniform1(_uUseAtlas, 1f);
            }
            else
            {
                _gl.BindTexture2D(0);
                _gl.Uniform1(_uUseAtlas, 0f);
            }

            _gl.DrawTriangles(batch.First, batch.Count);
        }
    }

    private void TryBakeLook(
        CadDocument document,
        CadEntity entity,
        EditableMesh mesh,
        HashSet<string> liveTextures,
        out float[][]? uv,
        out uint texture)
    {
        uv = null;
        texture = 0;
        var vertices = mesh.Vertices as Vector3[] ?? [.. mesh.Vertices];
        var indices = mesh.Indices as int[] ?? [.. mesh.Indices];
        if (vertices.Length == 0 || indices.Length == 0)
            return;
        if (!CadLookAtlas.TryBake(document, vertices, indices, entity, out var path, out var baked))
            return;
        liveTextures.Add(path);
        if (!_textures.TryGetValue(path, out texture))
        {
            using var decoded = SKBitmap.Decode(path);
            if (decoded is null)
                return;
            using var rgba = decoded.Copy(SKColorType.Rgba8888);
            if (rgba is null)
                return;
            texture = _gl.GenTexture();
            _gl.BindTexture2D(texture);
            _gl.TexImageRgba(rgba.Width, rgba.Height, PackedRgba(rgba));
            _textures[path] = texture;
        }

        uv = baked;
    }

    private void ReleaseTextures()
    {
        foreach (var texture in _textures.Values)
            _gl.DeleteTexture(texture);
        _textures.Clear();
    }

    private void DropUnusedTextures(HashSet<string> liveTextures)
    {
        if (_textures.Count == 0)
            return;
        var stale = _textures.Keys.Where(path => !liveTextures.Contains(path)).ToArray();
        foreach (var path in stale)
        {
            _gl.DeleteTexture(_textures[path]);
            _textures.Remove(path);
        }
    }

    private static byte[] PackedRgba(SKBitmap rgba)
    {
        var packed = new byte[rgba.Width * rgba.Height * 4];
        var src = rgba.GetPixelSpan();
        var stride = rgba.Width * 4;
        if (rgba.RowBytes == stride)
        {
            src[..packed.Length].CopyTo(packed);
            return packed;
        }

        for (var y = 0; y < rgba.Height; y++)
            src.Slice(y * rgba.RowBytes, stride).CopyTo(packed.AsSpan(y * stride));
        return packed;
    }

    private static void AppendEdges(EditableMesh mesh, bool lightEdges, List<float> dest)
    {
        var edges = new Dictionary<EdgeKey, EdgeAccum>();
        var verts = mesh.Vertices;
        var inds = mesh.Indices;
        for (var i = 0; i + 2 < inds.Count; i += 3)
        {
            var a = verts[inds[i]];
            var b = verts[inds[i + 1]];
            var c = verts[inds[i + 2]];
            var normal = Vector3.Cross(b - a, c - a);
            if (normal.LengthSquared() < 1e-12f)
                continue;
            normal = Vector3.Normalize(normal);
            AddEdge(edges, a, b, normal);
            AddEdge(edges, b, c, normal);
            AddEdge(edges, c, a, normal);
        }

        var cr = lightEdges ? 0.82f : 0.18f;
        var cg = lightEdges ? 0.86f : 0.22f;
        var cb = lightEdges ? 0.90f : 0.26f;
        foreach (var edge in edges.Values)
        {
            if (edge.Count > 1 && Vector3.Dot(edge.NormalA, edge.NormalB) > 0.906f)
                continue;
            dest.Add(edge.A.X);
            dest.Add(edge.A.Y);
            dest.Add(edge.A.Z);
            dest.Add(cr);
            dest.Add(cg);
            dest.Add(cb);
            dest.Add(1f);
            dest.Add(edge.B.X);
            dest.Add(edge.B.Y);
            dest.Add(edge.B.Z);
            dest.Add(cr);
            dest.Add(cg);
            dest.Add(cb);
            dest.Add(1f);
        }
    }

    private static void AddEdge(Dictionary<EdgeKey, EdgeAccum> edges, Vector3 a, Vector3 b, Vector3 normal)
    {
        var key = EdgeKey.Create(a, b);
        if (!edges.TryGetValue(key, out var edge))
        {
            edges[key] = new EdgeAccum(a, b, normal);
            return;
        }

        edge.Count++;
        edge.NormalB = normal;
        edges[key] = edge;
    }

    private void Upload(uint vao, uint vbo, List<float> values)
    {
        _gl.BindVertexArray(vao);
        _gl.BindArrayBuffer(vbo);
        _gl.BufferFloats(values.Count == 0 ? [] : [.. values]);
    }

    private static bool TryMesh(CadEvaluationCache cache, CadEntity entity, out EditableMesh mesh)
    {
        if (cache.ModeledMeshes.TryGetValue(entity.Id, out mesh!))
            return true;
        if (cache.CadMeshes.TryGetValue(entity.Id, out mesh!))
            return true;
        mesh = CadEntityTessellator.TryTessellate(entity)!;
        return mesh is not null;
    }

    private static void ReadAlbedo(float[]? albedo, out float r, out float g, out float b)
    {
        if (albedo is not { Length: >= 3 })
        {
            r = 0.64f;
            g = 0.72f;
            b = 0.75f;
            return;
        }

        var scale = albedo[0] > 1f || albedo[1] > 1f || albedo[2] > 1f ? 1f / 255f : 1f;
        r = System.Math.Clamp(albedo[0] * scale, 0f, 1f);
        g = System.Math.Clamp(albedo[1] * scale, 0f, 1f);
        b = System.Math.Clamp(albedo[2] * scale, 0f, 1f);
    }

    private static int VisibilityStamp(CadDocument document, Func<CadEntity, bool> shown)
    {
        var hash = new HashCode();
        foreach (var entity in document.Entities)
        {
            hash.Add(entity.Id);
            hash.Add(shown(entity));
            hash.Add(entity.Visible);
        }

        return hash.ToHashCode();
    }

    private static int SelectionStamp(
        CadDocument document,
        Func<Guid, bool> selected,
        Guid? hoverId,
        Func<Guid, bool>? finding)
    {
        var hash = new HashCode();
        hash.Add(hoverId);
        foreach (var entity in document.Entities)
        {
            if (selected(entity.Id) || finding?.Invoke(entity.Id) == true)
                hash.Add(entity.Id);
        }

        return hash.ToHashCode();
    }

    private readonly record struct PartRange(
        Guid Id,
        int Start,
        int Count,
        float R,
        float G,
        float B,
        float Alpha,
        EditableMesh Mesh,
        float[][]? Uv);

    private readonly record struct DrawBatch(uint Texture, int First, int Count);

    private readonly record struct EdgeKey(long Ax, long Ay, long Az, long Bx, long By, long Bz)
    {
        public static EdgeKey Create(Vector3 a, Vector3 b)
        {
            var ak = Pack(a);
            var bk = Pack(b);
            return Less(ak, bk)
                ? new EdgeKey(ak.X, ak.Y, ak.Z, bk.X, bk.Y, bk.Z)
                : new EdgeKey(bk.X, bk.Y, bk.Z, ak.X, ak.Y, ak.Z);
        }

        private static (long X, long Y, long Z) Pack(Vector3 p) =>
            ((long)MathF.Round(p.X * 10000f), (long)MathF.Round(p.Y * 10000f), (long)MathF.Round(p.Z * 10000f));

        private static bool Less((long X, long Y, long Z) a, (long X, long Y, long Z) b) =>
            a.X < b.X || (a.X == b.X && (a.Y < b.Y || (a.Y == b.Y && a.Z < b.Z)));
    }

    private struct EdgeAccum
    {
        public EdgeAccum(Vector3 a, Vector3 b, Vector3 normal)
        {
            A = a;
            B = b;
            NormalA = normal;
            NormalB = normal;
            Count = 1;
        }

        public Vector3 A;
        public Vector3 B;
        public Vector3 NormalA;
        public Vector3 NormalB;
        public int Count;
    }
}
