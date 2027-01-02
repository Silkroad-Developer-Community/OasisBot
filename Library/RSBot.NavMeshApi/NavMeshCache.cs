using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using RSBot.NavMeshApi.Mathematics;

namespace RSBot.NavMeshApi;

public enum NavMeshCacheResourceKind
{
    Terrain = 0,
    Dungeon = 1,
    ObjectIndex = 2,
    ObjectPath = 3,
}

public sealed class NavMeshCacheMiss
{
    public NavMeshCacheResourceKind Kind { get; }
    public RID Region { get; }
    public int ObjectIndex { get; }
    public string ObjectPath { get; }

    public NavMeshCacheMiss(
        NavMeshCacheResourceKind kind,
        RID region = default,
        int objectIndex = 0,
        string objectPath = null
    )
    {
        Kind = kind;
        Region = region;
        ObjectIndex = objectIndex;
        ObjectPath = objectPath;
    }
}

public static class NavMeshCachePaths
{
    public const int FormatVersion = 4;

    public static string GetCacheRoot(string dataPk2Path)
    {
        if (string.IsNullOrWhiteSpace(dataPk2Path))
            return null;
        var normalizedPath = Path.TrimEndingDirectorySeparator(
                Path.GetFullPath(Path.GetDirectoryName(dataPk2Path) ?? string.Empty)
            )
            .ToUpperInvariant();
        var installHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalizedPath)));
        var info = new FileInfo(dataPk2Path);
        var stamp = $"{info.Length:X}-{info.LastWriteTimeUtc.Ticks:X}";
        return Path.Combine(AppContext.BaseDirectory, "Data", "Cache", "NavMesh", installHash, stamp);
    }

    public static string GetNavigationDirectory(string cacheRoot) =>
        string.IsNullOrWhiteSpace(cacheRoot) ? null : Path.Combine(cacheRoot, "nav");

    public static string GetTerrainFile(string cacheRoot, RID region) =>
        Path.Combine(GetNavigationDirectory(cacheRoot), "terrain", $"nv_{(ushort)region:X4}.bin");

    public static string GetDungeonFile(string cacheRoot, RID region) =>
        Path.Combine(GetNavigationDirectory(cacheRoot), "dungeon", $"dof_{(ushort)region:X4}.bin");

    public static string GetObjectIndexFile(string cacheRoot, int index) =>
        Path.Combine(GetNavigationDirectory(cacheRoot), "objects", $"index_{index}.bin");

    public static string GetObjectPathFile(string cacheRoot, string path)
    {
        var key = Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes((path ?? string.Empty).ToUpperInvariant()))
        );
        return Path.Combine(GetNavigationDirectory(cacheRoot), "objects", $"path_{key}.bin");
    }
}
