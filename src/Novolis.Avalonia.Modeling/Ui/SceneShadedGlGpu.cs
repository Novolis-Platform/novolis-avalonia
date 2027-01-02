using System.Numerics;
using System.Runtime.InteropServices;
using Avalonia.OpenGL;
using Novolis.Avalonia.Modeling.Services;
using Novolis.Avalonia.Modeling.Session;
using Novolis.Silk;
using Novolis.Modeling;

namespace Novolis.Avalonia.Modeling.Ui;

sealed class SceneShadedGlGpu : ISceneShadedGlGpu
{
    private const int MaxLights = 8;

    private const string MeshVs = """
        #version 330 core
        layout(location = 0) in vec3 aPos;
        layout(location = 1) in vec3 aNormal;
        layout(location = 2) in vec4 aColor;
        uniform mat4 uMvp;
        uniform mat4 uModel;
        out vec3 vWorldPos;
        out vec3 vNormal;
        out vec4 vColor;
        void main() {
            vec4 world = uModel * vec4(aPos, 1.0);
            vWorldPos = world.xyz;
            vNormal = mat3(uModel) * aNormal;
            vColor = aColor;
            gl_Position = uMvp * vec4(aPos, 1.0);
        }
        """;

    private const string MeshFs = """
        #version 330 core
        in vec3 vWorldPos;
        in vec3 vNormal;
        in vec4 vColor;
        out vec4 FragColor;
        uniform vec3 uAmbient;
        uniform float uExposure;
        uniform vec3 uEye;
        uniform int uLightCount;
        uniform vec3 uLightPos[8];
        uniform vec3 uLightColor[8];
        uniform float uLightIntensity[8];
        uniform float uLightDirectional[8];
        void main() {
            vec3 n = normalize(vNormal);
            if (!gl_FrontFacing) n = -n;
            vec3 lit = uAmbient;
            for (int i = 0; i < uLightCount; i++) {
                vec3 L;
                float atten = 1.0;
                if (uLightDirectional[i] > 0.5) {
                    L = normalize(-uLightPos[i]);
                } else {
                    vec3 toL = uLightPos[i] - vWorldPos;
                    float dist = max(length(toL), 0.001);
                    L = toL / dist;
                    atten = 1.0 / (1.0 + 0.09 * dist + 0.032 * dist * dist);
                }
                float ndl = max(dot(n, L), 0.0);
                float spec = pow(max(dot(reflect(-L, n), normalize(uEye - vWorldPos)), 0.0), 32.0) * 0.25;
                lit += uLightColor[i] * uLightIntensity[i] * atten * (ndl + spec);
            }
            vec3 rgb = vColor.rgb * lit * uExposure;
            FragColor = vec4(clamp(rgb, 0.0, 1.0), vColor.a);
        }
        """;

    private const string WireVs = """
        #version 330 core
        layout(location = 0) in vec3 aPos;
        layout(location = 1) in vec3 aColor;
        uniform mat4 uMvp;
        out vec3 vColor;
        void main() {
            vColor = aColor;
            gl_Position = uMvp * vec4(aPos, 1.0);
        }
        """;

    private const string WireFs = """
        #version 330 core
        in vec3 vColor;
        out vec4 FragColor;
        void main() { FragColor = vec4(vColor, 0.55); }
        """;

    private const string GizmoFs = """
        #version 330 core
        in vec3 vColor;
        out vec4 FragColor;
        void main() { FragColor = vec4(vColor, 1.0); }
        """;

    private const string SkyVs = """
        #version 330 core
        out vec2 vNdc;
        void main() {
            vec2 p = vec2(gl_VertexID == 1 ? 3.0 : -1.0, gl_VertexID == 2 ? 3.0 : -1.0);
            vNdc = p;
            gl_Position = vec4(p, 0.999, 1.0);
        }
        """;

    private const string SkyFs = """
        #version 330 core
        in vec2 vNdc;
        uniform sampler2D uSky;
        uniform vec3 uForward;
        uniform vec3 uRight;
        uniform vec3 uUp;
        uniform float uTanX;
        uniform float uTanY;
        out vec4 FragColor;
        void main() {
            vec3 ray = normalize(uForward + uRight * vNdc.x * uTanX + uUp * vNdc.y * uTanY);
            float u = atan(ray.z, ray.x) / 6.2831853 + 0.5;
            float v = asin(clamp(ray.y, -1.0, 1.0)) / 3.14159265 + 0.5;
            FragColor = vec4(texture(uSky, vec2(u, v)).rgb, 1.0);
        }
        """;

    private const string ParticleVs = """
        #version 330 core
        layout(location = 0) in vec3 aPos;
        layout(location = 1) in vec4 aColor;
        layout(location = 2) in vec2 aUv;
        uniform mat4 uMvp;
        out vec4 vColor;
        out vec2 vUv;
        void main() {
            vColor = aColor;
            vUv = aUv;
            gl_Position = uMvp * vec4(aPos, 1.0);
        }
        """;

    private const string ParticleFs = """
        #version 330 core
        in vec4 vColor;
        in vec2 vUv;
        out vec4 FragColor;
        void main() {
            float r = length(vUv);
            float glow = smoothstep(1.0, 0.12, r);
            FragColor = vec4(vColor.rgb, vColor.a * glow);
        }
        """;

    private readonly GlCommands _gl;
    private readonly uint _meshProgram;
    private readonly uint _wireProgram;
    private readonly uint _gizmoProgram;
    private readonly uint _skyProgram;
    private readonly uint _skyVao;
    private readonly uint _particleProgram;
    private readonly uint _particleVao;
    private readonly uint _particleVbo;
    private readonly int _uMvpParticle;
    private readonly List<float> _particleFloats = new(4096);
    private readonly List<SceneParticle> _particles = [];
    private uint _skyTexture;
    private string? _skyKey;
    private readonly int _uSkyForward;
    private readonly int _uSkyRight;
    private readonly int _uSkyUp;
    private readonly int _uSkyTanX;
    private readonly int _uSkyTanY;
    private readonly uint _wireVao;
    private readonly uint _wireVbo;
    private readonly uint _gizmoVao;
    private readonly uint _gizmoVbo;
    private readonly int _uMvpMesh;
    private readonly int _uModelMesh;
    private readonly int _uAmbient;
    private readonly int _uExposure;
    private readonly int _uEye;
    private readonly int _uLightCount;
    private readonly int _uMvpWire;
    private readonly int _uMvpGizmo;
    private readonly int[] _uLightPosLoc = new int[MaxLights];
    private readonly int[] _uLightColorLoc = new int[MaxLights];
    private readonly int[] _uLightIntensityLoc = new int[MaxLights];
    private readonly int[] _uLightDirectionalLoc = new int[MaxLights];
    private readonly List<float> _wireFloats = new(8192);
    private readonly List<float> _gizmoFloats = new(64);
    private readonly List<WireSegment> _segments = new(4096);
    private readonly List<WireSegment> _gizmoSegments = new(16);
    private readonly List<MeshBatch> _batches = [];
    private int _wireVertexCount;
    private int _gizmoVertexCount;
    private int _wireMeshGeneration = -1;
    private int _wireWorldGeneration = -1;
    private int _batchMeshGeneration = -1;
    private IReadOnlyList<EvaluatedMesh>? _uploadMeshes;
    private int _uploadIndex;
    private int _uploadTriangle;
    private List<float>? _uploadFloats;
    public bool MeshUploadPending { get; private set; }
    private uint _msaaFbo;
    private uint _msaaColor;
    private uint _msaaDepth;
    private uint _resolveFbo;
    private uint _resolveColor;
    private uint _resolveDepth;
    private int _captureWidth;
    private int _captureHeight;
    private bool _disposed;

    public SceneShadedGlGpu(GlInterface glInterface)
    {
        _gl = GlCommands.FromProcAddress(glInterface.GetProcAddress);
        _meshProgram = _gl.CompileProgram(MeshVs, MeshFs);
        _wireProgram = _gl.CompileProgram(WireVs, WireFs);
        _gizmoProgram = _gl.CompileProgram(WireVs, GizmoFs);
        _skyProgram = _gl.CompileProgram(SkyVs, SkyFs);
        _uSkyForward = _gl.GetUniformLocation(_skyProgram, "uForward");
        _uSkyRight = _gl.GetUniformLocation(_skyProgram, "uRight");
        _uSkyUp = _gl.GetUniformLocation(_skyProgram, "uUp");
        _uSkyTanX = _gl.GetUniformLocation(_skyProgram, "uTanX");
        _uSkyTanY = _gl.GetUniformLocation(_skyProgram, "uTanY");
        _skyVao = _gl.GenVertexArray();
        _particleProgram = _gl.CompileProgram(ParticleVs, ParticleFs);
        _uMvpParticle = _gl.GetUniformLocation(_particleProgram, "uMvp");
        _particleVao = _gl.GenVertexArray();
        _particleVbo = _gl.GenBuffer();
        _gl.BindVertexArray(_particleVao);
        _gl.BindArrayBuffer(_particleVbo);
        const uint particleStride = 9 * sizeof(float);
        _gl.VertexAttribFloat(0, 3, particleStride, 0);
        _gl.VertexAttribFloat(1, 4, particleStride, 3 * sizeof(float));
        _gl.VertexAttribFloat(2, 2, particleStride, 7 * sizeof(float));
        _uMvpMesh = _gl.GetUniformLocation(_meshProgram, "uMvp");
        _uModelMesh = _gl.GetUniformLocation(_meshProgram, "uModel");
        _uAmbient = _gl.GetUniformLocation(_meshProgram, "uAmbient");
        _uExposure = _gl.GetUniformLocation(_meshProgram, "uExposure");
        _uEye = _gl.GetUniformLocation(_meshProgram, "uEye");
        _uLightCount = _gl.GetUniformLocation(_meshProgram, "uLightCount");
        for (var i = 0; i < MaxLights; i++)
        {
            _uLightPosLoc[i] = _gl.GetUniformLocation(_meshProgram, $"uLightPos[{i}]");
            _uLightColorLoc[i] = _gl.GetUniformLocation(_meshProgram, $"uLightColor[{i}]");
            _uLightIntensityLoc[i] = _gl.GetUniformLocation(_meshProgram, $"uLightIntensity[{i}]");
            _uLightDirectionalLoc[i] = _gl.GetUniformLocation(_meshProgram, $"uLightDirectional[{i}]");
        }

        _uMvpWire = _gl.GetUniformLocation(_wireProgram, "uMvp");
        _uMvpGizmo = _gl.GetUniformLocation(_gizmoProgram, "uMvp");

        _wireVao = _gl.GenVertexArray();
        _wireVbo = _gl.GenBuffer();
        _gl.BindVertexArray(_wireVao);
        _gl.BindArrayBuffer(_wireVbo);
        const uint wireStride = 6 * sizeof(float);
        _gl.VertexAttribFloat(0, 3, wireStride, 0);
        _gl.VertexAttribFloat(1, 3, wireStride, 3 * sizeof(float));

        _gizmoVao = _gl.GenVertexArray();
        _gizmoVbo = _gl.GenBuffer();
        _gl.BindVertexArray(_gizmoVao);
        _gl.BindArrayBuffer(_gizmoVbo);
        _gl.VertexAttribFloat(0, 3, wireStride, 0);
        _gl.VertexAttribFloat(1, 3, wireStride, 3 * sizeof(float));

        _gl.BindVertexArray(0);
    }

    public void Render(
        SceneSessionService session,
        SceneViewportCamera camera,
        SceneRenderSettings settings,
        int framebuffer,
        int w,
        int h,
        bool rebuildMesh)
    {
        _gl.BindFramebuffer(framebuffer);
        _gl.Viewport(w, h);
        _gl.EnableDepthLequal();
        _gl.SetCullFace(!settings.TwoSided);

        var clear = settings.ClearColor;
        _gl.ClearColorDepth(clear.X, clear.Y, clear.Z, 1f);

        camera.SyncActiveCamera();
        var eye = camera.Orbit.BuildEyePosition();
        var mvp = camera.BuildViewProjection(w / (float)h);
        DrawSkybox(settings, camera, eye, w, h);

        if (rebuildMesh || _batchMeshGeneration != session.Evaluator.MeshGeneration)
        {
            BeginMeshUpload(session);
            _batchMeshGeneration = session.Evaluator.MeshGeneration;
        }

        if (MeshUploadPending)
            UploadMeshSlice(session, settings.BaseColor, budget: 80_000);

        DrawBatches(session, settings, mvp, eye, glass: false);
        DrawBatches(session, settings, mvp, eye, glass: true);
        DrawParticles(session, camera, mvp, eye);

        if (settings.WireOverlay)
        {
            var wireRebuild = rebuildMesh
                || _wireVertexCount == 0
                || session.Evaluator.MeshGeneration != _wireMeshGeneration
                || session.Evaluator.WorldGeneration != _wireWorldGeneration;
            if (wireRebuild)
            {
                RebuildWire(session);
                _wireMeshGeneration = session.Evaluator.MeshGeneration;
                _wireWorldGeneration = session.Evaluator.WorldGeneration;
            }

            if (_wireVertexCount >= 2)
            {
                _gl.EnableBlend();
                _gl.UseProgram(_wireProgram);
                _gl.UniformMatrix4(_uMvpWire, mvp);
                _gl.BindVertexArray(_wireVao);
                _gl.DrawLines(_wireVertexCount);
                _gl.DisableBlend();
            }
        }

        if (settings.ShowEditorGizmos)
            DrawGizmo(session, camera, mvp);
    }

    public void ReadRgba(Span<byte> rgba, int w, int h)
    {
        if (rgba.Length < w * h * 4)
            throw new ArgumentException("RGBA buffer too small.", nameof(rgba));
        _gl.ReadRgba(rgba, w, h);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ClearBatches();
        _gl.DeleteBuffer(_wireVbo);
        _gl.DeleteVertexArray(_wireVao);
        _gl.DeleteBuffer(_gizmoVbo);
        _gl.DeleteVertexArray(_gizmoVao);
        _gl.DeleteProgram(_meshProgram);
        _gl.DeleteProgram(_wireProgram);
        _gl.DeleteProgram(_gizmoProgram);
        _gl.DeleteProgram(_skyProgram);
        _gl.DeleteVertexArray(_skyVao);
        _gl.DeleteProgram(_particleProgram);
        _gl.DeleteBuffer(_particleVbo);
        _gl.DeleteVertexArray(_particleVao);
        if (_skyTexture != 0)
            _gl.DeleteTexture(_skyTexture);
        ReleaseCaptureTargets();
    }

    public byte[] CaptureRgba(
        SceneSessionService session,
        SceneViewportCamera camera,
        SceneRenderSettings settings,
        int w,
        int h,
        bool rebuildMesh)
    {
        EnsureCaptureTargets(w, h);
        Render(session, camera, settings, (int)_msaaFbo, w, h, rebuildMesh);
        while (MeshUploadPending)
            UploadMeshSlice(session, settings.BaseColor, 250_000);
        Render(session, camera, settings, (int)_msaaFbo, w, h, rebuildMesh: false);
        _gl.BlitFramebuffer((int)_msaaFbo, (int)_resolveFbo, w, h);
        _gl.BindFramebuffer((int)_resolveFbo);
        var rgba = new byte[w * h * 4];
        _gl.ReadRgba(rgba, w, h);
        var flipped = new byte[rgba.Length];
        var stride = w * 4;
        for (var y = 0; y < h; y++)
            Buffer.BlockCopy(rgba, y * stride, flipped, (h - 1 - y) * stride, stride);
        return flipped;
    }

    void EnsureCaptureTargets(int width, int height)
    {
        if (_msaaFbo != 0 && _captureWidth == width && _captureHeight == height)
            return;
        ReleaseCaptureTargets();
        _captureWidth = width;
        _captureHeight = height;

        _msaaColor = _gl.GenRenderbuffer();
        _msaaDepth = _gl.GenRenderbuffer();
        _gl.BindRenderbuffer(_msaaColor);
        _gl.RenderbufferStorageMultisampleColor(4, width, height);
        _gl.BindRenderbuffer(_msaaDepth);
        _gl.RenderbufferStorageMultisampleDepth(4, width, height);
        _msaaFbo = _gl.GenFramebuffer();
        _gl.BindFramebuffer((int)_msaaFbo);
        _gl.FramebufferColorRenderbuffer(_msaaColor);
        _gl.FramebufferDepthRenderbuffer(_msaaDepth);
        if (!_gl.FramebufferComplete())
            throw new InvalidOperationException($"Shaded capture MSAA target incomplete at {width}x{height}.");

        _resolveColor = _gl.GenRenderbuffer();
        _resolveDepth = _gl.GenRenderbuffer();
        _gl.BindRenderbuffer(_resolveColor);
        _gl.RenderbufferStorageColor(width, height);
        _gl.BindRenderbuffer(_resolveDepth);
        _gl.RenderbufferStorageDepth(width, height);
        _resolveFbo = _gl.GenFramebuffer();
        _gl.BindFramebuffer((int)_resolveFbo);
        _gl.FramebufferColorRenderbuffer(_resolveColor);
        _gl.FramebufferDepthRenderbuffer(_resolveDepth);
        if (!_gl.FramebufferComplete())
            throw new InvalidOperationException($"Shaded capture resolve target incomplete at {width}x{height}.");
        _gl.BindFramebuffer(0);
    }

    void ReleaseCaptureTargets()
    {
        if (_msaaFbo != 0)
        {
            _gl.DeleteFramebuffer(_msaaFbo);
            _msaaFbo = 0;
        }

        if (_resolveFbo != 0)
        {
            _gl.DeleteFramebuffer(_resolveFbo);
            _resolveFbo = 0;
        }

        if (_msaaColor != 0)
        {
            _gl.DeleteRenderbuffer(_msaaColor);
            _msaaColor = 0;
        }

        if (_msaaDepth != 0)
        {
            _gl.DeleteRenderbuffer(_msaaDepth);
            _msaaDepth = 0;
        }

        if (_resolveColor != 0)
        {
            _gl.DeleteRenderbuffer(_resolveColor);
            _resolveColor = 0;
        }

        if (_resolveDepth != 0)
        {
            _gl.DeleteRenderbuffer(_resolveDepth);
            _resolveDepth = 0;
        }

        _captureWidth = 0;
        _captureHeight = 0;
    }

    private void UploadLights(SceneSessionService session, float lightScale)
    {
        Span<Vector3> pos = stackalloc Vector3[MaxLights];
        Span<Vector3> col = stackalloc Vector3[MaxLights];
        Span<float> inten = stackalloc float[MaxLights];
        Span<float> dir = stackalloc float[MaxLights];
        var count = 0;

        foreach (var ev in session.Evaluator.Cache.Lights)
        {
            if (count >= MaxLights) break;
            if (ev.Source is not LightNode light || !light.Enabled) continue;

            var color = new Vector3(
                light.Color.Length > 0 ? light.Color[0] : 1f,
                light.Color.Length > 1 ? light.Color[1] : 1f,
                light.Color.Length > 2 ? light.Color[2] : 1f);
            col[count] = color;
            inten[count] = System.Math.Max(0f, light.Intensity * lightScale);

            if (light.LightKind == LightKind.Infinite)
            {
                var forward = Vector3.TransformNormal(-Vector3.UnitZ, ev.WorldMatrix);
                if (forward.LengthSquared() < 1e-8f)
                    forward = -Vector3.UnitY;
                else
                    forward = Vector3.Normalize(forward);
                pos[count] = forward;
                dir[count] = 1f;
            }
            else
            {
                pos[count] = ev.WorldPosition;
                dir[count] = 0f;
            }

            count++;
        }

        if (count == 0)
        {
            // Default studio key so empty Look still shades.
            pos[0] = Vector3.Normalize(new Vector3(-0.45f, -0.75f, -0.4f));
            col[0] = Vector3.One;
            inten[0] = 1.4f * lightScale;
            dir[0] = 1f;
            count = 1;
        }

        _gl.Uniform1(_uLightCount, count);
        for (var i = 0; i < count; i++)
        {
            _gl.Uniform3(_uLightPosLoc[i], pos[i].X, pos[i].Y, pos[i].Z);
            _gl.Uniform3(_uLightColorLoc[i], col[i].X, col[i].Y, col[i].Z);
            _gl.Uniform1(_uLightIntensityLoc[i], inten[i]);
            _gl.Uniform1(_uLightDirectionalLoc[i], dir[i]);
        }
    }

    private void DrawBatches(
        SceneSessionService session,
        SceneRenderSettings settings,
        Matrix4x4 viewProjection,
        Vector3 eye,
        bool glass)
    {
        var worlds = new Dictionary<Guid, Matrix4x4>();
        foreach (var mesh in session.Evaluator.Cache.EvaluatedMeshes)
            worlds[mesh.SourceId] = mesh.World;

        var drew = false;
        foreach (var batch in _batches)
        {
            if (batch.Glass != glass || batch.VertexCount < 3)
                continue;
            if (!drew)
            {
                if (glass)
                {
                    _gl.EnableBlend();
                    _gl.SetDepthMask(false);
                }

                _gl.UseProgram(_meshProgram);
                var amb = settings.EffectiveAmbient;
                _gl.Uniform3(_uAmbient, amb.X, amb.Y, amb.Z);
                _gl.Uniform1(_uExposure, settings.Exposure);
                _gl.Uniform3(_uEye, eye.X, eye.Y, eye.Z);
                UploadLights(session, settings.LightScale);
                drew = true;
            }

            var world = worlds.TryGetValue(batch.SourceId, out var found) ? found : Matrix4x4.Identity;
            _gl.UniformMatrix4(_uModelMesh, world);
            _gl.UniformMatrix4(_uMvpMesh, world * viewProjection);
            _gl.BindVertexArray(batch.Vao);
            _gl.DrawTriangles(batch.VertexCount);
        }

        if (drew && glass)
        {
            _gl.SetDepthMask(true);
            _gl.DisableBlend();
        }
    }

    private void BeginMeshUpload(SceneSessionService session)
    {
        ClearBatches();
        _uploadMeshes = session.Evaluator.Cache.EvaluatedMeshes;
        _uploadIndex = 0;
        _uploadTriangle = 0;
        _uploadFloats = null;
        MeshUploadPending = _uploadMeshes.Count > 0;
    }

    private void UploadMeshSlice(SceneSessionService session, Vector3 baseColor, int budget)
    {
        if (_uploadMeshes is null)
        {
            MeshUploadPending = false;
            return;
        }

        var uploaded = 0;
        while (_uploadIndex < _uploadMeshes.Count && uploaded < budget)
        {
            var mesh = _uploadMeshes[_uploadIndex];
            uploaded += UploadMesh(session, mesh, baseColor, budget - uploaded);
            if (_uploadTriangle == 0)
                _uploadIndex++;
        }

        MeshUploadPending = _uploadIndex < _uploadMeshes.Count;
    }

    private int UploadMesh(SceneSessionService session, EvaluatedMesh mesh, Vector3 baseColor, int budget)
    {
        var color = ResolveColor(session, mesh.SourceId, baseColor);
        var verts = mesh.Vertices;
        var idx = mesh.Indices;
        _uploadFloats ??= new List<float>(System.Math.Min(idx.Length * 10, budget * 10));
        var start = _uploadTriangle;
        var end = System.Math.Min(idx.Length - (idx.Length % 3), start + budget * 3);
        for (var t = start; t + 2 < end; t += 3)
        {
            var i0 = idx[t];
            var i1 = idx[t + 1];
            var i2 = idx[t + 2];
            if ((uint)i0 >= (uint)verts.Length || (uint)i1 >= (uint)verts.Length || (uint)i2 >= (uint)verts.Length)
                continue;

            var a = verts[i0];
            var b = verts[i1];
            var c = verts[i2];
            var n = Vector3.Cross(b - a, c - a);
            if (n.LengthSquared() > 1e-12f)
                n = Vector3.Normalize(n);
            else
                n = Vector3.UnitY;

            PushVert(_uploadFloats, a, n, color);
            PushVert(_uploadFloats, b, n, color);
            PushVert(_uploadFloats, c, n, color);
        }

        _uploadTriangle = end;
        var finished = _uploadTriangle >= idx.Length - (idx.Length % 3);
        if (!finished)
            return end - start;

        var count = _uploadFloats.Count / 10;
        if (count >= 3)
        {
            var vao = _gl.GenVertexArray();
            var vbo = _gl.GenBuffer();
            _gl.BindVertexArray(vao);
            _gl.BindArrayBuffer(vbo);
            const uint meshStride = 10 * sizeof(float);
            _gl.VertexAttribFloat(0, 3, meshStride, 0);
            _gl.VertexAttribFloat(1, 3, meshStride, 3 * sizeof(float));
            _gl.VertexAttribFloat(2, 4, meshStride, 6 * sizeof(float));
            Upload(vbo, CollectionsMarshal.AsSpan(_uploadFloats));
            _batches.Add(new MeshBatch(mesh.SourceId, vao, vbo, count, color.W < 0.999f));
            _gl.BindVertexArray(0);
        }

        _uploadFloats = null;
        _uploadTriangle = 0;
        return System.Math.Max(1, end - start);
    }

    private void ClearBatches()
    {
        foreach (var batch in _batches)
        {
            _gl.DeleteBuffer(batch.Vbo);
            _gl.DeleteVertexArray(batch.Vao);
        }

        _batches.Clear();
    }

    private readonly record struct MeshBatch(Guid SourceId, uint Vao, uint Vbo, int VertexCount, bool Glass);

    private void DrawGizmo(SceneSessionService session, SceneViewportCamera camera, System.Numerics.Matrix4x4 mvp)
    {
        _gizmoSegments.Clear();
        var length = SceneGizmo.AxisLength(session, camera);
        WireSceneLineBuilder.AppendSplines(_gizmoSegments, session);
        WireSceneLineBuilder.AppendSelectionAxes(_gizmoSegments, session, length, camera.GizmoAxis);
        _gizmoFloats.Clear();
        foreach (var seg in _gizmoSegments)
        {
            var r = seg.R / 255f;
            var g = seg.G / 255f;
            var b = seg.Blue / 255f;
            _gizmoFloats.Add(seg.A.X); _gizmoFloats.Add(seg.A.Y); _gizmoFloats.Add(seg.A.Z);
            _gizmoFloats.Add(r); _gizmoFloats.Add(g); _gizmoFloats.Add(b);
            _gizmoFloats.Add(seg.B.X); _gizmoFloats.Add(seg.B.Y); _gizmoFloats.Add(seg.B.Z);
            _gizmoFloats.Add(r); _gizmoFloats.Add(g); _gizmoFloats.Add(b);
        }

        _gizmoVertexCount = _gizmoFloats.Count / 6;
        if (_gizmoVertexCount < 2)
            return;

        Upload(_gizmoVbo, CollectionsMarshal.AsSpan(_gizmoFloats));
        _gl.DisableDepth();
        _gl.UseProgram(_gizmoProgram);
        _gl.UniformMatrix4(_uMvpGizmo, mvp);
        _gl.BindVertexArray(_gizmoVao);
        _gl.DrawLines(_gizmoVertexCount);
        _gl.EnableDepthLequal();
    }

    private void RebuildWire(SceneSessionService session)
    {
        WireSceneLineBuilder.Build(session, _segments, gridHalf: 0);
        _wireFloats.Clear();
        foreach (var seg in _segments)
        {
            var r = seg.R / 255f;
            var g = seg.G / 255f;
            var b = seg.Blue / 255f;
            _wireFloats.Add(seg.A.X); _wireFloats.Add(seg.A.Y); _wireFloats.Add(seg.A.Z);
            _wireFloats.Add(r); _wireFloats.Add(g); _wireFloats.Add(b);
            _wireFloats.Add(seg.B.X); _wireFloats.Add(seg.B.Y); _wireFloats.Add(seg.B.Z);
            _wireFloats.Add(r); _wireFloats.Add(g); _wireFloats.Add(b);
        }

        _wireVertexCount = _wireFloats.Count / 6;
        if (_wireVertexCount < 2)
            return;
        Upload(_wireVbo, CollectionsMarshal.AsSpan(_wireFloats));
    }

    private static void PushVert(List<float> dest, Vector3 p, Vector3 n, Vector4 c)
    {
        dest.Add(p.X); dest.Add(p.Y); dest.Add(p.Z);
        dest.Add(n.X); dest.Add(n.Y); dest.Add(n.Z);
        dest.Add(c.X); dest.Add(c.Y); dest.Add(c.Z); dest.Add(c.W);
    }

    private static Vector4 ResolveColor(SceneSessionService session, Guid sourceId, Vector3 fallback)
    {
        if (session.Document.Find(sourceId) is MeshNode mesh && mesh.MaterialId is { } mid
            && session.Document.Find(mid) is MaterialNode mat && mat.Color.Length >= 3)
        {
            var alpha = mat.Color.Length >= 4 ? mat.Color[3] : 1f;
            return new Vector4(mat.Color[0], mat.Color[1], mat.Color[2], alpha);
        }

        return new Vector4(fallback, 1f);
    }

    private void Upload(uint vbo, ReadOnlySpan<float> floats)
    {
        _gl.BindArrayBuffer(vbo);
        _gl.BufferFloats(floats);
    }

    private void DrawParticles(SceneSessionService session, SceneViewportCamera camera, Matrix4x4 mvp, Vector3 eye)
    {
        SceneParticleField.Evaluate(session.Document, session.Evaluator.Worlds, session.CurrentTime, _particles);
        if (_particles.Count == 0)
            return;

        var target = camera.Orbit.Target;
        var forward = Vector3.Normalize(target - eye);
        var right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitY));
        if (right.LengthSquared() < 1e-8f)
            right = Vector3.UnitX;
        var up = Vector3.Normalize(Vector3.Cross(right, forward));

        _particleFloats.Clear();
        foreach (var particle in _particles)
        {
            var rx = right * particle.Size;
            var uy = up * particle.Size;
            var c = particle.Color;
            var a = particle.Alpha;
            AddParticleVertex(particle.Position - rx - uy, c, a, -1f, -1f);
            AddParticleVertex(particle.Position + rx - uy, c, a, 1f, -1f);
            AddParticleVertex(particle.Position + rx + uy, c, a, 1f, 1f);
            AddParticleVertex(particle.Position - rx - uy, c, a, -1f, -1f);
            AddParticleVertex(particle.Position + rx + uy, c, a, 1f, 1f);
            AddParticleVertex(particle.Position - rx + uy, c, a, -1f, 1f);
        }

        _gl.EnableBlendAdditive();
        _gl.SetDepthMask(false);
        _gl.UseProgram(_particleProgram);
        _gl.UniformMatrix4(_uMvpParticle, mvp);
        _gl.BindVertexArray(_particleVao);
        Upload(_particleVbo, CollectionsMarshal.AsSpan(_particleFloats));
        _gl.DrawTriangles(_particleFloats.Count / 9);
        _gl.SetDepthMask(true);
        _gl.DisableBlend();
        _gl.BindVertexArray(0);
    }

    private void AddParticleVertex(Vector3 position, Vector3 color, float alpha, float u, float v)
    {
        _particleFloats.Add(position.X);
        _particleFloats.Add(position.Y);
        _particleFloats.Add(position.Z);
        _particleFloats.Add(color.X);
        _particleFloats.Add(color.Y);
        _particleFloats.Add(color.Z);
        _particleFloats.Add(alpha);
        _particleFloats.Add(u);
        _particleFloats.Add(v);
    }

    private void DrawSkybox(SceneRenderSettings settings, SceneViewportCamera camera, Vector3 eye, int w, int h)
    {
        if (string.IsNullOrWhiteSpace(settings.Skybox) || StageSkybox.IsStudio(settings.Skybox))
            return;
        if (!EnsureSkyTexture(settings.Skybox))
            return;

        var target = camera.Orbit.Target;
        var forward = Vector3.Normalize(target - eye);
        var right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitY));
        if (right.LengthSquared() < 1e-8f)
            right = Vector3.UnitX;
        var up = Vector3.Normalize(Vector3.Cross(right, forward));
        var tanY = MathF.Tan(camera.Orbit.FieldOfViewDegrees * (MathF.PI / 180f) * 0.5f);
        var tanX = tanY * (w / (float)System.Math.Max(1, h));

        _gl.DisableDepth();
        _gl.UseProgram(_skyProgram);
        _gl.ActiveTexture0();
        _gl.BindTexture2D(_skyTexture);
        _gl.Uniform3(_uSkyForward, forward.X, forward.Y, forward.Z);
        _gl.Uniform3(_uSkyRight, right.X, right.Y, right.Z);
        _gl.Uniform3(_uSkyUp, up.X, up.Y, up.Z);
        _gl.Uniform1(_uSkyTanX, tanX);
        _gl.Uniform1(_uSkyTanY, tanY);
        _gl.BindVertexArray(_skyVao);
        _gl.DrawTriangles(3);
        _gl.EnableDepthLequal();
    }

    private bool EnsureSkyTexture(string? skybox)
    {
        var key = skybox?.Trim() ?? "";
        if (_skyTexture != 0 && string.Equals(_skyKey, key, StringComparison.Ordinal))
            return true;

        byte[] rgba;
        int width;
        int height;
        if (StageSkybox.IsSpace(key))
        {
            width = 2048;
            height = 1024;
            rgba = StageSkybox.CreateSpace(width, height);
        }
        else if (StageSkybox.IsFile(key) && TryLoadSkyFile(key, out width, out height, out rgba))
        {
        }
        else
        {
            return false;
        }

        if (_skyTexture == 0)
            _skyTexture = _gl.GenTexture();
        _gl.BindTexture2D(_skyTexture);
        _gl.TexImageRgba(width, height, rgba, wrapRepeatS: true);
        _skyKey = key;
        return true;
    }

    private static bool TryLoadSkyFile(string path, out int width, out int height, out byte[] rgba)
    {
        width = 0;
        height = 0;
        rgba = [];
        try
        {
            using var bitmap = new global::Avalonia.Media.Imaging.Bitmap(path);
            width = bitmap.PixelSize.Width;
            height = bitmap.PixelSize.Height;
            if (width <= 0 || height <= 0)
                return false;
            var bgra = new byte[checked(width * height * 4)];
            var handle = GCHandle.Alloc(bgra, GCHandleType.Pinned);
            try
            {
                bitmap.CopyPixels(new global::Avalonia.PixelRect(bitmap.PixelSize), handle.AddrOfPinnedObject(), bgra.Length, width * 4);
            }
            finally
            {
                handle.Free();
            }

            rgba = new byte[bgra.Length];
            for (var i = 0; i < bgra.Length; i += 4)
            {
                rgba[i] = bgra[i + 2];
                rgba[i + 1] = bgra[i + 1];
                rgba[i + 2] = bgra[i];
                rgba[i + 3] = bgra[i + 3];
            }

            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}

