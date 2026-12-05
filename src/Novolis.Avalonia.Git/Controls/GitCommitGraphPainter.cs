using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;
using Novolis.IO.Git;

namespace Novolis.Avalonia.Git;

internal static class GitCommitGraphPainter
{
    internal static readonly Color[] LaneColors =
    {
        Color.FromRgb(80, 180, 200),
        Color.FromRgb(220, 160, 80),
        Color.FromRgb(160, 120, 220),
        Color.FromRgb(100, 200, 140),
        Color.FromRgb(220, 100, 120),
        Color.FromRgb(120, 160, 220),
    };

    internal static void Paint(Canvas canvas, CommitGraphModel model, double rowH, double laneW, double pad)
    {
        canvas.Children.Clear();
        var laneCount = Math.Max(1, model.Lanes.Count);
        canvas.Width = pad * 2 + laneCount * laneW;
        canvas.Height = Math.Max(rowH, model.Nodes.Count * rowH + pad);
        PaintEdges(canvas, model, rowH, laneW, pad);
        PaintNodes(canvas, model, rowH, laneW, pad);
    }

    static void PaintEdges(Canvas canvas, CommitGraphModel model, double rowH, double laneW, double pad)
    {
        foreach (var edge in model.Edges)
        {
            var from = model.Nodes.FirstOrDefault(n => n.Sha == edge.From);
            var to = model.Nodes.FirstOrDefault(n => n.Sha == edge.To);
            if (from is null || to is null)
                continue;
            var x1 = pad + from.Lane * laneW + laneW / 2;
            var y1 = pad + from.Row * rowH + rowH / 2;
            var x2 = pad + to.Lane * laneW + laneW / 2;
            var y2 = pad + to.Row * rowH + rowH / 2;
            var brush = new SolidColorBrush(LaneColors[from.Lane % LaneColors.Length]);
            var midY = (y1 + y2) / 2;
            canvas.Children.Add(new Polyline
            {
                Points = new Points { new Point(x1, y1), new Point(x1, midY), new Point(x2, midY), new Point(x2, y2) },
                Stroke = brush,
                StrokeThickness = 1.5,
            });
        }
    }

    static void PaintNodes(Canvas canvas, CommitGraphModel model, double rowH, double laneW, double pad)
    {
        foreach (var n in model.Nodes)
        {
            var cx = pad + n.Lane * laneW + laneW / 2;
            var cy = pad + n.Row * rowH + rowH / 2;
            var color = LaneColors[n.Lane % LaneColors.Length];
            var size = n.IsMerge ? 10 : 8;
            var offset = size / 2;
            canvas.Children.Add(new Ellipse
            {
                Width = size,
                Height = size,
                Fill = new SolidColorBrush(color),
                Stroke = Brushes.White,
                StrokeThickness = 1,
                [Canvas.LeftProperty] = cx - offset,
                [Canvas.TopProperty] = cy - offset,
            });
        }
    }
}