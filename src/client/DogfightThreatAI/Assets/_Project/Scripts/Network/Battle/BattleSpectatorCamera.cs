using DogfightThreatAI.Gameplay.View;
using Mirror;
using UnityEngine;

internal sealed class BattleSpectatorCamera
{
    private readonly CameraFollow cameraFollow;
    private readonly int seats;
    private int lastSeat;

    public bool Active { get; private set; }
    public BattleNetworkPlayer Target { get; private set; }

    public BattleSpectatorCamera(int seats)
    {
        this.seats = seats;
        var camera = Camera.main;
        if (camera != null)
        {
            cameraFollow = camera.GetComponent<CameraFollow>();
        }
    }

    public static int ReadDirection() =>
        (Input.GetKeyDown(KeyCode.E) ? 1 : 0) - (Input.GetKeyDown(KeyCode.Q) ? 1 : 0);

    public BattleNetworkPlayer Present(BattleNetworkPlayer local, bool enabled, int direction)
    {
        if (!enabled)
        {
            if (Active)
            {
                cameraFollow?.SetTarget(local != null && local.Health > 0 ? local.RenderTarget : null);
                Active = false;
                Target = null;
                lastSeat = 0;
            }
            return local;
        }

        bool changed = !Active;
        Active = true;
        if (direction != 0 || !CanTrack(Target))
        {
            var next = FindNext(local, lastSeat != 0 ? lastSeat : local != null ? local.Seat : 0,
                direction < 0 ? -1 : 1);
            changed |= !ReferenceEquals(next, Target);
            Target = next;
            if (next != null)
            {
                lastSeat = next.Seat;
            }
        }
        if (changed && cameraFollow != null)
        {
            cameraFollow.SetTarget(Target != null ? Target.RenderTarget : null);
        }
        return Target;
    }

    public string Label(int surviving, bool guest)
    {
        if (Target == null)
        {
            return guest ? "旁观 · 等待参战飞机" : "已击毁 · 等待队友";
        }
        string label = guest ? $"旁观 · {Target.Seat} 号机" : $"观战队友 {Target.Seat} 号";
        return surviving > 1 ? label + " · Q / E 切换" : label;
    }

    private static bool CanTrack(BattleNetworkPlayer player) =>
        player != null && player.Health > 0 &&
        NetworkClient.spawned.TryGetValue(player.netId, out var identity) && identity == player.netIdentity;

    private BattleNetworkPlayer FindNext(BattleNetworkPlayer local, int seat, int direction)
    {
        BattleNetworkPlayer next = null;
        int best = int.MaxValue;
        foreach (var identity in NetworkClient.spawned.Values)
        {
            if (identity == null || !identity.TryGetComponent(out BattleNetworkPlayer candidate) ||
                candidate == local || candidate.Health <= 0 || candidate.Seat < 1 || candidate.Seat > seats)
            {
                continue;
            }
            int distance = (candidate.Seat - seat) * direction;
            if (distance <= 0)
            {
                distance += seats;
            }
            if (distance < best)
            {
                best = distance;
                next = candidate;
            }
        }
        return next;
    }
}
