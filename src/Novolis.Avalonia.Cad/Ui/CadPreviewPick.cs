using System.Numerics;
using Avalonia;
using Novolis.Cad.Primitives;

namespace Novolis.Avalonia.Cad.Ui;

/// <summary>Public Draft 3D pick used by walkabout and hosts.</summary>
public static class CadPreviewPick
{
    private static readonly CadDraft3DPicker Picker = new();

    public static CadEntity? Hit(
        CadDocument document,
        Vector3 eye,
        Vector3 target,
        float fieldOfViewDegrees,
        Size size,
        Point screen,
        float? clipY = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        var view = CadDraft3DProjection.CreateLookAt(eye, target, Vector3.UnitY);
        var aspect = (float)(size.Width / System.Math.Max(1, size.Height));
        var proj = Matrix4x4.CreatePerspectiveFieldOfView(
            fieldOfViewDegrees * (MathF.PI / 180f),
            aspect,
            0.05f,
            2000f);
        return Picker.Hit(
            document,
            entity => entity.Visible,
            eye,
            target,
            fieldOfViewDegrees,
            size,
            screen,
            view * proj,
            pickPixels: 10f,
            clipY,
            includeVolumes: false);
    }
}
