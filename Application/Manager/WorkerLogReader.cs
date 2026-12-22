using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace RSBot.Manager;

internal static class WorkerLogReader
{
    private const int MaxLines = 300;
    private const int MaxBytes = 128 * 1024;

    public static WorkerLogsResponse Read(string profile, int? processId)
    {
        var directory = ManagerProfileStore.GetAccountLogDirectory(profile);
        if (!Directory.Exists(directory))
            return new WorkerLogsResponse
            {
                Profile = profile,
                ProcessId = processId,
                Lines = Array.Empty<string>(),
            };

        var files = Directory.EnumerateFiles(directory, "*.log", SearchOption.AllDirectories).ToArray();
        var path = processId.HasValue
            ? files.FirstOrDefault(file =>
                Path.GetFileName(file).EndsWith($"-{processId.Value}.log", StringComparison.OrdinalIgnoreCase)
            )
            : files.OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();

        return new WorkerLogsResponse
        {
            Profile = profile,
            ProcessId = processId,
            FileName = path == null ? null : Path.GetFileName(path),
            Lines = path == null ? Array.Empty<string>() : ReadTail(path),
        };
    }

    private static string[] ReadTail(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var start = Math.Max(0, stream.Length - MaxBytes);
        stream.Seek(start, SeekOrigin.Begin);

        using var reader = new StreamReader(stream, new UTF8Encoding(false), true, 4096, leaveOpen: true);
        if (start > 0)
            reader.ReadLine();

        var lines = new Queue<string>(MaxLines);
        string line;
        while ((line = reader.ReadLine()) != null)
        {
            if (lines.Count == MaxLines)
                lines.Dequeue();
            lines.Enqueue(line);
        }

        return lines.ToArray();
    }
}

internal sealed class WorkerLogsResponse
{
    public string Profile { get; set; }
    public int? ProcessId { get; set; }
    public string FileName { get; set; }
    public string[] Lines { get; set; }
}
