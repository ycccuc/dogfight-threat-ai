using System;
using System.Collections.Generic;
using DogfightThreatAI.Core.Config;
using DogfightThreatAI.Core.Flight;
using DogfightThreatAI.Core.Math;

namespace DogfightThreatAI.Core.Combat
{
    /// <summary>双机演示场景的兼容入口。对局状态归 AirCombatRound，保留原有结算与事件接口。</summary>
    public sealed class ProjectileCombatSimulation : ICombatStatusView
    {
        const int PlayerSeat = 1;
        const int EnemySeat = 2;
        readonly AirCombatRound round;
        readonly AircraftCombatFrame[] frames = new AircraftCombatFrame[2];
        readonly List<WeaponEvent> events;
        float elapsed;

        public CombatStatus Status => new CombatStatus(round.Health(PlayerSeat), MaxHealth,
            MaxHealth - round.Health(PlayerSeat), round.Invulnerability(PlayerSeat), elapsed);
        public int EnemyHealth => round.Health(EnemySeat);
        public int MaxHealth { get; }
        public float EnemyInvulnerabilityRemaining => round.Invulnerability(EnemySeat);
        public bool IsFinished => round.AliveCount < frames.Length;
        public int ProjectileCapacity => round.ProjectileCapacity;
        public IReadOnlyList<ProjectileState> Projectiles => round.Projectiles;
        public IReadOnlyList<WeaponEvent> Events => events;
        public float PlayerCooldown01 => round.Cooldown01(PlayerSeat);

        public ProjectileCombatSimulation(WeaponSpec weapon, int maxHealth, float invulnerabilitySeconds)
        {
            if (maxHealth < 1 || invulnerabilitySeconds < 0 || float.IsNaN(invulnerabilitySeconds) ||
                float.IsInfinity(invulnerabilitySeconds))
            {
                throw new ArgumentOutOfRangeException(nameof(maxHealth));
            }
            if (weapon.ShotInterval <= 0f)
            {
                throw new ArgumentException(
                            "WeaponSpec must be initialized.",
                            nameof(weapon));
            }
            MaxHealth = maxHealth;
            round = new AirCombatRound(weapon, maxHealth, invulnerabilitySeconds, SweptHit);
            events = new List<WeaponEvent>(ProjectileCapacity * 2 + 4);
        }

        public void Tick(float dt, in FlightState playerPrevious, in FlightState player,
            in FlightState enemyPrevious, in FlightState enemy, float playerRadius, float enemyRadius,
            bool playerFire, bool enemyFire)
        {
            Tick(dt, new AircraftCombatFrame(playerPrevious, player, playerRadius, playerFire),
                new AircraftCombatFrame(enemyPrevious, enemy, enemyRadius, enemyFire));
        }

        public void Tick(float dt, in AircraftCombatFrame player, in AircraftCombatFrame enemy)
        {
            if (dt <= 0 || float.IsNaN(dt) || float.IsInfinity(dt))
            {
                throw new ArgumentOutOfRangeException(nameof(dt));
            }
            events.Clear();
            if (IsFinished)
            {
                return;
            }
            frames[PlayerSeat - 1] = player;
            frames[EnemySeat - 1] = enemy;
            elapsed += dt;
            round.Tick(dt, frames, events);
            if (IsFinished)
            {
                round.ClearProjectiles();
            }
        }

        // 双机只有一个候选对象，保留原有最近点判定的浮点边界。
        static bool SweptHit(Vec2 from, Vec2 to, float radius, out float fraction)
        {
            Vec2 delta = to - from;
            float t = delta.SqrMagnitude > .000001f ? -Vec2.Dot(from, delta) / delta.SqrMagnitude : 0f;
            fraction = MathF.Max(0, MathF.Min(1, t));
            return (from + delta * fraction).SqrMagnitude <= radius * radius;
        }
    }
}
