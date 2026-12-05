using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Profile = Novolis.Avalonia.GraphicalProfile.GraphicalProfile;
using Novolis.Avalonia.Cad.Session;
using Novolis.Avalonia.Cad.Ui;
using Novolis.Avalonia.Ship;
using Novolis.Avalonia.Ship.Design.Grips;
using Novolis.Avalonia.Ship.Design.Plan;
using Novolis.Avalonia.Ship.Design.Session;
using Novolis.Avalonia.Ship.Design.Services;
using Novolis.Avalonia.Ship.Design.Ui;
using Novolis.Cad.Primitives;
using Novolis.Ship.Analysis;
using Novolis.Ship.Design;

namespace Novolis.Avalonia.Ship.Design;

/// <summary>Object-first ship architect chrome: PLAN deck viewport + MODEL CAD + ANALYZE.</summary>
public static class ShipDesignChrome
{
    public static IDisposable Attach(CadSessionService cad, ShipDesignSession design)
    {
        ArgumentNullException.ThrowIfNull(cad);
        ArgumentNullException.ThrowIfNull(design);
        var shipAttachment = ShipChrome.Attach(cad);

        var syncDepth = 0;

        void SyncCadForModel()
        {
            if (design.Workspace != ShipWorkspaceKind.Model || !design.HasShip)
                return;
            syncDepth++;
            try
            {
                var source = design.SelectedObjectGeometry() ?? new CadDocument { Name = "empty", Entities = [] };
                cad.Document.Document.Entities.Clear();
                cad.Document.Document.Entities.AddRange(source.Entities);
                cad.Document.Document.Name = source.Name;
                cad.Document.Document.Properties = source.Properties;
                cad.Document.Notify();
            }
            finally
            {
                syncDepth--;
            }
        }

        void SyncDesignForCad()
        {
            if (syncDepth > 0 || !design.HasShip)
                return;
            if (design.Workspace != ShipWorkspaceKind.Model)
                return;
            if (design.SelectedObjectId is not { } oid)
                return;

            var snap = new CadDocument
            {
                Name = cad.Document.Document.Name,
                Entities = cad.Document.Document.Entities.ToList(),
                Properties = cad.Document.Document.Properties,
            };
            syncDepth++;
            try
            {
                design.Mutate(d => ShipDesignMutations.ReplaceObjectGeometry(d, oid, snap));
            }
            finally
            {
                syncDepth--;
            }
        }

        design.Changed += SyncCadForModel;
        cad.Document.Changed += SyncDesignForCad;
        return new Attachment(cad, design, SyncCadForModel, SyncDesignForCad, shipAttachment);
    }

    private sealed class Attachment : IDisposable
    {
        private readonly CadSessionService _cad;
        private readonly ShipDesignSession _design;
        private readonly Action _syncCadForModel;
        private readonly Action _syncDesignForCad;
        private readonly IDisposable _shipAttachment;
        private bool _disposed;

        public Attachment(
            CadSessionService cad,
            ShipDesignSession design,
            Action syncCadForModel,
            Action syncDesignForCad,
            IDisposable shipAttachment)
        {
            _cad = cad;
            _design = design;
            _syncCadForModel = syncCadForModel;
            _syncDesignForCad = syncDesignForCad;
            _shipAttachment = shipAttachment;
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            _design.Changed -= _syncCadForModel;
            _cad.Document.Changed -= _syncDesignForCad;
            _shipAttachment.Dispose();
        }
    }

    public static Control CreateShell(
        CadSessionService cad,
        ShipDesignSession design,
        Control editorSurface,
        TextBlock? status = null,
        TextBlock? inspector = null)
    {
        ArgumentNullException.ThrowIfNull(cad);
        ArgumentNullException.ThrowIfNull(design);
        ArgumentNullException.ThrowIfNull(editorSurface);

        inspector ??= new TextBlock
        {
            FontFamily = new FontFamily("Consolas,Courier New,monospace"),
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(8),
        };
        status ??= new TextBlock { Text = "PLAN", Margin = new Thickness(8, 4), Foreground = Profile.TextBrush };

        return ShipDesignChromeShellFactory.Build(cad, design, editorSurface, inspector, status);
    }
}
