using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Novolis.Agent.Core;
using Novolis.Agent.Surface;
using Novolis.Avalonia.Modeling.Session;
using Novolis.Modeling;

namespace Novolis.Avalonia.Modeling.Ui;

public sealed class TransformHud : UserControl
{
    private readonly SceneSessionService _session;
    private readonly NumericUpDown _px = Num("transform.pos.x");
    private readonly NumericUpDown _py = Num("transform.pos.y");
    private readonly NumericUpDown _pz = Num("transform.pos.z");
    private readonly NumericUpDown _rx = Num("transform.rot.x");
    private readonly NumericUpDown _ry = Num("transform.rot.y");
    private readonly NumericUpDown _rz = Num("transform.rot.z");
    private readonly NumericUpDown _sx = Num("transform.scale.x");
    private readonly NumericUpDown _sy = Num("transform.scale.y");
    private readonly NumericUpDown _sz = Num("transform.scale.z");
    private bool _suppress;

    public TransformHud(SceneSessionService session)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        Content = new StackPanel
        {
            Spacing = 2,
            Margin = new Thickness(8, 2),
            Children =
            {
                Row("P", _px, _py, _pz),
                Row("R", _rx, _ry, _rz),
                Row("S", _sx, _sy, _sz),
            },
        };
        Wire(_px, ApplyPosition);
        Wire(_py, ApplyPosition);
        Wire(_pz, ApplyPosition);
        Wire(_rx, ApplyRotation);
        Wire(_ry, ApplyRotation);
        Wire(_rz, ApplyRotation);
        Wire(_sx, ApplyScale);
        Wire(_sy, ApplyScale);
        Wire(_sz, ApplyScale);
        _session.DocumentChanged += SyncFromSelection;
        SyncFromSelection();
    }

    private void SyncFromSelection()
    {
        if (_session.IsTimeTick)
            return;
        _suppress = true;
        if (_session.Document.SelectionId is { } id && _session.Document.Find(id) is { } node)
        {
            var placement = PlacementNode(node);
            _px.Value = (decimal)placement.Transform.Position[0];
            _py.Value = (decimal)placement.Transform.Position[1];
            _pz.Value = (decimal)placement.Transform.Position[2];
            _rx.Value = (decimal)placement.Transform.RotationDeg[0];
            _ry.Value = (decimal)placement.Transform.RotationDeg[1];
            _rz.Value = (decimal)placement.Transform.RotationDeg[2];
            _sx.Value = (decimal)placement.Transform.Scale[0];
            _sy.Value = (decimal)placement.Transform.Scale[1];
            _sz.Value = (decimal)placement.Transform.Scale[2];
            IsEnabled = true;
        }
        else
        {
            _px.Value = 0;
            _py.Value = 0;
            _pz.Value = 0;
            _rx.Value = 0;
            _ry.Value = 0;
            _rz.Value = 0;
            _sx.Value = 1;
            _sy.Value = 1;
            _sz.Value = 1;
            IsEnabled = false;
        }

        _suppress = false;
    }

    private void ApplyPosition()
    {
        if (_suppress || _session.Document.SelectionId is not { } id)
            return;
        _session.Execute(new AgentCommand
        {
            ActionId = SceneSessionActionIds.SetTransform,
            NodeId = id.ToString(),
            X = (float)(_px.Value ?? 0),
            Y = (float)(_py.Value ?? 0),
            Z = (float)(_pz.Value ?? 0),
        });
    }

    private void ApplyRotation()
    {
        if (_suppress || _session.Document.SelectionId is not { } id)
            return;
        _session.Execute(new AgentCommand
        {
            ActionId = SceneSessionActionIds.SetTransform,
            NodeId = id.ToString(),
            Rx = (float)(_rx.Value ?? 0),
            Ry = (float)(_ry.Value ?? 0),
            Rz = (float)(_rz.Value ?? 0),
        });
    }

    private void ApplyScale()
    {
        if (_suppress || _session.Document.SelectionId is not { } id)
            return;
        _session.Execute(new AgentCommand
        {
            ActionId = SceneSessionActionIds.SetTransform,
            NodeId = id.ToString(),
        }.With("sx", (float)(_sx.Value ?? 1)).With("sy", (float)(_sy.Value ?? 1)).With("sz", (float)(_sz.Value ?? 1)));
    }

    private SceneNode PlacementNode(SceneNode node)
    {
        if (!_session.Document.IsStage)
            return node;
        var model = _session.Document.FindModel(node.Id) ?? _session.Document.FindModelForNode(node.Id);
        return model is not null && _session.Document.Find(model.GroupId) is { } group ? group : node;
    }

    private static void Wire(NumericUpDown box, Action apply) =>
        box.ValueChanged += (_, _) => apply();

    private static Control Row(string prefix, NumericUpDown x, NumericUpDown y, NumericUpDown z) =>
        new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            Children =
            {
                new TextBlock { Text = prefix, Width = 14, VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeight.SemiBold },
                Axis("X", x),
                Axis("Y", y),
                Axis("Z", z),
            },
        };

    private static Control Axis(string label, NumericUpDown box) =>
        new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 2,
            Children =
            {
                new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center },
                box,
            },
        };

    private static NumericUpDown Num(string agentId)
    {
        var box = new NumericUpDown
        {
            Width = 92,
            Increment = 0.1m,
            FormatString = "0.###",
            Minimum = decimal.MinValue,
            Maximum = decimal.MaxValue,
            Value = 0,
            AllowSpin = true,
            ShowButtonSpinner = true,
        };
        box.Name = agentId;
        AutomationProperties.SetName(box, agentId);
        return box;
    }
}
