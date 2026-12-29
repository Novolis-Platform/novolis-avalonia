using System.Diagnostics;
using Novolis.Avalonia.Cad.Ui;
using Novolis.Cad.Primitives;

namespace Novolis.Avalonia.Unit.Cad;

public sealed class CadDraft3DShadePainterTests
{
    [Test]
    public async Task PrepareScene_ReusesCacheUntilInvalidate()
    {
        var document = Boxes(48);
        var painter = new CadDraft3DShadePainter();

        var first = Stopwatch.StartNew();
        painter.PrepareScene(document, static _ => true);
        first.Stop();
        await Assert.That(painter.SceneRebuilds).IsEqualTo(1);

        var second = Stopwatch.StartNew();
        for (var i = 0; i < 8; i++)
            painter.PrepareScene(document, static _ => true);
        second.Stop();

        await Assert.That(painter.SceneRebuilds).IsEqualTo(1);
        await Assert.That(second.ElapsedMilliseconds).IsLessThan(System.Math.Max(50, first.ElapsedMilliseconds * 4));

        painter.Invalidate();
        painter.PrepareScene(document, static _ => true);
        await Assert.That(painter.SceneRebuilds).IsEqualTo(2);
    }

    private static CadDocument Boxes(int count)
    {
        var document = new CadDocument { Name = "shade-cache" };
        var layer = CadVec.EnsureDefaultLayer(document);
        for (var i = 0; i < count; i++)
        {
            document.Entities.Add(new CadEntity
            {
                Kind = "box",
                Name = $"box-{i}",
                Center = [i % 8 * 1.2f, 0.4f, i / 8 * 1.2f],
                HalfExtents = [0.45f, 0.4f, 0.45f],
                LayerId = layer,
            });
        }

        return document;
    }
}
