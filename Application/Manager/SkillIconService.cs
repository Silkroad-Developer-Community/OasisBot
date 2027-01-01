using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using RSBot.Core.Client;
using RSBot.FileSystem;

namespace RSBot.Manager;

internal static class SkillIconService
{
    private static readonly string CacheRoot = Path.Combine(AppContext.BaseDirectory, "Data", "Cache", "Icons");
    private static readonly ConcurrentDictionary<string, ClientIconSource> Sources = new(
        StringComparer.OrdinalIgnoreCase
    );

    public static byte[] GetIconWebP(string profile, uint skillId)
    {
        ManagerReferenceService.EnsureDatabase(profile);
        var source = ManagerProfileStore.GetSkillIconSource(profile);
        if (!ReferenceDataCache.TryGetCachedSkillIconFile(source.InstallPath, skillId, out var uiIconFile))
            return null;

        var iconFile = SkillIconReader.GetIconPath(uiIconFile);
        return GetIconWebP(profile, source, iconFile, uiIconFile);
    }

    public static byte[] GetCharacterPortraitWebP(string profile, string portraitFile)
    {
        if (
            string.IsNullOrWhiteSpace(portraitFile)
            || portraitFile.Length > 32
            || portraitFile.Contains("..", StringComparison.Ordinal)
            || portraitFile.Contains('\\')
            || portraitFile.Contains('/')
            || portraitFile.Contains(':')
            || !portraitFile.All(character => char.IsLetterOrDigit(character) || character == '_')
        )
            return null;

        var source = ManagerProfileStore.GetSkillIconSource(profile);
        var archivePath = $"interface\\character\\{portraitFile}.ddj";
        return GetIconWebP(profile, source, archivePath, archivePath);
    }

    public static byte[] GetIconWebPByPath(string profile, string iconPath)
    {
        if (string.IsNullOrWhiteSpace(iconPath))
            return null;

        var source = ManagerProfileStore.GetSkillIconSource(profile);
        var normalized = NormalizeArchiveIconPath(iconPath);
        if (normalized == null)
            return null;

        return GetIconWebP(profile, source, normalized, normalized);
    }

    private static string NormalizeArchiveIconPath(string iconPath)
    {
        var normalized = iconPath.Trim().Replace('/', '\\').TrimStart('\\');
        if (normalized.Length == 0 || normalized.Contains("..", StringComparison.Ordinal) || normalized.Contains(':'))
            return null;

        if (
            !normalized.StartsWith("icon\\", StringComparison.OrdinalIgnoreCase)
            && !normalized.StartsWith("interface\\", StringComparison.OrdinalIgnoreCase)
        )
            normalized = "icon\\" + normalized;

        return normalized;
    }

    private static byte[] GetIconWebP(
        string profile,
        (string InstallHash, string InstallPath, string Pk2Key) source,
        string cacheIconFile,
        string readIconTarget
    )
    {
        var mediaPk2Path = Path.Combine(source.InstallPath, "media.pk2");
        var stamp = GetMediaStamp(mediaPk2Path);
        if (stamp == null)
            return null;

        var cacheDirectory = Path.Combine(CacheRoot, source.InstallHash, stamp);
        var cachePath = Path.Combine(cacheDirectory, ComputeHash(cacheIconFile) + ".webp");
        if (TryReadCache(cachePath, out var cached))
            return cached;

        var clientSource = Sources.GetOrAdd(source.InstallHash, _ => new ClientIconSource());
        lock (clientSource.SyncRoot)
        {
            if (TryReadCache(cachePath, out cached))
                return cached;

            try
            {
                if (
                    clientSource.MediaPk2 == null
                    || !string.Equals(clientSource.MediaPath, mediaPk2Path, StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(clientSource.MediaStamp, stamp, StringComparison.Ordinal)
                )
                {
                    clientSource.Dispose();
                    clientSource.MediaPath = mediaPk2Path;
                    clientSource.MediaStamp = stamp;
                    clientSource.MediaPk2 = new PackFileSystem(mediaPk2Path, source.Pk2Key);
                }

                int width;
                int height;
                byte[] rgba;
                if (readIconTarget.StartsWith("icon\\", StringComparison.OrdinalIgnoreCase))
                    rgba = SkillIconReader.ReadArchiveIconRgba(
                        clientSource.MediaPk2,
                        readIconTarget,
                        out width,
                        out height
                    );
                else if (readIconTarget.StartsWith("interface\\", StringComparison.OrdinalIgnoreCase))
                    rgba = SkillIconReader.ReadArchiveImageRgbaDownscaled(
                        clientSource.MediaPk2,
                        readIconTarget,
                        1,
                        out width,
                        out height
                    );
                else
                    rgba = SkillIconReader.ReadIconRgba(clientSource.MediaPk2, readIconTarget, out width, out height);
                var webp = WebPEncoder.Encode(rgba, width, height);
                if (webp == null || webp.Length == 0)
                    return null;

                WriteAtomic(cachePath, webp);
                return webp;
            }
            catch (Exception exception)
            {
                clientSource.Dispose();
                ManagerLog.Error($"Could not load skill icon for profile '{profile}': {exception.Message}");
                return null;
            }
        }
    }

    private static bool TryReadCache(string cachePath, out byte[] bytes)
    {
        bytes = null;
        if (!File.Exists(cachePath))
            return false;

        try
        {
            var content = File.ReadAllBytes(cachePath);
            if (content.Length == 0)
                return false;

            bytes = content;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string GetMediaStamp(string mediaPk2Path)
    {
        try
        {
            var info = new FileInfo(mediaPk2Path);
            if (!info.Exists)
                return null;

            return $"{info.Length:X}-{info.LastWriteTimeUtc.Ticks:X}";
        }
        catch
        {
            return null;
        }
    }

    private static string ComputeHash(string value)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(value.ToUpperInvariant()));
        return Convert.ToHexString(bytes);
    }

    private static void WriteAtomic(string path, byte[] content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        var temporaryPath = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllBytes(temporaryPath, content);
            File.Move(temporaryPath, path, true);
        }
        catch
        {
            if (File.Exists(temporaryPath))
                File.Delete(temporaryPath);
            throw;
        }
    }

    private sealed class ClientIconSource
    {
        public object SyncRoot { get; } = new();
        public string MediaPath { get; set; }
        public string MediaStamp { get; set; }
        public PackFileSystem MediaPk2 { get; set; }

        public void Dispose()
        {
            try
            {
                MediaPk2?.Dispose();
            }
            catch
            {
                // Ignore cleanup failures while replacing a stale archive handle.
            }

            MediaPk2 = null;
        }
    }
}
