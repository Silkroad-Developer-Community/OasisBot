using System;
using System.IO;
using System.Text;

namespace RSBot.Manager;

internal static class ManagerLog
{
    private static readonly object SyncRoot = new();
    private static string _path;

    public static void Initialize()
    {
        var now = DateTime.Now;
        var directory = Path.Combine(AppContext.BaseDirectory, "User", "Logs", "Manager", now.ToString("yyyy-MM-dd"));
        Directory.CreateDirectory(directory);
        _path = Path.Combine(directory, $"manager-{now:yyyyMMdd-HHmmss}-{Environment.ProcessId}.log");
        Info("Manager starting.");
    }

    public static void Info(string message)
    {
        Write("INFO", message);
    }

    public static void Error(string message)
    {
        Write("ERROR", message);
    }

    private static void Write(string level, string message)
    {
        lock (SyncRoot)
        {
            if (string.IsNullOrEmpty(_path))
                throw new InvalidOperationException("The manager log has not been initialized.");

            File.AppendAllText(
                _path,
                $"[{DateTime.Now:O}] [{level}] {message}{Environment.NewLine}",
                new UTF8Encoding(false)
            );
        }
    }
}
