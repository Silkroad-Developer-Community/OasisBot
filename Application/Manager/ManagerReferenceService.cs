using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.Data.Sqlite;
using Newtonsoft.Json;
using RSBot.Core;
using RSBot.Core.Client;
using RSBot.Core.Client.ReferenceObjects;
using RSBot.Core.Cryptography;
using RSBot.FileSystem;

namespace RSBot.Manager;

internal static class ManagerReferenceService
{
    private const string ServerDep = "server_dep\\silkroad\\textdata";
    private const int ManagerSchemaVersion = 3;
    private const int BusyTimeoutSeconds = 30;
    private static readonly object SyncRoot = new();
    private static readonly ConcurrentDictionary<string, byte> VerifiedDatabases = new(StringComparer.OrdinalIgnoreCase);
    private static readonly string CacheRoot = Path.Combine(AppContext.BaseDirectory, "Data", "References");

    public static string EnsureDatabase(string profile)
    {
        try
        {
            var source = ManagerProfileStore.GetSkillIconSource(profile);
            var clientType = ManagerProfileStore.GetProfileClientType(profile);
            var configuredLanguage = ManagerProfileStore.GetProfileLanguage(profile);
            return EnsureDatabase(
                source.InstallHash,
                source.InstallPath,
                source.Pk2Key,
                clientType,
                configuredLanguage
            );
        }
        catch (Exception exception)
        {
            return exception.Message;
        }
    }

    private static string EnsureDatabase(
        string installHash,
        string installPath,
        string pk2Key,
        GameClientType clientType,
        string configuredLanguage
    )
    {
        string languageName = ReferenceLanguageDetector.ResolveLanguageName(clientType, configuredLanguage);
        string cacheTableName = ReferenceLanguageDetector.GetCacheTableName(languageName);
        Directory.CreateDirectory(CacheRoot);
        var databasePath = Path.Combine(CacheRoot, installHash + ".sqlite");
        var markerPath = Path.Combine(CacheRoot, installHash + ".refresh");
        var stampPath = databasePath + ".stamp";
        var managerStampPath = databasePath + ".manager.stamp";
        var mediaPath = Path.Combine(installPath, "media.pk2");
        var expectedStamp = ReferenceDataCache.GetMediaStamp(installPath);
        var verificationKey =
            $"{installHash}|{expectedStamp}|{clientType}|{configuredLanguage}|{cacheTableName}|{installPath}";

        lock (SyncRoot)
        {
            try
            {
                if (!File.Exists(mediaPath))
                    return $"media.pk2 was not found for client install '{installPath}'.";
                if (string.IsNullOrWhiteSpace(expectedStamp))
                    return $"media.pk2 could not be read for client install '{installPath}'.";

                var refreshRequested = File.Exists(markerPath);
                if (!refreshRequested && File.Exists(databasePath) && VerifiedDatabases.ContainsKey(verificationKey))
                    return null;

                string result;
                if (File.Exists(databasePath) && !refreshRequested)
                {
                    var savedStamp = File.Exists(stampPath) ? File.ReadAllText(stampPath).Trim() : string.Empty;
                    if (
                        string.Equals(savedStamp, expectedStamp, StringComparison.Ordinal)
                        && HasCoreTables(databasePath, cacheTableName)
                    )
                    {
                        result = IsManagerCacheFresh(databasePath, managerStampPath, expectedStamp, cacheTableName)
                            ? null
                            : EnsureManagerTables(
                                databasePath,
                                managerStampPath,
                                expectedStamp,
                                installPath,
                                mediaPath,
                                pk2Key,
                                clientType,
                                cacheTableName
                            );
                    }
                    else
                    {
                        result = RebuildDatabase(
                            databasePath,
                            markerPath,
                            stampPath,
                            managerStampPath,
                            installPath,
                            mediaPath,
                            pk2Key,
                            clientType,
                            configuredLanguage,
                            cacheTableName,
                            expectedStamp
                        );
                    }
                }
                else
                {
                    result = RebuildDatabase(
                        databasePath,
                        markerPath,
                        stampPath,
                        managerStampPath,
                        installPath,
                        mediaPath,
                        pk2Key,
                        clientType,
                        configuredLanguage,
                        cacheTableName,
                        expectedStamp
                    );
                }

                if (string.IsNullOrEmpty(result))
                    VerifiedDatabases[verificationKey] = 1;
                return result;
            }
            catch (Exception exception)
            {
                ManagerLog.Error($"Could not prepare reference cache for '{installPath}': {exception}");
                return exception.Message;
            }
        }
    }

    private static bool HasCoreTables(string databasePath, string textTableName)
    {
        return HasTable(databasePath, "ref_item")
            && HasTable(databasePath, "ref_character")
            && HasTable(databasePath, "ref_skill")
            && HasTable(databasePath, "ref_skill_mastery")
            && HasTable(databasePath, textTableName);
    }

    private static bool HasTextTable(string databasePath)
    {
        try
        {
            using var connection = new SqliteConnection(
                new SqliteConnectionStringBuilder
                {
                    DataSource = databasePath,
                    Mode = SqliteOpenMode.ReadOnly,
                    Pooling = true,
                    DefaultTimeout = BusyTimeoutSeconds,
                }.ToString()
            );
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText =
                "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name LIKE 'ref_text_lang_%' LIMIT 1;";
            return command.ExecuteScalar() != null;
        }
        catch
        {
            return false;
        }
    }

    private static string GetManagerStamp(string mediaStamp, string cacheTableName)
    {
        return $"{ManagerSchemaVersion}:{cacheTableName}:{mediaStamp}";
    }

    private static bool IsManagerCacheFresh(
        string databasePath,
        string managerStampPath,
        string expectedStamp,
        string cacheTableName
    )
    {
        var savedStamp = File.Exists(managerStampPath) ? File.ReadAllText(managerStampPath).Trim() : string.Empty;
        if (
            !string.Equals(
                savedStamp,
                GetManagerStamp(expectedStamp, cacheTableName),
                StringComparison.Ordinal
            )
        )
            return false;

        return HasTable(databasePath, "map_points")
            && HasColumn(databasePath, "map_points", "Services")
            && HasTable(databasePath, "ref_item_grouping")
            && HasTable(databasePath, "ref_magic_option");
    }

    private static string EnsureManagerTables(
        string databasePath,
        string managerStampPath,
        string expectedStamp,
        string installPath,
        string mediaPath,
        string pk2Key,
        GameClientType clientType,
        string cacheTableName
    )
    {
        try
        {
            using var fileSystem = new PackFileSystem(mediaPath, pk2Key);
            var dataPath = Path.Combine(installPath, "data.pk2");
            using var dataFileSystem = File.Exists(dataPath) ? new PackFileSystem(dataPath, pk2Key) : null;
            var mapPath = Path.Combine(installPath, "map.pk2");
            using var mapFileSystem = File.Exists(mapPath) ? new PackFileSystem(mapPath, pk2Key) : null;

            using var connection = new SqliteConnection(
                new SqliteConnectionStringBuilder
                {
                    DataSource = databasePath,
                    Mode = SqliteOpenMode.ReadWrite,
                    Pooling = true,
                    DefaultTimeout = BusyTimeoutSeconds,
                }.ToString()
            );
            connection.Open();
            var characters = LoadCharactersFromDatabase(connection);
            var texts = LoadTextsFromDatabase(connection, cacheTableName);

            using var transaction = connection.BeginTransaction();
            WriteMapPoints(
                connection,
                transaction,
                fileSystem,
                dataFileSystem,
                mapFileSystem,
                characters,
                texts
            );

            var itemGroupings = new Dictionary<string, ItemGroupingRecord>(600);
            LoadItemGrouping(fileSystem, itemGroupings);
            WriteTable(connection, transaction, "ref_item_grouping", itemGroupings);

            var magicOptions = new Dictionary<uint, MagicOptionRecord>(512);
            LoadMagicOptions(fileSystem, magicOptions, clientType);
            WriteTable(connection, transaction, "ref_magic_option", magicOptions);
            transaction.Commit();

            File.WriteAllText(managerStampPath, GetManagerStamp(expectedStamp, cacheTableName));
            ManagerLog.Info($"Built manager reference tables for '{installPath}' in '{databasePath}'.");
            return null;
        }
        catch (Exception exception)
        {
            ManagerLog.Error($"Could not build manager reference tables for '{installPath}': {exception}");
            return exception.Message;
        }
    }

    private static Dictionary<uint, RefObjChar> LoadCharactersFromDatabase(SqliteConnection connection)
    {
        var result = new Dictionary<uint, RefObjChar>(20000);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT \"Value\" FROM \"ref_character\";";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            try
            {
                var character = JsonConvert.DeserializeObject<RefObjChar>(reader.GetString(0));
                if (character != null)
                    result[character.ID] = character;
            }
            catch
            {
                // Ignore malformed character rows.
            }
        }
        return result;
    }

    private static Dictionary<string, RefText> LoadTextsFromDatabase(
        SqliteConnection connection,
        string preferredTableName
    )
    {
        var result = new Dictionary<string, RefText>(StringComparer.OrdinalIgnoreCase);
        string tableName;
        using (var tableCommand = connection.CreateCommand())
        {
            tableCommand.CommandText =
                "SELECT name FROM sqlite_master WHERE type = 'table' AND name LIKE 'ref_text_lang_%' "
                + "ORDER BY CASE WHEN name = $preferred THEN 0 ELSE 1 END, name LIMIT 1;";
            tableCommand.Parameters.AddWithValue("$preferred", preferredTableName);
            tableName = tableCommand.ExecuteScalar() as string;
        }
        if (string.IsNullOrWhiteSpace(tableName))
            return result;

        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT \"Value\" FROM \"{tableName}\";";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            try
            {
                var text = JsonConvert.DeserializeObject<RefText>(reader.GetString(0));
                if (text != null && !string.IsNullOrWhiteSpace(text.NameStrId))
                    result[text.NameStrId] = text;
            }
            catch
            {
                // Ignore malformed text rows.
            }
        }
        return result;
    }

    private static string RebuildDatabase(
        string databasePath,
        string markerPath,
        string stampPath,
        string managerStampPath,
        string installPath,
        string mediaPath,
        string pk2Key,
        GameClientType clientType,
        string configuredLanguage,
        string cacheTableName,
        string expectedStamp
    )
    {
        var existed = File.Exists(databasePath);
        try
        {
            SqliteConnection.ClearAllPools();
            BuildDatabase(databasePath, installPath, mediaPath, pk2Key, clientType, configuredLanguage);
            File.WriteAllText(stampPath, expectedStamp);
            File.WriteAllText(managerStampPath, GetManagerStamp(expectedStamp, cacheTableName));
            if (File.Exists(markerPath))
                TryDeleteFile(markerPath);
            ManagerLog.Info($"Built manager reference cache for '{installPath}' at '{databasePath}'.");
            return null;
        }
        catch (Exception exception)
        {
            if (!existed)
            {
                SqliteConnection.ClearAllPools();
                TryDeleteFile(databasePath);
            }
            ManagerLog.Error($"Could not build reference cache for '{installPath}': {exception}");
            return exception.Message;
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // Best-effort cleanup; the cache stamp controls freshness.
        }
    }

    public static string[] GetAvailableClientLanguages(string installPath)
    {
        string mediaPath = ResolveMediaPath(installPath);
        if (!File.Exists(mediaPath))
            throw new FileNotFoundException("media.pk2 was not found for the selected client path.", mediaPath);

        using var fileSystem = new PackFileSystem(mediaPath, "169841");
        return ReferenceLanguageDetector.GetAvailableLanguages(ReadTextUISystemLines(fileSystem));
    }

    private static string ResolveMediaPath(string installPath)
    {
        if (string.IsNullOrWhiteSpace(installPath))
            throw new ArgumentException("A client install path is required.", nameof(installPath));

        string path = installPath.Trim().Trim('"');
        if (path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            path = Path.GetDirectoryName(path) ?? string.Empty;
        return Path.Combine(Path.GetFullPath(path), "media.pk2");
    }

    private static IEnumerable<string> ReadTextUISystemLines(PackFileSystem fileSystem)
    {
        if (!fileSystem.TryGetFile($"{ServerDep}\\TextUISystem.txt", out var file))
            yield break;

        var firstLines = new List<string>();
        bool isList = false;
        using (var stream = file.OpenRead().GetStream())
        using (var reader = new StreamReader(stream, Encoding.UTF8, true))
        {
            while (!reader.EndOfStream)
            {
                string line = (reader.ReadLine() ?? string.Empty).TrimStart('\uFEFF');
                if (string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith("//", StringComparison.Ordinal))
                    continue;
                isList = !line.Contains('\t');
                firstLines.Add(line);
                break;
            }

            if (!isList)
            {
                while (!reader.EndOfStream)
                {
                    string line = (reader.ReadLine() ?? string.Empty).TrimStart('\uFEFF');
                    if (string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith("//", StringComparison.Ordinal))
                        continue;
                    firstLines.Add(line);
                }
            }
        }

        if (!isList)
        {
            foreach (string line in firstLines)
                yield return line;
            yield break;
        }

        foreach (var subFile in fileSystem.GetFileList(ServerDep, firstLines.ToArray()))
        {
            using var stream = subFile.OpenRead().GetStream();
            using var reader = new StreamReader(stream, Encoding.UTF8, true);
            while (!reader.EndOfStream)
            {
                string line = (reader.ReadLine() ?? string.Empty).TrimStart('\uFEFF');
                if (string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith("//", StringComparison.Ordinal))
                    continue;
                yield return line;
            }
        }
    }

    public static string GetMapStaticPointsJson(string profile)
    {
        var error = EnsureDatabase(profile);
        if (!string.IsNullOrWhiteSpace(error))
            throw new InvalidOperationException(error);

        var source = ManagerProfileStore.GetSkillIconSource(profile);
        var databasePath = Path.Combine(CacheRoot, source.InstallHash + ".sqlite");
        if (!File.Exists(databasePath))
            throw new InvalidOperationException("The manager reference cache is unavailable.");

        var npcs = new List<Dictionary<string, object>>();
        var returnPoints = new List<Dictionary<string, object>>();
        var groundTeleports = new List<Dictionary<string, object>>();
        using var connection = new SqliteConnection(
            new SqliteConnectionStringBuilder
            {
                DataSource = databasePath,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = true,
            }.ToString()
        );
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT \"Kind\", \"Id\", \"Name\", \"Code\", \"Region\", \"X\", \"Y\", \"Z\", \"Flags\", \"Links\", \"Services\" FROM \"map_points\";";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var kind = reader.GetString(0);
            var flags = reader.GetInt32(8);
            var services = reader.IsDBNull(10)
                ? new List<string>()
                : JsonConvert.DeserializeObject<List<string>>(reader.GetString(10)) ?? new List<string>();
            var item = new Dictionary<string, object>
            {
                ["id"] = int.TryParse(reader.GetString(1), out var id) ? id : 0,
                ["name"] = reader.GetString(2),
                ["code"] = reader.GetString(3),
                ["region"] = reader.GetInt32(4),
                ["x"] = reader.GetFloat(5),
                ["y"] = reader.GetFloat(6),
                ["z"] = reader.GetFloat(7),
                ["dungeon"] = (flags & 1) != 0,
                ["teleporter"] = (flags & 2) != 0,
                ["links"] = JsonConvert.DeserializeObject(reader.GetString(9)) ?? new List<object>(),
                ["services"] = services,
            };
            if (kind == "npc")
                npcs.Add(item);
            else if (kind == "return")
                returnPoints.Add(item);
            else if (kind == "ground")
                groundTeleports.Add(item);
        }

        return JsonConvert.SerializeObject(
            new Dictionary<string, object>
            {
                ["npcs"] = npcs,
                ["returnPoints"] = returnPoints,
                ["groundTeleports"] = groundTeleports,
            }
        );
    }

    private static bool HasTable(string databasePath, string tableName)
    {
        try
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
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = $name LIMIT 1;";
            command.Parameters.AddWithValue("$name", tableName);
            return command.ExecuteScalar() != null;
        }
        catch
        {
            return false;
        }
    }

    private static bool HasColumn(string databasePath, string tableName, string columnName)
    {
        try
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
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT 1 FROM pragma_table_info($table) WHERE name = $column LIMIT 1;";
            command.Parameters.AddWithValue("$table", tableName);
            command.Parameters.AddWithValue("$column", columnName);
            return command.ExecuteScalar() != null;
        }
        catch
        {
            return false;
        }
    }

    private static void BuildDatabase(
        string databasePath,
        string installPath,
        string mediaPath,
        string pk2Key,
        GameClientType clientType,
        string configuredLanguage
    )
    {
        using var fileSystem = new PackFileSystem(mediaPath, pk2Key);
        var dataPath = Path.Combine(installPath, "data.pk2");
        using var dataFileSystem = File.Exists(dataPath) ? new PackFileSystem(dataPath, pk2Key) : null;
        var mapPath = Path.Combine(installPath, "map.pk2");
        using var mapFileSystem = File.Exists(mapPath) ? new PackFileSystem(mapPath, pk2Key) : null;
        using var connection = new SqliteConnection(
            new SqliteConnectionStringBuilder
            {
                DataSource = databasePath,
                Mode = SqliteOpenMode.ReadWriteCreate,
                Pooling = true,
                DefaultTimeout = BusyTimeoutSeconds,
            }.ToString()
        );
        connection.Open();
        using var transaction = connection.BeginTransaction();

        var items = new Dictionary<uint, RefObjItem>(30000);
        LoadReferenceTable(fileSystem, "ItemData.txt", clientType >= GameClientType.Thailand, false, items, clientType);
        WriteTable(connection, transaction, "ref_item", items);

        var characters = new Dictionary<uint, RefObjChar>(20000);
        LoadReferenceTable(
            fileSystem,
            "CharacterData.txt",
            clientType >= GameClientType.Thailand,
            false,
            characters,
            clientType
        );
        LoadReferenceTable(fileSystem, "TeleportBuilding.txt", false, false, characters, clientType);
        WriteTable(connection, transaction, "ref_character", characters);

        var skills = new Dictionary<uint, RefSkill>(40000);
        var encryptedSkills = clientType == GameClientType.Vietnam || clientType == GameClientType.Vietnam274;
        LoadReferenceTable(
            fileSystem,
            encryptedSkills ? "SkillDataEnc.txt" : "SkillData.txt",
            encryptedSkills || clientType >= GameClientType.Thailand,
            encryptedSkills,
            skills,
            clientType
        );
        WriteTable(connection, transaction, "ref_skill", skills);

        var masteries = new Dictionary<uint, MasteryRecord>(32);
        LoadSkillMasteries(fileSystem, masteries, clientType);
        WriteTable(connection, transaction, "ref_skill_mastery", masteries);

        var texts = new Dictionary<string, RefText>(70000);
        LoadTextData(fileSystem, texts, clientType, configuredLanguage);
        string languageName = ReferenceLanguageDetector.ResolveLanguageName(clientType, configuredLanguage);
        DropTablesWithPrefix(connection, transaction, "ref_text_lang_");
        WriteTable(connection, transaction, ReferenceLanguageDetector.GetCacheTableName(languageName), texts);

        WriteMapPoints(connection, transaction, fileSystem, dataFileSystem, mapFileSystem, characters, texts);

        var itemGroupings = new Dictionary<string, ItemGroupingRecord>(600);
        LoadItemGrouping(fileSystem, itemGroupings);
        WriteTable(connection, transaction, "ref_item_grouping", itemGroupings);

        var magicOptions = new Dictionary<uint, MagicOptionRecord>(512);
        LoadMagicOptions(fileSystem, magicOptions, clientType);
        WriteTable(connection, transaction, "ref_magic_option", magicOptions);

        transaction.Commit();
    }

    private static (float X, float Y) ToWorldCoordinates(ushort region, float xOffset, float yOffset)
    {
        if ((region & 0x8000) != 0)
            return (xOffset / 10f, yOffset / 10f);
        var sectorX = region & 0xff;
        var sectorY = (region >> 8) & 0xff;
        return ((sectorX - 135) * 192f + xOffset / 10f, (sectorY - 92) * 192f + yOffset / 10f);
    }

    private static bool TryParseHexFloat(string value, out float result)
    {
        result = 0;
        if (string.IsNullOrWhiteSpace(value))
            return false;
        var text = value.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? value.Substring(2) : value;
        if (!uint.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var bits))
            return false;
        result = BitConverter.Int32BitsToSingle(unchecked((int)bits));
        return true;
    }

    private static void WriteMapPoints(
        SqliteConnection connection,
        SqliteTransaction transaction,
        PackFileSystem fileSystem,
        PackFileSystem dataFileSystem,
        PackFileSystem mapFileSystem,
        IReadOnlyDictionary<uint, RefObjChar> characters,
        IReadOnlyDictionary<string, RefText> texts
    )
    {
        using (var create = connection.CreateCommand())
        {
            create.Transaction = transaction;
            create.CommandText =
                "DROP TABLE IF EXISTS \"map_points\";"
                + "CREATE TABLE \"map_points\" (\"Kind\" TEXT NOT NULL, \"Id\" TEXT NOT NULL, \"Name\" TEXT NOT NULL, \"Code\" TEXT NOT NULL, \"Region\" INTEGER NOT NULL, \"X\" REAL NOT NULL, \"Y\" REAL NOT NULL, \"Z\" REAL NOT NULL, \"Flags\" INTEGER NOT NULL, \"Links\" TEXT NOT NULL, \"Services\" TEXT NOT NULL, PRIMARY KEY (\"Kind\", \"Id\"));";
            create.ExecuteNonQuery();
        }

        using var insert = connection.CreateCommand();
        insert.Transaction = transaction;
        insert.CommandText =
            "INSERT INTO \"map_points\" (\"Kind\", \"Id\", \"Name\", \"Code\", \"Region\", \"X\", \"Y\", \"Z\", \"Flags\", \"Links\", \"Services\") "
            + "VALUES ($kind, $id, $name, $code, $region, $x, $y, $z, $flags, $links, $services);";
        insert.Parameters.Add("$kind", SqliteType.Text);
        insert.Parameters.Add("$id", SqliteType.Text);
        insert.Parameters.Add("$name", SqliteType.Text);
        insert.Parameters.Add("$code", SqliteType.Text);
        insert.Parameters.Add("$region", SqliteType.Integer);
        insert.Parameters.Add("$x", SqliteType.Real);
        insert.Parameters.Add("$y", SqliteType.Real);
        insert.Parameters.Add("$z", SqliteType.Real);
        insert.Parameters.Add("$flags", SqliteType.Integer);
        insert.Parameters.Add("$links", SqliteType.Text);
        insert.Parameters.Add("$services", SqliteType.Text);
        insert.Prepare();

        void AddPoint(
            string kind,
            string id,
            string name,
            string code,
            ushort region,
            float x,
            float y,
            float z,
            int flags,
            string links = "[]",
            string services = "[]"
        )
        {
            insert.Parameters["$kind"].Value = kind;
            insert.Parameters["$id"].Value = id;
            insert.Parameters["$name"].Value = name ?? string.Empty;
            insert.Parameters["$code"].Value = code ?? string.Empty;
            insert.Parameters["$region"].Value = region;
            insert.Parameters["$x"].Value = x;
            insert.Parameters["$y"].Value = y;
            insert.Parameters["$z"].Value = z;
            insert.Parameters["$flags"].Value = flags;
            insert.Parameters["$links"].Value = string.IsNullOrWhiteSpace(links) ? "[]" : links;
            insert.Parameters["$services"].Value = string.IsNullOrWhiteSpace(services) ? "[]" : services;
            insert.ExecuteNonQuery();
        }

        static ushort ParseTeleportRegion(string value)
        {
            if (ushort.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var unsignedRegion))
                return unsignedRegion;
            if (short.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var signedRegion))
                return unchecked((ushort)signedRegion);
            return 0;
        }

        var teleporterIds = new HashSet<uint>();
        var teleports =
            new Dictionary<int, (string Code, uint Assoc, string ZoneKey, ushort Region, float X, float Z, float Y)>();
        foreach (var line in ReadRecordLines(fileSystem, "TeleportData.txt", false, false))
        {
            var parts = line.Split('\t');
            if (
                parts.Length < 9
                || parts[0] != "1"
                || !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var teleportId)
                || !uint.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var assocId)
                || !float.TryParse(parts[6], NumberStyles.Float, CultureInfo.InvariantCulture, out var tx)
                || !float.TryParse(parts[7], NumberStyles.Float, CultureInfo.InvariantCulture, out var tz)
                || !float.TryParse(parts[8], NumberStyles.Float, CultureInfo.InvariantCulture, out var ty)
            )
                continue;

            if (assocId != 0)
                teleporterIds.Add(assocId);
            teleports[teleportId] = (parts[2], assocId, parts[4], ParseTeleportRegion(parts[5]), tx, tz, ty);
        }

        var buildingPositions =
            new Dictionary<uint, (string Code, string NameKey, ushort Region, float X, float Z, float Y)>();
        foreach (var line in ReadRecordLines(fileSystem, "TeleportBuilding.txt", false, false))
        {
            var parts = line.Split('\t');
            if (
                parts.Length < 46
                || parts[0] != "1"
                || !uint.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var buildingId)
                || !float.TryParse(parts[43], NumberStyles.Float, CultureInfo.InvariantCulture, out var bx)
                || !float.TryParse(parts[44], NumberStyles.Float, CultureInfo.InvariantCulture, out var bz)
                || !float.TryParse(parts[45], NumberStyles.Float, CultureInfo.InvariantCulture, out var by)
            )
                continue;

            var buildingRegion = ParseTeleportRegion(parts[41]);
            buildingPositions[buildingId] = (parts[2], parts[5], buildingRegion, bx, bz, by);
        }

        var teleportLinks = new Dictionary<int, List<int>>();
        foreach (var line in ReadRecordLines(fileSystem, "TeleportLink.txt", false, false))
        {
            var parts = line.Split('\t');
            if (
                parts.Length < 3
                || parts[0] != "1"
                || !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var ownerId)
                || !int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var targetId)
            )
                continue;

            if (!teleportLinks.TryGetValue(ownerId, out var targets))
                teleportLinks[ownerId] = targets = new List<int>();
            if (!targets.Contains(targetId))
                targets.Add(targetId);
        }

        var objectPositions = new Dictionary<string, (ushort Region, float X, float Y, float Z)>(
            StringComparer.OrdinalIgnoreCase
        );
        void LoadObjectString(PackFileSystem source, string fileName)
        {
            if (source == null || !source.TryGetFile(fileName, out var objectFile))
                return;
            using var objectStream = objectFile.OpenRead().GetStream();
            using var objectReader = new StreamReader(objectStream, Encoding.UTF8, true);
            while (!objectReader.EndOfStream)
            {
                var line = (objectReader.ReadLine() ?? string.Empty).Trim();
                var firstQuote = line.IndexOf('"');
                var lastQuote = line.LastIndexOf('"');
                if (firstQuote <= 0 || lastQuote <= firstQuote)
                    continue;
                var tokens = line.Substring(0, firstQuote).Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (tokens.Length < 8)
                    continue;
                if (
                    !byte.TryParse(tokens[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var sx)
                    || !byte.TryParse(tokens[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var sy)
                    || !TryParseHexFloat(tokens[4], out var ox)
                    || !TryParseHexFloat(tokens[5], out var oz)
                    || !TryParseHexFloat(tokens[6], out var oy)
                )
                    continue;

                var objectName = line.Substring(firstQuote + 1, lastQuote - firstQuote - 1);
                var objectRegion = (ushort)((sy << 8) | sx);
                objectPositions[objectName] = (objectRegion, ox, oy, oz);
            }
        }
        LoadObjectString(dataFileSystem, "navmesh\\objectstring.ifo");
        LoadObjectString(mapFileSystem, "objectstring.ifo");

        var shopNpcCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var guildNpcCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in ReadRecordLines(fileSystem, "RefShopGroup.txt", false, false))
        {
            var parts = line.Split('\t');
            if (
                parts.Length < 5
                || !byte.TryParse(
                    parts[0].Trim(),
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out var groupService
                )
                || groupService == 0
            )
                continue;

            var npcCode = parts[4].Trim();
            if (npcCode.Length == 0 || npcCode.Equals("xxx", StringComparison.OrdinalIgnoreCase))
                continue;

            shopNpcCodes.Add(npcCode);
            if (parts[3].IndexOf("GUILD", StringComparison.OrdinalIgnoreCase) >= 0)
                guildNpcCodes.Add(npcCode);
        }

        var npcIndex = 0;
        foreach (var line in ReadRecordLines(fileSystem, "npcpos.txt", false, false))
        {
            var parts = line.Split('\t');
            if (
                parts.Length < 5
                || !uint.TryParse(parts[0], out var charId)
                || !characters.TryGetValue(charId, out var character)
                || character?.CodeName == null
                || !character.CodeName.StartsWith("NPC_", StringComparison.Ordinal)
                || !ushort.TryParse(parts[1], out var region)
                || !float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var x)
                || !float.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var z)
                || !float.TryParse(parts[4], NumberStyles.Float, CultureInfo.InvariantCulture, out var y)
            )
                continue;

            var world = ToWorldCoordinates(region, x, y);
            var name =
                texts.TryGetValue(character.NameStrID ?? string.Empty, out var text) && !IsEmptyText(text?.Data)
                    ? text.Data
                    : character.CodeName;
            var flags = ((region & 0x8000) != 0 ? 1 : 0) | (teleporterIds.Contains(character.ID) ? 2 : 0);
            var services = new List<string>();
            if (shopNpcCodes.Contains(character.CodeName))
                services.Add("shop");
            if (character.CodeName.IndexOf("WAREHOUSE", StringComparison.OrdinalIgnoreCase) >= 0)
                services.Add("storage");
            else if (
                guildNpcCodes.Contains(character.CodeName)
                || character.CodeName.IndexOf("GUILD", StringComparison.OrdinalIgnoreCase) >= 0
            )
                services.Add("guild-storage");
            if (character.CodeName.IndexOf("SMITH", StringComparison.OrdinalIgnoreCase) >= 0)
                services.Add("repair");
            if (character.CodeName.IndexOf("HORSE", StringComparison.OrdinalIgnoreCase) >= 0)
                services.Add("stable");
            if (character.CodeName.IndexOf("LEVEL_SUPPLIES", StringComparison.OrdinalIgnoreCase) >= 0)
                services.Add("supplies");

            AddPoint(
                "npc",
                (npcIndex++).ToString(CultureInfo.InvariantCulture),
                name,
                character.CodeName,
                region,
                world.X,
                world.Y,
                z / 10f,
                flags,
                "[]",
                JsonConvert.SerializeObject(services)
            );
        }

        foreach (var line in ReadRecordLines(fileSystem, "refoptionalteleport.txt", false, false))
        {
            var parts = line.Split('\t');
            if (
                parts.Length < 8
                || parts[0] != "1"
                || !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var pointId)
                || !ushort.TryParse(parts[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out var region)
                || region == 0
                || !float.TryParse(parts[5], NumberStyles.Float, CultureInfo.InvariantCulture, out var x)
                || !float.TryParse(parts[6], NumberStyles.Float, CultureInfo.InvariantCulture, out var z)
                || !float.TryParse(parts[7], NumberStyles.Float, CultureInfo.InvariantCulture, out var y)
            )
                continue;

            var world = ToWorldCoordinates(region, x, y);
            var name =
                !string.IsNullOrWhiteSpace(parts[3])
                && texts.TryGetValue(parts[3], out var text)
                && !IsEmptyText(text?.Data)
                    ? text.Data
                    : parts[2];
            var flags = (region & 0x8000) != 0 ? 1 : 0;
            AddPoint(
                "return",
                pointId.ToString(CultureInfo.InvariantCulture),
                name,
                parts[3],
                region,
                world.X,
                world.Y,
                z / 10f,
                flags
            );
        }

        foreach (var pair in teleports)
        {
            var teleport = pair.Value;
            if (
                teleport.Assoc != 0
                && characters.TryGetValue(teleport.Assoc, out var assocCharacter)
                && assocCharacter?.CodeName != null
                && assocCharacter.CodeName.StartsWith("NPC_", StringComparison.OrdinalIgnoreCase)
            )
                continue;

            ushort sourceRegion;
            float sourceX,
                sourceZ,
                sourceY;
            string sourceCode,
                sourceNameKey;
            if (buildingPositions.TryGetValue(teleport.Assoc, out var building))
            {
                sourceRegion = building.Region;
                sourceX = building.X;
                sourceZ = building.Z;
                sourceY = building.Y;
                sourceCode = building.Code;
                sourceNameKey = building.NameKey;
            }
            else
            {
                sourceRegion = teleport.Region;
                sourceX = teleport.X;
                sourceZ = teleport.Z;
                sourceY = teleport.Y;
                sourceCode = teleport.Code;
                sourceNameKey = teleport.ZoneKey;
            }

            if (objectPositions.TryGetValue(sourceCode, out var objectPosition))
            {
                sourceRegion = objectPosition.Region;
                sourceX = objectPosition.X;
                sourceY = objectPosition.Y;
                sourceZ = objectPosition.Z;
            }

            if (sourceRegion == 0 || (sourceX == 0 && sourceY == 0))
                continue;

            var world = ToWorldCoordinates(sourceRegion, sourceX, sourceY);
            var name =
                !string.IsNullOrWhiteSpace(sourceNameKey)
                && texts.TryGetValue(sourceNameKey, out var text)
                && !IsEmptyText(text?.Data)
                    ? text.Data
                    : sourceCode;
            var flags = (sourceRegion & 0x8000) != 0 ? 1 : 0;

            var links = new List<Dictionary<string, object>>();
            if (teleportLinks.TryGetValue(pair.Key, out var targetIds))
            {
                foreach (var targetId in targetIds)
                {
                    if (targetId == pair.Key || !teleports.TryGetValue(targetId, out var target))
                        continue;
                    var targetRegion = target.Region;
                    var targetX = target.X;
                    var targetY = target.Y;
                    var targetZ = target.Z;
                    if (objectPositions.TryGetValue(target.Code, out var targetObject))
                    {
                        targetRegion = targetObject.Region;
                        targetX = targetObject.X;
                        targetY = targetObject.Y;
                        targetZ = targetObject.Z;
                    }
                    var targetWorld = ToWorldCoordinates(targetRegion, targetX, targetY);
                    var targetName =
                        !string.IsNullOrWhiteSpace(target.ZoneKey)
                        && texts.TryGetValue(target.ZoneKey, out var targetText)
                        && !IsEmptyText(targetText?.Data)
                            ? targetText.Data
                            : target.Code;
                    links.Add(
                        new Dictionary<string, object>
                        {
                            ["id"] = targetId,
                            ["name"] = targetName,
                            ["code"] = target.Code,
                            ["region"] = targetRegion,
                            ["x"] = targetWorld.X,
                            ["y"] = targetWorld.Y,
                            ["z"] = targetZ / 10f,
                            ["dungeon"] = (targetRegion & 0x8000) != 0,
                        }
                    );
                }
            }

            AddPoint(
                "ground",
                pair.Key.ToString(CultureInfo.InvariantCulture),
                name,
                sourceCode,
                sourceRegion,
                world.X,
                world.Y,
                sourceZ / 10f,
                flags,
                JsonConvert.SerializeObject(links)
            );
        }
    }

    private static void DropTablesWithPrefix(SqliteConnection connection, SqliteTransaction transaction, string prefix)
    {
        var tables = new List<string>();
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText =
                "SELECT name FROM sqlite_master WHERE type = 'table' AND substr(name, 1, $length) = $prefix;";
            command.Parameters.AddWithValue("$length", prefix.Length);
            command.Parameters.AddWithValue("$prefix", prefix);
            using var reader = command.ExecuteReader();
            while (reader.Read())
                tables.Add(reader.GetString(0));
        }

        foreach (string table in tables)
        {
            using var dropCommand = connection.CreateCommand();
            dropCommand.Transaction = transaction;
            dropCommand.CommandText = $"DROP TABLE IF EXISTS \"{table}\";";
            dropCommand.ExecuteNonQuery();
        }
    }

    private static void WriteTable<TKey, TValue>(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string tableName,
        IReadOnlyDictionary<TKey, TValue> records
    )
    {
        using var dropCommand = connection.CreateCommand();
        dropCommand.Transaction = transaction;
        dropCommand.CommandText =
            $"DROP TABLE IF EXISTS \"{tableName}\"; CREATE TABLE \"{tableName}\" (\"Key\" TEXT PRIMARY KEY NOT NULL, \"Value\" TEXT NOT NULL);";
        dropCommand.ExecuteNonQuery();

        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"INSERT INTO \"{tableName}\" (\"Key\", \"Value\") VALUES ($key, $value);";
        command.Parameters.Add("$key", SqliteType.Text);
        command.Parameters.Add("$value", SqliteType.Text);
        command.Prepare();
        foreach (var record in records)
        {
            command.Parameters["$key"].Value = JsonConvert.SerializeObject(record.Key);
            command.Parameters["$value"].Value = JsonConvert.SerializeObject(record.Value);
            command.ExecuteNonQuery();
        }
    }

    private static void LoadReferenceTable<TKey, TReference>(
        PackFileSystem fileSystem,
        string fileName,
        bool listFile,
        bool encrypted,
        IDictionary<TKey, TReference> destination,
        GameClientType clientType
    )
        where TReference : new()
    {
        foreach (var line in ReadRecordLines(fileSystem, fileName, listFile, encrypted))
        {
            try
            {
                dynamic reference = new TReference();
                if (reference.Load(new ReferenceParser(line)))
                    destination[(TKey)reference.PrimaryKey] = reference;
            }
            catch
            {
                // Ignore malformed reference rows.
            }
        }
    }

    private static void LoadItemGrouping(PackFileSystem fileSystem, IDictionary<string, ItemGroupingRecord> destination)
    {
        if (!fileSystem.TryGetFile($"{ServerDep}\\item_grouping.txt", out var file))
            return;

        using var stream = file.OpenRead().GetStream();
        using var reader = new StreamReader(stream, Encoding.UTF8, true);
        var section = 0;
        while (!reader.EndOfStream)
        {
            var line = (reader.ReadLine() ?? string.Empty).TrimStart('\uFEFF');
            if (string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith("//", StringComparison.Ordinal))
                continue;

            var columns = line.Split('\t');
            var token = columns[0].Trim();
            if (string.Equals(token, "#section", StringComparison.OrdinalIgnoreCase))
            {
                var sectionName = columns.Length > 1 ? columns[1].Trim() : string.Empty;
                if (string.Equals(sectionName, "GROUPING_TID", StringComparison.OrdinalIgnoreCase))
                    section = 1;
                else if (string.Equals(sectionName, "GROUPING_CODENAME", StringComparison.OrdinalIgnoreCase))
                    section = 2;
                continue;
            }

            if (section == 1 && columns.Length > 5)
            {
                if (
                    !byte.TryParse(columns[1].Trim(), out var typeId1)
                    || !byte.TryParse(columns[2].Trim(), out var typeId2)
                    || !byte.TryParse(columns[3].Trim(), out var typeId3)
                    || !byte.TryParse(columns[4].Trim(), out var typeId4)
                )
                    continue;

                var groupKey = columns[5].Trim();
                if (groupKey.Length == 0)
                    continue;

                var record = new ItemGroupingRecord
                {
                    GroupKey = groupKey,
                    TypeID1 = typeId1,
                    TypeID2 = typeId2,
                    TypeID3 = typeId3,
                    TypeID4 = typeId4,
                };
                destination[$"T:{PackItemTypeId(typeId1, typeId2, typeId3, typeId4)}"] = record;
            }
            else if (section == 2 && columns.Length > 2)
            {
                var codeName = columns[1].Trim();
                var groupKey = columns[2].Trim();
                if (codeName.Length == 0 || groupKey.Length == 0)
                    continue;

                destination[$"N:{codeName.ToUpperInvariant()}"] = new ItemGroupingRecord
                {
                    CodeName = codeName,
                    GroupKey = groupKey,
                };
            }
        }
    }

    private static uint PackItemTypeId(byte typeId1, byte typeId2, byte typeId3, byte typeId4)
    {
        // Same packing as the client's STypeID (bionic/cash bits are not present on item records).
        return ((uint)(typeId4 & 0x1F) << 11)
            | ((uint)(typeId3 & 0x0F) << 7)
            | ((uint)(typeId2 & 0x03) << 5)
            | ((uint)(typeId1 & 0x07) << 2);
    }

    private static void LoadSkillMasteries(
        PackFileSystem fileSystem,
        IDictionary<uint, MasteryRecord> destination,
        GameClientType clientType
    )
    {
        foreach (var line in ReadRecordLines(fileSystem, "SkillMasteryData.txt", false, false))
        {
            try
            {
                var parser = new ReferenceParser(line);
                if (!parser.TryParse(0, out uint id))
                    continue;

                var nameCodeIndex = clientType >= GameClientType.Chinese_Old ? 3 : 2;
                parser.TryParse(nameCodeIndex, out string nameCode);
                destination[id] = new MasteryRecord { ID = id, NameCode = nameCode ?? string.Empty };
            }
            catch
            {
                // Ignore malformed mastery rows.
            }
        }
    }

    private static void LoadMagicOptions(
        PackFileSystem fileSystem,
        IDictionary<uint, MagicOptionRecord> destination,
        GameClientType clientType
    )
    {
        var listFile = clientType >= GameClientType.Chinese;
        foreach (var line in ReadRecordLines(fileSystem, "magicoption.txt", listFile, false))
        {
            var parts = line.Split('\t');
            if (
                parts.Length < 29
                || !byte.TryParse(parts[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var service)
                || service == 0
                || !uint.TryParse(parts[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)
                || id == 0
            )
                continue;

            var record = new MagicOptionRecord
            {
                Id = id,
                Name = parts[2].Trim(),
                AttrType = parts[3].Trim(),
                Level = byte.TryParse(
                    parts[4].Trim(),
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out var level
                )
                    ? level
                    : (byte)0,
                Params = new uint[16],
                AvailGroups = new string[10],
                ReqClasses = new int[10],
            };
            for (var i = 0; i < 16; i++)
                uint.TryParse(
                    parts[7 + i].Trim(),
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out record.Params[i]
                );
            for (var i = 0; i < 10; i++)
            {
                var groupIndex = 29 + i * 2;
                record.AvailGroups[i] = groupIndex < parts.Length ? parts[groupIndex].Trim() : string.Empty;
                var classIndex = groupIndex + 1;
                if (
                    classIndex < parts.Length
                    && !int.TryParse(
                        parts[classIndex].Trim(),
                        NumberStyles.Integer,
                        CultureInfo.InvariantCulture,
                        out record.ReqClasses[i]
                    )
                )
                    record.ReqClasses[i] = 0;
            }
            destination[id] = record;
        }
    }

    private static void LoadTextData(
        PackFileSystem fileSystem,
        IDictionary<string, RefText> destination,
        GameClientType clientType,
        string configuredLanguage
    )
    {
        var files = new List<(string Name, bool List)>();
        if (clientType >= GameClientType.Chinese)
        {
            files.Add(("TextUISystem.txt", true));
            files.Add(("TextZoneName.txt", true));
            files.Add(("TextQuest_OtherString.txt", true));
            files.Add(("TextData_Object.txt", true));
            files.Add(("TextData_Equip&Skill.txt", true));
            files.Add(("TextQuest_Speech&Name.txt", true));
            files.Add(("TextQuest_QuestString.txt", true));
        }
        else
        {
            files.Add(("TextUISystem.txt", false));
            files.Add(("TextZoneName.txt", false));
            var list = clientType >= GameClientType.Thailand;
            files.Add(("TextDataName.txt", list));
            files.Add(("TextQuest.txt", list));
        }

        int languageColumn = ReferenceLanguageDetector.ResolveColumn(
            clientType,
            configuredLanguage,
            ReadRecordLines(fileSystem, "TextUISystem.txt", clientType >= GameClientType.Chinese, false),
            out string detectedLanguage,
            out bool detected
        );
        ManagerLog.Info(
            detected
                ? $"Detected text language '{detectedLanguage}' at column {languageColumn}."
                : $"Falling back to text language column {languageColumn} ({detectedLanguage})."
        );

        foreach (var (fileName, listFile) in files)
        {
            foreach (var line in ReadRecordLines(fileSystem, fileName, listFile, false))
            {
                try
                {
                    var parser = new ReferenceParser(line);
                    if (!parser.TryParse(0, out byte service) || service == 0)
                        continue;

                    var nameIndex = clientType >= GameClientType.Chinese ? 2 : 1;
                    if (!parser.TryParse(nameIndex, out string nameStrId) || string.IsNullOrWhiteSpace(nameStrId))
                        continue;

                    var languageTab = languageColumn;
                    var maxColumns = parser.GetColumnCount();
                    parser.TryParse(languageTab, out string data);
                    while (IsEmptyText(data) && languageTab <= maxColumns)
                    {
                        parser.TryParse(languageTab, out data);
                        languageTab++;
                    }
                    if (IsEmptyText(data))
                        data = "0";

                    destination[nameStrId] = new RefText { Data = data, NameStrId = nameStrId };
                }
                catch
                {
                    // Ignore malformed text rows.
                }
            }
        }
    }

    private sealed class ItemGroupingRecord
    {
        public string GroupKey;
        public string CodeName;
        public byte TypeID1;
        public byte TypeID2;
        public byte TypeID3;
        public byte TypeID4;
    }

    private sealed class MagicOptionRecord
    {
        public uint Id;
        public string Name;
        public string AttrType;
        public byte Level;
        public uint[] Params;
        public string[] AvailGroups;
        public int[] ReqClasses;
    }

    private sealed class MasteryRecord
    {
        public uint ID;
        public string NameCode;
    }

    private static bool IsEmptyText(string data)
    {
        if (string.IsNullOrWhiteSpace(data) || data == "0" || data.StartsWith("?", StringComparison.Ordinal))
            return true;
        return false;
    }

    private static IEnumerable<string> ReadRecordLines(
        PackFileSystem fileSystem,
        string fileName,
        bool listFile,
        bool encrypted
    )
    {
        if (!listFile)
        {
            if (!fileSystem.TryGetFile($"{ServerDep}\\{fileName}", out var file))
                yield break;
            using var stream = file.OpenRead().GetStream();
            foreach (var line in ParseLines(stream, encrypted))
                yield return line;
            yield break;
        }

        if (!fileSystem.TryGetFile($"{ServerDep}\\{fileName}", out var listEntry))
            yield break;

        var names = new List<string>();
        using (var stream = listEntry.OpenRead().GetStream())
        using (var reader = new StreamReader(stream, Encoding.UTF8, true))
        {
            while (!reader.EndOfStream)
            {
                var line = (reader.ReadLine() ?? string.Empty).Trim().TrimStart('\uFEFF');
                if (line.Length == 0 || line.StartsWith("//", StringComparison.Ordinal))
                    continue;
                names.Add(line);
            }
        }

        foreach (var subFile in fileSystem.GetFileList(ServerDep, names.ToArray()))
        {
            using var stream = subFile.OpenRead().GetStream();
            foreach (var line in ParseLines(stream, encrypted))
                yield return line;
        }
    }

    private static IEnumerable<string> ParseLines(Stream stream, bool encrypted)
    {
        if (encrypted)
        {
            using var decrypted = new MemoryStream();
            SkillCryptoHelper.DecryptStream(stream, decrypted, 0x8C1F);
            decrypted.Position = 0;
            foreach (var line in ParseLines(decrypted, false))
                yield return line;
            yield break;
        }

        using var reader = new StreamReader(stream, Encoding.UTF8, true);
        while (!reader.EndOfStream)
        {
            var line = (reader.ReadLine() ?? string.Empty).TrimStart('\uFEFF');
            if (string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith("//", StringComparison.Ordinal))
                continue;
            yield return line;
        }
    }
}
