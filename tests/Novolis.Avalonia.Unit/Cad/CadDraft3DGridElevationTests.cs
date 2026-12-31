using Novolis.Avalonia.Cad.Ui;
using Novolis.Cad.Primitives;

namespace Novolis.Avalonia.Unit.Cad;

public sealed class CadDraft3DGridElevationTests
{
    [Test]
    public async Task ForDocument_EmptyDocument_UsesWorldZero()
    {
        var document = new CadDocument { Name = "Empty" };
        await Assert.That(CadDraft3DGridElevation.ForDocument(document)).IsEqualTo(0f);
    }

    [Test]
    public async Task ForDocument_UsesUndersideInsteadOfPlanDeck()
    {
        var document = new CadDocument { Name = "Raised" };
        document.Entities.Add(new CadEntity
        {
            Kind = "box",
            Name = "Hull",
            Center = [0f, 1.7f, 0f],
            HalfExtents = [2f, 2.2f, 4f],
        });

        await Assert.That(CadDraft3DGridElevation.ForDocument(document)).IsEqualTo(-0.5f);
    }
}
