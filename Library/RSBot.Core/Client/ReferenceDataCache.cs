using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using Newtonsoft.Json;
using RSBot.Core.Client.ReferenceObjects;
using RSBot.Core.Components;

namespace RSBot.Core.Client;

public static class ReferenceDataCache
{
    public const int ClientUpdateExitCode = 23;

    private static readonly string CacheRoot = Path.Combine(Kernel.BasePath, "Data", "References");

    public static void ExitForClientUpdate(string installPath)
    {
        MarkRefreshRequired(installPath);

        try
        {
            Kernel.Bot?.Stop();
        }
        catch (Exception exception)
        {
            Log.Error(exception);
        }

        try
        {
            Kernel.Proxy?.Shutdown();
        }
        catch (Exception exception)
        {
            Log.Error(exception);
        }

        try
        {
            RSBot.Core.Components.ClientManager.Kill();
        }
        catch (Exception exception)
        {
            Log.Error(exception);
        }

        Environment.Exit(ClientUpdateExitCode);
    }

    public static void MarkRefreshRequired(string installPath)
    {
        var markerPath = GetMarkerPath(installPath);
        Directory.CreateDirectory(Path.GetDirectoryName(markerPath));
        File.WriteAllText(markerPath, DateTime.UtcNow.ToString("O"));
    }

    public static bool TryGetCachedSkillIconFile(string installPath, uint skillId, out string uiIconFile)
    {
        uiIconFile = null;
        var databasePath = GetDatabasePath(installPath);
        if (!File.Exists(databasePath))
            return false;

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
            command.CommandText = "SELECT \"Value\" FROM \"ref_skill\" WHERE \"Key\" = $key LIMIT 1;";
            command.Parameters.AddWithValue("$key", JsonConvert.SerializeObject(skillId));
            var value = command.ExecuteScalar() as string;
            if (string.IsNullOrEmpty(value))
                return false;

            var skill = JsonConvert.DeserializeObject<RefSkill>(value);
            if (skill == null)
                return false;

            uiIconFile = skill.UI_IconFile;
            return true;
        }
        catch (SqliteException)
        {
            return false;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public static string GetMediaStamp(string installPath)
    {
        if (string.IsNullOrWhiteSpace(installPath))
            return null;
        var mediaPath = Path.Combine(installPath, "media.pk2");
        if (!File.Exists(mediaPath))
            return null;
        var info = new FileInfo(mediaPath);
        return $"{info.Length:X}:{info.LastWriteTimeUtc.Ticks:X}";
    }

    public static void WriteMediaStamp(string installPath)
    {
        var stamp = GetMediaStamp(installPath);
        if (string.IsNullOrWhiteSpace(stamp))
            return;
        var stampPath = GetStampPath(installPath);
        Directory.CreateDirectory(Path.GetDirectoryName(stampPath));
        File.WriteAllText(stampPath, stamp);
    }

    internal static ReferenceDataDatabase OpenForInstall(string installPath)
    {
        var databasePath = GetDatabasePath(installPath);
        var markerPath = GetMarkerPath(installPath);
        var stampPath = GetStampPath(installPath);
        var expectedStamp = GetMediaStamp(installPath);
        Directory.CreateDirectory(Path.GetDirectoryName(databasePath));

        var refreshRequested = File.Exists(markerPath);
        var stale = false;
        if (!refreshRequested && File.Exists(databasePath))
        {
            if (!string.IsNullOrWhiteSpace(expectedStamp))
            {
                var savedStamp = File.Exists(stampPath) ? File.ReadAllText(stampPath).Trim() : string.Empty;
                stale = !string.Equals(savedStamp, expectedStamp, StringComparison.Ordinal);
            }
        }

        if (refreshRequested || stale)
        {
            if (File.Exists(databasePath))
                ResetCoreTables(databasePath);
            TryDeleteFile(stampPath);
            if (refreshRequested)
                TryDeleteFile(markerPath);
        }

        return new ReferenceDataDatabase(databasePath);
    }

    private static void ResetCoreTables(string databasePath)
    {
        SqliteConnection.ClearAllPools();
        using var connection = new SqliteConnection(
            new SqliteConnectionStringBuilder
            {
                DataSource = databasePath,
                Mode = SqliteOpenMode.ReadWrite,
                Pooling = false,
                DefaultTimeout = 30,
            }.ToString()
        );
        connection.Open();
        using var transaction = connection.BeginTransaction();
        var tables = new List<string>();
        using (var list = connection.CreateCommand())
        {
            list.Transaction = transaction;
            list.CommandText =
                "SELECT name FROM sqlite_master WHERE type = 'table' AND "
                + "(name IN ('ref_item', 'ref_character', 'ref_skill', 'ref_skill_mastery', "
                + "'map_points', 'ref_item_grouping', 'ref_magic_option') OR name LIKE 'ref_text_lang_%');";
            using var reader = list.ExecuteReader();
            while (reader.Read())
                tables.Add(reader.GetString(0));
        }

        foreach (var table in tables)
        {
            using var drop = connection.CreateCommand();
            drop.Transaction = transaction;
            drop.CommandText = $"DROP TABLE IF EXISTS \"{table.Replace("\"", "\"\"")}\";";
            drop.ExecuteNonQuery();
        }
        transaction.Commit();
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

    private static string GetDatabasePath(string installPath)
    {
        return Path.Combine(CacheRoot, ClientPathHash.Compute(installPath) + ".sqlite");
    }

    private static string GetStampPath(string installPath)
    {
        return GetDatabasePath(installPath) + ".stamp";
    }

    private static string GetMarkerPath(string installPath)
    {
        return Path.Combine(CacheRoot, ClientPathHash.Compute(installPath) + ".refresh");
    }

    internal static string BuildConnectionString(string databasePath)
    {
        return new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = true,
            DefaultTimeout = 30,
        }.ToString();
    }
}

internal sealed class ReferenceDataDatabase
{
    private readonly string _databasePath;
    private readonly string _connectionString;

    public ReferenceDataDatabase(string databasePath)
    {
        _databasePath = databasePath;
        _connectionString = ReferenceDataCache.BuildConnectionString(databasePath);
    }

    public bool TryOpenTable<TKey, TValue>(string tableName, out IReadOnlyDictionary<TKey, TValue> table)
        where TKey : notnull
    {
        ValidateTableName(tableName);
        table = null;
        if (!File.Exists(_databasePath))
            return false;

        using var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT COUNT(*) FROM \"{tableName}\";";
        try
        {
            if (Convert.ToInt64(command.ExecuteScalar()) == 0)
                return false;
        }
        catch (SqliteException exception) when (exception.SqliteErrorCode == 1)
        {
            return false;
        }

        table = new SqliteReferenceDictionary<TKey, TValue>(_connectionString, tableName);
        return true;
    }

    public void ReplaceTable<TKey, TValue>(string tableName, IReadOnlyDictionary<TKey, TValue> records)
        where TKey : notnull
    {
        ValidateTableName(tableName);
        using var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var transaction = connection.BeginTransaction();

        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            $"DROP TABLE IF EXISTS \"{tableName}\"; CREATE TABLE \"{tableName}\" (\"Key\" TEXT PRIMARY KEY NOT NULL, \"Value\" TEXT NOT NULL);";
        command.ExecuteNonQuery();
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

        transaction.Commit();
    }

    public void DropTablesWithPrefix(string prefix)
    {
        if (string.IsNullOrWhiteSpace(prefix))
            return;

        using var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var transaction = connection.BeginTransaction();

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

        transaction.Commit();
    }

    private static void ValidateTableName(string tableName)
    {
        if (
            string.IsNullOrWhiteSpace(tableName)
            || tableName.Any(character => !char.IsLetterOrDigit(character) && character != '_')
        )
            throw new ArgumentException("Invalid reference table name.", nameof(tableName));
    }
}

internal interface ISqliteReferenceDictionary<TValue>
{
    bool TryGetValueByProperty(string propertyName, string value, out TValue result);
}

internal sealed class SqliteReferenceDictionary<TKey, TValue>
    : IReadOnlyDictionary<TKey, TValue>,
        ISqliteReferenceDictionary<TValue>
    where TKey : notnull
{
    private readonly string _connectionString;
    private readonly string _tableName;
    private readonly ConcurrentDictionary<TKey, TValue> _cache = new();

    public SqliteReferenceDictionary(string connectionString, string tableName)
    {
        _connectionString = connectionString;
        _tableName = tableName;
    }

    public TValue this[TKey key] =>
        TryGetValue(key, out var value)
            ? value
            : throw new KeyNotFoundException($"Reference key '{key}' was not found.");

    public IEnumerable<TKey> Keys => this.Select(pair => pair.Key);
    public IEnumerable<TValue> Values => this.Select(pair => pair.Value);

    public int Count
    {
        get
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = $"SELECT COUNT(*) FROM \"{_tableName}\";";
            return Convert.ToInt32(command.ExecuteScalar());
        }
    }

    public bool ContainsKey(TKey key)
    {
        return TryGetValue(key, out _);
    }

    public bool TryGetValue(TKey key, out TValue value)
    {
        if (_cache.TryGetValue(key, out value))
            return true;

        using var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT \"Value\" FROM \"{_tableName}\" WHERE \"Key\" = $key;";
        command.Parameters.AddWithValue("$key", JsonConvert.SerializeObject(key));
        using var reader = command.ExecuteReader();
        if (!reader.Read())
        {
            value = default;
            return false;
        }

        value = JsonConvert.DeserializeObject<TValue>(reader.GetString(0));
        if (value is null)
            return false;

        _cache.TryAdd(key, value);
        return true;
    }

    public bool TryGetValueByProperty(string propertyName, string value, out TValue result)
    {
        if (
            string.IsNullOrWhiteSpace(propertyName)
            || propertyName.Any(character => !char.IsLetterOrDigit(character) && character != '_')
        )
            throw new ArgumentException("Invalid reference property name.", nameof(propertyName));

        using var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText =
            $"SELECT \"Value\" FROM \"{_tableName}\" WHERE json_extract(\"Value\", '$.\"{propertyName}\"') = $value LIMIT 1;";
        command.Parameters.AddWithValue("$value", value);
        using var reader = command.ExecuteReader();
        if (!reader.Read())
        {
            result = default;
            return false;
        }

        result = JsonConvert.DeserializeObject<TValue>(reader.GetString(0));
        return result is not null;
    }

    public IEnumerator<KeyValuePair<TKey, TValue>> GetEnumerator()
    {
        using var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT \"Key\", \"Value\" FROM \"{_tableName}\";";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var key = JsonConvert.DeserializeObject<TKey>(reader.GetString(0));
            var value = JsonConvert.DeserializeObject<TValue>(reader.GetString(1));
            yield return new KeyValuePair<TKey, TValue>(key, value);
        }
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
