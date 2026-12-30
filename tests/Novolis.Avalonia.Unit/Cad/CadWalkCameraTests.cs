using System.Numerics;
using Novolis.Avalonia.Cad.Services;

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
    public async Task Tick_MovesForwardOnW()
    {
        var walk = new CadWalkCamera { Eye = Vector3.Zero, Yaw = 0f, Pitch = 0f, Speed = 10f };
        walk.SetKey("W", true);
        walk.Tick(0.5f);
        await Assert.That(walk.Eye.Z).IsLessThan(-4f);
    }
}
