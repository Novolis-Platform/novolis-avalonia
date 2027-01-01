namespace Novolis.Avalonia.Cad.Ui;

/// <summary>Feature edges and corners extracted from a tessellated solid.</summary>
internal sealed class CadMeshFeatureSet
{
    public List<CadMeshFeatureEdge> Edges { get; } = [];

    public List<CadMeshFeatureVertex> Vertices { get; } = [];
}
