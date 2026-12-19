using Mirror;
using System.Collections.Generic;
using UnityEngine;
using DogfightThreatAI.Core.Combat;
using DogfightThreatAI.Core.Config;
using DogfightThreatAI.Core.Flight;
using DogfightThreatAI.Core.Input;
using DogfightThreatAI.Core.Lobby;
using DogfightThreatAI.Core.Math;
using DogfightThreatAI.Core.World;
using DogfightThreatAI.Gameplay.Adapters;
using DogfightThreatAI.Gameplay.Combat;
using DogfightThreatAI.Gameplay.Config;
using DogfightThreatAI.Gameplay.InputSource;

[RequireComponent(typeof(NetworkIdentity))]
[RequireComponent(typeof(LobbyInputSource))]
public sealed class LobbyNetworkPlayer : NetworkBehaviour
{
    [SerializeField] private LobbyData data;
    [SerializeField] private WeaponData practiceCannon;

    [SyncVar]
    private bool readyToStart;

    [SyncVar(hook = nameof(OnAircraftChanged))]
    private byte aircraftId;
    [SyncVar] private VisiblePropulsionCue propulsionCue;

    public byte AircraftId => aircraftId;
    public bool ReadyToStart => readyToStart;

    private LobbyInputSource inputSource;
    private WeaponInputSource weaponInput;
    private SpriteRenderer aircraftRenderer;
    private LobbySimulation simulation;
    private readonly PlayerBoostModel boost = new PlayerBoostModel();
    private ProjectileView projectileView;
    private PlayerPropulsionView propulsionView;
    private readonly List<ProjectileState> shots = new List<ProjectileState>();
    private WeaponSpec cannon;
    private float nextShotTime;
    private bool dashPending;
    private bool clientFocused = true;
    private bool serverDash, serverSustain, serverBrake, serverFire;

    private FlightInput serverInput = new FlightInput(-1f, 0f);
    private float nextSendTime;
    private float lastInputTime;

    private void Awake()
    {
        inputSource = GetComponent<LobbyInputSource>();
        aircraftRenderer = GetComponent<SpriteRenderer>();
        if (practiceCannon != null)
        {
            cannon = practiceCannon.ToSpec();
        }
    }

    public override void OnStartClient()
    {
        base.OnStartClient();
        PresentAircraft(aircraftId);
        propulsionView = gameObject.AddComponent<PlayerPropulsionView>();
        propulsionView.Build(aircraftRenderer);
        if (cannon.ShotInterval > 0f)
        {
            projectileView = gameObject.AddComponent<ProjectileView>();
            projectileView.Build(Mathf.CeilToInt(cannon.Lifetime / cannon.ShotInterval) + 2, .18f, .9f);
        }
    }

    public override void OnStartLocalPlayer()
    {
        base.OnStartLocalPlayer();
        weaponInput = gameObject.AddComponent<WeaponInputSource>();
        weaponInput.Blocked = true;
    }

    private void OnApplicationFocus(bool focused)
    {
        clientFocused = focused;
        if (!focused && isLocalPlayer && weaponInput != null && NetworkClient.ready)
        {
            dashPending = false;
            weaponInput.Blocked = true;
            CmdSetInput(-1f, 0f, false, false, true, false);
        }
    }

    private void OnAircraftChanged(byte previous, byte current)
    {
        PresentAircraft(current);
    }

    private void PresentAircraft(byte id)
    {
        if (aircraftRenderer != null && NetworkManager.singleton is DogfightNetworkManager manager &&
            manager.AircraftAppearances != null)
        {
            var entry = manager.AircraftAppearances.Find(id);
            if (entry != null)
            {
                aircraftRenderer.sprite = entry.Sprite;
            }
        }
    }

    public void RequestAircraft(byte id)
    {
        if (isLocalPlayer && !readyToStart)
        {
            CmdSelectAircraft(id);
        }
    }

    [Command]
    private void CmdSelectAircraft(byte id)
    {
        if (NetworkManager.singleton is DogfightNetworkManager manager)
        {
            manager.SetLobbyAircraft(connectionToClient, this, id);
        }
    }

    [Server]
    internal void SetAircraftOnServer(byte id)
    {
        aircraftId = id;
    }

    public override void OnStartServer()
    {
        base.OnStartServer();

        if (data == null || !data.IsValid)
        {
            Debug.LogError("联网大厅飞机缺少有效的 Lobby 配置。", this);
            return;
        }

        // 使用 Network Manager 分配的出生位置。
        Vector3 position = transform.position;
        float heading = transform.SpawnHeadingRad();
        // 首次网络快照也要按精灵朝向显示，避免等待阶段与首个模拟步之间发生跳转。
        transform.rotation = Quaternion.Euler(0f, 0f, heading * Mathf.Rad2Deg - data.Aircraft.VisualForwardOffsetDeg);

        simulation = new LobbySimulation(
            AircraftSpecAdapter.ToSpec(data.Aircraft),
            data.MovementBounds,
            new Vec2(position.x, position.y),
            heading);

        lastInputTime = Time.unscaledTime;
    }

    private void Update()
    {
        // 每台电脑只读取属于自己的飞机的输入。
        if (!isLocalPlayer || weaponInput == null)
        {
            return;
        }

        bool active = clientFocused && Application.isFocused &&
            !(NetworkManager.singleton is DogfightNetworkManager manager && manager.ChatBlocksInput);
        weaponInput.Blocked = !active;
        dashPending = active && (dashPending || Input.GetKeyDown(KeyCode.Space));

        // 每秒发送约 20 次操作，保留发送间隔内的短按。
        if (Time.unscaledTime < nextSendTime)
        {
            return;
        }

        nextSendTime = Time.unscaledTime + 0.05f;

        FlightInput input = active ? inputSource.ReadInput(Time.deltaTime) : new FlightInput(-1f, 0f);
        bool braking = !active || Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow);
        CmdSetInput(input.Throttle, input.Steer, dashPending,
            active && (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)),
            braking, weaponInput.Consume());
        dashPending = false;
    }

    [Command]
    private void CmdSetInput(float throttle, float steer, bool dash, bool sustain, bool brake, bool fire)
    {
        // 网络传来的数据必须在服务器检查。
        if (float.IsNaN(throttle) || float.IsInfinity(throttle) ||
            float.IsNaN(steer) || float.IsInfinity(steer))
        {
            return;
        }

        serverInput = new FlightInput(
            Mathf.Clamp(throttle, -1f, 1f),
            Mathf.Clamp(steer, -1f, 1f));
        serverDash = !brake && (serverDash || dash);
        serverSustain = !brake && sustain;
        serverBrake = brake;
        serverFire = fire || (!brake && serverFire);

        lastInputTime = Time.unscaledTime;
    }

    private void FixedUpdate()
    {
        // 只有服务器推进飞行计算。
        if (!isServer || simulation == null)
        {
            return;
        }

        // 长时间没收到输入时刹车，避免持续沿用旧操作。
        if (Time.unscaledTime - lastInputTime > 0.5f)
        {
            serverInput = new FlightInput(-1f, 0f);
            serverDash = serverSustain = serverFire = false;
            serverBrake = true;
        }

        float dt = Time.fixedDeltaTime;
        boost.Step(serverDash, serverSustain, dt, simulation.Current.Speed, braking: serverBrake);
        serverDash = false;
        var input = serverInput;
        if (serverBrake)
        {
            simulation.Stop();
            input.Throttle = -1f;
        }
        else if (boost.RequestsForwardThrust)
        {
            input.Throttle = 1f;
        }
        simulation.Tick(input, dt, boost.SpeedMultiplier, boost.IsSustaining);
        propulsionCue = boost.IsOverheated ? VisiblePropulsionCue.Overheat : boost.IsDashing ? VisiblePropulsionCue.Dash :
            boost.IsSustaining ? VisiblePropulsionCue.Hold : VisiblePropulsionCue.None;

        // 把模拟结果写到物体上，交给 Network Transform 同步。
        var state = simulation.Current;

        transform.SetPositionAndRotation(
            new Vector3(
                state.Position.X,
                state.Position.Y,
                transform.position.z),
            Quaternion.Euler(
                0f,
                0f,
                state.Heading * Mathf.Rad2Deg
                    - data.Aircraft.VisualForwardOffsetDeg));
        if (serverFire && cannon.ShotInterval > 0f && Time.unscaledTime >= nextShotTime)
        {
            nextShotTime = Time.unscaledTime + cannon.ShotInterval;
            Vec2 muzzle = state.Position + state.Forward * (data.AircraftWidth * .55f);
            Vec2 velocity = state.Forward * (cannon.ProjectileSpeed * .55f);
            RpcPracticeShot(new Vector2(muzzle.X, muzzle.Y), new Vector2(velocity.X, velocity.Y));
        }
        serverFire = false;
    }

    // 练习弹只广播画面。大厅没有伤害、命中判定或战斗积分。
    [ClientRpc]
    private void RpcPracticeShot(Vector2 position, Vector2 velocity)
    {
        if (projectileView != null)
        {
            shots.Add(new ProjectileState
            {
                Position = new Vec2(position.x, position.y),
                Velocity = new Vec2(velocity.x, velocity.y),
                OwnerId = 1,
                Remaining = Mathf.Min(.55f, cannon.Lifetime)
            });
        }
    }

    [ClientCallback]
    private void LateUpdate()
    {
        if (propulsionView != null && data != null && data.Aircraft != null)
        {
            float heading = (transform.eulerAngles.z + data.Aircraft.VisualForwardOffsetDeg) * Mathf.Deg2Rad;
            propulsionView.Present(true, propulsionCue, 9f, transform.position,
                new Vector3(Mathf.Cos(heading), Mathf.Sin(heading)));
        }
        if (projectileView != null)
        {
            for (int i = shots.Count - 1; i >= 0; i--)
            {
                var shot = shots[i];
                shot.Remaining -= Time.deltaTime;
                if (shot.Remaining > 0f)
                {
                    shot.Position += shot.Velocity * Time.deltaTime;
                    shots[i] = shot;
                }
                else
                {
                    shots.RemoveAt(i);
                }
            }
            projectileView.Present(shots, 1f);
        }
    }

    public void RequestToggleReady()
    {
        if (!isLocalPlayer)
        {
            return;
        }

        CmdToggleReady();
    }

    [Command]
    private void CmdToggleReady()
    {
        if (NetworkManager.singleton is DogfightNetworkManager manager)
        {
            manager.SetLobbyReady(connectionToClient, this, !readyToStart);
        }
    }

    [Server]
    internal void SetReadyOnServer(bool ready)
    {
        readyToStart = ready;
    }
}
