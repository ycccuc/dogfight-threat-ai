using System;
using DogfightThreatAI.Gameplay.Adapters;
using DogfightThreatAI.Core.Combat;
using DogfightThreatAI.Core.Math;
using DogfightThreatAI.Gameplay.Config;
using DogfightThreatAI.Gameplay.InputSource;
using DogfightThreatAI.UI.Battle;
using UnityEngine;

namespace DogfightThreatAI.Gameplay.Combat
{
    /// <summary>本地任务的画面和 HUD。只读模拟结果，视图对象随父场景销毁。</summary>
    internal sealed class LocalPatrolView
    {
        readonly PlayerController player;
        readonly PatrolMission mission;
        readonly PatrolMissionLayout layout;
        readonly PlayerView playerView;
        readonly AircraftDamageView playerDamage;
        readonly KeyboardInputSource keyboard;
        readonly PlayerPropulsionView propulsion;
        public PatrolMissionHud Hud { get; }
        readonly PatrolHudPresenter presenter;
        readonly ProjectileView projectiles;
        readonly PatrolMissionEffects effects;
        PlayerView[] enemyViews;
        AircraftDamageView[] enemyDamage;
        readonly bool[] collisionFade;
        int[] enemyHealthCache;
        readonly int[] sectorRemaining;
        float nextHudUpdate;
        float lastEnemySince = -1f;
        int lastPlayerHealth;

        public LocalPatrolView(Transform parent, PlayerController player, PatrolMissionLayout layout,
            PatrolMission mission, Action retry, Action leave)
        {
            this.player = player;
            this.layout = layout;
            this.mission = mission;
            presenter = new PatrolHudPresenter(player.ArenaBounds.Value);
            sectorRemaining = new int[layout.Sectors.Length];
            for (int i = 0; i < sectorRemaining.Length; i++)
            {
                sectorRemaining[i] = mission.SectorRemaining(i);
            }
            collisionFade = new bool[mission.EnemyCount + 1];
            lastPlayerHealth = layout.PlayerHealth;
            playerView = player.GetComponentInChildren<PlayerView>();
            keyboard = player.GetComponent<KeyboardInputSource>();
            propulsion = player.gameObject.AddComponent<PlayerPropulsionView>();
            propulsion.Build(player.GetComponentInChildren<SpriteRenderer>());
            playerDamage = player.gameObject.AddComponent<AircraftDamageView>();
            projectiles = parent.gameObject.AddComponent<ProjectileView>();
            projectiles.Build(mission.Combat.ProjectileCapacity);
            effects = parent.gameObject.AddComponent<PatrolMissionEffects>();
            effects.Build(layout.PickupPoints());
            CreatePatrolViews(parent);

            Hud = presenter.Create(parent, "Patrol mission HUD", layout, retry, leave);
            for (int i = 0; i < sectorRemaining.Length; i++)
            {
                Hud.PresentSector(i, sectorRemaining[i]);
            }
        }

        void CreatePatrolViews(Transform parent)
        {
            enemyViews = new PlayerView[mission.EnemyCount];
            enemyDamage = new AircraftDamageView[mission.EnemyCount];
            enemyHealthCache = new int[mission.EnemyCount];
            for (int i = 0; i < enemyViews.Length; i++)
            {
                var sprite = PatrolHudPresenter.CreateAircraft(parent, layout, $"Patrol aircraft {i + 1}");
                var aircraft = sprite.gameObject;
                var view = aircraft.AddComponent<PlayerView>();
                view.SetVisualForward(layout.EnemyAircraft.VisualForwardOffsetDeg);
                var frame = mission.EnemyFrame(i);
                view.Render(frame.Current, frame.Previous, 1f, layout.EnemyAircraft.BodySprite);
                enemyViews[i] = view;
                enemyDamage[i] = aircraft.AddComponent<AircraftDamageView>();
                enemyHealthCache[i] = layout.EnemyHealth;
            }
        }

        public void AfterStep()
        {
            int hp = mission.Combat.Health(PatrolMission.PlayerSeat);
            if (hp < lastPlayerHealth)
            {
                collisionFade[0] = false;
                playerDamage.PlayHit();
                if (hp == 0 && playerView != null)
                {
                    playerView.SetVisible(false);
                }
            }
            for (int i = 0; i < enemyViews.Length; i++)
            {
                int enemyHp = mission.EnemyHealth(i);
                if (enemyHp < enemyHealthCache[i])
                {
                    collisionFade[i + 1] = false;
                    var view = enemyViews[i];
                    if (enemyHp == 0)
                    {
                        view.SetVisible(false);
                    }
                    else
                    {
                        enemyDamage[i].PlayHit();
                    }
                    Feedback(enemyHp == 0 ? "敌机击毁" : "命中敌机", false);
                }
                enemyHealthCache[i] = enemyHp;
            }
            if (hp < lastPlayerHealth)
            {
                Feedback("机体受损", true);
            }
            foreach (var collision in mission.Combat.Collisions)
            {
                collisionFade[collision.FirstSeat - 1] = true;
                collisionFade[collision.SecondSeat - 1] = true;
                effects.Impact(collision.Position);
                Feedback("机身碰撞  ·  机体受损", true);
            }
            lastPlayerHealth = hp;
            for (int i = 0; i < layout.Pickups.Length; i++)
            {
                if (mission.IsCollected(i))
                {
                    presenter.PresentPickup(i, mission.CollectedCount, effects);
                }
            }
        }

        void Feedback(string message, bool damage) => presenter.Feedback(message, damage, 1.1f);

        public void ShowResult()
        {
            Hud.ShowResult(mission.Outcome == MissionOutcome.Victory,
                mission.EnemyCount - mission.EnemiesRemaining, mission.EnemyCount, mission.Elapsed,
                mission.CollectedCount, layout.Pickups.Length);
        }

        public void Render()
        {
            presenter.UpdateFeedback();
            if (Time.unscaledTime >= nextHudUpdate)
            {
                nextHudUpdate = Time.unscaledTime + .12f;
                RefreshHud();
            }
            Hud.PresentPosition(presenter.ChartPosition(player.State.Position));
            Hud.PresentIntro(mission.Elapsed);
            RenderPatrols();
        }

        void RenderPatrols()
        {
            float alpha = SimulationTime.Interpolation();
            for (int i = 0; i < enemyViews.Length; i++)
            {
                if (enemyHealthCache[i] > 0)
                {
                    var frame = mission.EnemyFrame(i);
                    enemyViews[i].Render(frame.Current, frame.Previous, alpha, layout.EnemyAircraft.BodySprite);
                    enemyDamage[i].Present(true, mission.Combat.Invulnerability(i + 2), collisionFade[i + 1]);
                }
            }
        }

        public void LateRender()
        {
            float alpha = SimulationTime.Interpolation();
            playerDamage.Present(lastPlayerHealth > 0, mission.Combat.Invulnerability(PatrolMission.PlayerSeat),
                collisionFade[0]);
            projectiles.Present(mission.Combat.Projectiles, alpha);
            effects.Present();
            if (keyboard != null)
            {
                Hud.PresentBoost(keyboard.BoostEnergy01);
                var heading = player.State.Forward;
                propulsion.Present(lastPlayerHealth > 0, keyboard.VisiblePropulsionCue, player.State.Speed,
                    playerView != null ? playerView.RenderPosition : player.transform.position,
                    new Vector3(heading.X, heading.Y));
            }
        }

        public void RefreshHud()
        {
            int cleared = 0;
            int nearestSector = -1;
            float nearest = float.PositiveInfinity;
            Vec2 position = player.State.Position;
            for (int i = 0; i < layout.Sectors.Length; i++)
            {
                int left = mission.SectorRemaining(i);
                if (left != sectorRemaining[i])
                {
                    sectorRemaining[i] = left;
                    Hud.PresentSector(i, left);
                }
                if (left == 0)
                {
                    cleared++;
                    continue;
                }

                float distance = (SectorCenter(i) - position).SqrMagnitude;
                if (distance < nearest)
                {
                    nearest = distance;
                    nearestSector = i;
                }
            }

            string guidance = nearestSector >= 0
                ? $"最近目标  {layout.Sectors[nearestSector].name} · {PatrolHudPresenter.Bearing(SectorCenter(nearestSector) - position)}"
                : "敌方空域已清除";
            string radar = "";
            if (mission.EnemiesRemaining == 1)
            {
                if (lastEnemySince < 0f)
                {
                    lastEnemySince = mission.Elapsed;
                }
                if (mission.Elapsed - lastEnemySince >= 8f)
                {
                    for (int i = 0; i < enemyHealthCache.Length; i++)
                    {
                        if (enemyHealthCache[i] > 0)
                        {
                            radar = PatrolHudPresenter.Echo(mission.EnemyFrame(i).Current.Position - position);
                            break;
                        }
                    }
                }
            }

            string alert = PatrolHudPresenter.Alert(mission.ContactForPlayer(PatrolMission.PlayerSeat));
            Hud.PresentStatus(mission.EnemiesRemaining, mission.EnemyCount, cleared, layout.Sectors.Length,
                lastPlayerHealth, layout.PlayerHealth, 1f - mission.Combat.Cooldown01(PatrolMission.PlayerSeat), guidance, alert, radar);
        }

        Vec2 SectorCenter(int index) => layout.Sectors[index].center.ToCore();
    }
}
