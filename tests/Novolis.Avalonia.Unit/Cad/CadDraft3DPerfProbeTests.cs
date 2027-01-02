using System.Diagnostics;
using System.Numerics;
using Avalonia;
using Novolis.Avalonia.Cad.Ui;
using Novolis.Cad.Primitives;
using Novolis.Cad.Query;

namespace Novolis.Avalonia.Unit.Cad;

public sealed class CadDraft3DPerfProbeTests
{
    private static readonly string[] Documents =
    [
        @"C:\Users\frank\AppData\Local\Novolis\CAD Studio\default-workspace\draft.cadjson",
        @"D:\repos\books\assets\ships\calypso\calypso.cadjson",
        @"C:\Users\frank\AppData\Local\Novolis\CalypsoCad\generated\calypso.cadjson",
        @"C:\Users\frank\AppData\Local\Novolis\CalypsoCad\accepted\D3763CAE9F4EDC67\calypso.cadjson",
    ];

    [Test]
    public async Task Probe_LiveDocumentsStampPickAndShade()
    {
        var reports = new List<string>();
        foreach (var path in Documents)
        {
            if (!File.Exists(path))
            {
                reports.Add($"missing {path}");
                continue;
            }

            reports.Add(Probe(path));
        }

        File.WriteAllText(
            Path.Combine(Path.GetTempPath(), "cadstudio-draft3d-perf.txt"),
            string.Join(Environment.NewLine, reports));
        await Assert.That(reports.Count).IsGreaterThan(0);
    }

    private static string Probe(string path)
    {
        var load = Stopwatch.StartNew();
        var document = CadQuery.Load(path);
        load.Stop();

        var verts = 0;
        var indices = 0;
        var meshes = 0;
        foreach (var entity in document.Entities)
        {
            if (entity.MeshVertices is { Count: > 0 })
            {
                meshes++;
                verts += entity.MeshVertices.Count;
                indices += entity.MeshIndices?.Count ?? 0;
            }
        }

        var stamp = Time(() => CadDocumentStamp.Compute(document), 8);
        var picker = new CadDraft3DPicker();
        var eye = new Vector3(40f, 24f, 40f);
        var target = new Vector3(0f, 4f, 0f);
        var size = new Size(1100, 720);
        var vp = ViewProjection(eye, target, size);
        var prepare = Stopwatch.StartNew();
        picker.Prepare(document, static _ => true);
        prepare.Stop();
        var hull = picker.Hit(document, static _ => true, eye, target, 50f, size, new Point(550, 360), vp, 14f, null, false);
        var hit = Time(() => picker.Hit(document, static _ => true, eye, target, 50f, size, new Point(550, 360), vp, 14f, null, false), 12);
        var miss = Time(() => picker.Hit(document, static _ => true, eye, target, 50f, size, new Point(40, 40), vp, 14f, null, false), 12);

        var painter = new CadDraft3DShadePainter();
        var prepareScene = Stopwatch.StartNew();
        painter.PrepareScene(document, static _ => true);
        prepareScene.Stop();
        var prepareAgain = Time(() => painter.PrepareScene(document, static _ => true), 20);

        return
            path + Environment.NewLine +
            $"entities={document.Entities.Count} meshes={meshes} verts={verts} indices={indices} parts={painter.ShadedPartCount} hit={(hull?.Name ?? "-")}{Environment.NewLine}" +
            $"loadMs={load.Elapsed.TotalMilliseconds:0.0} stampMs={stamp:0.00} preparePickMs={prepare.Elapsed.TotalMilliseconds:0.0} pickHitMs={hit:0.00} pickMissMs={miss:0.00}{Environment.NewLine}" +
            $"prepareShadeMs={prepareScene.Elapsed.TotalMilliseconds:0.0} prepareShadeAgainMs={prepareAgain:0.00}{Environment.NewLine}";
    }

    private static double Time(Action action, int count)
    {
        action();
        var watch = Stopwatch.StartNew();
        for (var i = 0; i < count; i++)
            action();
        watch.Stop();
        return watch.Elapsed.TotalMilliseconds / count;
    }

    private static Matrix4x4 ViewProjection(Vector3 eye, Vector3 target, Size size)
    {
        var view = Matrix4x4.CreateLookAt(eye, target, Vector3.UnitY);
        var aspect = (float)(size.Width / System.Math.Max(1, size.Height));
        var proj = Matrix4x4.CreatePerspectiveFieldOfView(50f * (MathF.PI / 180f), aspect, 0.05f, 2000f);
        return view * proj;
    }
}
