using Android.Content;
using Novolis.Avalonia.Mobile;
using Novolis.IO.Platform.Android;

namespace Novolis.Avalonia.Mobile.Android;

/// <summary>Default Android app paths from <see cref="AndroidAppStorage"/>.</summary>
public sealed class AndroidAppDataPaths : IAppDataPaths
{
    /// <summary>Creates paths for the running application.</summary>
    public AndroidAppDataPaths(string productName = "BooksMobile")
        : this(
            global::Android.App.Application.Context
            ?? throw new InvalidOperationException("Android Application.Context is not available."),
            productName)
    {
    }

    /// <summary>Creates paths for the given context.</summary>
    public AndroidAppDataPaths(Context context, string productName = "BooksMobile")
        : this(OpenLocations(context, productName))
    {
    }

    static AndroidAppLocations OpenLocations(Context context, string productName)
    {
        ArgumentNullException.ThrowIfNull(context);
        // IO.Platform.Android must ship a net11.0-android TFM for Open(Context,…).
        // Until that lands (and for net11.0-only package refs), Open(string) uses
        // Application.Context — keep the Context parameter for call-site clarity.
        _ = context;
        return AndroidAppStorage.Open(productName);
    }

    /// <summary>Creates paths from an already resolved Android location set.</summary>
    public AndroidAppDataPaths(AndroidAppLocations locations)
    {
        ArgumentNullException.ThrowIfNull(locations);
        Locations = locations;
        ProductName = locations.ProductName;
        RootDirectory = locations.RootDirectory;
        WorkspaceDirectory = locations.WorkspaceDirectory;
        CacheDirectory = locations.CacheDirectory;
    }

    /// <summary>Resolved Android storage locations, including any legacy import result.</summary>
    public AndroidAppLocations Locations { get; }

    /// <inheritdoc />
    public string ProductName { get; }

    /// <inheritdoc />
    public string RootDirectory { get; }

    /// <inheritdoc />
    public string WorkspaceDirectory { get; }

    /// <inheritdoc />
    public string CacheDirectory { get; }
}
