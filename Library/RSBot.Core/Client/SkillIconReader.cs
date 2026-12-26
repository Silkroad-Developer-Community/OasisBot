using System;
using RSBot.Core.Graphics;
using RSBot.FileSystem;

namespace RSBot.Core.Client;

public static class SkillIconReader
{
    public const string DefaultIconPath = "icon\\icon_default.ddj";

    public static string GetIconPath(string uiIconFile)
    {
        if (
            string.IsNullOrWhiteSpace(uiIconFile)
            || string.Equals(uiIconFile.Trim(), "xxx", StringComparison.OrdinalIgnoreCase)
        )
            return DefaultIconPath;

        var normalized = uiIconFile.Trim().Replace('/', '\\').TrimStart('\\');
        if (normalized.StartsWith("icon\\", StringComparison.OrdinalIgnoreCase))
            return normalized;

        return $"icon\\{normalized}";
    }

    public static byte[] ReadIconPng(IFileSystem mediaPk2, string uiIconFile)
    {
        if (mediaPk2 == null)
            return null;

        try
        {
            var iconFile = GetIconPath(uiIconFile);
            if (!mediaPk2.TryGetFile(iconFile, out var file))
            {
                if (!mediaPk2.TryGetFile(DefaultIconPath, out file))
                    return null;
            }

            var ddj = file.ReadAllBytes();
            if (ddj == null || ddj.Length <= 20)
                return null;

            var dds = new byte[ddj.Length - 20];
            Buffer.BlockCopy(ddj, 20, dds, 0, dds.Length);
            return DdsDecoder.ToPng(dds);
        }
        catch
        {
            return null;
        }
    }

    public static byte[] ReadIconRgba(IFileSystem mediaPk2, string uiIconFile, out int width, out int height)
    {
        width = 0;
        height = 0;
        if (mediaPk2 == null)
            return null;

        try
        {
            var iconFile = GetIconPath(uiIconFile);
            if (!mediaPk2.TryGetFile(iconFile, out var file))
            {
                if (!mediaPk2.TryGetFile(DefaultIconPath, out file))
                    return null;
            }

            var ddj = file.ReadAllBytes();
            if (ddj == null || ddj.Length <= 20)
                return null;

            var dds = new byte[ddj.Length - 20];
            Buffer.BlockCopy(ddj, 20, dds, 0, dds.Length);
            return DdsDecoder.ToRgba(dds, 1, out width, out height);
        }
        catch
        {
            return null;
        }
    }

    public static byte[] ReadArchiveIconRgba(
        IFileSystem mediaPk2,
        string archivePath,
        out int width,
        out int height
    )
    {
        width = 0;
        height = 0;
        if (string.IsNullOrWhiteSpace(archivePath))
            return null;

        var normalized = archivePath.Replace('/', '\\').TrimStart('\\');
        if (!normalized.StartsWith("icon\\", StringComparison.OrdinalIgnoreCase))
            normalized = "icon\\" + normalized;

        return ReadArchiveImageRgbaDownscaled(mediaPk2, normalized, 1, out width, out height);
    }

    public static byte[] ReadArchiveIconPng(IFileSystem mediaPk2, string archivePath)
    {
        if (string.IsNullOrWhiteSpace(archivePath))
            return null;

        var normalized = archivePath.Replace('/', '\\').TrimStart('\\');
        if (!normalized.StartsWith("icon\\", StringComparison.OrdinalIgnoreCase))
            normalized = "icon\\" + normalized;

        return ReadArchiveImagePng(mediaPk2, normalized);
    }

    public static byte[] ReadArchiveImagePng(IFileSystem mediaPk2, string archivePath, int downscale = 1)
    {
        if (mediaPk2 == null || string.IsNullOrWhiteSpace(archivePath))
            return null;

        try
        {
            var normalized = archivePath.Replace('/', '\\').TrimStart('\\');
            if (!mediaPk2.TryGetFile(normalized, out var file))
                return null;

            var ddj = file.ReadAllBytes();
            if (ddj == null || ddj.Length <= 20)
                return null;

            var dds = new byte[ddj.Length - 20];
            Buffer.BlockCopy(ddj, 20, dds, 0, dds.Length);
            return DdsDecoder.ToPng(dds, downscale);
        }
        catch
        {
            return null;
        }
    }
    public static byte[] ReadArchiveImageRgbaDownscaled(
        IFileSystem mediaPk2,
        string archivePath,
        int downscale,
        out int width,
        out int height
    )
    {
        width = 0;
        height = 0;
        if (mediaPk2 == null || string.IsNullOrWhiteSpace(archivePath))
            return null;

        try
        {
            var normalized = archivePath.Replace('/', '\\').TrimStart('\\');
            if (!mediaPk2.TryGetFile(normalized, out var file))
                return null;

            var ddj = file.ReadAllBytes();
            if (ddj == null || ddj.Length <= 20)
                return null;

            var dds = new byte[ddj.Length - 20];
            Buffer.BlockCopy(ddj, 20, dds, 0, dds.Length);
            return DdsDecoder.ToRgba(dds, downscale, out width, out height);
        }
        catch
        {
            return null;
        }
    }

    public static byte[] ReadArchiveImageRgba(
        IFileSystem mediaPk2,
        string archivePath,
        int targetWidth,
        int targetHeight
    )
    {
        if (mediaPk2 == null || string.IsNullOrWhiteSpace(archivePath))
            return null;

        try
        {
            var normalized = archivePath.Replace('/', '\\').TrimStart('\\');
            if (!mediaPk2.TryGetFile(normalized, out var file))
                return null;

            var ddj = file.ReadAllBytes();
            if (ddj == null || ddj.Length <= 20)
                return null;

            var dds = new byte[ddj.Length - 20];
            Buffer.BlockCopy(ddj, 20, dds, 0, dds.Length);
            return DdsDecoder.ToRgbaScaled(dds, targetWidth, targetHeight);
        }
        catch
        {
            return null;
        }
    }

}
