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

    [Test]
    public async Task PrepareScene_KeepsHullMeshAndSkipsShellPlates()
    {
        var document = new CadDocument { Name = "mesh-preview" };
        var layer = CadVec.EnsureDefaultLayer(document);
        document.Entities.Add(new CadEntity
        {
            Kind = "mesh",
            Name = "ext-oml-hull",
            LayerId = layer,
            MeshVertices =
            [
                CadVec.Xyz(-0.5f, 0f, -0.5f),
                CadVec.Xyz(0.5f, 0f, -0.5f),
                CadVec.Xyz(0f, 0.8f, 0.5f),
            ],
            MeshIndices = [0, 1, 2],
            Properties = new Dictionary<string, System.Text.Json.JsonElement>
            {
                ["role"] = System.Text.Json.JsonSerializer.SerializeToElement("outer hull (manufacturer OML)"),
            },
        });
        document.Entities.Add(new CadEntity
        {
            Kind = "box",
            Name = "shell-panel-s0-e0",
            Center = [0f, 0.4f, 0f],
            HalfExtents = [0.45f, 0.4f, 0.45f],
            LayerId = layer,
            Properties = new Dictionary<string, System.Text.Json.JsonElement>
            {
                ["cadPartKind"] = System.Text.Json.JsonSerializer.SerializeToElement("ShellPanel"),
            },
        });

        var painter = new CadDraft3DShadePainter();
        painter.PrepareScene(document, static _ => true);
        await Assert.That(painter.ShadedPartCount).IsEqualTo(1);

        painter.Invalidate();
        painter.PrepareScene(document, entity => entity.Name == "shell-panel-s0-e0");
        await Assert.That(painter.ShadedPartCount).IsEqualTo(1);

        document.Entities.Add(new CadEntity
        {
            Kind = "box",
            Name = "FRAME-F0",
            Center = [0f, 0.4f, 0f],
            HalfExtents = [0.05f, 0.4f, 0.4f],
            LayerId = document.Entities[0].LayerId,
        });
        document.Entities[0].Visible = false;
        painter.Invalidate();
        painter.PrepareScene(document, static _ => true);
        await Assert.That(painter.ShadedPartCount).IsEqualTo(1);
    }

    [Test]
    public async Task PrepareScene_DrawsLookBearingShellPanelsInsteadOfTheHullProxy()
    {
        var document = MeshPreviewDocument(out var hull, out var panel, out _);
        panel.Coating = "hull-grey";

        var painter = new CadDraft3DShadePainter();
        painter.PrepareScene(document, static _ => true);
        await Assert.That(painter.ShadedPartCount).IsEqualTo(2);
        await Assert.That(CadMeshPreview.SkipDefaultShade(document, hull, overlaysOnly: false)).IsTrue();
        await Assert.That(CadMeshPreview.SkipDefaultShade(document, panel, overlaysOnly: false)).IsFalse();
    }

    [Test]
    public async Task PrepareScene_DrawsTheHullWhenTheHullCarriesTheLook()
    {
        var document = MeshPreviewDocument(out var hull, out var panel, out _);
        hull.Coating = "hull-grey";
        panel.Coating = "hull-grey";

        var painter = new CadDraft3DShadePainter();
        painter.PrepareScene(document, static _ => true);
        await Assert.That(CadMeshPreview.SkipDefaultShade(document, hull, overlaysOnly: false)).IsFalse();
        await Assert.That(CadMeshPreview.SkipDefaultShade(document, panel, overlaysOnly: false)).IsTrue();
        await Assert.That(painter.ShadedPartCount).IsEqualTo(2);
    }

    [Test]
    public async Task PrepareScene_HidesOverlayWhenHullIsHidden()
    {
        var document = MeshPreviewDocument(out var hull, out var panel, out var frame);
        hull.Visible = false;

        var painter = new CadDraft3DShadePainter();
        painter.PrepareScene(document, static _ => true);
        await Assert.That(painter.ShadedPartCount).IsEqualTo(1);

        var picker = new CadDraft3DPicker();
        picker.Prepare(document, static _ => true);
        await Assert.That(picker.CachedMeshCount).IsEqualTo(1);

        frame.Visible = false;
        picker.Invalidate();
        picker.Prepare(document, static _ => true);
        await Assert.That(picker.CachedMeshCount).IsEqualTo(1);
        painter.Invalidate();
        painter.PrepareScene(document, static _ => true);
        await Assert.That(painter.ShadedPartCount).IsEqualTo(1);
    }

    private static CadDocument MeshPreviewDocument(out CadEntity hull, out CadEntity panel, out CadEntity frame)
    {
        var document = new CadDocument { Name = "mesh-preview-hidden" };
        var layer = CadVec.EnsureDefaultLayer(document);
        hull = new CadEntity
        {
            Kind = "mesh",
            Name = "ext-oml-hull",
            LayerId = layer,
            MeshVertices =
            [
                CadVec.Xyz(-0.5f, 0f, -0.5f),
                CadVec.Xyz(0.5f, 0f, -0.5f),
                CadVec.Xyz(0f, 0.8f, 0.5f),
            ],
            MeshIndices = [0, 1, 2],
            Properties = new Dictionary<string, System.Text.Json.JsonElement>
            {
                ["role"] = System.Text.Json.JsonSerializer.SerializeToElement("outer hull (manufacturer OML)"),
            },
        };
        panel = new CadEntity
        {
            Kind = "box",
            Name = "shell-panel-s0-e0",
            Center = [0f, 0.4f, 0f],
            HalfExtents = [0.45f, 0.4f, 0.45f],
            LayerId = layer,
            Properties = new Dictionary<string, System.Text.Json.JsonElement>
            {
                ["cadPartKind"] = System.Text.Json.JsonSerializer.SerializeToElement("ShellPanel"),
            },
        };
        frame = new CadEntity
        {
            Kind = "box",
            Name = "FRAME-F0",
            Center = [0f, 0.4f, 0f],
            HalfExtents = [0.05f, 0.4f, 0.4f],
            LayerId = layer,
        };
        document.Entities.Add(hull);
        document.Entities.Add(panel);
        document.Entities.Add(frame);
        return document;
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
