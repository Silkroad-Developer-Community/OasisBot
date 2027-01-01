using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using RSBot.FileSystem;

namespace RSBot.Manager;

internal static class SkillTreeService
{
    private const int AttackParamCode = 6386804;
    private const string MasteryDataFile = "server_dep\\silkroad\\textdata\\SkillMasteryData.txt";
    private const string SkillGroupFile = "server_dep\\silkroad\\textdata\\skillgroup.txt";
    private static readonly object SyncRoot = new();
    private static readonly ConcurrentDictionary<string, CachedSkillTree> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    public static SkillTreeResponse GetSkillTree(string profile)
    {
        try
        {
            var ensureError = ManagerReferenceService.EnsureDatabase(profile);
            if (!string.IsNullOrWhiteSpace(ensureError))
                return new SkillTreeResponse
                {
                    Available = false,
                    Error = $"Could not build reference data: {ensureError}",
                };

            var source = ManagerProfileStore.GetSkillIconSource(profile);
            var databasePath = Path.Combine(
                AppContext.BaseDirectory,
                "Data",
                "References",
                source.InstallHash + ".sqlite"
            );
            if (!File.Exists(databasePath))
                return new SkillTreeResponse
                {
                    Available = false,
                    Error = "Reference cache is unavailable for this client.",
                };

            var info = new FileInfo(databasePath);
            var stamp = $"{info.Length:X}-{info.LastWriteTimeUtc.Ticks:X}";
            if (Cache.TryGetValue(source.InstallHash, out var cached) && cached.Stamp == stamp)
                return cached.Tree;

            lock (SyncRoot)
            {
                if (Cache.TryGetValue(source.InstallHash, out cached) && cached.Stamp == stamp)
                    return cached.Tree;

                var tree = BuildSkillTree(databasePath, source.InstallPath, source.Pk2Key);
                Cache[source.InstallHash] = new CachedSkillTree { Stamp = stamp, Tree = tree };
                return tree;
            }
        }
        catch (Exception exception)
        {
            ManagerLog.Error($"Could not load skill tree for profile '{profile}': {exception.Message}");
            return new SkillTreeResponse { Available = false, Error = exception.Message };
        }
    }

    public static bool TryGetMasteryIconFile(string profile, uint masteryId, out string iconFile)
    {
        iconFile = null;
        var tree = GetSkillTree(profile);
        var mastery = tree.Masteries.FirstOrDefault(item => item.Id == masteryId);
        if (mastery == null || string.IsNullOrWhiteSpace(mastery.IconFile))
            return false;

        iconFile = mastery.IconFile;
        return true;
    }

    public static bool TryGetGroupIconFile(string profile, uint masteryId, int page, int row, out string iconFile)
    {
        iconFile = null;
        var tree = GetSkillTree(profile);
        var mastery = tree.Masteries.FirstOrDefault(item => item.Id == masteryId && item.Page == page)
            ?? tree.Masteries.FirstOrDefault(item => item.Id == masteryId);
        var treeRow = mastery?.Rows.FirstOrDefault(item => item.RowIndex == row);
        if (treeRow == null || string.IsNullOrWhiteSpace(treeRow.IconFile))
            return false;

        iconFile = treeRow.IconFile;
        return true;
    }

    private static SkillTreeResponse BuildSkillTree(string databasePath, string installPath, string pk2Key)
    {
        using var connection = new SqliteConnection(
            new SqliteConnectionStringBuilder
            {
                DataSource = databasePath,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = true,
            }.ToString()
        );
        connection.Open();

        var texts = LoadTexts(connection);
        var masteryRows = LoadMasteries(connection);
        var skills = LoadSkills(connection);
        var mediaMetadata = LoadMediaMetadata(installPath, pk2Key);
        foreach (var entry in mediaMetadata.Masteries)
            masteryRows[entry.Key] = entry.Value;
        var groupRows = mediaMetadata.Groups;

        var masteries = new List<SkillTreeMastery>();
        foreach (
            var masterySkillGroup in skills.GroupBy(skill => (uint)skill.ReqCommon_Mastery1).OrderBy(group => group.Key)
        )
        {
            var masteryId = masterySkillGroup.Key;
            var pageBuckets = new List<SkillPageBucket>();
            foreach (
                var pageGroup in masterySkillGroup.GroupBy(skill =>
                    (TabId: skill.UI_SkillTab, Page: NormalizeSkillPage(skill.UI_SkillPage))
                )
            )
            {
                pageBuckets.Add(
                    new SkillPageBucket
                    {
                        TabId = pageGroup.Key.TabId,
                        Page = pageGroup.Key.Page,
                        Skills = pageGroup.ToList(),
                    }
                );
            }

            if (pageBuckets.Count > 1)
            {
                pageBuckets.Sort((left, right) => right.Skills.Count.CompareTo(left.Skills.Count));
                var primaryBucket = pageBuckets[0];
                var primaryCells = GetSkillGridCells(primaryBucket.Skills);
                for (var index = pageBuckets.Count - 1; index >= 1; index--)
                {
                    var bucket = pageBuckets[index];
                    var bucketCells = GetSkillGridCells(bucket.Skills);
                    if (bucketCells.Overlaps(primaryCells))
                        continue;

                    primaryBucket.Skills.AddRange(bucket.Skills);
                    primaryCells.UnionWith(bucketCells);
                    pageBuckets.RemoveAt(index);
                }

                pageBuckets.Sort(
                    (left, right) =>
                    {
                        var compare = left.TabId.CompareTo(right.TabId);
                        return compare != 0 ? compare : left.Page.CompareTo(right.Page);
                    }
                );
            }

            var multiplePages = pageBuckets.Count > 1;
            foreach (var pageBucket in pageBuckets)
            {
                var masteryPage = pageBucket.Page;
                var masterySkills = pageBucket.Skills.ToArray();
                var requiredRace = ResolveMasteryRequiredRace(masterySkills);
                var skillRows = new Dictionary<int, List<SkillTreeCell>>();
                foreach (
                    var rowGroup in masterySkills
                        .GroupBy(skill => (int)skill.UI_SkillColumn)
                        .OrderBy(group => group.Key)
                )
                {
                    var cells = new List<SkillTreeCell>();
                    foreach (
                        var cellGroup in rowGroup.GroupBy(skill => (int)skill.UI_SkillRow).OrderBy(group => group.Key)
                    )
                    {
                        var line = cellGroup
                            .GroupBy(skill => skill.GroupID)
                            .OrderByDescending(group => group.Count())
                            .ThenBy(group => group.Key)
                            .First();
                        var levels = line.GroupBy(skill => skill.Basic_Level)
                            .Select(group => group.OrderByDescending(skill => skill.ID).First())
                            .OrderBy(skill => skill.Basic_Level)
                            .ToArray();
                        if (levels.Length == 0)
                            continue;

                        var first = levels[0];
                        var displayName =
                            texts.TryGetValue(first.UI_SkillName, out var skillText) ? skillText.Data
                            : !string.IsNullOrWhiteSpace(first.Basic_Group) ? first.Basic_Group
                            : $"Skill {first.ID}";

                        cells.Add(
                            new SkillTreeCell
                            {
                                Column = (int)first.UI_SkillRow,
                                GroupId = (uint)first.GroupID,
                                BasicGroup = first.Basic_Group ?? string.Empty,
                                Name = displayName,
                                IconSkillId = first.ID,
                                Levels = levels.Select(ToLevel).ToArray(),
                            }
                        );
                    }

                    if (cells.Count > 0)
                        skillRows[rowGroup.Key] = cells;
                }

                if (skillRows.Count == 0)
                    continue;

                var rowIndices = new SortedSet<int>(skillRows.Keys);
                foreach (var group in groupRows.Values.Where(item => item.MasteryId == (int)masteryId))
                    rowIndices.Add(group.Row);

                var rows = new List<SkillTreeRow>();
                foreach (var rowIndex in rowIndices)
                {
                    groupRows.TryGetValue(GetGroupKey(masteryId, rowIndex), out var groupMeta);
                    var iconRowName = FormatRowLabel(groupMeta?.Icon);
                    var rowName =
                        !string.IsNullOrEmpty(groupMeta?.DescriptionID)
                        && texts.TryGetValue(groupMeta.DescriptionID, out var groupText)
                        && !string.IsNullOrWhiteSpace(groupText.Data)
                        && groupText.Data != "0"
                            ? groupText.Data
                        : !string.IsNullOrWhiteSpace(iconRowName) ? iconRowName
                        : $"Row {rowIndex}";

                    rows.Add(
                        new SkillTreeRow
                        {
                            RowIndex = rowIndex,
                            Name = rowName,
                            IconFile = NormalizeIconPath(groupMeta?.Icon),
                            Cells = skillRows.TryGetValue(rowIndex, out var cells)
                                ? cells.OrderBy(cell => cell.Column).ToArray()
                                : Array.Empty<SkillTreeCell>(),
                        }
                    );
                }

                if (rows.Count == 0)
                    continue;

                masteryRows.TryGetValue(masteryId, out var masteryMeta);
                var nameCode = masteryMeta?.NameCode ?? string.Empty;
                var masteryName =
                    !string.IsNullOrEmpty(nameCode) && texts.TryGetValue(nameCode, out var masteryText)
                        ? masteryText.Data
                    : !string.IsNullOrEmpty(nameCode) ? nameCode
                    : $"Mastery {masteryId}";
                var tabName =
                    !string.IsNullOrEmpty(masteryMeta?.TabNameCode)
                    && texts.TryGetValue(masteryMeta.TabNameCode, out var tabText)
                        ? tabText.Data
                        : string.Empty;

                masteries.Add(
                    new SkillTreeMastery
                    {
                        Id = masteryId,
                        Name = masteryName,
                        NameCode = nameCode,
                        Page = masteryPage,
                        PageName = ResolvePageName(texts, masterySkills, masteryPage, multiplePages),
                        RequiredRace = requiredRace,
                        TabId = masteryMeta?.TabId ?? pageBucket.TabId,
                        TabName = tabName,
                        GroupNum = masteryMeta?.GroupNum ?? rows.Count,
                        IconFile = NormalizeIconPath(masteryMeta?.Icon),
                        FocusIconFile = NormalizeIconPath(masteryMeta?.FocusIcon),
                        Rows = rows.ToArray(),
                    }
                );
            }
        }

        return new SkillTreeResponse { Available = true, Masteries = masteries.ToArray() };
    }

    private static Dictionary<string, CachedText> LoadTexts(SqliteConnection connection)
    {
        var result = new Dictionary<string, CachedText>(StringComparer.OrdinalIgnoreCase);
        using var tableCommand = connection.CreateCommand();
        tableCommand.CommandText =
            "SELECT name FROM sqlite_master WHERE type = 'table' AND name LIKE 'ref_text_lang_%' LIMIT 1;";
        var tableName = tableCommand.ExecuteScalar() as string;
        if (string.IsNullOrEmpty(tableName))
            return result;

        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT \"Value\" FROM \"{tableName}\";";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var text = JsonSerializer.Deserialize<CachedText>(reader.GetString(0), JsonOptions);
            if (text != null && !string.IsNullOrEmpty(text.NameStrId))
                result[text.NameStrId] = text;
        }

        return result;
    }

    private static Dictionary<uint, MasteryMetadata> LoadMasteries(SqliteConnection connection)
    {
        var result = new Dictionary<uint, MasteryMetadata>();
        using var tableCommand = connection.CreateCommand();
        tableCommand.CommandText =
            "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'ref_skill_mastery';";
        if (Convert.ToInt32(tableCommand.ExecuteScalar()) == 0)
            return result;

        using var command = connection.CreateCommand();
        command.CommandText = "SELECT \"Value\" FROM \"ref_skill_mastery\";";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var mastery = JsonSerializer.Deserialize<CachedMastery>(reader.GetString(0), JsonOptions);
            if (mastery != null && mastery.ID != 0)
            {
                result[mastery.ID] = new MasteryMetadata { Id = mastery.ID, NameCode = mastery.NameCode };
            }
        }

        return result;
    }

    private static int NormalizeSkillPage(int page) => page < 0 || page == byte.MaxValue ? 0 : page;

    private static HashSet<(int Column, int Row)> GetSkillGridCells(IEnumerable<CachedSkill> skills)
    {
        return new HashSet<(int Column, int Row)>(skills.Select(skill => (skill.UI_SkillColumn, skill.UI_SkillRow)));
    }

    private static string ResolvePageName(
        Dictionary<string, CachedText> texts,
        CachedSkill[] skills,
        int page,
        bool multiplePages
    )
    {
        if (!multiplePages)
            return string.Empty;

        var codes = skills.Select(skill => skill.Basic_Code ?? string.Empty);
        if (codes.Any(code => code.IndexOf("COLD", StringComparison.OrdinalIgnoreCase) >= 0))
            return ResolveCachedText(texts, "UIIT_STT_MASTERY_HAN", "Cold");
        if (codes.Any(code => code.IndexOf("LIGHTNING", StringComparison.OrdinalIgnoreCase) >= 0))
            return ResolveCachedText(texts, "UIIT_STT_MASTERY_PUNG", "Lightning");
        if (codes.Any(code => code.IndexOf("FIRE", StringComparison.OrdinalIgnoreCase) >= 0))
            return ResolveCachedText(texts, "UIIT_STT_MASTERY_HWA", "Fire");
        return $"Page {page + 1}";
    }

    private static string ResolveCachedText(Dictionary<string, CachedText> texts, string key, string fallback)
    {
        return texts.TryGetValue(key, out var text) && !string.IsNullOrWhiteSpace(text.Data)
            ? text.Data.Trim()
            : fallback;
    }

    private static string ResolveMasteryRequiredRace(IEnumerable<CachedSkill> skills)
    {
        var races = skills.Select(skill => (int)skill.ReqLearn_Race).Where(race => race != 3).Distinct().ToArray();
        if (races.Length != 1)
            return string.Empty;
        return races[0] switch
        {
            0 => "Chinese",
            1 => "European",
            _ => string.Empty,
        };
    }

    private static List<CachedSkill> LoadSkills(SqliteConnection connection)
    {
        var result = new List<CachedSkill>();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT \"Value\" FROM \"ref_skill\";";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var skill = JsonSerializer.Deserialize<CachedSkill>(reader.GetString(0), JsonOptions);
            if (skill == null)
                continue;
            if (skill.ReqCommon_Mastery1 <= 0)
                continue;
            if (
                skill.UI_SkillTab == byte.MaxValue
                || skill.UI_SkillColumn == byte.MaxValue
                || skill.UI_SkillRow == byte.MaxValue
            )
                continue;
            if (skill.ReqLearn_SP.HasValue && skill.ReqLearn_SP.Value <= 0)
                continue;
            if (skill.Basic_Level <= 0)
                continue;

            result.Add(skill);
        }

        return result;
    }

    private static (
        Dictionary<uint, MasteryMetadata> Masteries,
        Dictionary<long, SkillGroupMetadata> Groups
    ) LoadMediaMetadata(string installPath, string pk2Key)
    {
        var masteries = new Dictionary<uint, MasteryMetadata>();
        var groups = new Dictionary<long, SkillGroupMetadata>();
        var mediaPath = Path.Combine(installPath, "media.pk2");
        if (!File.Exists(mediaPath))
            return (masteries, groups);

        try
        {
            using var fileSystem = new PackFileSystem(mediaPath, pk2Key);
            ReadMasteryFile(fileSystem, masteries);
            ReadSkillGroupFile(fileSystem, groups);
        }
        catch (Exception exception)
        {
            ManagerLog.Error($"Could not read skill table metadata from client files: {exception.Message}");
        }

        return (masteries, groups);
    }

    private static void ReadMasteryFile(PackFileSystem fileSystem, Dictionary<uint, MasteryMetadata> masteries)
    {
        if (!fileSystem.TryGetFile(MasteryDataFile, out var file))
            return;

        using var reader = new StreamReader(file.OpenRead().GetStream(), Encoding.UTF8, true);
        while (!reader.EndOfStream)
        {
            var line = reader.ReadLine();
            if (string.IsNullOrWhiteSpace(line) || line.StartsWith("//", StringComparison.Ordinal))
                continue;

            var columns = line.Split('\t');
            if (columns.Length < 11 || !TryParseUInt(columns[0], out var id))
                continue;

            var nameCodeIndex =
                columns.Length >= 14 && !LooksLikeNameCode(columns[2]) && LooksLikeNameCode(columns[3]) ? 3 : 2;
            if (columns.Length <= nameCodeIndex + 10)
                continue;

            masteries[id] = new MasteryMetadata
            {
                Id = id,
                NameCode = columns[nameCodeIndex],
                GroupNum = TryParseInt(columns[nameCodeIndex + 1], out var groupNum) ? groupNum : 0,
                DescriptionID = columns[nameCodeIndex + 2],
                TabNameCode = columns[nameCodeIndex + 3],
                TabId = TryParseInt(columns[nameCodeIndex + 4], out var tabId) ? tabId : 0,
                Icon = columns[nameCodeIndex + 9],
                FocusIcon = columns[nameCodeIndex + 10],
            };
        }
    }

    private static void ReadSkillGroupFile(PackFileSystem fileSystem, Dictionary<long, SkillGroupMetadata> groups)
    {
        if (!fileSystem.TryGetFile(SkillGroupFile, out var file))
            return;

        using var reader = new StreamReader(file.OpenRead().GetStream(), Encoding.UTF8, true);
        while (!reader.EndOfStream)
        {
            var line = reader.ReadLine();
            if (string.IsNullOrWhiteSpace(line) || line.StartsWith("//", StringComparison.Ordinal))
                continue;

            var columns = line.Split('\t');
            if (columns.Length < 7 || !TryParseInt(columns[0], out var service) || service == 0)
                continue;
            var rowIndex = columns.Length - 3;
            var descriptionIndex = columns.Length - 2;
            var iconIndex = columns.Length - 1;
            if (!TryParseInt(columns[2], out var masteryId) || !TryParseInt(columns[rowIndex], out var row))
                continue;

            var group = new SkillGroupMetadata
            {
                MasteryId = masteryId,
                Row = row,
                DescriptionID = columns[descriptionIndex],
                Icon = columns[iconIndex],
            };
            groups[GetGroupKey((uint)masteryId, row)] = group;
        }
    }

    private static bool LooksLikeNameCode(string value)
    {
        return !string.IsNullOrWhiteSpace(value)
            && (
                value.StartsWith("UIIT_", StringComparison.OrdinalIgnoreCase)
                || value.StartsWith("SN_", StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, "xxx", StringComparison.OrdinalIgnoreCase)
            );
    }

    private static bool TryParseInt(string value, out int result)
    {
        if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out result))
            return true;

        if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var floating))
        {
            result = (int)floating;
            return true;
        }

        result = 0;
        return false;
    }

    private static bool TryParseUInt(string value, out uint result)
    {
        if (uint.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out result))
            return true;

        if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var floating))
        {
            result = (uint)floating;
            return true;
        }

        result = 0;
        return false;
    }

    private static long GetGroupKey(uint masteryId, int row) => ((long)masteryId << 32) | (uint)row;

    private static string FormatRowLabel(string iconPath)
    {
        var fileName = Path.GetFileName((iconPath ?? string.Empty).Replace('/', '\\'));
        if (string.IsNullOrWhiteSpace(fileName))
            return string.Empty;
        if (fileName.StartsWith("pack_", StringComparison.OrdinalIgnoreCase))
            fileName = fileName.Substring("pack_".Length);
        if (fileName.EndsWith(".ddj", StringComparison.OrdinalIgnoreCase))
            fileName = fileName.Substring(0, fileName.Length - 4);

        var words = fileName.Split(new[] { '_', ' ', '-' }, StringSplitOptions.RemoveEmptyEntries);
        for (var index = 0; index < words.Length; index++)
            words[index] = char.ToUpperInvariant(words[index][0]) + words[index].Substring(1);

        return string.Join(" ", words);
    }

    private static string NormalizeIconPath(string iconPath)
    {
        if (
            string.IsNullOrWhiteSpace(iconPath)
            || string.Equals(iconPath.Trim(), "xxx", StringComparison.OrdinalIgnoreCase)
        )
            return string.Empty;

        var normalized = iconPath.Trim().Replace('/', '\\').TrimStart('\\');
        if (normalized.Length == 0 || normalized.Contains("..", StringComparison.Ordinal))
            return string.Empty;

        if (!normalized.StartsWith("icon\\", StringComparison.OrdinalIgnoreCase))
            normalized = "icon\\" + normalized;

        return normalized;
    }

    private static SkillTreeLevel ToLevel(CachedSkill skill)
    {
        var paramsList = skill.Params ?? Array.Empty<int>();
        var isAttack = paramsList.Contains(AttackParamCode);
        var isPassive = skill.Basic_Activity == 0;
        var isImbue = skill.Basic_Activity == 1 && isAttack;
        var isTeleport = skill.Action_ActionDuration == 0 && paramsList.Length > 2 && paramsList[2] == 500;
        var isResurrection = (skill.TargetEtc_SelectDeadBody && !skill.TargetGroup_Enemy_M) || skill.GroupID == 659;

        return new SkillTreeLevel
        {
            Id = skill.ID,
            Level = skill.Basic_Level,
            Code = skill.Basic_Code ?? string.Empty,
            ReqMasteryLevel = skill.ReqCommon_MasteryLevel1,
            ReqMastery2 = skill.ReqCommon_Mastery2,
            ReqMasteryLevel2 = skill.ReqCommon_MasteryLevel2,
            ReqStrength = skill.ReqCommon_Str,
            ReqIntellect = skill.ReqCommon_Int,
            ReqSkill1 = skill.ReqLearn_Skill1,
            ReqSkill2 = skill.ReqLearn_Skill2,
            ReqSkill3 = skill.ReqLearn_Skill3,
            ReqSkillLevel1 = skill.ReqLearn_SkillLevel1,
            ReqSkillLevel2 = skill.ReqLearn_SkillLevel2,
            ReqSkillLevel3 = skill.ReqLearn_SkillLevel3,
            ReqLearnSp = skill.ReqLearn_SP ?? 0,
            ChainCode = skill.Basic_ChainCode,
            IsAttack = isAttack,
            IsPassive = isPassive,
            IsImbue = isImbue,
            IsTeleport = isTeleport,
            IsResurrection = isResurrection,
            TargetRequired = skill.Target_Required,
        };
    }

    private sealed class CachedSkillTree
    {
        public string Stamp { get; set; }
        public SkillTreeResponse Tree { get; set; }
    }

    private sealed class CachedText
    {
        public string Data { get; set; }
        public string NameStrId { get; set; }
    }

    private sealed class CachedMastery
    {
        public uint ID { get; set; }
        public string NameCode { get; set; }
    }

    private sealed class SkillPageBucket
    {
        public int TabId { get; set; }
        public int Page { get; set; }
        public List<CachedSkill> Skills { get; set; }
    }

    private sealed class MasteryMetadata
    {
        public uint Id { get; set; }
        public string NameCode { get; set; }
        public int GroupNum { get; set; }
        public string DescriptionID { get; set; }
        public string TabNameCode { get; set; }
        public int TabId { get; set; }
        public string Icon { get; set; }
        public string FocusIcon { get; set; }
    }

    private sealed class SkillGroupMetadata
    {
        public int MasteryId { get; set; }
        public int Row { get; set; }
        public string DescriptionID { get; set; }
        public string Icon { get; set; }
    }

    private sealed class CachedSkill
    {
        public uint ID { get; set; }
        public int GroupID { get; set; }
        public string Basic_Code { get; set; }
        public string Basic_Group { get; set; }
        public byte Basic_Level { get; set; }
        public byte Basic_Activity { get; set; }
        public uint Basic_ChainCode { get; set; }
        public int ReqCommon_Mastery1 { get; set; }
        public int ReqCommon_Mastery2 { get; set; }
        public byte ReqCommon_MasteryLevel1 { get; set; }
        public byte ReqCommon_MasteryLevel2 { get; set; }
        public int ReqCommon_Str { get; set; }
        public int ReqCommon_Int { get; set; }
        public int ReqLearn_Skill1 { get; set; }
        public int ReqLearn_Skill2 { get; set; }
        public int ReqLearn_Skill3 { get; set; }
        public byte ReqLearn_SkillLevel1 { get; set; }
        public byte ReqLearn_SkillLevel2 { get; set; }
        public byte ReqLearn_SkillLevel3 { get; set; }
        public int? ReqLearn_SP { get; set; }
        public byte ReqLearn_Race { get; set; }
        public int Action_ActionDuration { get; set; }
        public int UI_SkillTab { get; set; }
        public int UI_SkillPage { get; set; }
        public int UI_SkillColumn { get; set; }
        public int UI_SkillRow { get; set; }
        public string UI_SkillName { get; set; }
        public int[] Params { get; set; }
        public bool Target_Required { get; set; }
        public bool TargetEtc_SelectDeadBody { get; set; }
        public bool TargetGroup_Enemy_M { get; set; }
    }
}
