using Avalonia.OpenGL;

namespace Novolis.Avalonia.Cad.Ui;

/// <summary>Late-bound Silk GPU factory for Draft 3D (same load-order rules as Modeling).</summary>
internal static class CadDraft3DGlBootstrap
{
    internal static Func<GlInterface, CadDraft3DGlGpu>? CreateImpl;

    public static CadDraft3DGlGpu Create(GlInterface gl)
    {
        if (CreateImpl is null)
        {
            var type = Type.GetType("Novolis.Avalonia.Cad.Ui.CadDraft3DGlGpuFactory, Novolis.Avalonia.Cad", throwOnError: true)!;
            System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(type.TypeHandle);
            if (CreateImpl is null)
                throw new InvalidOperationException("CadDraft3DGlGpuFactory did not register.");
        }

        return CreateImpl(gl);
    }
}
