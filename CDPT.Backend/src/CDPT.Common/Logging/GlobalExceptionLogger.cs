namespace CDPT.Common.Logging;

/// <summary>Captures process-level exceptions that happen outside MVC middleware.</summary>
public static class GlobalExceptionLogger
{
    private static readonly object Gate = new();
    private static bool _registered;

    public static void Register(string serviceName)
    {
        lock (Gate)
        {
            if (_registered) return;
            _registered = true;
            AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            {
                var exception = args.ExceptionObject as Exception
                    ?? new Exception(args.ExceptionObject?.ToString() ?? "Unknown unhandled exception.");
                CdptLog.LogException(serviceName, exception, "Unhandled process exception");
            };
            TaskScheduler.UnobservedTaskException += (_, args) =>
            {
                CdptLog.LogException(serviceName, args.Exception, "Unobserved task exception");
                args.SetObserved();
            };
        }
    }
}
