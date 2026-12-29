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
    private static readonly ConcurrentDictionary<string, byte> MissingSectors = new(StringComparer.OrdinalIgnoreCase);
    public static byte[] EmptySectorWebP { get; } =
        Convert.FromBase64String(
            "UklGRkAAAABXRUJQVlA4WAoAAAAQAAAAAAAAAAAAQUxQSAIAAAAAAFZQOCAYAAAAMAEAnQEqAQABAAIANCWkAANwAP77/VAA"
        );

    public static byte[] GetSectorWebP(
        string profile,
        byte sectorX,
        byte sectorY,
        string dungeonName = null,
        string floorName = null,
        int downscale = 1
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
        downscale = Math.Clamp(downscale, 1, 4);
        var cacheKey = downscale > 1 ? $"{archivePath}|s{downscale}" : archivePath;
        var cacheDirectory = Path.Combine(CacheRoot, source.InstallHash, stamp);
        var cachePath = Path.Combine(cacheDirectory, ComputeHash(cacheKey) + ".webp");
        if (TryReadCache(cachePath, out var cached))
            return cached;

        var missingKey = $"{source.InstallHash}|{stamp}|{archivePath}";
        if (MissingSectors.ContainsKey(missingKey))
            return null;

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

                var rgba = SkillIconReader.ReadArchiveImageRgbaDownscaled(
                    clientSource.MediaPk2,
                    archivePath,
                    downscale,
                    out var width,
                    out var height
                );
                var webp = WebPEncoder.Encode(rgba, width, height);
                if (webp == null || webp.Length == 0)
                {
                    if (MissingSectors.Count > 4096)
                        MissingSectors.Clear();
                    MissingSectors[missingKey] = 1;
                    return null;
                }

                WriteAtomic(cachePath, webp);
                return webp;
            }
            catch (Exception exception)
            {
                clientSource.Dispose();
                ManagerLog.Error($"Could not load map sector {sectorX}x{sectorY} for '{profile}': {exception.Message}");
                return null;
            }
        }
    }

    public const int OverviewSectors = 16;
    public const int OverviewPixelsPerSector = 24;
    public const int OverviewSize = OverviewSectors * OverviewPixelsPerSector;
    public const int OverviewByteLength = OverviewSize * OverviewSize * 4;

    public static byte[] GetOverviewRgba(string profile, int groupX, int groupY)
    {
        if (string.IsNullOrWhiteSpace(profile) || groupX < 0 || groupY < 0 || groupX > 15 || groupY > 15)
            return null;

        var source = ManagerProfileStore.GetSkillIconSource(profile);
        var mediaPk2Path = Path.Combine(source.InstallPath, "media.pk2");
        var stamp = GetMediaStamp(mediaPk2Path);
        if (stamp == null)
            return null;

        var cacheDirectory = Path.Combine(CacheRoot, source.InstallHash, stamp, "overview");
        var cachePath = Path.Combine(cacheDirectory, $"{groupX}x{groupY}.rgba");
        if (TryReadCache(cachePath, out var cached) && cached.Length == OverviewByteLength)
            return cached;

        var result = new byte[OverviewByteLength];
        try
        {
            using var media = new PackFileSystem(mediaPk2Path, source.Pk2Key);
            for (var pixelRow = 0; pixelRow < OverviewSectors; pixelRow++)
            {
                // Map rows are top-down; sector Y increases toward the top of the map.
                var sectorY = groupY * OverviewSectors + (OverviewSectors - 1 - pixelRow);
                if (sectorY < 0 || sectorY > 255)
                    continue;

                for (var pixelCol = 0; pixelCol < OverviewSectors; pixelCol++)
                {
                    var sectorX = groupX * OverviewSectors + pixelCol;
                    if (sectorX < 0 || sectorX > 255)
                        continue;

                    var archivePath = BuildSectorPath((byte)sectorX, (byte)sectorY, null, null);
                    if (archivePath == null)
                        continue;

                    var sectorRgba = SkillIconReader.ReadArchiveImageRgba(
                        media,
                        archivePath,
                        OverviewPixelsPerSector,
                        OverviewPixelsPerSector
                    );
                    if (sectorRgba == null || sectorRgba.Length == 0)
                        continue;

                    for (var row = 0; row < OverviewPixelsPerSector; row++)
                    {
                        var sourceOffset = row * OverviewPixelsPerSector * 4;
                        var destinationOffset =
                            (
                                (pixelRow * OverviewPixelsPerSector + row) * OverviewSize
                                + pixelCol * OverviewPixelsPerSector
                            ) * 4;
                        Buffer.BlockCopy(
                            sectorRgba,
                            sourceOffset,
                            result,
                            destinationOffset,
                            OverviewPixelsPerSector * 4
                        );
                    }
                }
            }

            WriteAtomic(cachePath, result);
            return result;
        }
        catch (Exception exception)
        {
            ManagerLog.Error(
                $"Could not build map overview tile {groupX}x{groupY} for '{profile}': {exception.Message}"
            );
            return result;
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
