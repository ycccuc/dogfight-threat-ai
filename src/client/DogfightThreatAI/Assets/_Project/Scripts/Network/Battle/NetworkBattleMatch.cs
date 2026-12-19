using DogfightThreatAI.Core.Combat;
using DogfightThreatAI.Gameplay.Config;
using Mirror;
using UnityEngine;

public enum NetworkRoundPhase : byte
{
    Waiting,
    Fighting,
    Finished
}

/// <summary>把 Mirror 的玩家席位连接到一场纯 C# 对局，并同步结果和弹丸表现。</summary>
[RequireComponent(typeof(NetworkIdentity))]
[DefaultExecutionOrder(150)]
public sealed class NetworkBattleMatch : NetworkBehaviour
{
    private const double ResultsSeconds = .65d;

    [SerializeField] private BattleMapData battleMap;
    [SerializeField] private WeaponData weapon;
    [SerializeField] private PatrolMissionLayout patrolLayout;
    [SerializeField, Min(1)] private int maxHealth = 5;
    [SerializeField, Min(0f)] private float invulnerabilitySeconds = .7f;
    [SerializeField, Min(1f)] private float roundSeconds = 180f;
    [SerializeField, Min(1f)] private float loadingSeconds = 25f;

    [SyncVar] private NetworkRoundPhase phase;
    [SyncVar] private int aliveCount;
    [SyncVar] private int winner;
    [SyncVar] private double deadline;
    [SyncVar] private int patrolPlayers;
    [SyncVar] private double patrolStartedAt;
    [SyncVar] private float patrolDuration;
    [SyncVar] private bool patrolWon;
    private readonly SyncList<int> patrolHealth = new SyncList<int>();
    private readonly SyncList<int> patrolSectors = new SyncList<int>();
    private readonly SyncList<int> patrolRecords = new SyncList<int>();

    private AirCombatRound round;
    private BattleNetworkPlayer[] players;
    private AircraftCombatFrame[] frames;
    private NetworkDuelView duelView;
    private NetworkProjectileView projectileView;
    private PatrolMission patrol;
    private NetworkPatrolView patrolView;
    private Vector3[] patrolPoses;
    private double nextPatrolSnapshot;

    public NetworkRoundPhase Phase => phase;
    internal BattleMapData Map => battleMap;
    public bool IsCoop => patrolLayout != null;
    public int MaxHealth => IsCoop ? patrolLayout.PlayerHealth : maxHealth;
    public bool BlocksLocalInput => ChatBlocksInput ||
        (IsCoop ? patrolView != null && patrolView.BlocksInput : duelView != null && duelView.BlocksInput);
    private static bool ChatBlocksInput =>
        NetworkManager.singleton is DogfightNetworkManager manager && manager.ChatBlocksInput;

    public override void OnStartServer()
    {
        var manager = NetworkManager.singleton as DogfightNetworkManager;
        if (manager == null || manager.BattleSeatCount < 2 || battleMap == null ||
            (IsCoop ? !patrolLayout.IsConfigured : weapon == null))
        {
            Debug.LogError("联机战斗缺少地图、有效席位或对局配置。", this);
            return;
        }

        int seats = manager.BattleSeatCount;
        if (IsCoop)
        {
            patrol = patrolLayout.CreateMission(battleMap.Arena, seats);
            round = patrol.Combat;
            patrolPlayers = seats;
            patrolPoses = new Vector3[patrol.EnemyCount];
            for (int i = 0; i < patrol.EnemyCount; i++) patrolHealth.Add(patrol.EnemyHealth(i));
            for (int i = 0; i < patrol.SectorCount; i++) patrolSectors.Add(patrol.SectorRemaining(i));
            for (int i = 0; i < patrolLayout.Pickups.Length; i++) patrolRecords.Add(0);
        }
        else
        {
            round = new AirCombatRound(weapon.ToSpec(), seats, maxHealth, invulnerabilitySeconds);
        }
        players = new BattleNetworkPlayer[seats];
        frames = new AircraftCombatFrame[seats];
        deadline = NetworkTime.time + loadingSeconds;
        manager.RegisterBattle(this);
        for (int seat = 1; seat <= seats; seat++)
        {
            if (!manager.IsBattleSeatConnected(seat) && !manager.IsBattleSeatReserved(seat))
            {
                round.Forfeit(seat);
            }
        }
        UpdateAliveCount();
    }

    public override void OnStartClient()
    {
        var cannon = IsCoop ? patrolLayout.Weapon : weapon;
        if (cannon == null)
        {
            return;
        }

        var manager = NetworkManager.singleton;
        var spec = cannon.ToSpec();
        int seats = IsCoop ? patrolPlayers + patrolHealth.Count : manager.maxConnections;
        projectileView = new NetworkProjectileView(gameObject, AirCombatRound.CapacityFor(spec, seats));

        if (IsCoop)
        {
            patrolView = new NetworkPatrolView(transform, patrolLayout, battleMap.Arena, patrolPlayers, LeaveSession);
            return;
        }
        duelView = new NetworkDuelView(manager.maxConnections, LeaveSession, () => ChatBlocksInput);
    }

    public override void OnStopClient()
    {
        patrolView?.Dispose();
        patrolView = null;
        duelView?.Dispose();
        duelView = null;
        projectileView?.Clear();
        projectileView = null;
    }

    [Server]
    public void RegisterPlayer(BattleNetworkPlayer player)
    {
        int seat = player.Seat;
        if (round == null || seat < 1 || seat > players.Length)
        {
            return;
        }
        players[seat - 1] = player;
        player.ApplyHealth(round.Health(seat));
    }

    [Server]
    public void Forfeit(int seat)
    {
        if (round == null || phase == NetworkRoundPhase.Finished || seat < 1 || seat > players.Length)
        {
            return;
        }

        round.Forfeit(seat);
        players[seat - 1] = null;
        UpdateAliveCount();
    }

    [ServerCallback]
    private void FixedUpdate()
    {
        if (round == null)
        {
            return;
        }

        double now = NetworkTime.time;
        if (phase == NetworkRoundPhase.Finished)
        {
            if (now >= deadline && NetworkManager.singleton is DogfightNetworkManager manager)
            {
                manager.ReturnFinishedBattleToLobby(this);
            }
            return;
        }

        if (phase == NetworkRoundPhase.Waiting)
        {
            int loaded = 0;
            for (int i = 0; i < players.Length; i++)
            {
                if (round.Health(i + 1) <= 0)
                {
                    continue;
                }
                if (players[i] != null && players[i].ServerFlightReady)
                {
                    loaded++;
                }
                else if (now >= deadline &&
                    !(NetworkManager.singleton is DogfightNetworkManager manager &&
                        manager.IsBattleSeatReserved(i + 1)))
                {
                    round.Forfeit(i + 1);
                    if (players[i] != null)
                    {
                        players[i].ApplyHealth(0);
                    }
                }
            }

            UpdateAliveCount();
            if (loaded < aliveCount)
            {
                return;
            }
            if (loaded < (IsCoop ? 1 : 2))
            {
                FinishRound();
                return;
            }
            phase = NetworkRoundPhase.Fighting;
            deadline = now + roundSeconds;
            patrolStartedAt = now;
        }

        if ((!IsCoop && (aliveCount <= 1 || now >= deadline)) || (IsCoop && aliveCount == 0))
        {
            FinishRound();
            return;
        }

        for (int i = 0; i < players.Length; i++)
        {
            var player = players[i];
            frames[i] = player != null ? player.ConsumeCombatFrame() : default;
        }
        if (IsCoop)
        {
            patrol.TickTeam(Time.fixedDeltaTime, frames);
            PublishPatrol(now);
        }
        else
        {
            round.Tick(Time.fixedDeltaTime, frames);
        }

        for (int i = 0; i < players.Length; i++)
        {
            if (players[i] != null)
            {
                players[i].ApplyHealth(round.Health(i + 1));
            }
        }

        UpdateAliveCount();
        if (IsCoop ? patrol.Outcome != MissionOutcome.Active : aliveCount <= 1)
        {
            FinishRound();
            return;
        }

        foreach (int id in round.Removed)
        {
            RpcRemoveShot(id);
        }
        foreach (var shot in round.Fired)
        {
            RpcLaunchShot(shot.Id, shot.OwnerId,
                new Vector2(shot.Position.X, shot.Position.Y),
                new Vector2(shot.Velocity.X, shot.Velocity.Y), shot.Remaining, now);
        }
    }

    private void FinishRound()
    {
        if (IsCoop)
        {
            patrolWon = patrol.Outcome == MissionOutcome.Victory;
            patrolDuration = patrol.Elapsed;
        }
        else
        {
            winner = round.WinnerByHealth();
        }
        deadline = NetworkTime.time + ResultsSeconds;
        phase = NetworkRoundPhase.Finished;
    }

    private void UpdateAliveCount() => aliveCount = IsCoop ? patrol.PlayersRemaining : round.AliveCount;

    private void PublishPatrol(double now)
    {
        for (int i = 0; i < patrol.EnemyCount; i++)
        {
            int health = patrol.EnemyHealth(i);
            if (patrolHealth[i] != health) patrolHealth[i] = health;
        }
        for (int i = 0; i < patrol.SectorCount; i++)
        {
            int remaining = patrol.SectorRemaining(i);
            if (patrolSectors[i] != remaining) patrolSectors[i] = remaining;
        }
        for (int i = 0; i < patrolRecords.Count; i++)
        {
            int collector = patrol.CollectedBy(i);
            if (patrolRecords[i] != collector)
            {
                patrolRecords[i] = collector;
            }
        }
        for (int i = 0; i < players.Length; i++)
        {
            var player = players[i];
            if (player == null) continue;
            player.ApplyPatrolStatus(round.Cooldown01(i + 1), patrol.ContactForPlayer(i + 1));
        }
        foreach (var hit in round.Collisions)
        {
            int playerSeat = hit.FirstSeat;
            var player = players[playerSeat - 1];
            RpcPatrolCollision(player != null ? player.netId : 0, hit.SecondSeat - patrolPlayers - 1,
                new Vector2(hit.Position.X, hit.Position.Y));
        }
        if (now < nextPatrolSnapshot)
        {
            return;
        }
        nextPatrolSnapshot = now + .05;
        UpdatePatrolPoses();
        RpcPatrolPoses(now, patrolPoses);
    }

    private void UpdatePatrolPoses()
    {
        for (int i = 0; i < patrolPoses.Length; i++)
        {
            var frame = patrol.EnemyFrame(i).Current;
            patrolPoses[i] = new Vector3(frame.Position.X, frame.Position.Y, frame.Heading * Mathf.Rad2Deg);
        }
    }

    [ClientRpc(channel = Channels.Unreliable)]
    private void RpcPatrolPoses(double now, Vector3[] poses) => patrolView?.ReceivePoses(now, poses);

    [Server]
    internal void SendBattleSnapshot(NetworkConnectionToClient connection)
    {
        double now = NetworkTime.time;
        if (patrol != null)
        {
            UpdatePatrolPoses();
            TargetPatrolPoses(connection, now, patrolPoses);
        }
        if (round == null || phase != NetworkRoundPhase.Fighting)
        {
            return;
        }
        foreach (var shot in round.Projectiles)
        {
            TargetExistingShot(connection, shot.Id, shot.OwnerId,
                new Vector2(shot.Position.X, shot.Position.Y),
                new Vector2(shot.Velocity.X, shot.Velocity.Y), shot.Remaining, now);
        }
    }

    [TargetRpc]
    private void TargetPatrolPoses(NetworkConnectionToClient connection, double now, Vector3[] poses) =>
        patrolView?.ReceivePoses(now, poses);

    [TargetRpc]
    private void TargetExistingShot(NetworkConnectionToClient connection, int id, int owner,
        Vector2 position, Vector2 velocity, float remaining, double time) =>
        projectileView?.Add(id, owner, position, velocity, remaining, time);

    [ClientRpc]
    private void RpcPatrolCollision(uint playerId, int enemyIndex, Vector2 point)
    {
        bool local = NetworkClient.localPlayer != null && NetworkClient.localPlayer.netId == playerId;
        if (NetworkClient.spawned.TryGetValue(playerId, out var identity) &&
            identity.TryGetComponent<BattleNetworkPlayer>(out var player))
        {
            player.PresentCollision();
            // Render the local burst near the displayed aircraft when interpolation lags behind impact.
            Vector2 rendered = player.RenderPosition;
            if (local && (rendered - point).sqrMagnitude > 1f)
            {
                point = rendered;
            }
        }
        patrolView?.Collision(point, enemyIndex, local);
    }

    [ClientRpc]
    private void RpcLaunchShot(int id, int owner, Vector2 position, Vector2 velocity, float lifetime, double time) =>
        projectileView?.Add(id, owner, position, velocity, lifetime, time);

    [ClientRpc]
    private void RpcRemoveShot(int id) => projectileView?.Remove(id);

    [ClientCallback]
    private void LateUpdate()
    {
        if (duelView == null && patrolView == null)
        {
            return;
        }
        BattleNetworkPlayer local = null;
        if (NetworkClient.localPlayer != null)
        {
            NetworkClient.localPlayer.TryGetComponent(out local);
        }
        int seconds = Mathf.Max(0, Mathf.CeilToInt((float)(deadline - NetworkTime.time)));
        float returnProgress = phase == NetworkRoundPhase.Finished
            ? Mathf.Clamp01(1f - (float)((deadline - NetworkTime.time) / ResultsSeconds)) : 0f;
        if (IsCoop)
        {
            float elapsed = phase == NetworkRoundPhase.Finished ? patrolDuration :
                phase == NetworkRoundPhase.Waiting ? 0f : Mathf.Max(0f, (float)(NetworkTime.time - patrolStartedAt));
            patrolView.Present(phase, local, patrolHealth, patrolSectors, patrolRecords, patrolWon, elapsed,
                aliveCount, returnProgress);
        }
        else
        {
            duelView.Present(phase, local, maxHealth, aliveCount, seconds, winner, returnProgress);
        }
        projectileView.Present(NetworkTime.time, phase, IsCoop, patrolPlayers, local != null ? local.Seat : 0);
    }

    private void LeaveSession()
    {
        if (NetworkManager.singleton is DogfightNetworkManager manager)
        {
            manager.LeaveSession();
        }
    }
}
