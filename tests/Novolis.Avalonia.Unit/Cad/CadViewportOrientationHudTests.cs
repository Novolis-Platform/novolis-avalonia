using System.Numerics;
using Avalonia;
using Novolis.Avalonia.Cad.Ui;
using Novolis.Simulation.View;

namespace Novolis.Avalonia.Unit.Cad;

public sealed class CadViewportOrientationHudTests
{
    [Test]
    public async Task Draft3DCaption_NamesStandardViews()
    {
        await Assert.That(CadViewportOrientationHud.Draft3DCaption(0f, 1.45f)).IsEqualTo("Top");
        await Assert.That(CadViewportOrientationHud.Draft3DCaption(0f, -1.45f)).IsEqualTo("Bottom");
        await Assert.That(CadViewportOrientationHud.Draft3DCaption(0f, 0f)).IsEqualTo("Front");
        await Assert.That(CadViewportOrientationHud.Draft3DCaption(MathF.PI, 0f)).IsEqualTo("Back");
        await Assert.That(CadViewportOrientationHud.Draft3DCaption(MathF.PI * 0.5f, 0f)).IsEqualTo("Right");
        await Assert.That(CadViewportOrientationHud.Draft3DCaption(-MathF.PI * 0.5f, 0f)).IsEqualTo("Left");
        await Assert.That(CadViewportOrientationHud.Draft3DCaption(0.85f, 0.48f)).IsEqualTo("Iso");
    }

    [Test]
    public async Task Draft3DCaption_WrapsYaw_AndMarksUserViews()
    {
        await Assert.That(CadViewportOrientationHud.Draft3DCaption(MathF.PI * 2f, 0f)).IsEqualTo("Front");
        var user = CadViewportOrientationHud.Draft3DCaption(0.4f, 0.2f);
        await Assert.That(user.StartsWith("User", StringComparison.Ordinal)).IsTrue();
        await Assert.That(user.Contains('°')).IsTrue();
    }

    [Test]
    public async Task PlanCaption_StatesXzAndYUp()
    {
        await Assert.That(CadViewportOrientationHud.PlanCaption).IsEqualTo("Plan  ·  XZ  ·  +Y up");
    }

    [Test]
    public async Task FrontView_ProjectsXRightAndYUp()
    {
        var orbit = new OrbitCameraRig
        {
            Yaw = 0f,
            Pitch = 0f,
            Distance = 12f,
            Target = Vector3.Zero,
            FieldOfViewDegrees = 52f,
        };
        var size = new Size(400, 300);
        var eye = orbit.BuildEyePosition();
        var view = CadDraft3DProjection.CreateLookAt(eye, orbit.Target, Vector3.UnitY);
        var proj = Matrix4x4.CreatePerspectiveFieldOfView(
            orbit.FieldOfViewDegrees * (MathF.PI / 180f),
            (float)(size.Width / size.Height),
            0.05f,
            2000f);
        var vp = view * proj;

        await Assert.That(CadDraft3DProjection.TryProject(vp, size, Vector3.Zero, out var origin)).IsTrue();
        await Assert.That(CadDraft3DProjection.TryProject(vp, size, Vector3.UnitX, out var x)).IsTrue();
        await Assert.That(CadDraft3DProjection.TryProject(vp, size, Vector3.UnitY, out var y)).IsTrue();
        await Assert.That(System.Math.Abs(x.X - origin.X)).IsGreaterThan(4);
        await Assert.That(System.Math.Abs(x.Y - origin.Y)).IsLessThan(2);
        await Assert.That(y.Y).IsLessThan(origin.Y);
    }
}
