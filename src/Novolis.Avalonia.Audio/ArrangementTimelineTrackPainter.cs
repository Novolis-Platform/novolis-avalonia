using Avalonia;
using Avalonia.Media;
using Novolis.Audio.Edit;

namespace Novolis.Avalonia.Audio;

internal static class ArrangementTimelineTrackPainter
{
    internal static void PaintTracks(ArrangementTimelineControl host, DrawingContext context, Rect bounds)
    {
        var project = host.BoundProject;
        if (project is null)
            return;

        for (var t = 0; t < project.Tracks.Count; t++)
            PaintTrack(host, context, bounds.Width, project, t);
    }

    private static void PaintTrack(
        ArrangementTimelineControl host,
        DrawingContext context,
        double width,
        MusicProject project,
        int trackIndex)
    {
        var track = project.Tracks[trackIndex];
        var y = ArrangementTimelineControl.LayoutRulerHeight + trackIndex * host.TrackHeight;
        var selected = track.Id == host.SelectedTrackId;
        PaintTrackBackground(context, width, y, host.TrackHeight, selected);
        PaintTrackHeader(host, context, track, y, selected);
        PaintTrackClips(host, context, project, track, y);
    }

    private static void PaintTrackBackground(DrawingContext context, double width, double y, double trackHeight, bool selected)
    {
        context.FillRectangle(
            new SolidColorBrush(selected ? Color.FromRgb(36, 48, 58) : Color.FromRgb(30, 36, 44)),
            new Rect(0, y, width, trackHeight - 2));
    }

    private static void PaintTrackHeader(
        ArrangementTimelineControl host,
        DrawingContext context,
        ArrangementTrack track,
        double y,
        bool selected)
    {
        context.FillRectangle(
            new SolidColorBrush(selected ? Color.FromRgb(48, 62, 74) : Color.FromRgb(38, 44, 54)),
            new Rect(0, y, ArrangementTimelineControl.LayoutHeaderWidth - 2, host.TrackHeight - 2));
        if (selected)
        {
            context.DrawRectangle(
                null,
                new Pen(AudioEditPalette.Amber, 1.5),
                new Rect(1, y + 1, ArrangementTimelineControl.LayoutHeaderWidth - 4, host.TrackHeight - 4));
        }

        ArrangementTimelineControl.DrawHeaderButton(context, 4, y + 2, 52, 18, track.Mute ? "M" : "m", track.Mute);
        ArrangementTimelineControl.DrawHeaderButton(context, 60, y + 2, 52, 18, track.Solo ? "S" : "s", track.Solo);
        var name = new FormattedText(
            track.Name,
            System.Globalization.CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight,
            new Typeface("Segoe UI Semibold"),
            12,
            Brushes.White);
        context.DrawText(name, new Point(8, y + 28));
        var hint = new FormattedText(
            "click = target",
            System.Globalization.CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight,
            new Typeface("Segoe UI"),
            9,
            new SolidColorBrush(Color.FromRgb(140, 150, 160)));
        context.DrawText(hint, new Point(8, y + 46));
    }

    private static void PaintTrackClips(
        ArrangementTimelineControl host,
        DrawingContext context,
        MusicProject project,
        ArrangementTrack track,
        double y)
    {
        foreach (var clip in track.Clips)
        {
            var x = ArrangementTimelineControl.LayoutHeaderWidth + clip.TimelineStart.TotalSeconds * host.PixelsPerSecond;
            var w = Math.Max(8, clip.Duration.TotalSeconds * host.PixelsPerSecond - 2);
            var rect = new Rect(x, y + 8, w, host.TrackHeight - 16);
            var muted = track.Mute || (project.Tracks.Any(tr => tr.Solo) && !track.Solo);
            context.FillRectangle(
                new SolidColorBrush(muted ? Color.FromRgb(55, 60, 68) : Color.FromRgb(40, 90, 100)),
                rect);
            if (host.SelectedClipId == clip.Id)
                context.DrawRectangle(null, new Pen(AudioEditPalette.Amber, 1.5), rect);

            if (host.CurrentTool is ArrangementTool.Select)
            {
                context.FillRectangle(AudioEditPalette.Amber, new Rect(rect.X, rect.Y, 3, rect.Height));
                context.FillRectangle(AudioEditPalette.Amber, new Rect(rect.Right - 3, rect.Y, 3, rect.Height));
            }

            if (host.TryGetPeaks(clip.AssetId, out var peaks))
                ArrangementTimelineControl.DrawPeaks(context, peaks, rect.Deflate(4));

            var asset = project.FindAsset(clip.AssetId);
            var label = new FormattedText(
                asset?.Name ?? "?",
                System.Globalization.CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight,
                new Typeface("Segoe UI"),
                10,
                Brushes.White);
            context.DrawText(label, new Point(x + 6, y + 12));
        }
    }
}