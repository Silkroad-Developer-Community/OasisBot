using System;
using System.Collections.Generic;
using System.Linq;

namespace RSBot.Core.Client;

public sealed class ReferenceLanguageDefinition
{
    public ReferenceLanguageDefinition(string name, params string[] markers)
    {
        Name = name;
        Markers = markers;
    }

    public string Name { get; }
    public string[] Markers { get; }
}

public static class ReferenceLanguageDetector
{
    public const string AutoLanguage = "auto";

    private static readonly HashSet<string> ProbeKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "UIIS_STT_INSTALL_FOLDER",
        "UIIS_STT_MSG_INSTALL_START",
        "UIIT_STT_WIZARD",
    };

    private static readonly ReferenceLanguageDefinition[] Definitions =
    {
        new("Korean", "설치 폴더", "위저드"),
        new("ChineseTraditional", "安裝資料夾", "元素使"),
        new("ChineseSimplified", "安装文件夹", "法师"),
        new("German", "Installationsordner", "Zauberer"),
        new("Japanese", "インストールフォルダ", "ウィザード"),
        new("English", "Installation Folder", "Wizard"),
        new(
            "Vietnamese",
            "Thư mục cài đặt",
            "Th\u00ad m\u00f4c c\u00b5i \u00ae\u00c6t",
            "Pháp Thủy",
            "Ph\u00ef Th\u00f1y"
        ),
        new("Portuguese", "Pasta de instalação"),
        new("Russian", "Путь:", "Маг", "Папка установки", "Папка для установки", "Каталог установки"),
        new("Turkish", "Yükleme Klasörü", "Büyücü"),
        new("Spanish", "Carpeta de instalación"),
        new("Arabic", "مجلد التنصيب", "الساحر"),
    };

    private static readonly Dictionary<string, ReferenceLanguageDefinition> DefinitionsByName = Definitions
        .DistinctBy(definition => definition.Name)
        .ToDictionary(definition => definition.Name, StringComparer.OrdinalIgnoreCase);

    private static readonly Dictionary<string, HashSet<string>> MarkersByName = DefinitionsByName.ToDictionary(
        pair => pair.Key,
        pair => new HashSet<string>(pair.Value.Markers, StringComparer.OrdinalIgnoreCase),
        StringComparer.OrdinalIgnoreCase
    );

    private static readonly Dictionary<string, string> MarkerToLanguage = BuildMarkerLanguageMap();

    public static IReadOnlyList<ReferenceLanguageDefinition> Languages => Definitions;

    public static string GetLanguageName(GameClientType clientType)
    {
        return clientType switch
        {
            GameClientType.Korean => "Korean",
            GameClientType.Taiwan_Old or GameClientType.Taiwan => "ChineseTraditional",
            GameClientType.Chinese_Old or GameClientType.Chinese => "ChineseSimplified",
            GameClientType.Japanese_Old or GameClientType.Japanese => "Japanese",
            GameClientType.RuSro => "Russian",
            GameClientType.Turkey => "Turkish",
            GameClientType.Vietnam
            or GameClientType.Vietnam193
            or GameClientType.Vietnam274
            or GameClientType.VTC_Game => "Vietnamese",
            _ => "English",
        };
    }

    public static int GetFallbackColumn(GameClientType clientType)
    {
        return clientType switch
        {
            GameClientType.RuSro => 12,
            GameClientType.Japanese or GameClientType.Japanese_Old => 9,
            _ => 8,
        };
    }

    public static bool TryGetLanguage(string name, out ReferenceLanguageDefinition definition)
    {
        definition = null;
        if (string.IsNullOrWhiteSpace(name) || name.Equals(AutoLanguage, StringComparison.OrdinalIgnoreCase))
            return false;
        return DefinitionsByName.TryGetValue(name.Trim(), out definition);
    }

    public static string ResolveLanguageName(GameClientType clientType, string configuredLanguage)
    {
        return TryGetLanguage(configuredLanguage, out var definition)
            ? definition.Name
            : GetLanguageName(clientType);
    }

    public static string GetCacheTableName(string languageName)
    {
        string suffix = new string(
            (languageName ?? string.Empty)
                .Where(character => char.IsLetterOrDigit(character))
                .ToArray()
        ).ToLowerInvariant();
        if (suffix.Length == 0)
            suffix = "detected";
        return $"ref_text_lang_{suffix}";
    }

    public static int ResolveColumn(
        GameClientType clientType,
        IEnumerable<string> lines,
        out string languageName,
        out bool detected
    )
    {
        return ResolveColumn(clientType, null, lines, out languageName, out detected);
    }

    public static int ResolveColumn(
        GameClientType clientType,
        string configuredLanguage,
        IEnumerable<string> lines,
        out string languageName,
        out bool detected
    )
    {
        languageName = ResolveLanguageName(clientType, configuredLanguage);
        int column = DetectColumn(lines, languageName);
        detected = column >= 0;
        return detected ? column : GetFallbackColumn(clientType);
    }

    public static int DetectColumn(IEnumerable<string> lines, string languageName)
    {
        if (lines == null || string.IsNullOrWhiteSpace(languageName))
            return -1;
        if (!MarkersByName.TryGetValue(languageName, out var markers))
            return -1;

        foreach (string line in lines)
        {
            if (string.IsNullOrWhiteSpace(line))
                continue;

            string[] parts = line.Split('\t');
            if (parts.Length <= 3)
                continue;

            int keyIndex = -1;
            int searchLimit = Math.Min(parts.Length, 3);
            for (int index = 0; index < searchLimit; index++)
            {
                if (ProbeKeys.Contains(parts[index].Trim()))
                {
                    keyIndex = index;
                    break;
                }
            }
            if (keyIndex < 0)
                continue;

            for (int column = keyIndex + 1; column < parts.Length; column++)
            {
                string value = Normalize(parts[column]);
                if (value.Length > 0 && markers.Contains(value))
                    return column;
            }
        }

        return -1;
    }

    public static string[] GetAvailableLanguages(IEnumerable<string> lines)
    {
        if (lines == null)
            return Array.Empty<string>();

        var available = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string line in lines)
        {
            if (string.IsNullOrWhiteSpace(line))
                continue;

            string[] parts = line.Split('\t');
            if (parts.Length <= 3)
                continue;

            int keyIndex = FindProbeKeyIndex(parts);
            if (keyIndex < 0)
                continue;

            for (int column = keyIndex + 1; column < parts.Length; column++)
            {
                string value = Normalize(parts[column]);
                if (value.Length > 0 && MarkerToLanguage.TryGetValue(value, out string languageName))
                    available.Add(languageName);
            }
        }

        return Definitions
            .Where(definition => available.Contains(definition.Name))
            .Select(definition => definition.Name)
            .ToArray();
    }

    public static string GetLanguageNameForColumn(IEnumerable<string> lines, int column)
    {
        if (lines == null || column < 0)
            return string.Empty;

        foreach (string line in lines)
        {
            if (string.IsNullOrWhiteSpace(line))
                continue;

            string[] parts = line.Split('\t');
            if (parts.Length <= column)
                continue;

            int keyIndex = -1;
            int searchLimit = Math.Min(parts.Length, 3);
            for (int index = 0; index < searchLimit; index++)
            {
                if (ProbeKeys.Contains(parts[index].Trim()))
                {
                    keyIndex = index;
                    break;
                }
            }
            if (keyIndex < 0 || column <= keyIndex)
                continue;

            string value = Normalize(parts[column]);
            if (value.Length == 0)
                continue;

            foreach (var definition in Definitions)
            {
                if (MarkersByName[definition.Name].Contains(value))
                    return definition.Name;
            }
        }

        return string.Empty;
    }

    private static Dictionary<string, string> BuildMarkerLanguageMap()
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var definition in Definitions)
        {
            foreach (string marker in definition.Markers)
            {
                string normalized = Normalize(marker);
                if (normalized.Length > 0 && !result.ContainsKey(normalized))
                    result[normalized] = definition.Name;
            }
        }
        return result;
    }

    private static int FindProbeKeyIndex(string[] parts)
    {
        int searchLimit = Math.Min(parts.Length, 3);
        for (int index = 0; index < searchLimit; index++)
        {
            if (ProbeKeys.Contains(parts[index].Trim()))
                return index;
        }
        return -1;
    }

    private static string Normalize(string value)
    {
        return string.IsNullOrEmpty(value) ? string.Empty : value.Trim().TrimStart('\uFEFF');
    }
}
