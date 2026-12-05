using Novolis.Audio.Edit;

namespace Novolis.Avalonia.Audio;

internal static class ArrangementClipTrimEnd
{
    internal static void Apply(MusicProject project, ArrangementTimelineControl.PointerGesture gesture, TimeSpan time)
    {
        if (!TryGetClip(project, gesture, out var clip))
            return;

        WriteTrim(project, clip, gesture, time);
    }

    private static bool TryGetClip(
        MusicProject project,
        ArrangementTimelineControl.PointerGesture gesture,
        out ArrangementClip clip)
    {
        clip = null!;
        if (gesture.ClipId is not { } clipId)
            return false;

        var found = project.FindClip(clipId);
        if (found is null)
            return false;

        clip = found;
        return true;
    }

    private static TimeSpan MaxDuration(MusicProject project, ArrangementClip clip, TimeSpan oDur, TimeSpan oOff)
    {
        var asset = project.FindAsset(clip.AssetId);
        return asset is null ? oDur : asset.Duration - oOff;
    }

    private static void WriteTrim(
        MusicProject project,
        ArrangementClip clip,
        ArrangementTimelineControl.PointerGesture gesture,
        TimeSpan time)
    {
        var oStart = gesture.OriginStart!.Value;
        var oDur = gesture.OriginDuration!.Value;
        var oOff = gesture.OriginOffset!.Value;
        var maxDur = MaxDuration(project, clip, oDur, oOff);
        clip.TimelineStart = oStart;
        clip.SourceOffset = oOff;
        clip.Duration = ComputeDuration(oStart, time, maxDur);
    }

    private static TimeSpan ComputeDuration(TimeSpan oStart, TimeSpan time, TimeSpan maxDur)
    {
        var minEnd = oStart + TimeSpan.FromMilliseconds(30);
        var newEnd = time < minEnd ? minEnd : time;
        var newDur = newEnd - oStart;
        return newDur > maxDur ? maxDur : newDur;
    }
}