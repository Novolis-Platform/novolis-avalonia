using System.Numerics;
using Novolis.Avalonia.Cad.Ui;
using Novolis.Cad.Primitives;
using Novolis.Simulation.View;

namespace Novolis.Avalonia.Unit.Cad;

public sealed class CadDraft3DFrameCameraTests
{
    [Test]
    public async Task DistanceFor_KeepsSmallFramesOutsideNearbyWalls()
    {
        var close = CadDraft3DFrameCamera.DistanceFor(0.05f, 0.02f, 500f);
        var ship = CadDraft3DFrameCamera.DistanceFor(60f, 0.02f, 500f);
        await Assert.That(close).IsGreaterThanOrEqualTo(CadDraft3DFrameCamera.MinContextDistance);
        await Assert.That(ship).IsEqualTo(60f * 2.6f);
    }

    [Test]
    public async Task UnstickFromThinSolids_TurnsAwayFromAWallContainingTheEye()
    {
        var document = new CadDocument { Name = "Wall" };
        document.Entities.Add(new CadEntity
        {
            Kind = "box",
            Name = "Wall",
            Center = [0f, 1.2f, 0f],
            HalfExtents = [2f, 1.2f, 0.08f],
        });
        var orbit = new OrbitCameraRig
        {
            Target = new Vector3(0f, 1.2f, 0f),
            Distance = 0.05f,
            MinDistance = 0.02f,
            MaxDistance = 500f,
            MinPitch = -1.45f,
            Yaw = 0f,
            Pitch = 0f,
        };

        await Assert.That(CadDraft3DFrameCamera.EyeInsideThinSolid(orbit.BuildEyePosition(), document, 0.2f)).IsTrue();
        CadDraft3DFrameCamera.UnstickFromThinSolids(orbit, document, framedRadius: 0.2f);
        await Assert.That(CadDraft3DFrameCamera.EyeInsideThinSolid(orbit.BuildEyePosition(), document, 0.2f)).IsFalse();
    }

    [Test]
    public async Task ClearView_MovesABlockedMatFrameOntoAVisibleSide()
    {
        var document = new CadDocument { Name = "Mats" };
        document.Entities.Add(new CadEntity
        {
            Kind = "box",
            Name = "Bulkhead",
            Center = [0f, 1.2f, 1f],
            HalfExtents = [3f, 1.2f, 0.08f],
        });
        var orbit = new OrbitCameraRig
        {
            Target = new Vector3(0f, 1.2f, 0f),
            Distance = 3.2f,
            MinDistance = 0.02f,
            MaxDistance = 500f,
            MinPitch = -1.45f,
            Yaw = 0f,
            Pitch = 0f,
        };

        CadDraft3DFrameCamera.UnstickFromThinSolids(orbit, document, framedRadius: 2.5f);
        await Assert.That(CadDraft3DFrameCamera.EyeInsideThinSolid(orbit.BuildEyePosition(), document, 2.5f)).IsFalse();
        await Assert.That(orbit.Distance).IsLessThan(20f);
        var eye = orbit.BuildEyePosition();
        await Assert.That(eye.Z).IsLessThan(0.9f);
    }

    [Test]
    public async Task UnstickWholeModelFrame_IgnoresHiddenWallAtCandidateEye()
    {
        var document = new CadDocument();
        document.Entities.Add(new CadEntity
        {
            Kind = "box", Center = [0f, 0f, 24f], HalfExtents = [2f, 2f, 0.1f],
        });
        document.Entities.Add(new CadEntity
        {
            Kind = "box", Center = [0f, 0f, -24f], HalfExtents = [2f, 2f, 0.1f], Visible = false,
        });
        var orbit = new OrbitCameraRig { Target = Vector3.Zero, Distance = 24f, Yaw = 0f, Pitch = 0f };
        await Assert.That(CadDraft3DFrameCamera.EyeInsideThinSolid(orbit.BuildEyePosition(), document, 10f)).IsTrue();

        CadDraft3DFrameCamera.UnstickFromThinSolids(orbit, document, framedRadius: 10f);

        await Assert.That(orbit.BuildEyePosition().Z).IsLessThan(-23f);
        await Assert.That(orbit.Distance).IsEqualTo(24f);
    }

    [Test]
    public async Task GridExtent_CoversAShipLongerThanTheOldFortyMetreCap()
    {
        var extent = CadDraft3DBoxGridExtent.Compute(orbitDistance: 80f, gridStep: 0.5f, modelHalfExtent: 63f);
        await Assert.That(extent).IsGreaterThan(40f);
        await Assert.That(extent).IsGreaterThanOrEqualTo(63f);
    }
}
