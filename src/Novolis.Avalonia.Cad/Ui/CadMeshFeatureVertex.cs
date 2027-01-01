using System.Numerics;

namespace Novolis.Avalonia.Cad.Ui;

/// <summary>A mesh corner that sits on a feature edge.</summary>
internal readonly record struct CadMeshFeatureVertex(int Index, Vector3 Point);
