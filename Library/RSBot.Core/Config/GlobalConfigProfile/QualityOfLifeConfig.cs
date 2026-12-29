namespace RSBot.Core.GlobalConfigProfile
{
    public class QualityOfLifeConfig
    {
        public bool WeaponSwitching { get; set; } = true;
        public bool HideFrostSecurityUpdateWindow { get; set; } = true;
        public bool AbuseSkillRecoveryTimeframe { get; set; } = false;
        public bool WasdTargetReference { get; set; } = false;
        public float WasdMoveDistance { get; set; } = 10f;
    }
}
