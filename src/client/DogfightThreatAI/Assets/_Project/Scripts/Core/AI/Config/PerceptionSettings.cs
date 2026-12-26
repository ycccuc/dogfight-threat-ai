using static DogfightThreatAI.Core.AI.Config.PatrolValidation;

namespace DogfightThreatAI.Core.AI.Config
{
    /// <summary>感知距离使用世界单位，证据增长和衰减按每秒计算。</summary>
    [System.Serializable]
    public struct PerceptionSettings
    {
        public float SightRange;
        public float SightHalfAngleDegrees;
        public float MemorySeconds;
        public float HearingRange;
        public float ImpactClueDistance;
        public float HearingClueSeconds;
        public float VisualClueSeconds;
        public float ClueCellSize;
        public float EvidenceAfterLoss;
        public float EvidenceDecayPerSecond;
        public float BaseEvidencePerSecond;
        public float ProximityBonusPerSecond;
        public float AlignmentBonusPerSecond;

        public static PerceptionSettings Default => new PerceptionSettings
        {
            SightRange = 27f,
            SightHalfAngleDegrees = 57f,
            MemorySeconds = 11f,
            HearingRange = 14f,
            ImpactClueDistance = 6f,
            HearingClueSeconds = 3f,
            VisualClueSeconds = 1.4f,
            ClueCellSize = 4f,
            EvidenceAfterLoss = .45f,
            EvidenceDecayPerSecond = .8f,
            BaseEvidencePerSecond = .65f,
            ProximityBonusPerSecond = 1.65f,
            AlignmentBonusPerSecond = .8f
        };

        internal static PerceptionSettings WithSight(float range, float halfAngleDegrees, float? memory = null)
        {
            var settings = Default;
            settings.SightRange = range;
            settings.SightHalfAngleDegrees = halfAngleDegrees;
            settings.MemorySeconds = memory ?? settings.MemorySeconds;
            return settings;
        }

        internal void Validate()
        {
            Positive(SightRange, nameof(SightRange));
            Require(SightHalfAngleDegrees > 0f && SightHalfAngleDegrees < 180f, nameof(SightHalfAngleDegrees));
            Positive(MemorySeconds, nameof(MemorySeconds));
            NonNegative(HearingRange, nameof(HearingRange));
            NonNegative(ImpactClueDistance, nameof(ImpactClueDistance));
            Positive(HearingClueSeconds, nameof(HearingClueSeconds));
            Positive(VisualClueSeconds, nameof(VisualClueSeconds));
            Positive(ClueCellSize, nameof(ClueCellSize));
            Require(EvidenceAfterLoss >= 0f && EvidenceAfterLoss <= 1f, nameof(EvidenceAfterLoss));
            Positive(EvidenceDecayPerSecond, nameof(EvidenceDecayPerSecond));
            Positive(BaseEvidencePerSecond, nameof(BaseEvidencePerSecond));
            NonNegative(ProximityBonusPerSecond, nameof(ProximityBonusPerSecond));
            NonNegative(AlignmentBonusPerSecond, nameof(AlignmentBonusPerSecond));
        }
    }
}
