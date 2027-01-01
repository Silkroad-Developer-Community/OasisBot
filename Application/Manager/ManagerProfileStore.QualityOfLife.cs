using System;
using System.IO;
using System.Text.Json.Nodes;
using RSBot.Core;

namespace RSBot.Manager;

internal static partial class ManagerProfileStore
{
    public static QualityOfLifeConfigResponse GetQualityOfLifeConfig(string requestedProfile)
    {
        var profile = ValidateProfileName(requestedProfile);
        lock (SyncRoot)
        {
            var (existingProfile, profileDirectory) = ResolveProfileDirectory(profile);
            var profilePath = Path.Combine(profileDirectory, "#profile.json");
            var root = File.Exists(profilePath) ? ReadProfileSettings(profilePath) : new JsonObject();
            var qolKey = FindProperty(root, "QualityOfLife");
            var qol = qolKey != null ? root[qolKey] as JsonObject : null;
            return new QualityOfLifeConfigResponse
            {
                WeaponSwitching = qol != null && ReadBooleanProperty(qol, "WeaponSwitching"),
                HideFrostSecurityUpdateWindow =
                    qol != null && ReadBooleanProperty(qol, "HideFrostSecurityUpdateWindow"),
                AbuseSkillRecoveryTimeframe = qol != null && ReadBooleanProperty(qol, "AbuseSkillRecoveryTimeframe"),
                WasdTargetReference = qol != null && ReadBooleanProperty(qol, "WasdTargetReference"),
                WasdMoveDistance =
                    qol == null ? 5f : Math.Clamp(ReadFloatProperty(qol, "WasdMoveDistance", 5f), 0.5f, 100f),
                ContinueMovementAfterTeleport =
                    qol != null && ReadBooleanProperty(qol, "ContinueMovementAfterTeleport"),
                TeleportMoveDistance =
                    qol == null ? 10f : Math.Clamp(ReadFloatProperty(qol, "TeleportMoveDistance", 10f), 0.5f, 100f),
                AutoSelfCastBuffs = qol != null && ReadBooleanProperty(qol, "AutoSelfCastBuffs"),
                AbuseShieldEquipRecoveryTimeframe =
                    qol != null && ReadBooleanProperty(qol, "AbuseShieldEquipRecoveryTimeframe"),
                IsRuSro = GetProfileClientType(existingProfile) == GameClientType.RuSro,
            };
        }
    }

    public static QualityOfLifeConfigResponse SaveQualityOfLifeConfig(
        string requestedProfile,
        QualityOfLifeConfigResponse request
    )
    {
        if (request == null)
            throw new ArgumentException("Quality of life settings are required.");

        var profile = ValidateProfileName(requestedProfile);
        lock (SyncRoot)
        {
            var (existingProfile, profileDirectory) = ResolveProfileDirectory(profile);
            var profilePath = Path.Combine(profileDirectory, "#profile.json");
            var root = File.Exists(profilePath) ? ReadProfileSettings(profilePath) : new JsonObject();
            var qol = GetOrCreateObject(root, "QualityOfLife", profilePath);
            SetProperty(qol, "WeaponSwitching", JsonValue.Create(request.WeaponSwitching));
            SetProperty(qol, "HideFrostSecurityUpdateWindow", JsonValue.Create(request.HideFrostSecurityUpdateWindow));
            SetProperty(qol, "AbuseSkillRecoveryTimeframe", JsonValue.Create(request.AbuseSkillRecoveryTimeframe));
            SetProperty(qol, "WasdTargetReference", JsonValue.Create(request.WasdTargetReference));
            var wasdMoveDistance = float.IsFinite(request.WasdMoveDistance)
                ? Math.Clamp(request.WasdMoveDistance, 0.5f, 100f)
                : 5f;
            SetProperty(qol, "WasdMoveDistance", JsonValue.Create(wasdMoveDistance));
            SetProperty(
                qol,
                "ContinueMovementAfterTeleport",
                JsonValue.Create(request.ContinueMovementAfterTeleport)
            );
            var teleportMoveDistance = float.IsFinite(request.TeleportMoveDistance)
                ? Math.Clamp(request.TeleportMoveDistance, 0.5f, 100f)
                : 10f;
            SetProperty(qol, "TeleportMoveDistance", JsonValue.Create(teleportMoveDistance));
            SetProperty(qol, "AutoSelfCastBuffs", JsonValue.Create(request.AutoSelfCastBuffs));
            SetProperty(
                qol,
                "AbuseShieldEquipRecoveryTimeframe",
                JsonValue.Create(request.AbuseShieldEquipRecoveryTimeframe)
            );
            WriteAtomic(profilePath, root.ToJsonString(JsonOptions));
            return GetQualityOfLifeConfig(existingProfile);
        }
    }
}
