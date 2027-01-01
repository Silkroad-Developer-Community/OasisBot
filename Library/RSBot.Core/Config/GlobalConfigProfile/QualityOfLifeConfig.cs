namespace RSBot.Core.GlobalConfigProfile
{
    public class QualityOfLifeConfig
    {
        public bool WeaponSwitching { get; set; } = false;
        public bool HideFrostSecurityUpdateWindow { get; set; } = false;
        public bool AbuseSkillRecoveryTimeframe { get; set; } = false;
        public bool WasdTargetReference { get; set; } = false;
        public float WasdMoveDistance { get; set; } = 10f;
        public bool ContinueMovementAfterTeleport { get; set; } = false;
        public float TeleportMoveDistance { get; set; } = 10f;
        public bool AutoSelfCastBuffs { get; set; } = false;
        public bool AbuseShieldEquipRecoveryTimeframe { get; set; } = false;
    }
}
