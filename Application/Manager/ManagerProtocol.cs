using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using RSBot.Core.Components;

namespace RSBot.Manager;

internal static class ManagerProtocol
{
    public const int ClientUpdateExitCode = 23;

    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };
}

internal sealed class WorkerRequest
{
    public string Id { get; set; }
    public string Command { get; set; }
    public string Script { get; set; }
    public string[] Args { get; set; }
}

internal sealed class WorkerResponse
{
    public string Id { get; set; }
    public bool Success { get; set; }
    public string Error { get; set; }
    public string Output { get; set; }
    public JsonElement? Data { get; set; }
}

internal sealed class TrainingAreaResponse
{
    public string Name { get; set; }
    public int Radius { get; set; }
    public ushort Region { get; set; }
    public float X { get; set; }
    public float Y { get; set; }
    public float Z { get; set; }
    public bool IsActive { get; set; }
}

internal sealed class TrainingOptionsResponse
{
    public bool AttackWeakerFirst { get; set; }
    public bool DontFollowMobs { get; set; }
    public bool IgnoreDimensionPillar { get; set; }
    public bool RespectCooldowns { get; set; }
    public bool WalkAround { get; set; } = true;
    public bool ReturnToCenter { get; set; }
    public bool CastBuffs { get; set; } = true;
    public bool UseMount { get; set; } = true;
    public bool UseReverseScroll { get; set; }
    public byte ReverseScrollMode { get; set; } = 3;
    public int ReverseScrollTeleportId { get; set; }
    public string WalkbackFile { get; set; }
    public bool BerserkWhenFull { get; set; }
    public bool BerserkOnMonsterRarity { get; set; }
    public bool BerserkOnMonsterAmount { get; set; }
    public byte MinBerserkMonsterAmount { get; set; } = 5;
    public bool BerserkAvoidance { get; set; }
}

internal sealed class MonsterReferenceItem
{
    public uint Id { get; set; }
    public string CodeName { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int Level { get; set; }
}

internal sealed class MonsterListResponse
{
    public bool Available { get; set; }
    public string Error { get; set; }
    public MonsterReferenceItem[] Monsters { get; set; } = Array.Empty<MonsterReferenceItem>();
}

internal sealed class TrainingAvoidanceResponse
{
    public string[] AvoidMonsters { get; set; } = Array.Empty<string>();
    public string[] PreferMonsters { get; set; } = Array.Empty<string>();
    public string[] BerserkMonsters { get; set; } = Array.Empty<string>();
    public string[] AvoidMonsterCodes { get; set; } = Array.Empty<string>();
    public string[] PreferMonsterCodes { get; set; } = Array.Empty<string>();
    public string[] BerserkMonsterCodes { get; set; } = Array.Empty<string>();
}

internal sealed class ScriptOptionResponse
{
    public string Path { get; set; }
    public string Name { get; set; }
}

internal sealed class TrainingPlanResponse
{
    public string Profile { get; set; }
    public string Character { get; set; }
    public string ConfigFile { get; set; }
    public bool HasConfig { get; set; }
    public TrainingAreaResponse[] Areas { get; set; }
    public TrainingOptionsResponse Options { get; set; }
    public TrainingAvoidanceResponse Avoidance { get; set; } = new();
    public PickupConfigResponse Pickup { get; set; } = new();
    public ScriptOptionResponse[] AvailableScripts { get; set; } = Array.Empty<ScriptOptionResponse>();
}

internal sealed class TrainingSaveRequest
{
    public TrainingAreaResponse[] Areas { get; set; }
    public TrainingOptionsResponse Options { get; set; }
    public TrainingAvoidanceResponse Avoidance { get; set; }
    public PickupConfigResponse Pickup { get; set; }
}

internal sealed class TrainingViewResponse
{
    public string Profile { get; set; }
    public TrainingPlanResponse Plan { get; set; }
    public string SessionId { get; set; }
    public bool SessionRunning { get; set; }
    public JsonElement? Report { get; set; }
    public string ReportError { get; set; }
}

internal sealed class PythonExecutionRequest
{
    public string Target { get; set; }
    public string Source { get; set; }
    public string[] Args { get; set; }
}

internal sealed class PythonExecutionResponse
{
    public bool Success { get; set; }
    public PythonSessionResult[] Results { get; set; }
}

internal sealed class PythonSessionResult
{
    public string SessionId { get; set; }
    public bool Success { get; set; }
    public string Output { get; set; }
    public string Error { get; set; }
}

internal sealed class CreateSessionRequest
{
    public string Profile { get; set; }
    public string Account { get; set; }
    public string Character { get; set; }
}

internal sealed class ProfileRequest
{
    public string Profile { get; set; }
    public string Client { get; set; }
    public string Username { get; set; }
    public string Password { get; set; }
    public string SecondaryPassword { get; set; }
    public string ServerName { get; set; }
    public int Channel { get; set; } = 1;
    public string Character { get; set; }
}

internal sealed class ClientVolumeRequest
{
    public int Volume { get; set; } = 100;
}

internal sealed class CustomCssRequest
{
    public string Css { get; set; }
}

internal sealed class StreamerModeRequest
{
    public bool Enabled { get; set; }
}

internal sealed class QualityOfLifeConfigResponse
{
    public bool WeaponSwitching { get; set; }
    public bool HideFrostSecurityUpdateWindow { get; set; }
    public bool AbuseSkillRecoveryTimeframe { get; set; }
    public bool WasdTargetReference { get; set; }
    public float WasdMoveDistance { get; set; } = 5f;
    public bool ContinueMovementAfterTeleport { get; set; }
    public float TeleportMoveDistance { get; set; } = 10f;
    public bool AutoSelfCastBuffs { get; set; }
    public bool AbuseShieldEquipRecoveryTimeframe { get; set; }
    public bool IsRuSro { get; set; }
}

internal sealed class ClientLanguagesRequest
{
    public string InstallPath { get; set; }
}

internal sealed class ClientRequest
{
    public string Name { get; set; }
    public string InstallPath { get; set; }
    public string Executable { get; set; }
    public string ClientType { get; set; }
    public string Language { get; set; }
    public bool? NavMeshEnabled { get; set; }
}

internal sealed class ClientResponse
{
    public string Name { get; set; }
    public string InstallPath { get; set; }
    public string Executable { get; set; }
    public string ClientType { get; set; }
    public string Language { get; set; }
    public bool NavMeshEnabled { get; set; }
    public string[] Profiles { get; set; }
}

internal sealed class ClientOptionsResponse
{
    public string Client { get; set; }
    public string Path { get; set; }
    public uint Version { get; set; }
    public SROptionResponse[] Options { get; set; } = Array.Empty<SROptionResponse>();
    public bool ConsoleKeyEmulation { get; set; }
    public uint ConsoleKeyCode { get; set; } = 123;
    public uint SelectCharacterKeyCode { get; set; } = 0;
    public uint StartBotCurrentAreaKeyCode { get; set; } = 116;
    public uint StartBotKeyCode { get; set; } = 117;
    public uint StopBotKeyCode { get; set; } = 118;
    public bool NavMeshEnabled { get; set; }
}

internal sealed class SROptionResponse
{
    public uint Id { get; set; }
    public string Tab { get; set; }
    public string Scope { get; set; }
    public string Name { get; set; }
    public string Type { get; set; }
    public string Value { get; set; }
}

internal sealed class SROptionSetUpdateRequest
{
    public SROptionUpdate[] Options { get; set; } = Array.Empty<SROptionUpdate>();
    public bool? ConsoleKeyEmulation { get; set; }
    public uint? ConsoleKeyCode { get; set; }
    public uint? SelectCharacterKeyCode { get; set; }
    public uint? StartBotCurrentAreaKeyCode { get; set; }
    public uint? StartBotKeyCode { get; set; }
    public uint? StopBotKeyCode { get; set; }
    public bool? NavMeshEnabled { get; set; }
}

internal sealed class SROptionUpdate
{
    public uint Id { get; set; }
    public string Value { get; set; }
}

internal sealed class CreateAutoLoginRequest
{
    public string Profile { get; set; }
    public string Username { get; set; }
    public string Password { get; set; }
    public string SecondaryPassword { get; set; }
    public int Channel { get; set; } = 1;
    public string ServerName { get; set; }
    public string Character { get; set; }
}

internal sealed class AutoLoginResult
{
    public string Profile { get; set; }
    public string Username { get; set; }
}

internal sealed class AutoLoginSettingsRequest
{
    public string Profile { get; set; }
    public string Username { get; set; }
    public string Character { get; set; }
    public bool Enabled { get; set; }
    public bool StartBot { get; set; }
    public bool HideOnStartClient { get; set; }
    public bool TrimClientMemory { get; set; }
    public bool EnableLoginDelay { get; set; }
    public decimal LoginDelay { get; set; } = 3;
    public bool EnableStaticCaptcha { get; set; }
    public string StaticCaptcha { get; set; }
    public bool CharacterAutoSelect { get; set; }
    public bool CharacterAutoSelectFirst { get; set; } = true;
    public bool CharacterAutoSelectHigher { get; set; }
}

internal sealed class AutoLoginProfileResponse
{
    public bool Enabled { get; set; }
    public string Username { get; set; }
    public AutoLoginAccountResponse[] Accounts { get; set; }
    public bool StartBot { get; set; }
    public bool HideOnStartClient { get; set; }
    public bool TrimClientMemory { get; set; }
    public bool EnableLoginDelay { get; set; }
    public decimal LoginDelay { get; set; }
    public bool EnableStaticCaptcha { get; set; }
    public string StaticCaptcha { get; set; }
    public bool CharacterAutoSelect { get; set; }
    public bool CharacterAutoSelectFirst { get; set; }
    public bool CharacterAutoSelectHigher { get; set; }
}

internal sealed class AutoLoginAccountResponse
{
    public string Username { get; set; }
    public string ServerName { get; set; }
    public byte Channel { get; set; }
    public string SelectedCharacter { get; set; }
    public string[] Characters { get; set; }
}

internal sealed class SessionResponse
{
    public string Id { get; set; }
    public string Profile { get; set; }
    public int ProcessId { get; set; }
    public bool Running { get; set; }
    public bool ClientRunning { get; set; }
    public bool Clientless { get; set; }
    public bool GameReady { get; set; }
    public bool PlayerConnected { get; set; }
    public bool BotRunning { get; set; }
}

internal sealed class WorkerRuntimeState
{
    public bool ClientRunning { get; set; }
    public bool Clientless { get; set; }
    public bool ClientVisible { get; set; }
    public bool GameReady { get; set; }
    public bool PlayerConnected { get; set; }
    public bool BotRunning { get; set; }
    public string Character { get; set; }
    public uint CharacterModel { get; set; }
    public int CharacterLevel { get; set; }
    public string CharacterRace { get; set; }
    public uint CharacterUniqueId { get; set; }
    public string CharacterPortrait { get; set; }
    public string ServerName { get; set; }
    public float X { get; set; }
    public float Y { get; set; }
    public float Z { get; set; }
    public ushort Region { get; set; }
    public int Health { get; set; }
    public int MaximumHealth { get; set; }
    public int Mana { get; set; }
    public int MaximumMana { get; set; }
    public long Experience { get; set; }
    public long MaximumExperience { get; set; }
    public uint SkillExperience { get; set; }
    public uint SkillPoints { get; set; }
    public ushort StatPoints { get; set; }
    public byte BerzerkPoints { get; set; }
    public ulong Gold { get; set; }
    public ushort Strength { get; set; }
    public ushort Intelligence { get; set; }
    public JsonElement? PlayerDetails { get; set; }
}

internal sealed class ProfileStateResponse
{
    public string Profile { get; set; }
    public bool SessionRunning { get; set; }
    public int ClientVolume { get; set; } = 100;
    public bool ClientRunning { get; set; }
    public bool Clientless { get; set; }
    public bool ClientVisible { get; set; }
    public bool GameReady { get; set; }
    public bool PlayerConnected { get; set; }
    public bool BotRunning { get; set; }
    public string Character { get; set; }
    public uint CharacterModel { get; set; }
    public int CharacterLevel { get; set; }
    public string CharacterRace { get; set; }
    public uint CharacterUniqueId { get; set; }
    public string CharacterPortrait { get; set; }
    public string ServerName { get; set; }
    public float X { get; set; }
    public float Y { get; set; }
    public float Z { get; set; }
    public ushort Region { get; set; }
    public int Health { get; set; }
    public int MaximumHealth { get; set; }
    public int Mana { get; set; }
    public int MaximumMana { get; set; }
    public long Experience { get; set; }
    public long MaximumExperience { get; set; }
    public uint SkillExperience { get; set; }
    public uint SkillPoints { get; set; }
    public ushort StatPoints { get; set; }
    public byte BerzerkPoints { get; set; }
    public ulong Gold { get; set; }
    public ushort Strength { get; set; }
    public ushort Intelligence { get; set; }
    public AuthPromptRequest AuthPrompt { get; set; }
    public string Error { get; set; }
}

internal sealed class AttackSkillGroupResponse
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public List<string> MonsterCodes { get; set; } = new();
    public List<uint> SkillIds { get; set; } = new();
}

internal sealed class SkillsConfigResponse
{
    public uint ImbueSkillId { get; set; }
    public uint TeleportSkillId { get; set; }
    public uint ResurrectionSkillId { get; set; }
    public Dictionary<int, List<uint>> AttackSkillsByRarity { get; set; } = new();
    public List<AttackSkillGroupResponse> AttackSkillGroups { get; set; } = new();
    public List<uint> BuffSkills { get; set; } = new();
    public bool UseSkillsInOrder { get; set; }
    public bool UseDefaultAttack { get; set; } = true;
    public bool CastBuffsBetweenAttacks { get; set; } = true;
    public bool CastBuffsInBerserk { get; set; } = true;
    public bool CastBuffsDuringWalkBack { get; set; }
    public bool CastBuffsInTowns { get; set; }
    public bool UseTeleportSkill { get; set; }
    public bool WarlockMode { get; set; }
    public bool DoNotAttack { get; set; }
    public bool AcceptResurrection { get; set; } = true;
    public bool ResurrectPartyMembers { get; set; }
    public ushort? ResDelaySeconds { get; set; } = 120;
    public ushort? ResRadius { get; set; } = 100;
    public bool ShowAttacks { get; set; } = true;
    public bool ShowBuffs { get; set; } = true;
    public bool HideLowerLevelSkills { get; set; }
}

internal sealed class SkillsViewResponse
{
    public string Profile { get; set; }
    public SkillsConfigResponse Config { get; set; }
    public bool SessionRunning { get; set; }
    public JsonElement? Skills { get; set; }
    public string SkillsError { get; set; }
    public SkillReferenceSummary[] SkillReferences { get; set; } = Array.Empty<SkillReferenceSummary>();
}

internal sealed class SkillTreeResponse
{
    public bool Available { get; set; }
    public string Error { get; set; }
    public SkillTreeMastery[] Masteries { get; set; } = Array.Empty<SkillTreeMastery>();
}

internal sealed class SkillTreeMastery
{
    public uint Id { get; set; }
    public string Name { get; set; }
    public string NameCode { get; set; }
    public int Page { get; set; }
    public string PageName { get; set; }
    public string RequiredRace { get; set; }
    public int TabId { get; set; }
    public string TabName { get; set; }
    public int GroupNum { get; set; }
    public string IconFile { get; set; }
    public string FocusIconFile { get; set; }
    public SkillTreeRow[] Rows { get; set; } = Array.Empty<SkillTreeRow>();
}

internal sealed class SkillTreeRow
{
    public int RowIndex { get; set; }
    public string Name { get; set; }
    public string IconFile { get; set; }
    public SkillTreeCell[] Cells { get; set; } = Array.Empty<SkillTreeCell>();
}

internal sealed class SkillTreeCell
{
    public int Column { get; set; }
    public uint GroupId { get; set; }
    public string BasicGroup { get; set; }
    public string Name { get; set; }
    public uint IconSkillId { get; set; }
    public SkillTreeLevel[] Levels { get; set; } = Array.Empty<SkillTreeLevel>();
}

internal sealed class SkillTreeLevel
{
    public uint Id { get; set; }
    public int Level { get; set; }
    public string Code { get; set; }
    public int ReqMasteryLevel { get; set; }
    public int ReqMastery2 { get; set; }
    public int ReqMasteryLevel2 { get; set; }
    public int ReqStrength { get; set; }
    public int ReqIntellect { get; set; }
    public int ReqSkill1 { get; set; }
    public int ReqSkill2 { get; set; }
    public int ReqSkill3 { get; set; }
    public int ReqSkillLevel1 { get; set; }
    public int ReqSkillLevel2 { get; set; }
    public int ReqSkillLevel3 { get; set; }
    public int ReqLearnSp { get; set; }
    public uint ChainCode { get; set; }
    public bool IsAttack { get; set; }
    public bool IsPassive { get; set; }
    public bool IsImbue { get; set; }
    public bool IsTeleport { get; set; }
    public bool IsResurrection { get; set; }
    public bool TargetRequired { get; set; }
}

internal sealed class SkillCastRequest
{
    public uint SkillId { get; set; }
}

internal sealed class SkillLearnRequest
{
    public uint SkillId { get; set; }
}

internal sealed class MasteryRaiseRequest
{
    public uint MasteryId { get; set; }
    public byte Levels { get; set; } = 1;
}

internal sealed class ProtectionConfigResponse
{
    public bool UseSpeedDrug { get; set; } = true;
    public bool UseHpPotions { get; set; } = true;
    public int MinHpPotionPercent { get; set; } = 75;
    public int MinHpPotionsLeft { get; set; } = 15;
    public bool UseMpPotions { get; set; } = true;
    public int MinMpPotionPercent { get; set; } = 75;
    public int MinMpPotionsLeft { get; set; } = 15;
    public int ChinesePotionCooldownMs { get; set; } = 1100;
    public int ChinesePercentPotionCooldownMs { get; set; } = 4100;
    public int EuropeanPotionCooldownMs { get; set; } = 15100;
    public int EuropeanPercentPotionCooldownMs { get; set; } = 4100;
    public bool UseVigorHp { get; set; }
    public int MinPlayerHpVigorPercent { get; set; } = 50;
    public bool UseVigorMp { get; set; }
    public int MinPlayerMpVigorPercent { get; set; } = 50;
    public bool UseUniversalPills { get; set; } = true;
    public bool UseAbnormalStatePotion { get; set; } = true;
    public int UniversalPillCooldownMs { get; set; } = 1100;
    public int PurificationPillCooldownMs { get; set; } = 20100;
    public bool UseSkillHp { get; set; }
    public int MinSkillHpPercent { get; set; } = 50;
    public uint HpSkillId { get; set; }
    public bool UseSkillMp { get; set; }
    public int MinSkillMpPercent { get; set; } = 50;
    public uint MpSkillId { get; set; }
    public bool UseBadStatusSkill { get; set; }
    public uint BadStatusSkillId { get; set; }
    public bool UsePetHp { get; set; }
    public int MinPetHpPercent { get; set; } = 80;
    public bool UsePetHgp { get; set; }
    public int MinPetHgpPercent { get; set; } = 90;
    public bool AutoSummonAttackPet { get; set; }
    public bool AutoReviveAttackPet { get; set; }
    public bool ReturnOnFullPetInventory { get; set; }
    public bool CheckDead { get; set; }
    public int DeadTimeoutSeconds { get; set; } = 30;
    public bool CheckDurability { get; set; }
    public bool CheckInventoryFull { get; set; }
    public bool CheckNoArrows { get; set; }
    public bool CheckNoHpPotions { get; set; }
    public bool CheckNoMpPotions { get; set; }
    public bool CheckLevelUp { get; set; }
    public bool StopBotOnReturnToTown { get; set; }
    public bool CheckShardFatigue { get; set; }
    public int ShardFatigueMinToDc { get; set; } = 15;
}

internal sealed class LevelingConfigResponse
{
    public bool AutoAllocateStatPoints { get; set; }
    public double StrengthPercent { get; set; } = 100;
    public bool IncludeEquipmentInStatAllocation { get; set; }
    public bool AllocateStatPointsWhenBotStopped { get; set; }
    public bool AutoLearnMastery { get; set; }
    public bool LearnMasteryWhenBotStopped { get; set; }
    public bool LearnMasterySkillsWhenBotStopped { get; set; }
    public List<uint> SelectedMasteryIds { get; set; } = new();
    public int MasteryGap { get; set; }
    public int MasteryLimitMultiplier { get; set; } = 2;
    public int MasteryLimitExtra { get; set; }
}

internal sealed class LevelingViewResponse
{
    public string Profile { get; set; }
    public LevelingConfigResponse Config { get; set; }
    public bool SessionRunning { get; set; }
    public JsonElement? State { get; set; }
    public string StateError { get; set; }
}

internal sealed class ApiError
{
    public string Error { get; set; }
    public string Code { get; set; }
}
