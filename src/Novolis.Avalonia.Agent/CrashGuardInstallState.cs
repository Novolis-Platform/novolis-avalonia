namespace Novolis.Avalonia.Agent;

internal static class CrashGuardInstallState
{
    internal static bool TryBeginInstall(string appName, out string error)
    {
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(appName))
        {
            error = "App name required.";
            return false;
        }

        return true;
    }

    internal static bool TryClaimInstall(ref bool installed)
    {
        if (installed)
            return false;
        installed = true;
        return true;
    }
}