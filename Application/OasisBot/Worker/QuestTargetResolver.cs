using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using RSBot.Core;
using RSBot.Core.Objects;

namespace RSBot.Worker;

internal static class QuestTargetResolver
{
    private const string ServerDep = "server_dep\\silkroad\\textdata";
    private static readonly Lazy<QuestTargetData> Data = new(LoadData);
    private static readonly Lazy<Dictionary<string, uint>> CharacterCodes = new(LoadCharacterCodes);

    public static bool TryGetNearestPosition(
        uint characterId,
        Position origin,
        out Position position,
        out int spawnCount
    )
    {
        position = default;
        spawnCount = 0;
        if (!Data.Value.PositionsByCharacter.TryGetValue(characterId, out var positions) || positions.Count == 0)
            return false;

        spawnCount = positions.Count;
        position = positions[0];
        if (origin.Region.Id == 0)
            return true;

        var bestDistance = origin.DistanceTo(position);
        for (var index = 1; index < positions.Count; index++)
        {
            var candidate = positions[index];
            var distance = origin.DistanceTo(candidate);
            if (distance >= bestDistance)
                continue;
            position = candidate;
            bestDistance = distance;
        }

        return true;
    }

    public static bool TryGetNearestPositionInRegion(
        uint characterId,
        ushort regionId,
        Position origin,
        out Position position,
        out int spawnCount
    )
    {
        position = default;
        spawnCount = 0;
        if (
            regionId == 0
            || !Data.Value.PositionsByCharacter.TryGetValue(characterId, out var positions)
            || positions.Count == 0
        )
            return false;

        var found = false;
        var bestDistance = double.MaxValue;
        foreach (var candidate in positions)
        {
            if (candidate.Region.Id != regionId)
                continue;
            spawnCount++;
            var distance = origin.Region.Id == 0 ? 0 : origin.DistanceTo(candidate);
            if (found && distance >= bestDistance)
                continue;
            position = candidate;
            bestDistance = distance;
            found = true;
        }
        return found;
    }

    public static bool TryGetCharacterIdByCodeName(string codeName, out uint characterId)
    {
        characterId = 0;
        if (string.IsNullOrWhiteSpace(codeName))
            return false;
        return CharacterCodes.Value.TryGetValue(codeName.Trim(), out characterId);
    }

    public static IReadOnlyList<string> GetMonsterCodes(string questCode)
    {
        if (string.IsNullOrWhiteSpace(questCode))
            return Array.Empty<string>();
        return Data.Value.MonsterCodesByQuest.TryGetValue(questCode, out var codes) ? codes : Array.Empty<string>();
    }

    public static IReadOnlyList<string> GetNpcCodes(string questCode, bool preferEnd)
    {
        if (string.IsNullOrWhiteSpace(questCode) || !Data.Value.NpcCodesByQuest.TryGetValue(questCode, out var entry))
            return Array.Empty<string>();

        if (preferEnd && entry.End.Count > 0)
            return entry.End;
        return entry.Start.Count > 0 ? entry.Start : entry.End;
    }

    private static Dictionary<string, uint> LoadCharacterCodes()
    {
        var result = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
        var fileSystem = Game.MediaPk2;
        if (fileSystem == null)
            return result;

        var fileNames = new List<string>();
        if (fileSystem.TryGetFile($"{ServerDep}\\CharacterData.txt", out var listFile) && listFile != null)
        {
            using var listStream = listFile.OpenRead().GetStream();
            using var listReader = new StreamReader(listStream, Encoding.UTF8, true);
            while (!listReader.EndOfStream)
            {
                var line = listReader.ReadLine();
                if (string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith("//", StringComparison.Ordinal))
                    continue;
                fileNames.Add(line.Trim());
            }
        }

        if (fileNames.Count > 0)
        {
            foreach (var file in fileSystem.GetFileList(ServerDep, fileNames.ToArray()))
            {
                using var stream = file.OpenRead().GetStream();
                using var reader = new StreamReader(stream, Encoding.UTF8, true);
                while (!reader.EndOfStream)
                {
                    var line = reader.ReadLine();
                    if (string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith("//", StringComparison.Ordinal))
                        continue;
                    var parts = line.Split('\t');
                    if (parts.Length < 3)
                        continue;
                    if (
                        !uint.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)
                        || string.IsNullOrWhiteSpace(parts[2])
                    )
                        continue;
                    var code = parts[2].Trim();
                    if (code.Length == 0 || code.Equals("xxx", StringComparison.OrdinalIgnoreCase))
                        continue;
                    result[code] = id;
                }
            }
        }

        return result;
    }

    private static QuestTargetData LoadData()
    {
        var data = new QuestTargetData();
        if (Game.MediaPk2 == null)
            return data;

        LoadNpcPositions(data);
        LoadQuestMonsterCodes(data);
        LoadQuestNpcCodes(data);
        return data;
    }

    private static void LoadNpcPositions(QuestTargetData data)
    {
        foreach (var line in ReadLines("npcpos.txt"))
        {
            var parts = line.Split('\t');
            if (parts.Length < 5)
                continue;
            if (
                !uint.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var characterId)
                || !ushort.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var region)
                || !float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var x)
                || !float.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var z)
                || !float.TryParse(parts[4], NumberStyles.Float, CultureInfo.InvariantCulture, out var y)
            )
                continue;

            if (!data.PositionsByCharacter.TryGetValue(characterId, out var positions))
                data.PositionsByCharacter[characterId] = positions = new List<Position>();

            positions.Add(new Position(new Region(region), x, y, z));
        }
    }

    private static void LoadQuestMonsterCodes(QuestTargetData data)
    {
        foreach (var line in ReadLines("quest.txt"))
        {
            var parts = line.Split('\t');
            if (parts.Length < 12)
                continue;

            var questCode = parts[2].Trim();
            if (string.IsNullOrEmpty(questCode))
                continue;

            var codes = ParseCodeList(parts[11]);
            if (codes.Count == 0)
                continue;

            if (!data.MonsterCodesByQuest.TryGetValue(questCode, out var list))
                data.MonsterCodesByQuest[questCode] = list = new List<string>();

            AddUnique(list, codes);
        }
    }

    private static void LoadQuestNpcCodes(QuestTargetData data)
    {
        foreach (var line in ReadLines("questcontentsdata.txt"))
        {
            var parts = line.Split('\t');
            if (parts.Length == 0)
                continue;

            var questCode = parts[0].Trim();
            if (string.IsNullOrEmpty(questCode) || questCode.Equals("xxx", StringComparison.OrdinalIgnoreCase))
                continue;

            var startCodes = ParseCodeList(parts.Length > 17 ? parts[17] : string.Empty);
            var endCodes = ParseCodeList(parts.Length > 18 ? parts[18] : string.Empty);
            if (startCodes.Count == 0 && endCodes.Count == 0)
                continue;

            if (!data.NpcCodesByQuest.TryGetValue(questCode, out var entry))
                data.NpcCodesByQuest[questCode] = entry = new QuestNpcEntry();

            AddUnique(entry.Start, startCodes);
            AddUnique(entry.End, endCodes);
        }
    }

    private static List<string> ParseCodeList(string raw)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(raw))
            return result;

        foreach (var token in raw.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var code = token.Trim();
            if (code.Length == 0 || code.Equals("xxx", StringComparison.OrdinalIgnoreCase))
                continue;
            result.Add(code);
        }
        return result;
    }

    private static void AddUnique(List<string> target, IEnumerable<string> values)
    {
        foreach (var value in values)
        {
            if (target.Exists(existing => string.Equals(existing, value, StringComparison.OrdinalIgnoreCase)))
                continue;
            target.Add(value);
        }
    }

    private static IEnumerable<string> ReadLines(string fileName)
    {
        var fileSystem = Game.MediaPk2;
        if (fileSystem == null || !fileSystem.TryGetFile($"{ServerDep}\\{fileName}", out var file) || file == null)
            yield break;

        using var stream = file.OpenRead().GetStream();
        using var reader = new StreamReader(stream, Encoding.UTF8, true);
        while (!reader.EndOfStream)
        {
            var line = reader.ReadLine();
            if (string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith("//", StringComparison.Ordinal))
                continue;
            yield return line;
        }
    }

    private sealed class QuestTargetData
    {
        public Dictionary<uint, List<Position>> PositionsByCharacter { get; } = new();
        public Dictionary<string, List<string>> MonsterCodesByQuest { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, QuestNpcEntry> NpcCodesByQuest { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private sealed class QuestNpcEntry
    {
        public List<string> Start { get; } = new();
        public List<string> End { get; } = new();
    }
}
