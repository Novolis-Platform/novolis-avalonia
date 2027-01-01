using Novolis.Avalonia.Cad.Ui;

namespace Novolis.Avalonia.Unit.Cad;

public sealed class CadDraftDisplayTests
{
    [Test]
    public async Task DirectionalViews_UseSimpleWhenShadedIsSelected()
    {
        await Assert.That(CadDraftDisplay.ForPane(
            CadDraftDisplayMode.Shaded, CadDraft3DLayout.Single, CadStandardView.Iso, 0f, 0f))
            .IsEqualTo(CadDraftDisplayMode.Simple);
        await Assert.That(CadDraftDisplay.ForPane(
            CadDraftDisplayMode.ShadedEdges, CadDraft3DLayout.Single, CadStandardView.Iso, 0f, 1.45f))
            .IsEqualTo(CadDraftDisplayMode.Simple);
        await Assert.That(CadDraftDisplay.ForPane(
            CadDraftDisplayMode.Shaded, CadDraft3DLayout.Single, CadStandardView.Iso, 0.85f, 0.48f))
            .IsEqualTo(CadDraftDisplayMode.Shaded);
    }

    [Test]
    public async Task Quad_KeepsIsoShaded_AndSimplifiesTheOtherPanes()
    {
        await Assert.That(CadDraftDisplay.ForPane(
            CadDraftDisplayMode.ShadedEdges, CadDraft3DLayout.Quad, CadStandardView.Iso, 0.85f, 0.48f))
            .IsEqualTo(CadDraftDisplayMode.ShadedEdges);
        await Assert.That(CadDraftDisplay.ForPane(
            CadDraftDisplayMode.ShadedEdges, CadDraft3DLayout.Quad, CadStandardView.Top, 0f, 1.45f))
            .IsEqualTo(CadDraftDisplayMode.Simple);
        await Assert.That(CadDraftDisplay.ForPane(
            CadDraftDisplayMode.Shaded, CadDraft3DLayout.Quad, CadStandardView.Front, 0f, 0f))
            .IsEqualTo(CadDraftDisplayMode.Simple);
        await Assert.That(CadDraftDisplay.ForPane(
            CadDraftDisplayMode.Shaded, CadDraft3DLayout.Quad, CadStandardView.Right, MathF.PI * 0.5f, 0f))
            .IsEqualTo(CadDraftDisplayMode.Simple);
    }

    [Test]
    public async Task PaneOverride_WinsOverDirectionalSimple()
    {
        await Assert.That(CadDraftDisplay.ForPane(
            CadDraftDisplayMode.Shaded,
            CadDraft3DLayout.Single,
            CadStandardView.Iso,
            0f,
            0f,
            CadDraftDisplayMode.Shaded))
            .IsEqualTo(CadDraftDisplayMode.Shaded);
        await Assert.That(CadDraftDisplay.ForPane(
            CadDraftDisplayMode.ShadedEdges,
            CadDraft3DLayout.Quad,
            CadStandardView.Front,
            0f,
            0f,
            CadDraftDisplayMode.Wire))
            .IsEqualTo(CadDraftDisplayMode.Wire);
    }

    [Test]
    public async Task Parser_AcceptsSimple()
    {
        await Assert.That(CadDraftDisplayModeParser.TryParse("simple", out var mode)).IsTrue();
        await Assert.That(mode).IsEqualTo(CadDraftDisplayMode.Simple);
        await Assert.That(CadDraftDisplayModeParser.ToStorage(CadDraftDisplayMode.Simple)).IsEqualTo("simple");
    }
}
