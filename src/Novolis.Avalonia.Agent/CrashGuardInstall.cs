namespace Novolis.Avalonia.Agent;

internal static class CrashGuardInstall
{
    internal static void RegisterAppDomainHandlers()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            var ex = e.ExceptionObject as Exception
                     ?? new Exception(e.ExceptionObject?.ToString() ?? "Unknown unhandled exception");
            CrashGuard.Report(ex, "AppDomain.UnhandledException", openEditor: true, writeMiniDump: true);
        };

        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            CrashGuard.Report(e.Exception, "TaskScheduler.UnobservedTaskException", openEditor: true, writeMiniDump: false);
            e.SetObserved();
        };
    }
}