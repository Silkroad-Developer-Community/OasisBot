using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace RSBot.Manager;

internal static partial class SkillInfoService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        IncludeFields = true,
    };

    private static readonly object SkillIndexSync = new();
    private static readonly Dictionary<string, SkillIndex> SkillIndexes = new(StringComparer.OrdinalIgnoreCase);

    private sealed class SkillIndex
    {
        public string Stamp { get; set; }
        public Dictionary<uint, SkillRecord> ById { get; set; } = new();
        public Dictionary<string, List<SkillRecord>> ByFamily { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private static string GetStamp(string databasePath)
    {
        var stampPath = databasePath + ".stamp";
        return File.Exists(stampPath) ? File.ReadAllText(stampPath).Trim() : string.Empty;
    }

    private static string GetFamilyKey(SkillRecord skill)
    {
        if (skill == null)
            return null;

        if (!string.IsNullOrWhiteSpace(skill.Basic_Group) && skill.Basic_Group != "xxx")
            return "g:" + skill.Basic_Group;

        if (skill.GroupID > 0)
            return "id:" + skill.GroupID;

        if (!string.IsNullOrWhiteSpace(skill.UI_SkillName) && skill.UI_SkillName != "xxx")
            return "n:" + skill.UI_SkillName;

        return null;
    }

    private static SkillIndex LoadSkillIndex(string databasePath)
    {
        var stamp = GetStamp(databasePath);
        lock (SkillIndexSync)
        {
            if (SkillIndexes.TryGetValue(databasePath, out var cached) && cached.Stamp == stamp)
                return cached;
        }

        var index = new SkillIndex { Stamp = stamp };
        using (
            var connection = new SqliteConnection(
                new SqliteConnectionStringBuilder
                {
                    DataSource = databasePath,
                    Mode = SqliteOpenMode.ReadOnly,
                    Pooling = true,
                }.ToString()
            )
        )
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT \"Value\" FROM \"ref_skill\";";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                SkillRecord skill;
                try
                {
                    skill = JsonSerializer.Deserialize<SkillRecord>(reader.GetString(0), JsonOptions);
                }
                catch
                {
                    continue;
                }

                if (skill == null || skill.ID == 0)
                    continue;

                index.ById[skill.ID] = skill;
                var family = GetFamilyKey(skill);
                if (family == null)
                    continue;

                if (!index.ByFamily.TryGetValue(family, out var list))
                    index.ByFamily[family] = list = new List<SkillRecord>();
                list.Add(skill);
            }
        }

        lock (SkillIndexSync)
            SkillIndexes[databasePath] = index;

        return index;
    }

    private static SkillRecord FindHighestLevel(SkillIndex index, string family)
    {
        if (family == null || !index.ByFamily.TryGetValue(family, out var candidates))
            return null;

        return candidates
            .OrderByDescending(skill => skill.Basic_Level)
            .ThenByDescending(skill => skill.ID)
            .FirstOrDefault();
    }

    private static string FindFamilyInOtherReferences(uint skillId, string activeDatabasePath)
    {
        var referenceRoot = Path.Combine(AppContext.BaseDirectory, "Data", "References");
        if (!Directory.Exists(referenceRoot))
            return null;

        foreach (var path in Directory.EnumerateFiles(referenceRoot, "*.sqlite"))
        {
            if (string.Equals(path, activeDatabasePath, StringComparison.OrdinalIgnoreCase))
                continue;

            try
            {
                using var connection = new SqliteConnection(
                    new SqliteConnectionStringBuilder
                    {
                        DataSource = path,
                        Mode = SqliteOpenMode.ReadOnly,
                        Pooling = true,
                    }.ToString()
                );
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "SELECT \"Value\" FROM \"ref_skill\" WHERE \"Key\" = $key LIMIT 1;";
                command.Parameters.Add("$key", SqliteType.Text).Value = skillId.ToString(CultureInfo.InvariantCulture);
                var value = command.ExecuteScalar() as string;
                if (string.IsNullOrWhiteSpace(value))
                    continue;

                var skill = JsonSerializer.Deserialize<SkillRecord>(value, JsonOptions);
                var family = GetFamilyKey(skill);
                if (family != null)
                    return family;
            }
            catch
            {
                // Ignore unavailable or malformed reference caches.
            }
        }

        return null;
    }

    public static SkillReferenceSummary[] GetSkillSummaries(string profile, IEnumerable<uint> skillIds)
    {
        var ids = (skillIds ?? Array.Empty<uint>()).Where(id => id > 0).Distinct().ToArray();
        if (ids.Length == 0)
            return Array.Empty<SkillReferenceSummary>();

        try
        {
            var ensureError = ManagerReferenceService.EnsureDatabase(profile);
            if (!string.IsNullOrWhiteSpace(ensureError))
                return Array.Empty<SkillReferenceSummary>();

            var source = ManagerProfileStore.GetSkillIconSource(profile);
            var databasePath = Path.Combine(
                AppContext.BaseDirectory,
                "Data",
                "References",
                source.InstallHash + ".sqlite"
            );
            if (!File.Exists(databasePath))
                return Array.Empty<SkillReferenceSummary>();

            var masteries = new Dictionary<uint, string>();
            using var connection = new SqliteConnection(
                new SqliteConnectionStringBuilder
                {
                    DataSource = databasePath,
                    Mode = SqliteOpenMode.ReadOnly,
                    Pooling = true,
                }.ToString()
            );
            connection.Open();
            using (var masteryCommand = connection.CreateCommand())
            {
                masteryCommand.CommandText = "SELECT \"Value\" FROM \"ref_skill_mastery\";";
                using var masteryReader = masteryCommand.ExecuteReader();
                while (masteryReader.Read())
                {
                    try
                    {
                        var mastery = JsonSerializer.Deserialize<MasteryRecord>(
                            masteryReader.GetString(0),
                            JsonOptions
                        );
                        if (mastery == null || mastery.ID == 0)
                            continue;
                        var masteryName = !string.IsNullOrWhiteSpace(mastery.NameCode)
                            ? ItemReferenceService.GetText(profile, mastery.NameCode)
                            : string.Empty;
                        if (string.IsNullOrWhiteSpace(masteryName))
                            masteryName = mastery.NameCode ?? $"Mastery {mastery.ID}";
                        masteries[mastery.ID] = masteryName;
                    }
                    catch
                    {
                        // Ignore malformed mastery rows.
                    }
                }
            }

            var index = LoadSkillIndex(databasePath);
            var result = new List<SkillReferenceSummary>();
            foreach (var skillId in ids)
            {
                if (!index.ById.TryGetValue(skillId, out var skill))
                {
                    var family = FindFamilyInOtherReferences(skillId, databasePath);
                    skill = FindHighestLevel(index, family);
                }

                if (skill != null)
                    result.Add(BuildSummary(profile, skill, masteries));
            }

            return result.ToArray();
        }
        catch (Exception exception)
        {
            ManagerLog.Error($"Could not resolve skill summaries: {exception.Message}");
            return Array.Empty<SkillReferenceSummary>();
        }
    }

    private static SkillReferenceSummary BuildSummary(
        string profile,
        SkillRecord skill,
        Dictionary<uint, string> masteries
    )
    {
        var name = !string.IsNullOrWhiteSpace(skill.UI_SkillName)
            ? ItemReferenceService.GetText(profile, skill.UI_SkillName)
            : string.Empty;
        if (string.IsNullOrWhiteSpace(name))
            name = !string.IsNullOrWhiteSpace(skill.Basic_Code) ? skill.Basic_Code : $"Skill #{skill.ID}";

        var masteryId = (uint)Math.Max(skill.ReqCommon_Mastery1, 0);
        var masteryName =
            masteries.TryGetValue(masteryId, out var resolvedMastery) ? resolvedMastery
            : masteryId == 0 ? "Ability"
            : $"Mastery {masteryId}";
        var paramsList = skill.Params ?? Array.Empty<int>();
        var isAttack = paramsList.Contains(6386804);
        var isPassive = skill.Basic_Activity == 0;
        var isImbue = skill.Basic_Activity == 1 && isAttack;
        var isTeleport = skill.Action_ActionDuration == 0 && paramsList.Length > 2 && paramsList[2] == 500;
        var isResurrection = (skill.TargetEtc_SelectDeadBody && !skill.TargetGroup_Enemy_M) || skill.GroupID == 659;

        return new SkillReferenceSummary
        {
            Id = skill.ID,
            Name = name,
            Level = skill.Basic_Level,
            MasteryId = masteryId,
            MasteryName = masteryName,
            IsAttack = isAttack,
            IsImbue = isImbue,
            IsPassive = isPassive,
            IsTeleport = isTeleport,
            IsResurrection = isResurrection,
            IsLowLevel = false,
            TargetRequired = skill.Target_Required,
        };
    }

    public static SkillInfoResponse GetSkillInfo(string profile, uint skillId)
    {
        if (skillId == 0)
            return new SkillInfoResponse { Available = false, Error = "A valid skill ID is required." };

        try
        {
            var ensureError = ManagerReferenceService.EnsureDatabase(profile);
            if (!string.IsNullOrWhiteSpace(ensureError))
                return new SkillInfoResponse { Available = false, Error = ensureError };

            var source = ManagerProfileStore.GetSkillIconSource(profile);
            var databasePath = Path.Combine(
                AppContext.BaseDirectory,
                "Data",
                "References",
                source.InstallHash + ".sqlite"
            );
            if (!File.Exists(databasePath))
                return new SkillInfoResponse
                {
                    Available = false,
                    Error = "Reference cache is unavailable for this client.",
                };

            SkillRecord skill = null;
            string clientTooltip = string.Empty;
            using (
                var connection = new SqliteConnection(
                    new SqliteConnectionStringBuilder
                    {
                        DataSource = databasePath,
                        Mode = SqliteOpenMode.ReadOnly,
                        Pooling = true,
                    }.ToString()
                )
            )
            {
                connection.Open();
                skill = LoadSkillRecord(connection, skillId);
                if (skill == null)
                {
                    var index = LoadSkillIndex(databasePath);
                    var family = FindFamilyInOtherReferences(skillId, databasePath);
                    skill = FindHighestLevel(index, family);
                }

                if (skill != null)
                    clientTooltip = BuildClientSkillTooltip(profile, skill, id => LoadSkillRecord(connection, id));
            }

            if (skill == null)
                return new SkillInfoResponse
                {
                    Available = false,
                    Error = $"Skill {skillId} was not found in reference data.",
                };

            var name = !string.IsNullOrWhiteSpace(skill.UI_SkillName)
                ? ItemReferenceService.GetText(profile, skill.UI_SkillName)
                : string.Empty;
            if (string.IsNullOrWhiteSpace(name))
                name = !string.IsNullOrWhiteSpace(skill.Basic_Code) ? skill.Basic_Code : $"Skill #{skill.ID}";

            var paramsList = skill.Params ?? Array.Empty<int>();
            var isAttack = paramsList.Contains(6386804);
            var isPassive = skill.Basic_Activity == 0;
            var isImbue = skill.Basic_Activity == 1 && isAttack;
            var isTeleport = skill.Action_ActionDuration == 0 && paramsList.Length > 2 && paramsList[2] == 500;
            var isResurrection = (skill.TargetEtc_SelectDeadBody && !skill.TargetGroup_Enemy_M) || skill.GroupID == 659;

            var flags = new List<ItemInfoFlag>();
            void AddFlag(bool condition, string nameValue, string label)
            {
                if (condition)
                    flags.Add(new ItemInfoFlag { Name = nameValue, Label = label });
            }

            AddFlag(isPassive, "IsPassive", "Passive");
            AddFlag(!isPassive, "IsActive", "Active");
            AddFlag(isAttack, "IsAttack", "Attack");
            AddFlag(isImbue, "IsImbue", "Imbue");
            AddFlag(isTeleport, "IsTeleport", "Teleport");
            AddFlag(isResurrection, "IsResurrection", "Resurrection");
            AddFlag(skill.Target_Required, "TargetRequired", "Target required");
            AddFlag(skill.TargetType_Animal, "TargetAnimal", "Animal target");
            AddFlag(skill.TargetGroup_Self, "TargetSelf", "Self target");
            AddFlag(skill.TargetGroup_Ally, "TargetAlly", "Ally target");
            AddFlag(skill.TargetGroup_Party, "TargetParty", "Party target");
            AddFlag(skill.TargetGroup_Enemy_M, "TargetEnemyMonster", "Enemy monster target");
            AddFlag(skill.TargetGroup_Enemy_P, "TargetEnemyPlayer", "Enemy player target");
            AddFlag(skill.TargetEtc_SelectDeadBody, "SelectDeadBody", "Can select dead body");
            AddFlag(skill.ReqLearn_SP > 0, "HasSkillPointCost", "SP cost");
            AddFlag(skill.Consume_MP != 0, "HasManaCost", "MP cost");

            var sections = new List<ItemInfoSection>();
            void AddSection(string title, params (string Label, object Value)[] properties)
            {
                sections.Add(
                    new ItemInfoSection
                    {
                        Title = title,
                        Properties = properties
                            .Select(property => new ItemInfoProperty
                            {
                                Label = property.Label,
                                Value = FormatValue(property.Value),
                            })
                            .ToArray(),
                    }
                );
            }

            AddSection(
                "Identity",
                ("Skill ID", skill.ID),
                ("Basic code", skill.Basic_Code),
                ("Basic name", skill.Basic_Name),
                ("Basic group", skill.Basic_Group),
                ("Basic original", skill.Basic_Original),
                ("Group ID", skill.GroupID),
                ("Level", skill.Basic_Level),
                ("Activity", skill.Basic_Activity),
                ("Chain code", skill.Basic_ChainCode),
                ("UI skill name", skill.UI_SkillName),
                ("Icon file", skill.UI_IconFile)
            );

            AddSection(
                "Timings and action",
                ("Preparing time", skill.Action_PreparingTime),
                ("Casting time", skill.Action_CastingTime),
                ("Action duration", skill.Action_ActionDuration),
                ("Reuse delay", skill.Action_ReuseDelay),
                ("Cool time", skill.Action_CoolTime),
                ("Cooldown group", skill.CoolTimeGroup),
                ("Overlap", skill.Action_Overlap),
                ("Auto attack type", skill.Action_AutoAttackType),
                ("Range", skill.Action_Range),
                ("HP cost", skill.Consume_HP),
                ("MP cost", skill.Consume_MP),
                ("HP cost %", skill.Consume_HPRatio),
                ("MP cost %", skill.Consume_MPRatio),
                ("HWAN cost", skill.Consume_HWAN),
                ("Params", string.Join(", ", paramsList))
            );

            AddSection(
                "Targeting",
                ("Target required", skill.Target_Required),
                ("Target animal", skill.TargetType_Animal),
                ("Target self", skill.TargetGroup_Self),
                ("Target ally", skill.TargetGroup_Ally),
                ("Target party", skill.TargetGroup_Party),
                ("Target enemy monster", skill.TargetGroup_Enemy_M),
                ("Target enemy player", skill.TargetGroup_Enemy_P),
                ("Select dead body", skill.TargetEtc_SelectDeadBody)
            );

            AddSection(
                "Requirements",
                ("Mastery 1", skill.ReqCommon_Mastery1),
                ("Mastery 1 level", skill.ReqCommon_MasteryLevel1),
                ("Mastery 2", skill.ReqCommon_Mastery2),
                ("Mastery 2 level", skill.ReqCommon_MasteryLevel2),
                ("Required STR", skill.ReqCommon_Str),
                ("Required INT", skill.ReqCommon_Int),
                ("Learn skill 1", skill.ReqLearn_Skill1),
                ("Learn skill 1 level", skill.ReqLearn_SkillLevel1),
                ("Learn skill 2", skill.ReqLearn_Skill2),
                ("Learn skill 2 level", skill.ReqLearn_SkillLevel2),
                ("Learn skill 3", skill.ReqLearn_Skill3),
                ("Learn skill 3 level", skill.ReqLearn_SkillLevel3),
                ("Required SP", skill.ReqLearn_SP),
                ("Required race", skill.ReqLearn_Race),
                ("Restriction 1", skill.Req_Restriction1),
                ("Restriction 2", skill.Req_Restriction2),
                ("Cast weapon 1", skill.ReqCast_Weapon1),
                ("Cast weapon 2", skill.ReqCast_Weapon2)
            );

            AddSection(
                "UI layout",
                ("Skill tab", skill.UI_SkillTab),
                ("Skill page", skill.UI_SkillPage),
                ("Skill column", skill.UI_SkillColumn),
                ("Skill row", skill.UI_SkillRow)
            );

            var tooltip = ResolveSkillText(profile, skill.UI_SkillToolTip);
            var tooltipDescription = ResolveSkillText(profile, skill.UI_SkillToolTip_Desc);
            var studyDescription = ResolveSkillText(profile, skill.UI_SkillStudy_Desc);
            if (!string.IsNullOrWhiteSpace(tooltip))
                AddSection("Description", ("Tooltip", tooltip));
            if (!string.IsNullOrWhiteSpace(tooltipDescription))
                AddSection("Tooltip description", ("Description", tooltipDescription));
            if (!string.IsNullOrWhiteSpace(studyDescription))
                AddSection("Study description", ("Description", studyDescription));

            return new SkillInfoResponse
            {
                Available = true,
                Id = skill.ID,
                Code = skill.Basic_Code ?? string.Empty,
                Name = name,
                IconFile = skill.UI_IconFile ?? string.Empty,
                ClientTooltip = clientTooltip,
                Tooltip = tooltip,
                Description = tooltipDescription,
                StudyDescription = studyDescription,
                Flags = flags.ToArray(),
                Sections = sections.ToArray(),
            };
        }
        catch (Exception exception)
        {
            ManagerLog.Error($"Could not load skill info for '{skillId}': {exception.Message}");
            return new SkillInfoResponse { Available = false, Error = exception.Message };
        }
    }

    private static SkillRecord LoadSkillRecord(SqliteConnection connection, uint skillId)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT \"Value\" FROM \"ref_skill\" WHERE \"Key\" = $key LIMIT 1;";
        command.Parameters.AddWithValue("$key", skillId.ToString(CultureInfo.InvariantCulture));
        var value = command.ExecuteScalar() as string;
        if (string.IsNullOrWhiteSpace(value))
            return null;
        return JsonSerializer.Deserialize<SkillRecord>(value, JsonOptions);
    }

    private static string ResolveSkillText(string profile, string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;
        return ResolveSkillDisplayText(profile, value);
    }

    private static string FormatValue(object value)
    {
        if (value == null)
            return string.Empty;
        return Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
    }

    private sealed class MasteryRecord
    {
        public uint ID { get; set; }
        public string NameCode { get; set; }
    }

    private sealed class SkillRecord
    {
        public uint ID { get; set; }
        public int GroupID { get; set; }
        public string Basic_Code { get; set; }
        public string Basic_Name { get; set; }
        public string Basic_Group { get; set; }
        public int Basic_Original { get; set; }
        public byte Basic_Level { get; set; }
        public byte Basic_Activity { get; set; }
        public uint Basic_ChainCode { get; set; }
        public int Action_PreparingTime { get; set; }
        public int Action_CastingTime { get; set; }
        public int Action_ActionDuration { get; set; }
        public int Action_ReuseDelay { get; set; }
        public int Action_CoolTime { get; set; }
        public int Action_Overlap { get; set; }
        public byte CoolTimeGroup => (byte)(unchecked((uint)Action_Overlap) >> 24);
        public int Action_AutoAttackType { get; set; }
        public int Action_Range { get; set; }
        public bool Target_Required { get; set; }
        public bool TargetType_Animal { get; set; }
        public bool TargetGroup_Self { get; set; }
        public bool TargetGroup_Ally { get; set; }
        public bool TargetGroup_Party { get; set; }
        public bool TargetGroup_Enemy_M { get; set; }
        public bool TargetGroup_Enemy_P { get; set; }
        public bool TargetEtc_SelectDeadBody { get; set; }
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
        public int ReqLearn_SP { get; set; }
        public byte ReqLearn_Race { get; set; }
        public int Req_Restriction1 { get; set; }
        public int Req_Restriction2 { get; set; }
        public int ReqCast_Weapon1 { get; set; }
        public int ReqCast_Weapon2 { get; set; }
        public int Consume_HP { get; set; }
        public int Consume_MP { get; set; }
        public int Consume_HPRatio { get; set; }
        public int Consume_MPRatio { get; set; }
        public int Consume_HWAN { get; set; }
        public byte UI_SkillTab { get; set; }
        public byte UI_SkillPage { get; set; }
        public byte UI_SkillColumn { get; set; }
        public byte UI_SkillRow { get; set; }
        public string UI_SkillName { get; set; }
        public string UI_IconFile { get; set; }
        public string UI_SkillToolTip { get; set; }
        public string UI_SkillToolTip_Desc { get; set; }
        public string UI_SkillStudy_Desc { get; set; }
        public int[] Params { get; set; }
    }
}
