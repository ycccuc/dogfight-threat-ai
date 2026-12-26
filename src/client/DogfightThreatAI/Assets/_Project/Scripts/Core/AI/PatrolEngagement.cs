using System;
using DogfightThreatAI.Core.AI.Config;
using DogfightThreatAI.Core.Config;
using DogfightThreatAI.Core.Flight;
using DogfightThreatAI.Core.Math;

namespace DogfightThreatAI.Core.AI
{
    /// <summary>根据已确认的观测计算射击窗口，保留本机的开火和撤退计时。</summary>
    internal struct PatrolEngagement
    {
        readonly EngagementSettings settings;
        readonly WeaponSpec weapon;
        readonly int side;
        float fireCooldown;
        float retreatCooldown;
        float retreatTime;
        Vec2 retreatPoint;

        internal Vec2 Aim { get; private set; }
        internal bool CanShoot { get; private set; }
        internal bool ShouldRetreat { get; private set; }

        internal PatrolEngagement(WeaponSpec weapon, int side, EngagementSettings settings)
        {
            this = default;
            this.settings = settings;
            this.weapon = weapon;
            this.side = side;
        }

        internal void Update(in FlightState self, FlightState? confirmed, int health, bool tookHit, float dt)
        {
            fireCooldown = MathF.Max(0f, fireCooldown - dt);
            retreatCooldown = MathF.Max(0f, retreatCooldown - dt);
            retreatTime = MathF.Max(0f, retreatTime - dt);

            CanShoot = false;
            bool tooClose = false;
            if (confirmed.HasValue)
            {
                var observation = confirmed.Value;
                float distance = Vec2.Distance(self.Position, observation.Position);
                float lead = MathF.Min(settings.MaxLeadSeconds, distance / weapon.ProjectileSpeed);
                Aim = observation.Position + observation.Velocity * lead * settings.LeadScale;
                float aimError = MathF.Abs(Vec2.NormalizeAngle((Aim - self.Position).AngleRad - self.Heading));
                tooClose = distance < settings.CloseDistance;
                CanShoot = distance > settings.CloseDistance &&
                    distance < MathF.Min(settings.MaxAttackDistance, weapon.ProjectileSpeed * weapon.Lifetime) &&
                    aimError < settings.AimToleranceRad;
            }
            ShouldRetreat = retreatTime > 0f ||
                (retreatCooldown <= 0f && (tooClose || (health <= settings.RetreatHealth && tookHit)));
        }

        // 只有行为树实际选中攻击或撤退才消耗冷却。
        internal bool RequestFire()
        {
            if (fireCooldown <= 0f)
            {
                fireCooldown = side < 0 ? settings.LeftShotSpacingSeconds : settings.RightShotSpacingSeconds;
                return true;
            }
            return false;
        }

        internal Vec2 Retreat(in FlightState self, FlightState? confirmed)
        {
            if (retreatTime <= 0f)
            {
                Vec2 away = confirmed.HasValue ? (self.Position - confirmed.Value.Position).Normalized : self.Forward;
                if (away.SqrMagnitude < .01f)
                {
                    away = self.Forward;
                }
                var lateral = new Vec2(-away.Y, away.X) * side;
                retreatPoint = self.Position + away * settings.RetreatDistance + lateral * settings.RetreatLateralOffset;
                retreatTime = settings.RetreatSeconds;
                retreatCooldown = settings.RetreatCooldownSeconds;
            }
            return retreatPoint;
        }
    }
}
