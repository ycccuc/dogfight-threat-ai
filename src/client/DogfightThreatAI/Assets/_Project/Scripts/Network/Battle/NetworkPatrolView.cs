using System;
using System.Collections.Generic;
using DogfightThreatAI.Gameplay.Adapters;
using DogfightThreatAI.Core.Math;
using DogfightThreatAI.Gameplay.Combat;
using DogfightThreatAI.Gameplay.Config;
using DogfightThreatAI.UI.Battle;
using Mirror;
using UnityEngine;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("DogfightThreatAI.Tests.PlayMode")]

/// <summary>Client-side mission journal, patrol snapshots and collision effects.</summary>
internal sealed class NetworkPatrolView
{
    readonly PatrolMissionLayout layout;
    readonly PatrolMissionHud hud;
    readonly PatrolMissionEffects effects;
    readonly GameObject worldRoot;
    readonly SpriteRenderer[] enemies;
    readonly float[] collisionUntil;
    readonly List<(double Time, Vector3[] Poses)> snapshots = new List<(double, Vector3[])>(16);
    readonly PatrolHudPresenter presenter;
    float nextStatusUpdate;
    NetworkRoundPhase phase = (NetworkRoundPhase)byte.MaxValue;
    bool menuOpen;
    readonly BattleSpectatorCamera spectatorCamera;

    public bool BlocksInput => menuOpen || phase != NetworkRoundPhase.Fighting;

    public NetworkPatrolView(Transform parent, PatrolMissionLayout layout, Bounds2D arena, int teamSize, Action leave)
    {
        this.layout = layout;
        spectatorCamera = new BattleSpectatorCamera(teamSize);
        presenter = new PatrolHudPresenter(arena);
        hud = presenter.Create(parent, "Coop patrol HUD", layout, null, leave);
        hud.UseNetworkLabels();
        hud.ShowNetworkWaiting();
        // 飞机、物品与火花都用世界坐标渲染，和 HUD 的分辨率缩放分离。
        worldRoot = new GameObject("Coop patrol world");
        worldRoot.transform.SetParent(parent, false);
        effects = worldRoot.AddComponent<PatrolMissionEffects>();
        effects.Build(layout.PickupPoints());
        int count = 0;
        foreach (var sector in layout.Sectors)
        {
            count += sector.enemies;
        }
        enemies = new SpriteRenderer[count];
        collisionUntil = new float[count];
        for (int i = 0; i < count; i++)
        {
            var sprite = PatrolHudPresenter.CreateAircraft(worldRoot.transform, layout, $"Remote patrol {i + 1}");
            sprite.enabled = false;
            enemies[i] = sprite;
        }
    }

    public void ReceivePoses(double time, Vector3[] poses)
    {
        if (poses == null || poses.Length != enemies.Length ||
            (snapshots.Count > 0 && time <= snapshots[snapshots.Count - 1].Time))
        {
            return;
        }
        if (snapshots.Count == 16)
        {
            snapshots.RemoveAt(0);
        }
        snapshots.Add((time, poses));
    }

    public void Collision(Vector2 position, int enemyIndex, bool local)
    {
        effects.Impact(new Vec2(position.x, position.y));
        if (enemyIndex >= 0 && enemyIndex < collisionUntil.Length)
        {
            collisionUntil[enemyIndex] = Time.unscaledTime + PatrolMissionEffects.CollisionFeedbackSeconds;
        }
        if (local)
        {
            presenter.Feedback("机身碰撞  ·  机体 -1", true, 1.6f);
        }
    }

    public void Present(NetworkRoundPhase current, BattleNetworkPlayer local, IList<int> enemyHealth,
        IList<int> sectors, IList<int> pickups, bool won, float elapsed, int survivingPlayers, float returnProgress)
    {
        var manager = NetworkManager.singleton as DogfightNetworkManager;
        bool canUseKeys = Application.isFocused && (manager == null || !manager.ChatBlocksInput);
        bool phaseChanged = phase != current;
        phase = current;
        if (current == NetworkRoundPhase.Fighting && canUseKeys)
        {
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                if (menuOpen)
                {
                    CloseMenu();
                }
                else
                {
                    menuOpen = true;
                    hud.ShowNetworkMenu(CloseMenu);
                }
            }
            if (!menuOpen && Input.GetKeyDown(KeyCode.Tab))
            {
                hud.ToggleChart();
            }
        }
        if (phaseChanged && current == NetworkRoundPhase.Fighting)
        {
            CloseMenu();
        }
        bool guest = manager != null && manager.IsSpectating;
        bool watch = current == NetworkRoundPhase.Fighting && (guest || (local != null && local.Health <= 0));
        int direction = watch && !menuOpen && canUseKeys ? BattleSpectatorCamera.ReadDirection() : 0;
        var previousView = spectatorCamera.Target;
        bool wasSpectating = spectatorCamera.Active;
        BattleNetworkPlayer viewpoint = spectatorCamera.Present(local, watch, direction);

        RenderPatrols(enemyHealth);
        effects.Present();
        presenter.UpdateFeedback();
        hud.PresentIntro(elapsed);
        if (viewpoint != null)
        {
            Vector3 position = viewpoint.RenderPosition;
            hud.PresentPosition(presenter.ChartPosition(new Vec2(position.x, position.y)));
        }
        hud.PresentBoost(viewpoint != null ? viewpoint.BoostEnergy01 : 0f);
        if (!phaseChanged && current == NetworkRoundPhase.Finished)
        {
            hud.PresentNetworkReturnTransition(returnProgress);
        }
        if (!phaseChanged && wasSpectating == spectatorCamera.Active &&
            ReferenceEquals(previousView, spectatorCamera.Target) &&
            Time.unscaledTime < nextStatusUpdate)
        {
            return;
        }
        nextStatusUpdate = Time.unscaledTime + .1f;

        int remaining = 0, cleared = 0;
        for (int i = 0; i < sectors.Count; i++)
        {
            remaining += sectors[i];
            if (sectors[i] == 0)
            {
                cleared++;
            }
            hud.PresentSector(i, sectors[i]);
        }
        int collected = 0;
        for (int i = 0; i < pickups.Count; i++)
        {
            if (pickups[i] > 0)
            {
                collected++;
            }
        }
        for (int i = 0; i < pickups.Count; i++)
        {
            int seat = pickups[i];
            if (seat > 0)
            {
                string collector = local != null && local.Seat == seat ? "你拾取" : $"队友 {seat} 号拾取";
                presenter.PresentPickup(i, collected, effects, collector);
            }
            else
            {
                hud.PresentCollection(i, layout.Pickups[i].name, false, collected);
            }
        }
        string alert = spectatorCamera.Active ? spectatorCamera.Label(survivingPlayers, guest) : local == null ? "" :
            PatrolHudPresenter.Alert(local.PatrolContact);
        string radar = RemainingBearing(viewpoint, enemyHealth, remaining);
        hud.PresentStatus(remaining, enemies.Length, cleared, sectors.Count,
            viewpoint != null ? viewpoint.Health : 0, layout.PlayerHealth, viewpoint != null ? viewpoint.CannonReady01 : 0f,
            "队伍目标 · 清剿全部巡逻机", alert, radar);
        if (phaseChanged && current == NetworkRoundPhase.Finished)
        {
            hud.ShowResult(won, enemies.Length - remaining, enemies.Length, elapsed, collected,
                layout.Pickups.Length, autoReturn: true);
            hud.PresentNetworkReturnTransition(returnProgress);
        }
    }

    string RemainingBearing(BattleNetworkPlayer local, IList<int> enemyHealth, int remaining)
    {
        if (remaining != 1 || local == null || snapshots.Count == 0)
        {
            return "";
        }
        for (int i = 0; i < enemyHealth.Count; i++)
        {
            if (enemyHealth[i] > 0)
            {
                Vector2 relative = (Vector2)(snapshots[snapshots.Count - 1].Poses[i] - local.RenderPosition);
                return PatrolHudPresenter.Echo(relative.ToCore());
            }
        }
        return "";
    }

    void RenderPatrols(IList<int> health)
    {
        if (snapshots.Count == 0)
        {
            return;
        }
        double now = NetworkTime.time;
        // Remote clients already use Mirror's buffered server timeline; host needs its own short buffer.
        double target = NetworkServer.active ? now - .1 : now;
        while (snapshots.Count > 1 && snapshots[1].Time <= target)
        {
            snapshots.RemoveAt(0);
        }
        var from = snapshots[0];
        var to = snapshots[Math.Min(1, snapshots.Count - 1)];
        float alpha = Mathf.Clamp01((float)((target - from.Time) / Math.Max(.001, to.Time - from.Time)));
        for (int i = 0; i < enemies.Length; i++)
        {
            var sprite = enemies[i];
            sprite.enabled = i < health.Count && health[i] > 0;
            if (!sprite.enabled)
            {
                continue;
            }
            Vector3 point = Vector3.Lerp(from.Poses[i], to.Poses[i], alpha);
            float angle = Mathf.LerpAngle(from.Poses[i].z, to.Poses[i].z, alpha);
            sprite.transform.SetPositionAndRotation(new Vector3(point.x, point.y, 0),
                Quaternion.Euler(0, 0, angle - layout.EnemyAircraft.VisualForwardOffsetDeg));
            sprite.color = PatrolMissionEffects.CollisionTint(Color.white, collisionUntil[i] - Time.unscaledTime);
        }
    }

    void CloseMenu()
    {
        menuOpen = false;
        hud.ShowFlight();
    }

    public void Dispose()
    {
        UnityEngine.Object.Destroy(worldRoot);
        UnityEngine.Object.Destroy(hud.gameObject);
    }
}
