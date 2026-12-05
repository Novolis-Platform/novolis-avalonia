using Novolis.Avalonia.Ship.Design.Plan;
using Novolis.Avalonia.Ship.Design.Services;
using Novolis.Avalonia.Ship.Design.Session;

namespace Novolis.Avalonia.Ship.Design;

internal sealed class ShipDesignChromeShellCallbacks
{
    private readonly ShipDesignSession _design;
    private readonly ShipArchitectToolController _toolsController;
    private readonly ShipDeckPlanViewport _planViewport;
    private readonly ShipDesignChromeStatusSink _statusSink;
    private readonly Action<string> _setStatus;

    internal ShipDesignChromeShellCallbacks(
        ShipDesignSession design,
        ShipArchitectToolController toolsController,
        ShipDeckPlanViewport planViewport,
        ShipDesignChromeStatusSink statusSink,
        Action<string> setStatus)
    {
        _design = design;
        _toolsController = toolsController;
        _planViewport = planViewport;
        _statusSink = statusSink;
        _setStatus = setStatus;
    }

    internal void OnPlanWorkspaceEnter()
    {
        _setStatus("PLAN — Wall / Room / Opening on the deck plan");
        _planViewport.Fit();
    }

    internal void OnModelWorkspaceEnter()
    {
        _setStatus(_design.SelectedObjectId is null
            ? "MODEL — select an object on PLAN first"
            : "MODEL — CAD construction on selection");
    }

    internal void OnAnalyzeWorkspaceEnter()
    {
        _setStatus(_design.HasShip
            ? $"ANALYZE · worst {_design.Analysis.Worst} · mass {_design.Analysis.TotalMassKg / 1000f:0.#} t"
            : "ANALYZE — create a ship first");
    }

    internal void OnShipCreated()
    {
        _statusSink.OnDesignChanged();
        _setStatus($"Created {_design.Design.Ship.Name} — draw Wall / Room on the plan");
        _design.SetActiveTool(ShipDesignTool.Bulkhead);
        _toolsController.OnToolChanged();
        _planViewport.Fit();
    }

    internal void OnExportScene()
    {
        if (!_design.HasShip)
        {
            _setStatus("Create a ship before exporting.");
            return;
        }

        var outDir = Path.Combine(_design.DataRoot, "exports");
        Directory.CreateDirectory(outDir);
        var path = Path.Combine(outDir, "ship-analyze.nov3djson");
        var eval = ShipDesignEvaluator.Evaluate(_design.Design, path);
        _setStatus($"Scene export · {eval.MeshNodeCount} meshes · {eval.CutoutCount} cutouts → {path}");
    }
}