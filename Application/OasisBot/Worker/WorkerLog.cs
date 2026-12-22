using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using RSBot.Core;
using RSBot.Core.Components;

namespace RSBot.Worker;

internal static class WorkerLog
{
    public static TextWriter Open(string profile, string character = null)
    {
        var timestamp = DateTime.Now;
        var path = UserLogPaths.GetWorkerLogFile(profile, character, timestamp, Process.GetCurrentProcess().Id);
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var writer = new StreamWriter(
            new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read),
            new UTF8Encoding(false)
        )
        {
            AutoFlush = true,
        };
        var characterInfo = string.IsNullOrWhiteSpace(character) ? string.Empty : $" for character '{character}'";
        writer.WriteLine($"[{DateTime.Now:O}] Worker started for profile '{profile}'{characterInfo}.");
        return TextWriter.Synchronized(writer);
    }
}
