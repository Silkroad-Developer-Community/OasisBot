using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace RSBot.Core.Components;

public static class ClientPathHash
{
    public static string Compute(string installPath)
    {
        if (string.IsNullOrWhiteSpace(installPath))
            throw new ArgumentException("A client install path is required.", nameof(installPath));

        var normalizedPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(installPath)).ToUpperInvariant();
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(normalizedPath));
        return Convert.ToHexString(bytes);
    }
}
