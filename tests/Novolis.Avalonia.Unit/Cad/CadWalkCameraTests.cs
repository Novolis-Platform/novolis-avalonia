using System.Numerics;
using Novolis.Avalonia.Cad.Services;
using Novolis.Cad.Query;

namespace Novolis.Avalonia.Unit.Cad;

public sealed class CadWalkCameraTests
{
    [Test]
    public async Task YawZero_LooksTowardNegativeZ()
    {
        var walk = new CadWalkCamera { Eye = Vector3.Zero, Yaw = 0f, Pitch = 0f };
        await Assert.That(walk.Forward.Z).IsLessThan(-0.99f);
        await Assert.That(MathF.Abs(walk.Forward.X)).IsLessThan(0.01f);
    }

    [Test]
    public async Task Place_StartsAtEyeHeightOutsideTheBounds()
    {
        var walk = new CadWalkCamera();
        walk.Place(new Vector3(-2f, 0f, -4f), new Vector3(2f, 6f, 4f), new Vector3(0f, 3f, 0f));
        await Assert.That(walk.Eye.Y).IsEqualTo(1.65f);
        await Assert.That(walk.Eye.Z).IsGreaterThan(4f);
        await Assert.That(walk.Forward.Z).IsLessThan(0f);
    }

    [Test]
    public async Task PlaceAtOrigin_StandsAtOneEightyAndLooksForward()
    {
        var walk = new CadWalkCamera();
        walk.PlaceAtOrigin();
        await Assert.That(walk.Eye.X).IsEqualTo(0f);
        await Assert.That(walk.Eye.Y).IsEqualTo(1.8f);
        await Assert.That(walk.Eye.Z).IsEqualTo(0f);
        await Assert.That(walk.Forward.Z).IsGreaterThan(0.99f);
        await Assert.That(MathF.Abs(walk.Forward.X)).IsLessThan(0.01f);
        await Assert.That(MathF.Abs(walk.Pitch)).IsLessThan(0.01f);
    }

    [Test]
    public async Task PlaceClear_LeavesABlockedOriginForAnOpenFloor()
    {
        var solids = new[]
        {
            Box("floor", new Vector3(0f, -0.05f, 0f), new Vector3(20f, 0.05f, 20f)),
            Box("wall-port", new Vector3(-0.4f, 1.5f, 0f), new Vector3(0.08f, 1.5f, 4f)),
            Box("wall-stbd", new Vector3(0.4f, 1.5f, 0f), new Vector3(0.08f, 1.5f, 4f)),
            Box("wall-fore", new Vector3(0f, 1.5f, 2.2f), new Vector3(0.5f, 1.5f, 0.08f)),
        };
        var walk = new CadWalkCamera();
        walk.PlaceClear(solids);
        await Assert.That(walk.Eye.Y).IsEqualTo(1.8f);
        await Assert.That(MathF.Abs(walk.Eye.X)).IsGreaterThan(1f);
        await Assert.That(walk.Forward.Z).IsGreaterThan(0.99f);
    }

    [Test]
    public async Task Tick_MovesForwardOnW()
    {
        var walk = new CadWalkCamera { Eye = Vector3.Zero, Yaw = 0f, Pitch = 0f, Speed = 10f };
        walk.SetKey("W", true);
        walk.Tick(0.5f);
        await Assert.That(walk.Eye.Z).IsLessThan(-4f);
    }

    [Test]
    public async Task Tick_StrafesStarboardWhenLookingForward()
    {
        var walk = new CadWalkCamera();
        walk.PlaceAtOrigin();
        walk.Speed = 10f;
        walk.SetKey("D", true);
        walk.Tick(0.5f);
        await Assert.That(walk.Eye.X).IsGreaterThan(4f);
        await Assert.That(MathF.Abs(walk.Eye.Z)).IsLessThan(0.01f);
    }

    static CadTourSolid Box(string name, Vector3 center, Vector3 half)
    {
        var v = new Vector3[8];
        var i = 0;
        for (var z = -1; z <= 1; z += 2)
        for (var y = -1; y <= 1; y += 2)
        for (var x = -1; x <= 1; x += 2)
            v[i++] = center + new Vector3(x * half.X, y * half.Y, z * half.Z);
        int[] idx =
        [
            0, 1, 3, 0, 3, 2,
            4, 6, 7, 4, 7, 5,
            0, 4, 5, 0, 5, 1,
            2, 3, 7, 2, 7, 6,
            0, 2, 6, 0, 6, 4,
            1, 5, 7, 1, 7, 3,
        ];
        return new CadTourSolid(v, idx, center, half, Vector3.One, name, Guid.NewGuid());
    }
}
