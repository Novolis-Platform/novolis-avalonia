using System.Text.Json;

namespace Novolis.Avalonia.Cad.Core;

/// <summary>
/// Workspace paths + persisted options. Host apps may point <see cref="DataRoot"/> at their LocalAppData folder.
/// </summary>
public sealed class CadEditorSettings
{
    private readonly JsonSerializerOptions _json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    public CadEditorSettings(string? dataRoot = null, string workspaceFolderName = "default-workspace")
    {
        DataRoot = string.IsNullOrWhiteSpace(dataRoot)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Novolis",
                "Cad")
            : dataRoot;
        WorkspaceFolderName = workspaceFolderName;
    }

    public string DataRoot { get; }

    public string WorkspaceFolderName { get; }

    public string SettingsPath => Path.Combine(DataRoot, "settings.json");

    public string WorkspacePath => Path.Combine(DataRoot, WorkspaceFolderName);

    public string DocumentPath => Path.Combine(WorkspacePath, "draft.cadjson");

    public string PhysDocumentPath => Path.Combine(WorkspacePath, "draft.cadphys.json");

    /// <summary>Nested options (kept as <c>Settings</c> for call-site compatibility).</summary>
    public CadEditorOptions Settings { get; private set; } = new();

    public void Load()
    {
        Directory.CreateDirectory(DataRoot);
        if (!File.Exists(SettingsPath))
            return;

        var loaded = JsonSerializer.Deserialize<CadEditorOptions>(File.ReadAllText(SettingsPath), _json);
        if (loaded is not null)
            Settings = loaded;
        SeedRecentDocuments();
    }

    private void SeedRecentDocuments()
    {
        if (Settings.RecentDocumentPaths is not null)
            return;

        Settings.RecentDocumentPaths = [];
        if (!string.IsNullOrWhiteSpace(Settings.LastDocumentPath) && File.Exists(Settings.LastDocumentPath))
            Settings.RecentDocumentPaths.Add(Path.GetFullPath(Settings.LastDocumentPath));
    }

    public const int MaxRecentDocuments = 12;

    public IReadOnlyList<string> RecentDocuments()
    {
        Settings.RecentDocumentPaths ??= [];
        var paths = new List<string>();
        foreach (var path in Settings.RecentDocumentPaths)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                continue;
            var full = Path.GetFullPath(path);
            if (paths.Exists(existing => string.Equals(existing, full, StringComparison.OrdinalIgnoreCase)))
                continue;
            paths.Add(full);
            if (paths.Count >= MaxRecentDocuments)
                break;
        }

        return paths;
    }

    public void RememberRecentDocument(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return;

        var full = Path.GetFullPath(path);
        Settings.RecentDocumentPaths ??= [];
        Settings.RecentDocumentPaths.RemoveAll(existing =>
            string.Equals(TryFullPath(existing), full, StringComparison.OrdinalIgnoreCase));
        Settings.RecentDocumentPaths.Insert(0, full);
        while (Settings.RecentDocumentPaths.Count > MaxRecentDocuments)
            Settings.RecentDocumentPaths.RemoveAt(Settings.RecentDocumentPaths.Count - 1);
        Save();
    }

    public void ClearRecentDocuments()
    {
        Settings.RecentDocumentPaths = [];
        Save();
    }

    private static string? TryFullPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;
        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception)
        {
            return path;
        }
    }

    public void Save()
    {
        Directory.CreateDirectory(DataRoot);
        File.WriteAllText(SettingsPath, JsonSerializer.Serialize(Settings, _json));
    }
}
