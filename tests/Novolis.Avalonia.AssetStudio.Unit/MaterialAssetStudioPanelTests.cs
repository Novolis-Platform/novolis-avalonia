using Novolis.AssetStudio.Authoring;
using Novolis.Avalonia.AssetStudio;
using Novolis.Visual.Compile;
using Novolis.Visual.Materials;
using Novolis.Visual.Presets;

namespace Novolis.Avalonia.AssetStudio.Unit;

public sealed class MaterialAssetStudioPanelTests
{
    [Test]
    public async Task Browser_exposes_all_no_code_asset_templates_and_assets()
    {
        var catalog = VisualPresetCatalog.CreateDefault();
        var browser = new AssetStudioMaterialBrowserPanel();
        browser.SetCatalogs(
            presets: catalog,
            assets: catalog.Templates.Select(template => template.Asset));

        await Assert.That(
                browser.Entries
                    .Count(entry => entry.Kind == "Template"))
            .IsEqualTo(4);
        await Assert.That(
                browser.Entries
                    .Count(entry => entry.Kind == "Asset"))
            .IsEqualTo(4);
    }

    [Test]
    public async Task Asset_inspector_uses_exposed_parameter_metadata()
    {
        var template = VisualPresetCatalog.CreateDefault()
            .Find("neon-sign")!;
        var inspector = new AssetStudioAssetInspectorPanel();
        inspector.SetAsset(template.Asset);

        await Assert.That(inspector.Asset).IsEqualTo(template.Asset);
        await Assert.That(inspector.Instance).IsNotNull();
        await Assert.That(
                inspector.Instance!.Resolve("sign.text").Kind)
            .IsEqualTo(Novolis.Visual.Definitions.VisualValueKind.Text);
    }

    [Test]
    public async Task Material_preview_returns_lit_reference_bytes()
    {
        var material = VisualPresetCatalog.CreateDefault()
            .Find("lightsaber-blade")!
            .Materials
            .Single();
        var compilation = VisualCompiler.Compile(
            material.Recipe,
            new VisualCompileOptions(
                registry: VisualCompiler.CreateDefaultRegistry(),
                strict: true));
        var service = new CpuAssetStudioPreviewService(
            VisualCompiler.CreateDefaultRegistry());

        var result = await service.RequestAsync(
            new AssetStudioSemanticState(material.Recipe));

        await Assert.That(compilation.Success).IsTrue();
        await Assert.That(result.Status).IsEqualTo("Ready");
        await Assert.That(result.PngBytes).IsNotNull();
        await Assert.That(result.PngBytes!.Length).IsGreaterThan(100);
    }

    [Test]
    public async Task Cabin_white_look_exposes_finish_controls_and_compiles()
    {
        var cabin = CadLookCatalog.Find("cad.coating.cabin-white")!;
        var inspector = new AssetStudioMaterialInspectorPanel();
        inspector.SetMaterial(cabin);
        var compilation = VisualMaterialCompiler.CompileMaterial(
            cabin,
            options: new VisualCompileOptions(
                registry: VisualCompiler.CreateDefaultRegistry(),
                strict: true));

        await Assert.That(inspector.Graph!.Parameters.Length).IsGreaterThan(8);
        await Assert.That(inspector.TryRefresh(cabin)).IsTrue();
        await Assert.That(cabin.FindParameter("roughness")).IsNotNull();
        await Assert.That(cabin.FindParameter("roughness")!.Editor.Group).IsEqualTo("Surface");
        await Assert.That(compilation.IsValid).IsTrue();

        var evaluated = AssetStudioMaterialEvaluation.Evaluate(compilation);
        var scene = AssetStudioRaylibPreviewRenderer.ToSceneMaterial(evaluated);
        await Assert.That(evaluated.Roughness).IsEqualTo(0.48);
        await Assert.That(scene.Roughness).IsEqualTo((float)evaluated.Roughness);
        await Assert.That(scene.Coat).IsEqualTo((float)evaluated.Clearcoat);
        await Assert.That(scene.GrainMm).IsEqualTo((float)evaluated.GrainMm);
        await Assert.That(scene.ReliefMm).IsEqualTo((float)evaluated.ReliefMm);
        await Assert.That(scene.Sheen).IsEqualTo((float)evaluated.Sheen);
        await Assert.That(scene.Transmission).IsEqualTo((float)evaluated.Transmission);
        await Assert.That(scene.Ior).IsEqualTo((float)evaluated.Ior);
        await Assert.That(scene.Anisotropy).IsEqualTo((float)evaluated.Anisotropy);
        await Assert.That(scene.Absorption).IsEqualTo((float)evaluated.Absorption);

        var neon = AssetStudioMaterialEvaluation.EvaluateGraph(CadLookCatalog.Find("look.neon-lightsaber")!);
        var neonScene = AssetStudioRaylibPreviewRenderer.ToSceneMaterial(neon);
        await Assert.That(neon.EmissionStrength).IsEqualTo(18);
        await Assert.That(neonScene.Emission).IsEqualTo(18f);
        await Assert.That(neonScene.EmissionColor.X).IsEqualTo(0.25f);
        await Assert.That(neonScene.EmissionColor.Y).IsEqualTo(0.78f);
        await Assert.That(neonScene.EmissionColor.Z).IsEqualTo(1f);

        var star = AssetStudioMaterialEvaluation.EvaluateGraph(CadLookCatalog.Find("look.star-sun")!);
        var starScene = AssetStudioRaylibPreviewRenderer.ToSceneMaterial(star);
        await Assert.That(star.BaseColor.Red).IsEqualTo(1);
        await Assert.That(star.EmissionStrength).IsEqualTo(48);
        await Assert.That(starScene.Emission).IsEqualTo(48f);
        await Assert.That(starScene.EmissionColor.X).IsEqualTo(1f);
        await Assert.That(AssetStudioRaylibPreviewRenderer.ToColor(star).Y).IsEqualTo(0.86f);

        var cabinWhite = AssetStudioMaterialEvaluation.EvaluateGraph(cabin);
        await Assert.That(cabinWhite.BaseColor.Red).IsEqualTo(0.86);
        await Assert.That(cabinWhite.EmissionStrength).IsEqualTo(0);
        await Assert.That(AssetStudioRaylibPreviewRenderer.ToColor(cabinWhite).X).IsEqualTo(0.86f);

        var granite = CadLookCatalog.Find("cad.stock.granite")!;
        var graniteCompilation = VisualMaterialCompiler.CompileMaterial(
            granite,
            options: new VisualCompileOptions(
                registry: VisualCompiler.CreateDefaultRegistry(),
                strict: true));
        var graniteValue = AssetStudioMaterialEvaluation.Evaluate(graniteCompilation);
        await Assert.That(graniteValue.Pattern).IsEqualTo(1);
        await Assert.That(graniteValue.PatternContrast).IsEqualTo(0.55);
        await Assert.That(AssetStudioRaylibPreviewRenderer.ToSceneMaterial(graniteValue).Texture).IsNotNull();

        var glass = AssetStudioMaterialEvaluation.EvaluateGraph(CadLookCatalog.Find("cad.stock.glass")!);
        var alon = AssetStudioMaterialEvaluation.EvaluateGraph(CadLookCatalog.Find("cad.stock.alon")!);
        await Assert.That(glass.Transmission).IsGreaterThan(0.9);
        await Assert.That(alon.Transmission).IsGreaterThan(0.9);
        await Assert.That(AssetStudioRaylibPreviewRenderer.ToSceneMaterial(glass).Transmission).IsEqualTo((float)glass.Transmission);
        await Assert.That(AssetStudioRaylibPreviewRenderer.ToSceneMaterial(alon).Transmission).IsEqualTo((float)alon.Transmission);
        await Assert.That(AssetStudioRaylibPreviewRenderer.ToSceneMaterial(alon).Ior).IsEqualTo(1.79f);
    }

    [Test]
    public async Task Edited_roughness_changes_evaluated_raylib_finish()
    {
        var cabin = CadLookCatalog.Find("cad.coating.cabin-white")!;
        var session = AssetStudioAuthoringSession.Create(
            AssetStudioDocument.CreateMaterial(cabin));
        var result = session.SetMaterialControl(
            "roughness",
            new Novolis.Visual.Definitions.ScalarValue(0.19));
        await Assert.That(result.Succeeded).IsTrue();
        var compilation = VisualMaterialCompiler.CompileMaterial(
            result.Session.Document.Material!,
            options: new VisualCompileOptions(
                registry: VisualCompiler.CreateDefaultRegistry(),
                strict: true));
        var evaluated = AssetStudioMaterialEvaluation.Evaluate(compilation);
        await Assert.That(evaluated.Roughness).IsEqualTo(0.19);
        await Assert.That(
                AssetStudioRaylibPreviewRenderer.ToSceneMaterial(evaluated).Roughness)
            .IsEqualTo(0.19f);
    }

    [Test]
    public async Task Blank_untitled_material_path_traces_to_png()
    {
        var material = AssetStudioBlankDocumentFactory.CreateBlankMaterial();
        var compilation = VisualMaterialCompiler.CompileMaterial(
            material,
            options: new VisualCompileOptions(
                registry: VisualCompiler.CreateDefaultRegistry(),
                strict: true));
        await Assert.That(compilation.IsValid).IsTrue();

        var png = AssetStudioActualPreviewRenderer.Render(
            compilation,
            "Material Sphere",
            width: 160,
            height: 120);
        await Assert.That(png.Length).IsGreaterThan(100);
    }

    [Test]
    public async Task Asset_preview_renders_generic_component_geometry_to_png()
    {
        var template = VisualPresetCatalog.CreateDefault()
            .Find("orbital-reusable-rocket")!;
        var material = template.Materials.First();
        var compilation = VisualCompiler.Compile(
            material.Recipe,
            new VisualCompileOptions(
                registry: VisualCompiler.CreateDefaultRegistry(),
                strict: true));

        var png = AssetStudioActualPreviewRenderer.RenderAsset(
            compilation,
            template.Asset);

        await Assert.That(png.Length).IsGreaterThan(100);
    }

}
