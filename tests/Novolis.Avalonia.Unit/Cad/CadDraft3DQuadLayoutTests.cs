using Novolis.Avalonia.Cad.Ui;

namespace Novolis.Avalonia.Unit.Cad;

public sealed class CadDraft3DQuadLayoutTests
{
    [Test]
    public async Task Panes_AreTopIsoOverFrontRight()
    {
        var panes = CadDraft3DQuadLayout.Panes(200, 100);
        await Assert.That(panes.Length).IsEqualTo(4);
        await Assert.That(panes[0].Label).IsEqualTo("Top");
        await Assert.That(panes[1].Label).IsEqualTo("Iso");
        await Assert.That(panes[2].Label).IsEqualTo("Front");
        await Assert.That(panes[3].Label).IsEqualTo("Right");
        await Assert.That(panes[0].DefaultView).IsEqualTo(CadStandardView.Top);
        await Assert.That(panes[1].DefaultView).IsEqualTo(CadStandardView.Iso);
        await Assert.That(panes[2].DefaultView).IsEqualTo(CadStandardView.Front);
        await Assert.That(panes[3].DefaultView).IsEqualTo(CadStandardView.Right);
        await Assert.That(panes[0].Width).IsEqualTo(100);
        await Assert.That(panes[0].Height).IsEqualTo(50);
        await Assert.That(panes[1].X).IsEqualTo(100);
        await Assert.That(panes[2].Y).IsEqualTo(50);
        await Assert.That(panes[3].X).IsEqualTo(100);
        await Assert.That(panes[3].Y).IsEqualTo(50);
    }

    [Test]
    public async Task HitIndex_MapsQuadrants()
    {
        await Assert.That(CadDraft3DQuadLayout.HitIndex(200, 100, 10, 10)).IsEqualTo(0);
        await Assert.That(CadDraft3DQuadLayout.HitIndex(200, 100, 150, 10)).IsEqualTo(1);
        await Assert.That(CadDraft3DQuadLayout.HitIndex(200, 100, 10, 80)).IsEqualTo(2);
        await Assert.That(CadDraft3DQuadLayout.HitIndex(200, 100, 150, 80)).IsEqualTo(3);
    }

    [Test]
    public async Task Parser_AcceptsQuadAliases()
    {
        await Assert.That(CadDraft3DLayoutParser.TryParse("quad", out var quad)).IsTrue();
        await Assert.That(quad).IsEqualTo(CadDraft3DLayout.Quad);
        await Assert.That(CadDraft3DLayoutParser.TryParse("all views", out _)).IsFalse();
        await Assert.That(CadDraft3DLayoutParser.TryParse("allviews", out var all)).IsTrue();
        await Assert.That(all).IsEqualTo(CadDraft3DLayout.Quad);
        await Assert.That(CadDraft3DLayoutParser.ToStorage(CadDraft3DLayout.Quad)).IsEqualTo("quad");
        await Assert.That(CadDraft3DLayoutParser.ToStorage(CadDraft3DLayout.Single)).IsEqualTo("single");
    }
}
