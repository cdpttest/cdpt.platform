using NLog;

namespace CDPT.Common.Logging;

/// <summary>Small typed facade over NLog so request/business/external/exception streams stay separate.</summary>
public static class CdptLog
{
    public static ILogger Business(string module) => LogManager.GetLogger($"CDPT.Business.{module}");
    public static ILogger Request(string module) => LogManager.GetLogger($"CDPT.Request.{module}");
    public static ILogger External(string module) => LogManager.GetLogger($"CDPT.External.{module}");
    public static ILogger Exception(string module) => LogManager.GetLogger($"CDPT.Exception.{module}");
    public static ILogger Debug(string module) => LogManager.GetLogger($"CDPT.Debug.{module}");

    public static void LogException(string module, Exception exception, string message, params object?[] args) =>
        Exception(module).Error(exception, message, args);
}
