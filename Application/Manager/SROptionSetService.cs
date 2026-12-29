using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace RSBot.Manager;

internal static class SROptionSetService
{
    private const string SettingDirectory = "setting";
    private const string OptionFileName = "SROptionSet.dat";

    private const string DefinitionData = """
1|Video|Graphic 1|ShadowDetail|2 bytes
2|Video|Graphic 1|BackgroundSightRange|2 bytes
3|Video|Graphic 1|CharacterSightRange|2 bytes
4|Video|Graphic 1|WaterReflection|2 bytes
5|Video|Graphic 1|WaterDetail|2 bytes
6|Video|Graphic 1|MetallicSheen|2 bytes
7|Video|Graphic 1|LightEffect|2 bytes
8|Video|Graphic 1|TextureFiltering|2 bytes
9|Video|Graphic 1|TextureDetail|2 bytes
10|Video|Graphic 1|LensFlare|2 bytes
11|Video|Graphic 1|BloomEffect|2 bytes
12|Video|Graphic 1|DynamicAnimation|2 bytes
13|Video|Graphic 1|EffectQuallity|2 bytes
14|Video|Graphic 1||2 bytes
15|Video|Graphic 1||2 bytes
16|Video|Graphic 1|Graphic 1 Option 16|2 bytes
101|Video|Graphic 2|ShadowDetail|2 bytes
102|Video|Graphic 2|BackgroundSightRange|2 bytes
103|Video|Graphic 2|CharacterSightRange|2 bytes
104|Video|Graphic 2|WaterReflection|2 bytes
105|Video|Graphic 2|WaterDetail|2 bytes
106|Video|Graphic 2|MetallicSheen|2 bytes
107|Video|Graphic 2|LightEffect|2 bytes
108|Video|Graphic 2|TextureFiltering|2 bytes
109|Video|Graphic 2|TextureDetail|2 bytes
110|Video|Graphic 2|LensFlare|2 bytes
111|Video|Graphic 2|BloomEffect|2 bytes
112|Video|Graphic 2|DynamicAnimation|2 bytes
113|Video|Graphic 2|EffectQuallity|2 bytes
114|Video|Graphic 2||2 bytes
115|Video|Graphic 2||2 bytes
116|Video|Graphic 2|Graphic 2 Option 116|2 bytes
501|Video|Graphic 1|Type|byte
502|Video|Graphic 1|Brightness|byte
503|Video|Graphic 1|WindowResolutionWidth|uint
504|Video|Graphic 1|WindowResolutionHeight|uint
601|Video|Graphic 2|Type|byte
602|Video|Graphic 2|Brightness|byte
603|Video|Graphic 2|WindowResolutionWidth|uint
604|Video|Graphic 2|WindowResolutionHeight|uint
1001|Audio|BackgroundVolume|BackgroundVolumeSlider|uint
1002|Audio|FXVolume|FXVolumeSlider|uint
1003|Audio|EnvironmentalVolume|EnvironmentalVolumeSlider|uint
1004|Audio|BackgroundVolume|BackgroundVolumeCheckbox|bool
1005|Audio|FXVolume|FXVolumeCheckBox|bool
1006|Audio|EnvironmentalVolume|EnvironmentalVolumeCheckbox|bool
2001|Setting|Community|GameGuideCheckBox|bool
2002|Setting|Community|PartyInvitationCheckbox|bool
2003|Setting|Community|ExchangeRequestCheckbox|bool
2004|Setting|Community|PersonalMsgCheckbox|bool
2005|Setting|||bool
2006|Setting|||bool
2007|Setting|||bool
2008|Setting|Display|SystemUIAutoHideCheckbox|bool
2009|Setting|Display|QuickPartyViewBuffStatusCheckbox|bool
2010|Setting|Indicate Name Setting|OwnNameCheckbox|bool
2011|Setting|Indicate Name Setting|OtherNameCheckbox|bool
2012|Setting|Indicate Name Setting|MonsterNamCheckbox|bool
2013|Setting|Indicate Name Setting|NPCNameCheckbox|bool
2014|Setting|Indicate Name Setting|GuildNameCheckbox|bool
2015|Video|Window Mode|isWindowMode|bool
2016|Setting|Others|HighSettingIntroCheckbox|bool
2017|Setting|Display|FortressWarMarkCheckbox|bool
2018|Setting|Display|HideAbilityPetsCheckbox|bool
2019|Setting|Others|HPWarningCheckbox|bool
2020|Setting|Others|MPWarningCheckbox|bool
2021|Setting|Display|SelfConditionCheckbox|bool
2022|Setting|Display|COSConditionCheckbox|bool
2023|Setting|Display|PartyMemberStatusCheckbox|bool
2024|Setting|Display|MonsterConditionCheckbox|bool
2025|Setting|Display|OpenTheGuideCheckbox|bool
2026|Setting|Display|ActivateActionShortcutCheckbox|bool
2027|Setting|Others|CameraRotationMethod1Checkbox|bool
2028|Setting|Others|CameraRotationMethod2Checkbox|bool
2030|Setting|Options|Option 2030|bool
3001|KeyMap|Custom shortcut|KeyCharacter|uint (KeyCode)
3002|KeyMap|Custom shortcut|KeyInventory|uint (KeyCode)
3003|KeyMap|Custom shortcut|KeySkill|uint (KeyCode)
3004|KeyMap|Custom shortcut|KeyAction|uint (KeyCode)
3005|KeyMap|Custom shortcut|KeyParty|uint (KeyCode)
3006|KeyMap|Custom shortcut|KeyQuest|uint (KeyCode)
3007|KeyMap|Custom shortcut|KeyCommunity|uint (KeyCode)
3008|KeyMap|Custom shortcut|KeyWorldMap|uint (KeyCode)
3009|KeyMap|Custom shortcut|KeyBerserkerMode|uint (KeyCode)
3011|KeyMap|Custom shortcut|KeyHelp|uint (KeyCode)
3012|KeyMap|Custom shortcut|KeyViewDropItem|uint (KeyCode)
3013|KeyMap|Custom shortcut|KeyMouseQuickSlot|uint (KeyCode)
3014|KeyMap|Custom shortcut|KeySitStand|uint (KeyCode)
3015|KeyMap|Custom shortcut|KeyAutoPickup|uint (KeyCode)
3016|KeyMap|Custom shortcut|KeyCOSInfo|uint (KeyCode)
3017|KeyMap|Custom shortcut|KeyCOSRide|uint (KeyCode)
3018|KeyMap|Custom shortcut|KeyCOSRelease|uint (KeyCode)
3019|KeyMap|Custom shortcut|KeyCOSFollow|uint (KeyCode)
3020|KeyMap|Custom shortcut|KeyCOSAttack|uint (KeyCode)
3021|KeyMap|Custom shortcut|KeyCOSAIType|uint (KeyCode)
3023|KeyMap|Custom shortcut|KeyReplyWhisper|uint (KeyCode)
3024|KeyMap|Custom shortcut|KeyAutoPotion|uint (KeyCode)
3025|KeyMap|Custom shortcut|KeyCOSSelection|uint (KeyCode)
3026|KeyMap|Custom shortcut|KeyPartyMatch|uint (KeyCode)
3027|KeyMap|Custom shortcut|KeyAlchemy|uint (KeyCode)
3029|KeyMap|Custom shortcut|KeyTargetEnemy|uint (KeyCode)
3030|KeyMap|Custom shortcut|KeyTargetRecent|uint (KeyCode)
3031|KeyMap|Custom shortcut|KeyTargetSupport|uint (KeyCode)
3032|KeyMap|Custom shortcut|KeyTargetSee|uint (KeyCode)
3033|KeyMap|Custom shortcut|KeyAcademy|uint (KeyCode)
3034|KeyMap|Custom shortcut|KeyHideFriends|uint (KeyCode)
3035|KeyMap|Custom shortcut|KeyHideEnemies|uint (KeyCode)
3036|KeyMap|Custom shortcut|Key 3036|uint (KeyCode)
3101|KeyMap||isMouseShortcutSwapped|bool
3201|Setting|Options|Option 3201|bool
3202|Setting|Options|Option 3202|bool
3203|Setting|Options|Option 3203|uint
3303|Setting|Options|Option 3303|bool
9999|Video|Display|Selected display configuration|byte
""";

    private static readonly Dictionary<uint, OptionDefinition> Definitions = LoadDefinitions();

    public static ClientOptionsResponse ReadOptions(string clientName, string installPath)
    {
        string optionPath = GetOptionPath(installPath);
        ParsedOptionFile parsed = ParseFile(File.ReadAllBytes(optionPath));
        return new ClientOptionsResponse
        {
            Client = clientName,
            Path = optionPath,
            Version = parsed.Version,
            Options = parsed
                .Records.Select(record => new SROptionResponse
                {
                    Id = record.Id,
                    Tab = record.Tab,
                    Scope = record.Scope,
                    Name = record.Name,
                    Type = record.TypeName,
                    Value = FormatValue(record.Type, record.Value),
                })
                .ToArray(),
        };
    }

    public static ClientOptionsResponse SaveOptions(
        string clientName,
        string installPath,
        SROptionSetUpdateRequest request
    )
    {
        if (request == null)
            throw new ArgumentException("Option updates are required.");

        string optionPath = GetOptionPath(installPath);
        ParsedOptionFile parsed = ParseFile(File.ReadAllBytes(optionPath));

        var updates = new Dictionary<uint, string>();
        foreach (SROptionUpdate update in request.Options ?? Array.Empty<SROptionUpdate>())
        {
            if (update == null)
                continue;
            updates[update.Id] = update.Value ?? string.Empty;
        }

        foreach (OptionRecord record in parsed.Records)
        {
            if (!updates.TryGetValue(record.Id, out string value))
                continue;
            record.Value = ParseValue(record.Type, record.Name, value);
        }

        byte[] output = Serialize(parsed);
        string temporaryPath = optionPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temporaryPath, output);
            File.Move(temporaryPath, optionPath, true);
        }
        catch
        {
            try
            {
                if (File.Exists(temporaryPath))
                    File.Delete(temporaryPath);
            }
            catch
            {
                // Best-effort cleanup.
            }
            throw;
        }

        return ReadOptions(clientName, installPath);
    }

    private static string GetOptionPath(string installPath)
    {
        if (string.IsNullOrWhiteSpace(installPath))
            throw new ArgumentException("A client install path is required.", nameof(installPath));

        string path = installPath.Trim().Trim('"');
        if (path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            path = Path.GetDirectoryName(path) ?? string.Empty;
        string optionPath = Path.Combine(Path.GetFullPath(path), SettingDirectory, OptionFileName);
        if (!File.Exists(optionPath))
            throw new FileNotFoundException("SROptionSet.dat was not found for this client.", optionPath);
        return optionPath;
    }

    private static Dictionary<uint, OptionDefinition> LoadDefinitions()
    {
        var definitions = new Dictionary<uint, OptionDefinition>();
        foreach (string rawLine in DefinitionData.Split('\n'))
        {
            string line = rawLine.Trim();
            if (line.Length == 0)
                continue;
            string[] parts = line.Split('|');
            if (parts.Length < 5 || !uint.TryParse(parts[0], out uint id))
                continue;
            OptionValueType type = ParseType(parts[4]);
            definitions[id] = new OptionDefinition
            {
                Id = id,
                Tab = parts[1].Trim(),
                Scope = parts[2].Trim(),
                Name = parts[3].Trim(),
                Type = type,
                TypeName = TypeName(type),
                Size = TypeSize(type),
            };
        }
        return definitions;
    }

    private static OptionValueType ParseType(string rawType)
    {
        return rawType.Trim().ToLowerInvariant() switch
        {
            "bool" => OptionValueType.Bool,
            "byte" => OptionValueType.Byte,
            "2 bytes" => OptionValueType.TwoBytes,
            "uint" => OptionValueType.UInt,
            "uint (keycode)" => OptionValueType.KeyCode,
            _ => OptionValueType.UInt,
        };
    }

    private static string TypeName(OptionValueType type)
    {
        return type switch
        {
            OptionValueType.Bool => "bool",
            OptionValueType.Byte => "byte",
            OptionValueType.TwoBytes => "2 bytes",
            OptionValueType.UInt => "uint",
            OptionValueType.KeyCode => "uint (KeyCode)",
            _ => "uint",
        };
    }

    private static int TypeSize(OptionValueType type)
    {
        return type switch
        {
            OptionValueType.TwoBytes => 2,
            OptionValueType.UInt => 4,
            OptionValueType.KeyCode => 4,
            _ => 1,
        };
    }

    private static ParsedOptionFile ParseFile(byte[] bytes)
    {
        if (bytes.Length < 4)
            throw new InvalidDataException("SROptionSet.dat is too short.");

        uint version = BitConverter.ToUInt32(bytes, 0);
        var records = new List<OptionRecord>();
        if (!TryParseRecords(bytes, 4, records))
            throw new InvalidDataException("SROptionSet.dat contains an unsupported or malformed option record.");

        int consumed = 4 + records.Sum(record => 4 + record.Value.Length);
        byte[] trailing = consumed < bytes.Length ? bytes[consumed..] : Array.Empty<byte>();
        return new ParsedOptionFile
        {
            Version = version,
            Records = records,
            Trailing = trailing,
        };
    }

    private static bool TryParseRecords(byte[] bytes, int offset, List<OptionRecord> records)
    {
        if (offset == bytes.Length)
            return true;
        if (offset == bytes.Length - 1 && bytes[offset] == 0)
            return true;
        if (offset + 4 > bytes.Length)
            return false;

        uint id = BitConverter.ToUInt32(bytes, offset);
        int valueOffset = offset + 4;

        if (Definitions.TryGetValue(id, out OptionDefinition definition))
        {
            if (valueOffset + definition.Size > bytes.Length)
                return false;
            records.Add(CreateRecord(definition, bytes, valueOffset));
            if (TryParseRecords(bytes, valueOffset + definition.Size, records))
                return true;
            records.RemoveAt(records.Count - 1);
            return false;
        }

        foreach (int size in new[] { 1, 2, 4 })
        {
            if (valueOffset + size > bytes.Length)
                continue;
            OptionValueType type = size switch
            {
                2 => OptionValueType.TwoBytes,
                4 => OptionValueType.UInt,
                _ => OptionValueType.Byte,
            };
            var unknown = new OptionDefinition
            {
                Id = id,
                Tab = "Other",
                Scope = string.Empty,
                Name = $"Unknown option {id}",
                Type = type,
                TypeName = TypeName(type),
                Size = size,
            };
            records.Add(CreateRecord(unknown, bytes, valueOffset));
            if (TryParseRecords(bytes, valueOffset + size, records))
                return true;
            records.RemoveAt(records.Count - 1);
        }

        return false;
    }

    private static OptionRecord CreateRecord(OptionDefinition definition, byte[] bytes, int valueOffset)
    {
        return new OptionRecord
        {
            Id = definition.Id,
            Tab = definition.Tab,
            Scope = definition.Scope,
            Name = definition.Name,
            Type = definition.Type,
            TypeName = definition.TypeName,
            Value = bytes[valueOffset..(valueOffset + definition.Size)],
        };
    }

    private static byte[] Serialize(ParsedOptionFile parsed)
    {
        using var stream = new MemoryStream();
        stream.Write(BitConverter.GetBytes(parsed.Version), 0, 4);
        foreach (OptionRecord record in parsed.Records)
        {
            stream.Write(BitConverter.GetBytes(record.Id), 0, 4);
            stream.Write(record.Value, 0, record.Value.Length);
        }
        stream.Write(parsed.Trailing, 0, parsed.Trailing.Length);
        return stream.ToArray();
    }

    private static string FormatValue(OptionValueType type, byte[] value)
    {
        return type switch
        {
            OptionValueType.TwoBytes => $"{value[0]},{value[1]}",
            OptionValueType.UInt or OptionValueType.KeyCode => BitConverter.ToUInt32(value, 0).ToString(),
            OptionValueType.Bool => value[0] != 0 ? "1" : "0",
            _ => value[0].ToString(),
        };
    }

    private static byte[] ParseValue(OptionValueType type, string name, string rawValue)
    {
        string value = (rawValue ?? string.Empty).Trim();
        switch (type)
        {
            case OptionValueType.Bool:
                if (value is "1" || value.Equals("true", StringComparison.OrdinalIgnoreCase))
                    return new[] { (byte)1 };
                if (value is "0" || value.Equals("false", StringComparison.OrdinalIgnoreCase) || value.Length == 0)
                    return new[] { (byte)0 };
                throw new ArgumentException($"Option '{name}' requires a boolean value.");

            case OptionValueType.Byte:
                if (!byte.TryParse(value, out byte byteValue))
                    throw new ArgumentException($"Option '{name}' requires a value from 0 to 255.");
                return new[] { byteValue };

            case OptionValueType.TwoBytes:
                string[] parts = value.Split(
                    ',',
                    StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries
                );
                if (
                    parts.Length != 2
                    || !byte.TryParse(parts[0], out byte first)
                    || !byte.TryParse(parts[1], out byte second)
                )
                    throw new ArgumentException($"Option '{name}' requires two values from 0 to 255 (e.g. 1,2).");
                return new[] { first, second };

            case OptionValueType.UInt:
            case OptionValueType.KeyCode:
                if (!uint.TryParse(value, out uint uintValue))
                    throw new ArgumentException($"Option '{name}' requires an unsigned integer value.");
                return BitConverter.GetBytes(uintValue);

            default:
                throw new ArgumentException($"Option '{name}' has an unsupported value type.");
        }
    }

    private enum OptionValueType
    {
        Byte,
        Bool,
        TwoBytes,
        UInt,
        KeyCode,
    }

    private sealed class OptionDefinition
    {
        public uint Id { get; set; }
        public string Tab { get; set; }
        public string Scope { get; set; }
        public string Name { get; set; }
        public OptionValueType Type { get; set; }
        public string TypeName { get; set; }
        public int Size { get; set; }
    }

    private sealed class OptionRecord
    {
        public uint Id { get; set; }
        public string Tab { get; set; }
        public string Scope { get; set; }
        public string Name { get; set; }
        public OptionValueType Type { get; set; }
        public string TypeName { get; set; }
        public byte[] Value { get; set; }
    }

    private sealed class ParsedOptionFile
    {
        public uint Version { get; set; }
        public List<OptionRecord> Records { get; set; }
        public byte[] Trailing { get; set; }
    }
}
