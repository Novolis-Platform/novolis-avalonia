using Avalonia.Controls;
using Novolis.Audio.Catalog;

namespace Novolis.Avalonia.Audio;

internal static class MediaCatalogSelectionPresenter
{
    internal static void ApplyDetailText(MediaCatalogWorkspace host, MediaItem item) =>
        host.SetDetailText(FormatDetail(item));

    internal static void SyncTransformBoxes(MediaCatalogWorkspace host, MediaItem item)
    {
        foreach (var (id, box) in host.TransformBoxes)
            SyncTransformBox(host, item, id, box);
    }

    private static void SyncTransformBox(MediaCatalogWorkspace host, MediaItem item, string id, CheckBox box)
    {
        var step = host.TransformPipeline.Steps.FirstOrDefault(s => s.Id == id);
        box.IsEnabled = step is not null && step.AppliesTo(item);
        if (!box.IsEnabled)
        {
            box.IsChecked = false;
            return;
        }

        if (box.IsChecked != true && step is not null)
            box.IsChecked = true;
    }

    private static string FormatDetail(MediaItem i) =>
        $"{i.Title}\n{i.ArtistOrSource}\nLicense: {i.License.Name}\n" +
        $"Download: {(i.CanDownload ? "allowed" : "blocked / inspiration")}\n" +
        $"Tags: {string.Join(", ", i.Tags)}\n" +
        (i.Notes ?? "") +
        (string.IsNullOrEmpty(i.DownloadUrl) ? "" : $"\nURL: {i.DownloadUrl}");
}