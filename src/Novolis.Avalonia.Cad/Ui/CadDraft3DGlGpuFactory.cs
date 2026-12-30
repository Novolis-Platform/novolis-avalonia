using Avalonia.OpenGL;

namespace Novolis.Avalonia.Cad.Ui;

/// <summary>Registers Silk Draft 3D GPU factory — loaded only when OpenGL init demands it.</summary>
internal static class CadDraft3DGlGpuFactory
{
    static CadDraft3DGlGpuFactory() =>
        CadDraft3DGlBootstrap.CreateImpl = static gl => new CadDraft3DGlGpu(gl);
}
