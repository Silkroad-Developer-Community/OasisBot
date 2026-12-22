using System;
using System.Collections.Concurrent;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using RSBot.Core.Client;
using RSBot.FileSystem;

namespace RSBot.Manager;

internal static class MapTileService
{
    private static readonly string CacheRoot = Path.Combine(AppContext.BaseDirectory, "Data", "Cache", "MapTiles");
    private static readonly ConcurrentDictionary<string, ClientMapSource> Sources = new(
        StringComparer.OrdinalIgnoreCase
    );

    public static byte[] GetSectorPng(
        string profile,
        byte sectorX,
        byte sectorY,
        string dungeonName = null,
        string floorName = null
    )
    {
        if (string.IsNullOrWhiteSpace(profile))
            return null;

        var source = ManagerProfileStore.GetSkillIconSource(profile);
        var mediaPk2Path = Path.Combine(source.InstallPath, "media.pk2");
        var stamp = GetMediaStamp(mediaPk2Path);
        if (stamp == null)
            return null;

        var archivePath = BuildSectorPath(sectorX, sectorY, dungeonName, floorName);
        if (archivePath == null)
            return null;
        var cacheDirectory = Path.Combine(CacheRoot, source.InstallHash, stamp);
        var cachePath = Path.Combine(cacheDirectory, ComputeHash(archivePath) + ".png");
        if (TryReadCache(cachePath, out var cached))
            return cached;

        var clientSource = Sources.GetOrAdd(source.InstallHash, _ => new ClientMapSource());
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

                var png = SkillIconReader.ReadArchiveImagePng(clientSource.MediaPk2, archivePath);
                if (png == null || png.Length == 0)
                    return null;

                WriteAtomic(cachePath, png);
                return png;
            }
            catch (Exception exception)
            {
                clientSource.Dispose();
                ManagerLog.Error($"Could not load map sector {sectorX}x{sectorY} for '{profile}': {exception.Message}");
                return null;
            }
        }
    }

    private static string BuildSectorPath(byte sectorX, byte sectorY, string dungeonName, string floorName)
    {
        var hasDungeon = !string.IsNullOrWhiteSpace(dungeonName);
        var hasFloor = !string.IsNullOrWhiteSpace(floorName);
        if (!hasDungeon && !hasFloor)
            return $"minimap\\{sectorX}x{sectorY}.ddj";
        if (!hasDungeon || !hasFloor)
            return null;

        var dungeonSegment = NormalizeSegment(dungeonName);
        var floorSegment = NormalizeSegment(floorName);
        if (dungeonSegment == null || floorSegment == null)
            return null;

        return $"minimap_d\\{dungeonSegment}\\{floorSegment}_{sectorX}x{sectorY}.ddj";
    }

    private static string NormalizeSegment(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        var trimmed = value.Trim();
        foreach (var character in trimmed)
        {
            if (!char.IsLetterOrDigit(character) && character != '_' && character != '-')
                return null;
        }
        return trimmed;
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

    private sealed class ClientMapSource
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
