using System.Collections.Generic;
using DogfightThreatAI.Core.Combat;
using DogfightThreatAI.Core.Math;
using DogfightThreatAI.Gameplay.Combat;
using UnityEngine;

/// <summary>客户端只缓存显示快照，服务器时间由对局接线层传入。</summary>
internal sealed class NetworkProjectileView
{
    private readonly ProjectileView projectileView;
    private readonly List<VisualShot> visualShots = new List<VisualShot>();
    private readonly List<ProjectileState> renderShots = new List<ProjectileState>();

    private struct VisualShot
    {
        public ProjectileState State;
        public double SpawnTime;
    }

    public NetworkProjectileView(GameObject parent, int capacity)
    {
        projectileView = parent.AddComponent<ProjectileView>();
        projectileView.Build(capacity);
    }

    public void Clear()
    {
        visualShots.Clear();
        renderShots.Clear();
        if (projectileView != null)
        {
            projectileView.Present(renderShots, 1f);
        }
    }

    public void Add(int id, int owner, Vector2 position, Vector2 velocity, float lifetime, double time)
    {
        visualShots.Add(new VisualShot
        {
            SpawnTime = time,
            State = new ProjectileState
            {
                Id = id,
                OwnerId = owner,
                Position = new Vec2(position.x, position.y),
                Velocity = new Vec2(velocity.x, velocity.y),
                Remaining = lifetime
            }
        });
    }

    public void Remove(int id)
    {
        for (int i = 0; i < visualShots.Count; i++)
        {
            if (visualShots[i].State.Id == id)
            {
                visualShots.RemoveAt(i);
                return;
            }
        }
    }

    public void Present(double now, NetworkRoundPhase phase, bool coop, int teamSize, int localSeat)
    {
        renderShots.Clear();
        if (phase == NetworkRoundPhase.Finished)
        {
            visualShots.Clear();
        }
        else
        {
            for (int i = visualShots.Count - 1; i >= 0; i--)
            {
                var shot = visualShots[i];
                float age = (float)(now - shot.SpawnTime);
                if (age >= shot.State.Remaining)
                {
                    visualShots.RemoveAt(i);
                }
                else if (age >= 0f)
                {
                    var state = shot.State;
                    state.Position += state.Velocity * age;
                    state.PreviousPosition = state.Position;
                    bool friendly = coop ? state.OwnerId <= teamSize : localSeat > 0 && state.OwnerId == localSeat;
                    state.OwnerId = friendly ? 1 : 2;
                    renderShots.Add(state);
                }
            }
        }
        projectileView.Present(renderShots, 1f);
    }
}
