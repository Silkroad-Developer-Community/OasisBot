using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace RSBot.Manager;

internal static class MonsterReferenceService
{
    private static readonly object SyncRoot = new();
    private static readonly ConcurrentDictionary<string, CachedMonsterDataset> Cache = new(
        StringComparer.OrdinalIgnoreCase
    );
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        IncludeFields = true,
    };

    public static MonsterListResponse GetMonsters(string profile)
    {
        var dataset = GetDataset(profile, out var error);
        if (dataset == null)
            return new MonsterListResponse { Available = false, Error = error };

        return new MonsterListResponse
        {
            Available = true,
            Monsters = dataset.Monsters,
        };
    }

    private static CachedMonsterDataset GetDataset(string profile, out string error)
    {
        error = null;
        try
        {
            var ensureError = ManagerReferenceService.EnsureDatabase(profile);
            if (!string.IsNullOrWhiteSpace(ensureError))
            {
                error = $"Could not build reference data: {ensureError}";
                return null;
            }

            var source = ManagerProfileStore.GetSkillIconSource(profile);
            var databasePath = Path.Combine(
                AppContext.BaseDirectory,
                "Data",
                "References",
                source.InstallHash + ".sqlite"
            );
            if (!File.Exists(databasePath))
            {
                error = "Reference cache is unavailable for this client.";
                return null;
            }

            var info = new FileInfo(databasePath);
            var stamp = $"{info.Length:X}-{info.LastWriteTimeUtc.Ticks:X}";
            if (Cache.TryGetValue(source.InstallHash, out var cached) && cached.Stamp == stamp)
                return cached;

            lock (SyncRoot)
            {
                if (Cache.TryGetValue(source.InstallHash, out cached) && cached.Stamp == stamp)
                    return cached;

                var dataset = BuildDataset(databasePath);
                dataset.Stamp = stamp;
                Cache[source.InstallHash] = dataset;
                return dataset;
            }
        }
        catch (Exception exception)
        {
            ManagerLog.Error($"Could not load monster reference data for profile '{profile}': {exception.Message}");
            error = exception.Message;
            return null;
        }
    }

    private static CachedMonsterDataset BuildDataset(string databasePath)
    {
        var dataset = new CachedMonsterDataset();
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
        var monsters = new List<MonsterReferenceItem>();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT \"Value\" FROM \"ref_character\";";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            MonsterRecord record;
            try
            {
                record = JsonSerializer.Deserialize<MonsterRecord>(reader.GetString(0), JsonOptions);
            }
            catch
            {
                continue;
            }

            if (
                record == null
                || record.ID == 0
                || record.Service == 0
                || record.TypeID2 != 2
                || record.TypeID3 != 1
                || string.IsNullOrWhiteSpace(record.CodeName)
                || !record.CodeName.StartsWith("MOB_", StringComparison.OrdinalIgnoreCase)
            )
                continue;

            var codeName = record.CodeName.Trim();
            var name = ResolveName(record, texts);
            monsters.Add(
                new MonsterReferenceItem
                {
                    Id = record.ID,
                    CodeName = codeName,
                    Name = name,
                    Level = record.Level,
                }
            );
        }

        dataset.Monsters = monsters
            .GroupBy(item => item.CodeName, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.CodeName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return dataset;
    }

    private static Dictionary<string, string> LoadTexts(SqliteConnection connection)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using var tableCommand = connection.CreateCommand();
        tableCommand.CommandText =
            "SELECT name FROM sqlite_master WHERE type = 'table' AND name LIKE 'ref_text_lang_%' LIMIT 1;";
        var tableName = tableCommand.ExecuteScalar() as string;
        if (string.IsNullOrWhiteSpace(tableName))
            return result;

        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT \"Value\" FROM \"{tableName}\";";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            try
            {
                var text = JsonSerializer.Deserialize<TextRecord>(reader.GetString(0), JsonOptions);
                if (text != null && !string.IsNullOrWhiteSpace(text.NameStrId))
                    result[text.NameStrId] = text.Data ?? string.Empty;
            }
            catch
            {
                // Ignore malformed localization rows.
            }
        }

        return result;
    }

    private static string ResolveName(MonsterRecord record, Dictionary<string, string> texts)
    {
        if (
            !string.IsNullOrWhiteSpace(record.NameStrID)
            && texts.TryGetValue(record.NameStrID, out var translated)
            && !string.IsNullOrWhiteSpace(translated)
            && translated.Trim().Any(character => character != '?' && !char.IsWhiteSpace(character))
        )
            return translated.Trim();

        if (
            !string.IsNullOrWhiteSpace(record.ObjName)
            && !string.Equals(record.ObjName, "xxx", StringComparison.OrdinalIgnoreCase)
            && record.ObjName.Trim().Any(character => character != '?' && !char.IsWhiteSpace(character))
        )
            return record.ObjName.Trim();

        return record.CodeName.Trim();
    }

    private sealed class CachedMonsterDataset
    {
        public string Stamp { get; set; }
        public MonsterReferenceItem[] Monsters { get; set; } = Array.Empty<MonsterReferenceItem>();
    }

    private sealed class MonsterRecord
    {
        public byte Service { get; set; }
        public uint ID { get; set; }
        public string CodeName { get; set; }
        public string ObjName { get; set; }
        public string NameStrID { get; set; }
        public byte TypeID2 { get; set; }
        public byte TypeID3 { get; set; }
        public int Level { get; set; }
    }

    private sealed class TextRecord
    {
        public string Data { get; set; }
        public string NameStrId { get; set; }
    }
}
