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
                WeaponSwitching = qol == null || ReadBooleanProperty(qol, "WeaponSwitching", true),
                HideFrostSecurityUpdateWindow =
                    qol == null || ReadBooleanProperty(qol, "HideFrostSecurityUpdateWindow", true),
                AbuseSkillRecoveryTimeframe =
                    qol != null && ReadBooleanProperty(qol, "AbuseSkillRecoveryTimeframe"),
                WasdTargetReference =
                    qol != null && ReadBooleanProperty(qol, "WasdTargetReference"),
                WasdMoveDistance =
                    qol == null
                        ? 5f
                        : Math.Clamp(ReadFloatProperty(qol, "WasdMoveDistance", 5f), 0.5f, 100f),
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
            SetProperty(
                qol,
                "HideFrostSecurityUpdateWindow",
                JsonValue.Create(request.HideFrostSecurityUpdateWindow)
            );
            SetProperty(
                qol,
                "AbuseSkillRecoveryTimeframe",
                JsonValue.Create(request.AbuseSkillRecoveryTimeframe)
            );
            SetProperty(
                qol,
                "WasdTargetReference",
                JsonValue.Create(request.WasdTargetReference)
            );
            var wasdMoveDistance = float.IsFinite(request.WasdMoveDistance)
                ? Math.Clamp(request.WasdMoveDistance, 0.5f, 100f)
                : 5f;
            SetProperty(qol, "WasdMoveDistance", JsonValue.Create(wasdMoveDistance));
            WriteAtomic(profilePath, root.ToJsonString(JsonOptions));
            return GetQualityOfLifeConfig(existingProfile);
        }
    }
}
