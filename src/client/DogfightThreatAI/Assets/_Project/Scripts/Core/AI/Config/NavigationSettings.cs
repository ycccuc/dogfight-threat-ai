using static DogfightThreatAI.Core.AI.Config.PatrolValidation;

namespace DogfightThreatAI.Core.AI.Config
{
    /// <summary>巡逻半径按区域半尺寸缩放，速度与转向上限仍受机型限制。</summary>
    [System.Serializable]
    public struct NavigationSettings
    {
        public float OuterRouteRatio;
        public float InnerRouteRatio;
        public float LeashMargin;
        public float ResumeRadiusRatio;
        public float WaypointRadius;
        public float SearchRadius;
        public float TurnResponseSeconds;
        public float BlindPursuitSeconds;
        public float TurnRateDegPerSec;
        public float PursuitSpeed;
        public float CruiseSpeed;
        public float InvestigationOffset;
        public float SearchLateralOffset;
        public float SearchForwardOffset;
        public float SearchDiagonalForwardOffset;
        public float MinPredictionSpeed;

        public static NavigationSettings Default => new NavigationSettings
        {
            OuterRouteRatio = .78f,
            InnerRouteRatio = .57f,
            LeashMargin = 48f,
            ResumeRadiusRatio = .65f,
            WaypointRadius = 2.5f,
            SearchRadius = 3f,
            TurnResponseSeconds = .23f,
            BlindPursuitSeconds = 2.6f,
            TurnRateDegPerSec = 95f,
            PursuitSpeed = 8.2f,
            CruiseSpeed = 4.4f,
            InvestigationOffset = 5f,
            SearchLateralOffset = 7f,
            SearchForwardOffset = 3f,
            SearchDiagonalForwardOffset = 6f,
            MinPredictionSpeed = 1f
        };

        internal void Validate()
        {
            Require(OuterRouteRatio > 0f && OuterRouteRatio <= 1f, nameof(OuterRouteRatio));
            Require(InnerRouteRatio > 0f && InnerRouteRatio <= 1f, nameof(InnerRouteRatio));
            NonNegative(LeashMargin, nameof(LeashMargin));
            Require(ResumeRadiusRatio > 0f && ResumeRadiusRatio <= 1f, nameof(ResumeRadiusRatio));
            Positive(WaypointRadius, nameof(WaypointRadius));
            Positive(SearchRadius, nameof(SearchRadius));
            Positive(TurnResponseSeconds, nameof(TurnResponseSeconds));
            NonNegative(BlindPursuitSeconds, nameof(BlindPursuitSeconds));
            Positive(TurnRateDegPerSec, nameof(TurnRateDegPerSec));
            Positive(PursuitSpeed, nameof(PursuitSpeed));
            Positive(CruiseSpeed, nameof(CruiseSpeed));
            Positive(InvestigationOffset, nameof(InvestigationOffset));
            Positive(SearchLateralOffset, nameof(SearchLateralOffset));
            Positive(SearchForwardOffset, nameof(SearchForwardOffset));
            Positive(SearchDiagonalForwardOffset, nameof(SearchDiagonalForwardOffset));
            NonNegative(MinPredictionSpeed, nameof(MinPredictionSpeed));
        }
    }
}
