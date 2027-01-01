using Novolis.Avalonia.Cad.Commands;
using Novolis.Avalonia.Cad.Core;
using Novolis.Avalonia.Cad.Services;
using Novolis.Avalonia.Cad.Session;
using Novolis.Avalonia.Cad.Ui;
using Novolis.Cad.Primitives;

namespace Novolis.Avalonia.Unit.Cad;

public sealed class CadCommercialActionsTests
{
    [Test]
    public async Task DisplayMode_Parser_AcceptsProfessionalNames()
    {
        await Assert.That(CadDraftDisplayModeParser.TryParse("wire", out var wire)).IsTrue();
        await Assert.That(wire).IsEqualTo(CadDraftDisplayMode.Wire);
        await Assert.That(CadDraftDisplayModeParser.TryParse("hidden", out var hidden)).IsTrue();
        await Assert.That(hidden).IsEqualTo(CadDraftDisplayMode.Hidden);
        await Assert.That(CadDraftDisplayModeParser.TryParse("simple", out var simple)).IsTrue();
        await Assert.That(simple).IsEqualTo(CadDraftDisplayMode.Simple);
        await Assert.That(CadDraftDisplayModeParser.TryParse("shaded", out var shaded)).IsTrue();
        await Assert.That(shaded).IsEqualTo(CadDraftDisplayMode.Shaded);
        await Assert.That(CadDraftDisplayModeParser.TryParse("shadededges", out var edges)).IsTrue();
        await Assert.That(edges).IsEqualTo(CadDraftDisplayMode.ShadedEdges);
        await Assert.That(CadDraftDisplayModeParser.TryParse("nope", out _)).IsFalse();
    }

    [Test]
    public async Task Measure_ReportsBoxSize()
    {
        var (doc, cad, root) = Create();
        try
        {
            var box = new CadEntity
            {
                Kind = "box",
                Name = "Plate",
                Center = [0f, 0.5f, 0f],
                HalfExtents = [1f, 0.5f, 0.25f],
            };
            doc.Document.Entities.Add(box);
            doc.SetSelection(box.Id);

            var result = cad.Execute(new CadCommandDto { ActionId = CadSessionActionIds.Measure });
            await Assert.That(result.Ok).IsTrue();
            await Assert.That(result.Message).Contains("2");
            await Assert.That(result.Message).Contains("1");
            await Assert.That(result.Message).Contains("0.5");
        }
        finally { TryDelete(root); }
    }

    [Test]
    public async Task ExportStl_WritesSolidMesh()
    {
        var (doc, cad, root) = Create();
        try
        {
            doc.Document.Entities.Add(new CadEntity
            {
                Kind = "box",
                Name = "Block",
                Center = [0f, 0.5f, 0f],
                HalfExtents = [0.5f, 0.5f, 0.5f],
            });
            var path = Path.Combine(root, "block.stl");
            var result = cad.Execute(new CadCommandDto { ActionId = CadSessionActionIds.ExportStl, Path = path });
            await Assert.That(result.Ok).IsTrue();
            await Assert.That(File.Exists(path)).IsTrue();
            await Assert.That(new FileInfo(path).Length).IsGreaterThan(80);
        }
        finally { TryDelete(root); }
    }

    [Test]
    public async Task ImportStep_AddsMetreMeshToTheOpenDocument()
    {
        var (doc, cad, root) = Create();
        try
        {
            doc.Document.Entities.Add(new CadEntity
            {
                Kind = "box",
                Name = "Block",
                Center = [0f, 0.5f, 0f],
                HalfExtents = [0.2f, 0.1f, 0.05f],
            });
            var step = Path.Combine(root, "block.step");
            var exported = cad.Execute(new CadCommandDto { ActionId = CadSessionActionIds.ExportStep, Path = step });
            await Assert.That(exported.Ok).IsTrue();
            await Assert.That(await File.ReadAllTextAsync(step)).Contains("SI_UNIT($,.METRE.)");

            var imported = cad.Execute(new CadCommandDto { ActionId = CadSessionActionIds.ImportStep, Path = step });
            await Assert.That(imported.Ok).IsTrue();
            await Assert.That(doc.Document.Entities.Count).IsEqualTo(2);
            await Assert.That(doc.Document.Entities.Any(entity => entity.Kind == "mesh")).IsTrue();
        }
        finally { TryDelete(root); }
    }

    [Test]
    public async Task JsonAddBox_UsesCenterAndHalfExtents()
    {
        var (doc, cad, root) = Create();
        try
        {
            using var json = System.Text.Json.JsonDocument.Parse("""
                {
                  "actionId": "addbox",
                  "center": [1.6, 0.35, 0],
                  "spacing": [0.15, 0.35, 0.15],
                  "properties": { "name": "Post" }
                }
                """);
            var result = CadSessionJsonDispatcher.Dispatch(
                cad,
                "command",
                json.RootElement);
            var typed = (CadCommandResultDto)result;
            await Assert.That(typed.Ok).IsTrue();
            var box = doc.Document.Entities.Single(entity => entity.Name == "Post");
            await Assert.That(box.Center![0]).IsEqualTo(1.6f);
            await Assert.That(box.HalfExtents![0]).IsEqualTo(0.15f);
        }
        finally { TryDelete(root); }
    }

    [Test]
    public async Task ExportDxf_DefaultLayerZero_Succeeds()
    {
        var (doc, cad, root) = Create();
        try
        {
            doc.Document.Entities.Add(new CadEntity
            {
                Kind = "box",
                Name = "Block",
                Center = [0f, 0.5f, 0f],
                HalfExtents = [0.5f, 0.5f, 0.5f],
            });
            var path = Path.Combine(root, "block.dxf");
            var result = cad.Execute(new CadCommandDto { ActionId = CadSessionActionIds.ExportDxf, Path = path });
            await Assert.That(result.Ok).IsTrue();
            await Assert.That(File.Exists(path)).IsTrue();
        }
        finally { TryDelete(root); }
    }

    [Test]
    public async Task RenderStill_SoftwareSelection_WritesPng()
    {
        var (doc, cad, root) = Create();
        try
        {
            var left = new CadEntity
            {
                Kind = "box",
                Name = "Left",
                Center = [-0.4f, 0.2f, 0f],
                HalfExtents = [0.15f, 0.15f, 0.15f],
            };
            var right = new CadEntity
            {
                Kind = "box",
                Name = "Right",
                Center = [0.4f, 0.2f, 0f],
                HalfExtents = [0.15f, 0.15f, 0.15f],
            };
            doc.Document.Entities.Add(left);
            doc.Document.Entities.Add(right);
            doc.SetSelection(right.Id);
            var path = Path.Combine(root, "right-software.png");
            var result = cad.Execute(new CadCommandDto
            {
                ActionId = CadSessionActionIds.RenderStill,
                Kind = "software",
                Realization = "selection",
                Mode = "iso",
                Path = path,
            });
            await Assert.That(result.Ok).IsTrue();
            await Assert.That(File.Exists(path)).IsTrue();
            await Assert.That(new FileInfo(path).Length).IsGreaterThan(80);
        }
        finally { TryDelete(root); }
    }

    [Test]
    public async Task RenderStill_SilkSelection_WritesPng()
    {
        var (doc, cad, root) = Create();
        try
        {
            var box = new CadEntity
            {
                Kind = "box",
                Name = "Block",
                Center = [0f, 0.2f, 0f],
                HalfExtents = [0.2f, 0.2f, 0.2f],
            };
            doc.Document.Entities.Add(box);
            doc.SetSelection(box.Id);
            var path = Path.Combine(root, "block-silk.png");
            var result = cad.Execute(new CadCommandDto
            {
                ActionId = CadSessionActionIds.RenderStill,
                Kind = "silk",
                Realization = "selection",
                Mode = "iso",
                Path = path,
            });
            if (!result.Ok && !OperatingSystem.IsWindows() && SilkCaptureUnavailable(result.Message))
            {
                Skip.Test("Silk headless capture needs a GL context: " + result.Message);
                return;
            }

            if (!result.Ok)
                throw new InvalidOperationException(result.Message ?? "Silk selection render failed.");

            await Assert.That(result.Ok).IsTrue();
            await Assert.That(File.Exists(path)).IsTrue();
            await Assert.That(new FileInfo(path).Length).IsGreaterThan(80);
        }
        finally { TryDelete(root); }
    }

    [Test]
    public async Task Materials_AssignPresetAndFinish()
    {
        var (doc, cad, root) = Create();
        try
        {
            var box = new CadEntity
            {
                Kind = "box",
                Name = "Block",
                Center = [0f, 0.2f, 0f],
                HalfExtents = [0.2f, 0.2f, 0.2f],
            };
            doc.Document.Entities.Add(box);
            doc.SetSelection(box.Id);
            var listed = cad.Execute(new CadCommandDto { ActionId = CadSessionActionIds.ListMaterials });
            await Assert.That(listed.Ok).IsTrue();
            await Assert.That(listed.Paths ?? []).Contains("Steel");
            var assigned = cad.Execute(new CadCommandDto
            {
                ActionId = CadSessionActionIds.SetMaterial,
                Kind = "Steel",
            });
            await Assert.That(assigned.Ok).IsTrue();
            await Assert.That(box.Material).IsEqualTo("Steel");
            var finish = cad.Execute(new CadCommandDto
            {
                ActionId = CadSessionActionIds.SetMaterialFinish,
                Properties = new Dictionary<string, string> { ["roughness"] = "0.77" },
            });
            await Assert.That(finish.Ok).IsTrue();
            var resolved = CadMaterialLibrary.For(doc.Document).Resolve(box);
            await Assert.That(resolved.Metalness).IsGreaterThan(0.8f);
            await Assert.That(resolved.Roughness).IsEqualTo(0.77f);
            var custom = cad.Execute(new CadCommandDto
            {
                ActionId = CadSessionActionIds.SetMaterialFinish,
                Properties = new Dictionary<string, string>
                {
                    ["transmission"] = "0.4",
                    ["ior"] = "1.45",
                    ["albedoR"] = "0.2",
                    ["albedoG"] = "0.3",
                    ["albedoB"] = "0.4",
                },
            });
            await Assert.That(custom.Ok).IsTrue();
            resolved = CadMaterialLibrary.For(doc.Document).Resolve(box);
            await Assert.That(resolved.Transmission).IsEqualTo(0.4f);
            await Assert.That(resolved.Ior).IsEqualTo(1.45f);
            await Assert.That(resolved.Albedo[2]).IsEqualTo(0.4f);
        }
        finally { TryDelete(root); }
    }

    [Test]
    public async Task SetDisplayMode_UpdatesSettings()
    {
        var (_, cad, root) = Create();
        try
        {
            var result = cad.Execute(new CadCommandDto
            {
                ActionId = CadSessionActionIds.SetDisplayMode,
                Kind = "wire",
            });
            await Assert.That(result.Ok).IsTrue();
            await Assert.That(cad.Settings.Settings.DisplayMode).IsEqualTo("wire");
        }
        finally { TryDelete(root); }
    }

    [Test]
    public async Task SetDisplayMode_PaneLeavesGlobalMode()
    {
        var (_, cad, root) = Create();
        try
        {
            cad.Settings.Settings.DisplayMode = "shaded";
            var result = cad.Execute(new CadCommandDto
            {
                ActionId = CadSessionActionIds.SetDisplayMode,
                Kind = "simple",
                Properties = new Dictionary<string, string> { ["pane"] = "2" },
            });
            await Assert.That(result.Ok).IsTrue();
            await Assert.That(cad.Settings.Settings.DisplayMode).IsEqualTo("shaded");
        }
        finally { TryDelete(root); }
    }

    private static (CadDocumentSession Doc, CadSessionService Cad, string Root) Create()
    {
        var root = Path.Combine(Path.GetTempPath(), "novolis-cad-commercial-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var settings = new CadEditorSettings(root);
        var doc = new CadDocumentSession(settings);
        doc.NewDocument();
        var bus = new CadCommandBus(doc);
        var dispatcher = new CadCommandDispatcher(doc, bus, settings);
        var cad = new CadSessionService(doc, settings, bus, dispatcher);
        return (doc, cad, root);
    }

    private static void TryDelete(string root)
    {
        try { Directory.Delete(root, recursive: true); } catch { /* ignore */ }
    }

    private static bool SilkCaptureUnavailable(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
            return false;
        return message.Contains("GLFW", StringComparison.OrdinalIgnoreCase)
               || message.Contains("OpenGL", StringComparison.OrdinalIgnoreCase)
               || message.Contains("GLX", StringComparison.OrdinalIgnoreCase)
               || message.Contains("EGL", StringComparison.OrdinalIgnoreCase)
               || message.Contains("DISPLAY", StringComparison.OrdinalIgnoreCase)
               || message.Contains("Unable to create", StringComparison.OrdinalIgnoreCase)
               || message.Contains("Failed to create", StringComparison.OrdinalIgnoreCase)
               || message.Contains("headless", StringComparison.OrdinalIgnoreCase)
               || message.Contains("Silk offscreen capture failed", StringComparison.OrdinalIgnoreCase);
    }
}
