using System;
using DogfightThreatAI.Core.Combat;
using DogfightThreatAI.Core.Math;
using DogfightThreatAI.Gameplay.Adapters;
using UnityEngine;

namespace DogfightThreatAI.Gameplay.Config
{
    public sealed class PatrolMissionLayout : ScriptableObject
    {
        [Serializable]
        public sealed class Sector
        {
            public string name;
            public Vector2 center;
            public Vector2 halfSize;
            [Range(1, 4)] public int enemies = 2;
        }

        [Serializable]
        public sealed class Pickup
        {
            public string name;
            public Vector2 position;
        }

        [SerializeField] AircraftData enemyAircraft;
        [SerializeField] WeaponData weapon;
        [SerializeField] Sector[] sectors;
        [SerializeField] Pickup[] pickups;
        [SerializeField, Min(1)] int playerHealth = 5;
        [SerializeField, Min(1)] int enemyHealth = 2;
        [SerializeField] PatrolProfileData patrolProfile;

        public PatrolProfileData PatrolProfile => patrolProfile;
        public AircraftData EnemyAircraft => enemyAircraft;
        public WeaponData Weapon => weapon;
        public Sector[] Sectors => sectors;
        public Pickup[] Pickups => pickups;
        public int PlayerHealth => playerHealth;
        public int EnemyHealth => enemyHealth;
        public bool IsConfigured => enemyAircraft != null && enemyAircraft.BodySprite != null &&
            weapon != null && patrolProfile != null && sectors != null && sectors.Length > 0 && pickups != null;

        public PatrolMission CreateMission(Bounds2D arena, int players = 1)
        {
            if (patrolProfile == null)
            {
                throw new InvalidOperationException("Patrol mission requires a patrol profile.");
            }
            var areas = Array.ConvertAll(sectors, s => new PatrolSector(s.center.ToCore(), s.halfSize.ToCore(), s.enemies));
            return new PatrolMission(arena, weapon.ToSpec(), AircraftSpecAdapter.ToSpec(enemyAircraft),
                areas, playerHealth, enemyHealth, patrolProfile.ToSpec(), PickupPoints(), players);
        }

        public Vec2[] PickupPoints() => Array.ConvertAll(pickups, p => p.position.ToCore());
    }
}
