using Novolis.Visual.Compile;
using Novolis.Visual.Definitions;
using Novolis.Visual.Evaluation;
using Novolis.Visual.Materials;

namespace Novolis.Avalonia.AssetStudio;

/// <summary>
/// Evaluates a compiled look graph to the material snapshot the preview must
/// shade. Preview never substitutes a hardcoded finish.
/// </summary>
internal static class AssetStudioMaterialEvaluation
{
    public static MaterialValue Evaluate(VisualIR compilation)
    {
        ArgumentNullException.ThrowIfNull(compilation);
        if (!compilation.Success)
        {
            throw new InvalidOperationException(
                "The look graph did not compile, so the preview cannot invent a finish.");
        }

        var output = compilation.Outputs.FirstOrDefault(
            candidate => candidate.Contract.ValueKind == VisualValueKind.Material)
            ?? throw new InvalidOperationException(
                "The look graph has no material output.");

        var result = VisualEvaluator.Evaluate(
            compilation,
            options: new VisualEvaluationOptions());
        if (!result.TryGetOutput(output.Id, out var value) ||
            value is not MaterialValue material)
        {
            throw new InvalidOperationException(
                "The look graph did not evaluate to a material.");
        }

        return material;
    }

    public static MaterialValue EvaluateGraph(MaterialGraph graph)
    {
        ArgumentNullException.ThrowIfNull(graph);
        var compilation = VisualMaterialCompiler.CompileMaterial(
            graph,
            options: new VisualCompileOptions(
                registry: VisualCompiler.CreateDefaultRegistry(),
                strict: true));
        return Evaluate(compilation);
    }
}
