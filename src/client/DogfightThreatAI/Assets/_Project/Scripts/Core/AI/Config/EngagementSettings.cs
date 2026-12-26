using static DogfightThreatAI.Core.AI.Config.PatrolValidation;

namespace DogfightThreatAI.Core.AI.Config
{
    /// <summary>射击节奏仅控制开火请求，实际射速由武器冷却决定。</summary>
    [System.Serializable]
    public struct EngagementSettings
    {
        public float CloseDistance;
        public float MaxAttackDistance;
        public float AimToleranceRad;
        public float MaxLeadSeconds;
        public float LeadScale;
        public float AttackSpeedRatio;
        public float LeftShotSpacingSeconds;
        public float RightShotSpacingSeconds;
        public int RetreatHealth;
        public float RetreatSeconds;
        public float RetreatCooldownSeconds;
        public float RetreatDistance;
        public float RetreatLateralOffset;

        public static EngagementSettings Default => new EngagementSettings
        {
            CloseDistance = 3f,
            MaxAttackDistance = 19f,
            AimToleranceRad = .135f,
            MaxLeadSeconds = .6f,
            LeadScale = .78f,
            AttackSpeedRatio = .86f,
            LeftShotSpacingSeconds = 1.25f,
            RightShotSpacingSeconds = 1.55f,
            RetreatHealth = 1,
            RetreatSeconds = 1.9f,
            RetreatCooldownSeconds = 7f,
            RetreatDistance = 9f,
            RetreatLateralOffset = 5f
        };

        internal void Validate()
        {
            Positive(CloseDistance, nameof(CloseDistance));
            Positive(MaxAttackDistance, nameof(MaxAttackDistance));
            Require(MaxAttackDistance > CloseDistance, nameof(MaxAttackDistance));
            Require(AimToleranceRad > 0f && AimToleranceRad <= System.MathF.PI, nameof(AimToleranceRad));
            NonNegative(MaxLeadSeconds, nameof(MaxLeadSeconds));
            NonNegative(LeadScale, nameof(LeadScale));
            Require(AttackSpeedRatio > 0f && AttackSpeedRatio <= 1f, nameof(AttackSpeedRatio));
            Positive(LeftShotSpacingSeconds, nameof(LeftShotSpacingSeconds));
            Positive(RightShotSpacingSeconds, nameof(RightShotSpacingSeconds));
            Require(RetreatHealth > 0, nameof(RetreatHealth));
            Positive(RetreatSeconds, nameof(RetreatSeconds));
            Positive(RetreatCooldownSeconds, nameof(RetreatCooldownSeconds));
            Positive(RetreatDistance, nameof(RetreatDistance));
            NonNegative(RetreatLateralOffset, nameof(RetreatLateralOffset));
        }
    }
}
