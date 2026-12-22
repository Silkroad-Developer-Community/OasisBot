using System;
using System.Collections.Generic;
using System.Linq;
using RSBot.Core.Client.ReferenceObjects;

namespace RSBot.Core.Components;

public static class CharacterAppearance
{
    private static readonly object PortraitLock = new();
    private static volatile Dictionary<uint, string> _portraitFiles;

    public static string GetRace(uint modelId)
    {
        if (modelId == 0 || Game.ReferenceManager == null)
            return string.Empty;

        if (!Game.ReferenceManager.CharacterData.TryGetValue(modelId, out var record) || record == null)
            return string.Empty;

        var codeName = record.CodeName ?? string.Empty;
        if (codeName.StartsWith("CHAR_CH_", StringComparison.OrdinalIgnoreCase))
            return "Chinese";
        if (codeName.StartsWith("CHAR_EU_", StringComparison.OrdinalIgnoreCase))
            return "European";

        return GetRaceName(record.Country);
    }

    public static string GetRaceName(ObjectCountry country)
    {
        return country switch
        {
            ObjectCountry.Chinese => "Chinese",
            ObjectCountry.Europe => "European",
            _ => string.Empty,
        };
    }

    public static string GetPortraitFile(uint modelId)
    {
        if (modelId == 0 || Game.ReferenceManager == null)
            return null;

        var map = GetPortraitFiles();
        if (map == null)
            return null;

        return map.TryGetValue(modelId, out var file) ? file : null;
    }

    private static Dictionary<uint, string> GetPortraitFiles()
    {
        var existing = _portraitFiles;
        if (existing != null)
            return existing;

        var referenceManager = Game.ReferenceManager;
        if (
            referenceManager == null
            || referenceManager.CharacterData == null
            || referenceManager.CharacterData.Count == 0
        )
            return null;

        lock (PortraitLock)
        {
            if (_portraitFiles != null)
                return _portraitFiles;

            var map = new Dictionary<uint, string>();
            AddPortraitFiles(map, referenceManager.CharacterData, "CHAR_CH_MAN_", "char_ch_man");
            AddPortraitFiles(map, referenceManager.CharacterData, "CHAR_CH_WOMAN_", "char_ch_woman");
            AddPortraitFiles(map, referenceManager.CharacterData, "CHAR_EU_MAN_", "char_eu_man");
            AddPortraitFiles(map, referenceManager.CharacterData, "CHAR_EU_WOMAN_", "char_eu_woman");
            _portraitFiles = map;
            return map;
        }
    }

    private static void AddPortraitFiles(
        Dictionary<uint, string> map,
        IReadOnlyDictionary<uint, RefObjChar> characterData,
        string prefix,
        string filePrefix
    )
    {
        var ordered = characterData
            .Values.Where(item =>
                item?.CodeName != null && item.CodeName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            )
            .OrderBy(item => item.ID)
            .ToList();
        for (var index = 0; index < ordered.Count; index++)
            map[ordered[index].ID] = $"{filePrefix}{index + 1}";
    }
}
