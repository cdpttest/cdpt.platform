using System;
using System.Diagnostics;

namespace CDPT.Common
{
    public static class RuntimeEnvironment
    {
        public static void EnsureProcessEnvironment(params string[] names)
        {
            foreach (var name in names)
            {
                if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(name))) continue;
                var value = Environment.GetEnvironmentVariable(name, EnvironmentVariableTarget.User)
                    ?? Environment.GetEnvironmentVariable(name, EnvironmentVariableTarget.Machine);
                if (!string.IsNullOrWhiteSpace(value))
                    Environment.SetEnvironmentVariable(name, value);
            }
        }
    }
}

namespace CDPT.Common.Logging
{
    public static class LoggingBootstrapper
    {
        public static void Load(string serviceName)
        {
            Console.WriteLine($"[CDPT] {serviceName} runner starting (net48)");
        }
    }

    public static class CdptLog
    {
        public static RunnerLogger Business(string name) => new RunnerLogger(name);

        public static void LogException(string name, Exception exception, string message, params object[] args)
        {
            var suffix = args.Length == 0 ? string.Empty : " " + string.Join(" ", args);
            Console.Error.WriteLine($"[{name}] {message}{suffix}: {exception}");
        }
    }

    public sealed class RunnerLogger
    {
        private readonly string _name;
        public RunnerLogger(string name) => _name = name;

        public void Info(string message, params object[] args) => Write("INFO", message, args);
        public void Warn(string message, params object[] args) => Write("WARN", message, args);
        public void Warn(Exception exception, string message, params object[] args) => Write("WARN", message, args, exception);
        public void Error(string message, params object[] args) => Write("ERROR", message, args);

        private void Write(string level, string message, object[] args, Exception? exception = null)
        {
            var suffix = args.Length == 0 ? string.Empty : " " + string.Join(" ", args);
            Console.Error.WriteLine($"[{_name}] {level} {message}{suffix}");
            if (exception != null) Console.Error.WriteLine(exception);
        }
    }
}
