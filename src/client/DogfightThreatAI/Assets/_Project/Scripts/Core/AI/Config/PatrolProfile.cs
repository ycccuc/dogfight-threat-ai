using System;

namespace DogfightThreatAI.Core.AI.Config
{
    /// <summary>开局时校验并复制配置。多个驾驶员可以共享，观测和计时由各机单独保存。</summary>
    public readonly struct PatrolProfile
    {
        public readonly PerceptionSettings Perception;
        public readonly NavigationSettings Navigation;
        public readonly EngagementSettings Engagement;

        public PatrolProfile(PerceptionSettings perception, NavigationSettings navigation, EngagementSettings engagement)
        {
            perception.Validate();
            navigation.Validate();
            engagement.Validate();
            Perception = perception;
            Navigation = navigation;
            Engagement = engagement;
        }

        // 保留只指定视野的既有 Core 入口。
        public static PatrolProfile WithSight(float range, float halfAngleDegrees)
        {
            return new PatrolProfile(PerceptionSettings.WithSight(range, halfAngleDegrees),
                NavigationSettings.Default, EngagementSettings.Default);
        }

        internal void EnsureInitialized()
        {
            // default(PatrolProfile) 会绕过构造校验。
            if (Perception.SightRange == 0f)
            {
                throw new ArgumentException("Patrol profile must be initialized.");
            }
        }
    }

    internal static class PatrolValidation
    {
        internal static void Positive(float value, string field) =>
            Require(value > 0f && value < float.PositiveInfinity, field);

        internal static void NonNegative(float value, string field) =>
            Require(value >= 0f && value < float.PositiveInfinity, field);

        internal static void Require(bool valid, string field)
        {
            if (!valid)
            {
                throw new ArgumentOutOfRangeException(field, "Invalid patrol setting.");
            }
        }
    }
}
