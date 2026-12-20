using System;
using DogfightThreatAI.Core.Config;
using DogfightThreatAI.Core.Flight;
using DogfightThreatAI.Core.Math;

namespace DogfightThreatAI.Core.AI
{
    /// <summary>根据已确认的观测计算射击窗口，保留本机的开火和撤退计时。</summary>
    internal struct PatrolEngagement
    {
        const float CloseDistance = 3f;
        const float MaxAttackDistance = 19f;
        const float AimToleranceRad = .135f;
        const float MaxLeadSeconds = .6f;
        const float LeadScale = .78f;
        const float RetreatSeconds = 1.9f;
        const float RetreatCooldownSeconds = 7f;

        readonly WeaponSpec weapon;
        readonly int side;
        float fireCooldown;
        float retreatCooldown;
        float retreatTime;
        Vec2 retreatPoint;

        internal Vec2 Aim { get; private set; }
        internal bool CanShoot { get; private set; }
        internal bool ShouldRetreat { get; private set; }

        internal PatrolEngagement(WeaponSpec weapon, int side)
        {
            this = default;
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
                float lead = MathF.Min(MaxLeadSeconds, distance / weapon.ProjectileSpeed);
                Aim = observation.Position + observation.Velocity * lead * LeadScale;
                float aimError = MathF.Abs(Vec2.NormalizeAngle((Aim - self.Position).AngleRad - self.Heading));
                tooClose = distance < CloseDistance;
                CanShoot = distance > CloseDistance &&
                    distance < MathF.Min(MaxAttackDistance, weapon.ProjectileSpeed * weapon.Lifetime) &&
                    aimError < AimToleranceRad;
            }
            ShouldRetreat = retreatTime > 0f ||
                (retreatCooldown <= 0f && (tooClose || (health <= 1 && tookHit)));
        }

        // 只有行为树实际选中攻击或撤退才消耗冷却。
        internal bool RequestFire()
        {
            if (fireCooldown <= 0f)
            {
                fireCooldown = side < 0 ? 1.25f : 1.55f;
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
                retreatPoint = self.Position + away * 9f + lateral * 5f;
                retreatTime = RetreatSeconds;
                retreatCooldown = RetreatCooldownSeconds;
            }
            return retreatPoint;
        }
    }
}
