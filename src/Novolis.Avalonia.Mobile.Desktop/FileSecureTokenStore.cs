using System.Text;
using Novolis.Avalonia.Mobile;

namespace Novolis.Avalonia.Mobile.Desktop;

/// <summary>Stores OAuth tokens in a user-only directory. Linux desktop hosts use this backend.</summary>
public sealed class FileSecureTokenStore : ISecureTokenStore
{
    readonly string _directory;

    /// <summary>Creates a store under <paramref name="directory"/>.</summary>
    public FileSecureTokenStore(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        _directory = directory;
        Directory.CreateDirectory(_directory);
        RestrictDirectory(_directory);
    }

    /// <inheritdoc />
    public async Task<string?> GetAsync(string key, CancellationToken cancellationToken = default)
    {
        var path = PathFor(key);
        if (!File.Exists(path))
            return null;
        return await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task SetAsync(string key, string value, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(value);
        var path = PathFor(key);
        await File.WriteAllTextAsync(path, value, cancellationToken).ConfigureAwait(false);
        RestrictFile(path);
    }

    /// <inheritdoc />
    public Task RemoveAsync(string key, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var path = PathFor(key);
        if (File.Exists(path))
            File.Delete(path);
        return Task.CompletedTask;
    }

    string PathFor(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        var safe = Convert.ToHexString(Encoding.UTF8.GetBytes(key.Trim()));
        return Path.Combine(_directory, safe + ".token");
    }

    static void RestrictDirectory(string directory)
    {
        if (OperatingSystem.IsWindows())
            return;
        File.SetUnixFileMode(
            directory,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    static void RestrictFile(string path)
    {
        if (OperatingSystem.IsWindows())
            return;
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }
}
