using System.Numerics;

namespace Novolis.Avalonia.Cad.Ui;

/// <summary>A CAD crease or boundary edge, excluding tessellation diagonals.</summary>
internal readonly record struct CadMeshFeatureEdge(int A, int B, Vector3 PointA, Vector3 PointB);
