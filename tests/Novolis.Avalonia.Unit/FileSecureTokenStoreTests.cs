using Novolis.Avalonia.Mobile.Desktop;

namespace Novolis.Avalonia.Unit;

public sealed class FileSecureTokenStoreTests
{
    [Test]
    public async Task RoundTripsAndRemovesAToken()
    {
        var directory = Path.Combine(Path.GetTempPath(), "novolis-token-" + Guid.NewGuid().ToString("N"));
        var store = new FileSecureTokenStore(directory);
        try
        {
            await store.SetAsync("github", "secret-token");
            await Assert.That(await store.GetAsync("github")).IsEqualTo("secret-token");
            await store.RemoveAsync("github");
            await Assert.That(await store.GetAsync("github")).IsNull();
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task WindowsCredentialTokenStore_StaysRegisteredAndRoundTrips()
    {
        var directory = Path.Combine(Path.GetTempPath(), "novolis-cred-" + Guid.NewGuid().ToString("N"));
        var store = new WindowsCredentialTokenStore(directory);
        var key = "novolis-linux-store-" + Guid.NewGuid().ToString("N");
        try
        {
            await store.SetAsync(key, "linux-or-windows-token");
            await Assert.That(await store.GetAsync(key)).IsEqualTo("linux-or-windows-token");
            if (!OperatingSystem.IsWindows())
                await Assert.That(Directory.Exists(directory)).IsTrue();
            await store.RemoveAsync(key);
            await Assert.That(await store.GetAsync(key)).IsNull();
        }
        finally
        {
            await store.RemoveAsync(key);
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }
}
