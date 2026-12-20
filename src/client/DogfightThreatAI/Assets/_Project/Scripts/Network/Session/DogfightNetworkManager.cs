using System;
using System.Collections;
using System.Collections.Generic;
using DogfightThreatAI.Core.Session;
using DogfightThreatAI.Gameplay.Config;
using DogfightThreatAI.UI.Menu;
using DogfightThreatAI.UI.Navigation;
using Mirror;
using UnityEngine;
using UnityEngine.SceneManagement;

public sealed class DogfightNetworkManager : NetworkManager
{
#if UNITY_EDITOR
    public const string EditorLobbyPreviewKey = "DogfightThreatAI.PreviewLobbyAircraft";
#endif
    [Header("对局配置")]
    [SerializeField] private GameObject battlePlayerPrefab;
    [SerializeField] private string battleSceneName = "NetworkBattle";
    [SerializeField] private string coopSceneName = "NetworkPatrol";
    [SerializeField, Min(2)] private int minimumPlayers = 2;
    [SerializeField] private AircraftAppearanceCatalog aircraftAppearances;
    [Header("独立服务器")]
    [SerializeField] private string standaloneRoomId = "100001";
    [SerializeField] private string standaloneRoomName = "河谷机库";
    [SerializeField] private bool serverOnlyInEditor;

    private bool matchStarting;
    private NetworkBattleMatch activeBattle;
    private readonly RoomSession room = new RoomSession();
    private readonly Dictionary<int, double> nextRequestTimes = new Dictionary<int, double>();
    private readonly RoomChatChannel chat = new RoomChatChannel();
    private RoomChatServer chatServer;
    private readonly Dictionary<Guid, int> activeGuests = new Dictionary<Guid, int>();
    private readonly HashSet<int> spectators = new HashSet<int>();
    private int managedPlayerCapacity;
    private readonly Dictionary<Guid, ReservedSeat> reservedSeats = new Dictionary<Guid, ReservedSeat>();
    private readonly List<Guid> expiredSeats = new List<Guid>();
    private bool serverStopping;
    private bool joinedManagedRoom;
    private bool leavingSession;
    private bool admissionScenePending;
    private Uri clientDirectory;
    private string clientGuest;
    private RoomStatusPublisher roomStatus;
    public SessionStateMessage ClientSession { get; private set; }
    public string CurrentRoomId { get; private set; }
    public bool IsLocalRoomOwner => NetworkClient.isConnected && ClientSession.IsRoomOwner;
    public int BattleSeatCount => room.BattleSeatCount;
    private int PlayerCapacity => authenticator is RoomAdmissionAuthenticator && managedPlayerCapacity > 0
        ? managedPlayerCapacity : maxConnections;
    internal bool IsSpectating { get; private set; }
    internal bool ChatBlocksInput => chat.BlocksInput;
    public AircraftAppearanceCatalog AircraftAppearances => aircraftAppearances;
    private bool InBattle => SceneManager.GetActiveScene().name == battleSceneName ||
        SceneManager.GetActiveScene().name == coopSceneName;

    private sealed class ReservedSeat
    {
        public int PreviousConnection;
        public double ExpiresAt;
        public NetworkIdentity Player;
    }

    public override void Awake()
    {
        // 返回大厅时保留跨场景的管理器，销毁大厅场景带来的副本。
        if (singleton != null && singleton != this)
        {
            Destroy(gameObject);
            return;
        }
        base.Awake();
    }

    public override void OnStartServer()
    {
        base.OnStartServer();
        matchStarting = false;
        activeBattle = null;
        room.Clear();
        nextRequestTimes.Clear();
        activeGuests.Clear();
        spectators.Clear();
        reservedSeats.Clear();
        serverStopping = false;
        NetworkServer.RegisterHandler<SessionRequestMessage>(OnSessionRequest, true);
        chatServer = new RoomChatServer(room, spectators.Contains, IsAttachedMember, () => serverStopping);
        if (mode == NetworkManagerMode.ServerOnly && transport is PortTransport port)
        {
            roomStatus = new RoomStatusPublisher(standaloneRoomId, standaloneRoomName);
            if (authenticator is RoomAdmissionAuthenticator admission)
            {
                admission.SetServerInstance(roomStatus.InstanceId);
            }
            UpdateRoomStatus();
            roomStatus.Start(port.Port);
        }
    }

    public override void LateUpdate()
    {
        base.LateUpdate();
        if (NetworkServer.active && !serverStopping)
        {
            ExpireReservedSeats();
        }
        UpdateRoomStatus();
    }

    private void UpdateRoomStatus()
    {
        if (roomStatus == null)
        {
            return;
        }
        string stage = InBattle ? "battle" :
            matchStarting || NetworkServer.isLoadingScene ||
            SceneManager.GetActiveScene().name != SceneNavigation.LobbyScene ? "loading" : "lobby";
        roomStatus.Update(room.Count, PlayerCapacity, spectators.Count, stage);
    }

    public override void Start()
    {
#if UNITY_EDITOR
        if (UnityEditor.SessionState.GetBool(EditorLobbyPreviewKey, false))
        {
            UnityEditor.SessionState.EraseBool(EditorLobbyPreviewKey);
            if (transport is PortTransport testTransport)
            {
                // 端口 0 由操作系统分配空闲端口，本机 Host 客户端使用本地连接。
                testTransport.Port = 0;
                StartHost();
            }
            else
            {
                Debug.LogError("联机选机测试需要支持端口配置的传输组件。", this);
            }
            return;
        }
#endif
        if (DedicatedServerBootstrap.Requested || (Application.isEditor && serverOnlyInEditor))
        {
            if (!NetworkServer.active && !NetworkClient.active && ConfigureManagedRoom())
            {
                StartServer();
            }
            return;
        }
        base.Start();
    }

    private bool ConfigureManagedRoom()
    {
        string setting = System.Environment.GetEnvironmentVariable("DOGFIGHT_ROOM_PORT");
        if (string.IsNullOrEmpty(setting))
        {
            return true;
        }
        string key = System.Environment.GetEnvironmentVariable("DOGFIGHT_ROOM_KEY");
        if (!(transport is PortTransport port) || !ushort.TryParse(setting, out ushort roomPort) ||
            roomPort < 1024 || key == null || key.Length < 32)
        {
            Debug.LogError("房间战斗服的端口或入场密钥配置无效。", this);
            return false;
        }

        port.Port = roomPort;
        if (managedPlayerCapacity == 0)
        {
            managedPlayerCapacity = maxConnections;
        }
        maxConnections = managedPlayerCapacity + RoomAdmissionProtocol.SpectatorCapacity;
        var admission = gameObject.AddComponent<RoomAdmissionAuthenticator>();
        admission.ConfigureServer(roomPort, key);
        authenticator = admission;
        return true;
    }

    internal void ConnectRoom(Uri address, string roomId, string ticket, string guest,
        Uri directory = null, bool reconnect = false)
    {
        CurrentRoomId = roomId;
        clientDirectory = directory;
        clientGuest = guest;
        if (!string.IsNullOrEmpty(ticket))
        {
            var admission = GetComponent<RoomAdmissionAuthenticator>();
            if (admission == null)
            {
                admission = gameObject.AddComponent<RoomAdmissionAuthenticator>();
            }
            admission.ConfigureClient(ticket, guest, reconnect);
            authenticator = admission;
        }
        StartClient(address);
    }

    public override void OnStartClient()
    {
        base.OnStartClient();
        leavingSession = false;
        joinedManagedRoom = false;
        admissionScenePending = false;
        IsSpectating = false;
        ClientSession = default;
        NetworkClient.RegisterHandler<SessionStateMessage>(OnSessionState, true);
        chat.StartClient(transform, CanSendRoomChat);
    }

    internal void SetAdmissionRole(bool pending, bool spectator)
    {
        admissionScenePending = pending;
        IsSpectating = spectator;
    }

    public override void OnClientConnect()
    {
        if (!admissionScenePending)
        {
            if (IsSpectating)
            {
                ReadyToObserve();
            }
            else
            {
                base.OnClientConnect();
            }
        }
    }

    public override void OnClientSceneChanged()
    {
        if (IsSpectating)
        {
            ReadyToObserve();
        }
        else
        {
            base.OnClientSceneChanged();
        }
    }

    private static void ReadyToObserve()
    {
        if (!NetworkClient.ready && NetworkClient.connection?.isAuthenticated == true)
        {
            NetworkClient.Ready();
        }
    }

    public override void OnClientDisconnect()
    {
        if (joinedManagedRoom)
        {
            var directory = clientDirectory;
            string guest = clientGuest;
            string roomId = CurrentRoomId;
            MainMenuController.NotifyRoomDisconnected(directory == null || IsSpectating ? (Action)null :
                () => LobbyConnectionPanel.QueueReconnect(directory, roomId, guest));
            joinedManagedRoom = false;
        }
        base.OnClientDisconnect();
    }

    public override void OnStopClient()
    {
        ClientSession = default;
        CurrentRoomId = null;
        clientDirectory = null;
        clientGuest = null;
        IsSpectating = false;
        if (authenticator is RoomAdmissionAuthenticator && !NetworkServer.active)
        {
            authenticator = null;
        }
        NetworkClient.UnregisterHandler<SessionStateMessage>();
        chat.StopClient();
        base.OnStopClient();
    }

    public override void OnStopServer()
    {
        serverStopping = true;
        roomStatus?.Dispose();
        roomStatus = null;
        room.Clear();
        nextRequestTimes.Clear();
        activeGuests.Clear();
        spectators.Clear();
        reservedSeats.Clear();
        NetworkServer.UnregisterHandler<SessionRequestMessage>();
        chatServer?.Stop();
        chatServer = null;
        base.OnStopServer();
    }

    public override void OnStopHost()
    {
        serverStopping = true;
        base.OnStopHost();
    }

    private void OnSessionState(SessionStateMessage state)
    {
        ClientSession = state;
        if (!leavingSession && CurrentRoomId != null)
        {
            joinedManagedRoom = true;
        }
    }

    private bool CanSendRoomChat() => !leavingSession && ClientSession.PlayerCount > 0 &&
        NetworkClient.ready && !NetworkClient.isLoadingScene && (NetworkClient.localPlayer != null || IsSpectating);

    public override void OnServerConnect(NetworkConnectionToClient connection)
    {
        var admission = connection.authenticationData as RoomAdmissionAuthenticator.Admission;
        if (admission?.Reconnect != true && admission?.Spectator != true && (matchStarting || InBattle))
        {
            connection.Disconnect();
            return;
        }
        base.OnServerConnect(connection);
        PublishSession();
    }

    internal bool CanAdmit(NetworkConnectionToClient connection, RoomAdmissionAuthenticator.Admission admission)
    {
        if (serverStopping || activeGuests.ContainsKey(admission.GuestId))
        {
            return false;
        }
        int claimedViewers = 0;
        foreach (var other in NetworkServer.connections.Values)
        {
            if (other == connection || !(other.authenticationData is RoomAdmissionAuthenticator.Admission current))
            {
                continue;
            }
            if (current.GuestId == admission.GuestId)
            {
                return false;
            }
            if (current.Spectator)
            {
                claimedViewers++;
            }
        }
        if (admission.Spectator)
        {
            return !reservedSeats.ContainsKey(admission.GuestId) && !room.Contains(connection.connectionId) &&
                room.Count > 0 &&
                claimedViewers < RoomAdmissionProtocol.SpectatorCapacity;
        }
        if (admission.Reconnect)
        {
            return TryGetReservedSeat(admission.GuestId, out var seat) &&
                (seat.PreviousConnection == connection.connectionId || !room.Contains(connection.connectionId));
        }
        return !reservedSeats.ContainsKey(admission.GuestId) && !room.Contains(connection.connectionId) &&
            room.Count < PlayerCapacity && !matchStarting && !NetworkServer.isLoadingScene && !InBattle;
    }

    public override void OnServerReady(NetworkConnectionToClient connection)
    {
        if (connection.authenticationData is RoomAdmissionAuthenticator.Admission admission && admission.Spectator)
        {
            if (room.Count == 0)
            {
                connection.Disconnect();
                return;
            }
            if (connection.isReady)
            {
                return;
            }
            spectators.Add(connection.connectionId);
            NetworkServer.SetClientReady(connection);
            // Mirror's normal snapshot is triggered by adding a player. A spectator has no owned object.
            connection.Send(new ObjectSpawnStartedMessage());
            foreach (var identity in NetworkServer.spawned.Values)
            {
                if (identity != null && identity.gameObject.activeSelf)
                {
                    NetworkServer.RebuildObservers(identity, true);
                }
            }
            connection.Send(new ObjectSpawnFinishedMessage());
            activeBattle?.SendBattleSnapshot(connection);
            PublishSession();
            return;
        }
        base.OnServerReady(connection);
        PublishSession();
    }

    public bool CanStartMatch()
    {
        return NetworkClient.isConnected && ClientSession.CanStartMatch;
    }

    private bool CanStartMatch(NetworkConnectionToClient requester)
    {
        if (!NetworkServer.active || requester == null || !requester.isAuthenticated ||
            !room.CanStart(requester.connectionId, minimumPlayers) ||
            matchStarting || NetworkServer.isLoadingScene ||
            SceneManager.GetActiveScene().name != SceneNavigation.LobbyScene)
        {
            return false;
        }

        int count = 0;

        // 使用服务器连接记录，不能相信客户端 UI 显示的人数。
        foreach (NetworkConnectionToClient connection
                 in NetworkServer.connections.Values)
        {
            if (connection == null || !room.Contains(connection.connectionId))
            {
                continue;
            }
            if (!connection.isAuthenticated ||
                !connection.isReady ||
                connection.identity == null)
            {
                return false;
            }

            LobbyNetworkPlayer player =
                connection.identity.GetComponent<LobbyNetworkPlayer>();

            if (player == null || !player.ReadyToStart)
            {
                return false;
            }

            count++;
        }

        return count >= minimumPlayers && count == room.Count;
    }

    public void StartMatch()
    {
        RequestSessionAction(SessionAction.StartVersus);
    }

    public void StartCoop()
    {
        RequestSessionAction(SessionAction.StartCoop);
    }

    // Host 和远程客户端走相同的消息路径，权限始终在服务器重新检查。
    private void RequestSessionAction(SessionAction action)
    {
        if (NetworkClient.isConnected)
        {
            NetworkClient.Send(new SessionRequestMessage { Action = action });
        }
    }

    private void OnSessionRequest(NetworkConnectionToClient sender, SessionRequestMessage message)
    {
        if (serverStopping || !sender.isAuthenticated)
        {
            return;
        }
        if (message.Action == SessionAction.Leave &&
            sender.authenticationData is RoomAdmissionAuthenticator.Admission admission)
        {
            if (activeGuests.Remove(admission.GuestId))
            {
                ReleaseSeat(sender.connectionId, sender.identity);
            }
            sender.Disconnect();
            return;
        }
        if (!sender.isReady ||
            sender.identity == null || !room.IsOwner(sender.connectionId))
        {
            return;
        }
        double now = NetworkTime.time;
        if (nextRequestTimes.TryGetValue(sender.connectionId, out double next) && now < next)
        {
            return;
        }
        nextRequestTimes[sender.connectionId] = now + .25;
        switch (message.Action)
        {
            case SessionAction.StartVersus:
                BeginBattle(sender, battleSceneName);
                break;
            case SessionAction.StartCoop:
                BeginBattle(sender, coopSceneName);
                break;
        }
    }

    private void BeginBattle(NetworkConnectionToClient requester, string scene)
    {
        // 点击时再次检查，防止期间有人取消准备或离开。
        if (!CanStartMatch(requester))
        {
            Debug.LogWarning("无法开始：需要房主发起，人数足够且所有玩家已准备。");
            return;
        }

        if (battlePlayerPrefab == null ||
            battlePlayerPrefab.GetComponent<NetworkIdentity>() == null ||
            battlePlayerPrefab.GetComponent<BattleNetworkPlayer>() == null)
        {
            Debug.LogError("请配置有效的 BattleNetworkPlayer 预制体。");
            return;
        }

        if (!Application.CanStreamedLevelBeLoaded(scene))
        {
            Debug.LogError($"请在 Build Settings 中加入并勾选 {scene}。");
            return;
        }

        room.BeginBattle();
        matchStarting = true;
        PublishSession();

        // Mirror 通知所有客户端加载同一个场景。
        ServerChangeScene(scene);
    }

    public void RegisterBattle(NetworkBattleMatch battle)
    {
        activeBattle = battle;
    }

    public bool IsBattleSeatConnected(int seat)
    {
        return room.TryGetBattleConnection(seat, out int connection) && IsAttachedMember(connection);
    }

    internal bool IsBattleSeatReserved(int seat)
    {
        if (!room.TryGetBattleConnection(seat, out int previous))
        {
            return false;
        }
        foreach (var reservation in reservedSeats.Values)
        {
            if (reservation.PreviousConnection == previous && reservation.ExpiresAt > NetworkTime.time)
            {
                return true;
            }
        }
        return false;
    }

    public override void OnServerDisconnect(NetworkConnectionToClient connection)
    {
        if (spectators.Remove(connection.connectionId))
        {
            chatServer?.Forget(connection.connectionId);
        }
        if (connection.authenticationData is RoomAdmissionAuthenticator.Admission admission)
        {
            if (activeGuests.Remove(admission.GuestId))
            {
                if (serverStopping)
                {
                    ReleaseSeat(connection.connectionId, connection.identity);
                }
                else
                {
                    ReserveSeat(admission.GuestId, connection);
                }
            }
        }
        else if (!(authenticator is RoomAdmissionAuthenticator))
        {
            ReleaseSeat(connection.connectionId, connection.identity);
        }
        base.OnServerDisconnect(connection);
        PublishSession();
        ReturnEmptyBattleToLobby();
    }

    private void ReserveSeat(Guid guest, NetworkConnectionToClient connection)
    {
        NetworkIdentity player = connection.identity;
        if (player != null)
        {
            if (player.TryGetComponent(out BattleNetworkPlayer aircraft))
            {
                aircraft.StopServerInput();
            }
            NetworkServer.RemovePlayerForConnection(connection, RemovePlayerOptions.KeepActive);
        }
        reservedSeats.Add(guest, new ReservedSeat
        {
            PreviousConnection = connection.connectionId,
            ExpiresAt = NetworkTime.time + RoomAdmissionProtocol.ReconnectSeconds,
            Player = player
        });
        nextRequestTimes.Remove(connection.connectionId);
        room.TransferOwner(IsAttachedMember);
    }

    private void ReleaseSeat(int connectionId, NetworkIdentity player)
    {
        if (activeBattle != null)
        {
            activeBattle.Forfeit(room.BattleSeatOf(connectionId));
        }
        room.Leave(connectionId);
        nextRequestTimes.Remove(connectionId);
        chatServer?.Forget(connectionId);
        if (player != null)
        {
            NetworkServer.Destroy(player.gameObject);
        }
        room.TransferOwner(IsAttachedMember);
    }

    private bool TryGetReservedSeat(Guid guest, out ReservedSeat seat) =>
        reservedSeats.TryGetValue(guest, out seat) && seat.ExpiresAt > NetworkTime.time;

    private bool IsAttachedMember(int memberId)
    {
        if (!NetworkServer.connections.TryGetValue(memberId, out var connection) || !connection.isAuthenticated)
        {
            return false;
        }
        return !(authenticator is RoomAdmissionAuthenticator) ||
            (connection.authenticationData is RoomAdmissionAuthenticator.Admission admission &&
                activeGuests.TryGetValue(admission.GuestId, out int id) && id == memberId);
    }

    private void ExpireReservedSeats()
    {
        double now = NetworkTime.time;
        foreach (var reservation in reservedSeats)
        {
            if (reservation.Value.ExpiresAt <= now)
            {
                expiredSeats.Add(reservation.Key);
            }
        }
        if (expiredSeats.Count == 0)
        {
            return;
        }
        foreach (Guid guest in expiredSeats)
        {
            var seat = reservedSeats[guest];
            reservedSeats.Remove(guest);
            ReleaseSeat(seat.PreviousConnection, seat.Player);
        }
        expiredSeats.Clear();
        PublishSession();
        ReturnEmptyBattleToLobby();
    }

    private void ReturnEmptyBattleToLobby()
    {
        if (serverStopping || !NetworkServer.active || room.Count > 0)
        {
            return;
        }
        foreach (var connection in new List<NetworkConnectionToClient>(NetworkServer.connections.Values))
        {
            if (connection.authenticationData is RoomAdmissionAuthenticator.Admission admission && admission.Spectator)
            {
                connection.Disconnect();
            }
        }
        if (InBattle && !NetworkServer.isLoadingScene)
        {
            ServerChangeScene(SceneNavigation.LobbyScenePath);
        }
    }

    public override void OnServerSceneChanged(string sceneName)
    {
        if (SceneManager.GetActiveScene().name == SceneNavigation.LobbyScene)
        {
            activeBattle = null;
            matchStarting = false;
            room.EndBattle();
        }
        base.OnServerSceneChanged(sceneName);
        PublishSession();
        // 也覆盖所有玩家在切场景期间离开的情况。
        ReturnEmptyBattleToLobby();
    }

    internal void ReturnFinishedBattleToLobby(NetworkBattleMatch battle)
    {
        if (!serverStopping && NetworkServer.active && !NetworkServer.isLoadingScene && InBattle &&
            battle != null && battle == activeBattle && battle.Phase == NetworkRoundPhase.Finished)
        {
            ServerChangeScene(SceneNavigation.LobbyScenePath);
        }
    }

    public void SetLobbyReady(NetworkConnectionToClient connection, LobbyNetworkPlayer player, bool ready)
    {
        if (!CanChangeLobbyPlayer(connection, player) || !room.SetReady(connection.connectionId, ready))
        {
            return;
        }
        player.SetReadyOnServer(ready);
        PublishSession();
    }

    internal void SetLobbyAircraft(NetworkConnectionToClient connection, LobbyNetworkPlayer player, byte id)
    {
        if (!CanChangeLobbyPlayer(connection, player) || aircraftAppearances == null ||
            aircraftAppearances.Find(id) == null || !room.SelectAircraft(connection.connectionId, id))
        {
            return;
        }

        player.SetAircraftOnServer(id);
    }

    private bool CanChangeLobbyPlayer(NetworkConnectionToClient connection, LobbyNetworkPlayer player)
    {
        return NetworkServer.active && !matchStarting && !NetworkServer.isLoadingScene && !InBattle &&
            connection != null && connection.isAuthenticated && connection.isReady &&
            connection.identity != null && player != null &&
            connection.identity.gameObject == player.gameObject;
    }

    private byte AircraftForConnection(int connectionId)
    {
        if (room.TryGetAircraft(connectionId, out byte selected))
        {
            return selected;
        }

        var entries = aircraftAppearances != null ? aircraftAppearances.Entries : null;
        return entries != null && entries.Count > 0
            ? entries[room.Count % entries.Count]?.Id ?? (byte)0
            : (byte)0;
    }

    private void PublishSession()
    {
        if (!NetworkServer.active || serverStopping)
        {
            return;
        }
        foreach (NetworkConnectionToClient connection in NetworkServer.connections.Values)
        {
            if (connection == null || !connection.isAuthenticated ||
                (!spectators.Contains(connection.connectionId) &&
                    (!room.Contains(connection.connectionId) || !IsAttachedMember(connection.connectionId))))
            {
                continue;
            }
            connection.Send(new SessionStateMessage
            {
                IsRoomOwner = room.IsOwner(connection.connectionId),
                CanStartMatch = CanStartMatch(connection),
                PlayerCount = room.Count,
                ReadyCount = room.ReadyCount
            });
        }
    }

    public void LeaveSession()
    {
        joinedManagedRoom = false;
        leavingSession = true;
        if (NetworkServer.active && NetworkClient.active)
        {
            StopHost();
        }
        else if (NetworkServer.active)
        {
            StopServer();
        }
        else if (NetworkClient.active)
        {
            if (CurrentRoomId != null && NetworkClient.connection?.isAuthenticated == true)
            {
                NetworkClient.Send(new SessionRequestMessage { Action = SessionAction.Leave });
                StartCoroutine(WaitForLeave(NetworkClient.connection));
                return;
            }
            StopClient();
        }
    }

    private IEnumerator WaitForLeave(NetworkConnection connection)
    {
        yield return new WaitForSecondsRealtime(1f);
        if (ReferenceEquals(NetworkClient.connection, connection))
        {
            StopClient();
        }
    }

    public override void OnServerAddPlayer(NetworkConnectionToClient connection)
    {
        var admission = connection.authenticationData as RoomAdmissionAuthenticator.Admission;
        if (admission?.Spectator == true)
        {
            return;
        }
        if (connection.identity != null)
        {
            Debug.LogError("这个连接已经有玩家对象。");
            return;
        }

        ReservedSeat reservation = null;
        if (admission != null && !activeGuests.ContainsKey(admission.GuestId))
        {
            bool maySpawn = admission.Reconnect
                ? TryGetReservedSeat(admission.GuestId, out reservation)
                : !matchStarting && !InBattle && !room.Contains(connection.connectionId) && room.Count < PlayerCapacity;
            if (!maySpawn)
            {
                connection.Disconnect();
                return;
            }
        }
        int memberId = reservation?.PreviousConnection ?? connection.connectionId;
        if (reservation != null && reservation.Player != null)
        {
            if (NetworkServer.AddPlayerForConnection(connection, reservation.Player.gameObject))
            {
                RestoreSeat(admission.GuestId, reservation, connection);
                PublishSession();
            }
            return;
        }
        bool inBattle = InBattle;

        int seat = inBattle ? room.BattleSeatOf(memberId) : 0;
        if (inBattle && (seat == 0 || activeBattle == null))
        {
            Debug.LogError("无法生成战斗玩家：该连接没有席位，或战斗控制器未初始化。", this);
            connection.Disconnect();
            return;
        }

        GameObject prefab = inBattle ? battlePlayerPrefab : playerPrefab;

        if (prefab == null)
        {
            Debug.LogError("当前场景缺少玩家预制体配置。");
            return;
        }

        Transform spawn = GetStartPosition();

        if (spawn == null)
        {
            Debug.LogError("当前场景没有可用的 Network Start Position。");
            return;
        }

        GameObject player = Instantiate(
            prefab, spawn.position, spawn.rotation);

        player.name = $"{prefab.name} [connId={connection.connectionId}]";

        byte aircraftId = AircraftForConnection(memberId);
        BattleNetworkPlayer battlePlayer = null;
        if (inBattle)
        {
            battlePlayer = player.GetComponent<BattleNetworkPlayer>();
            battlePlayer.AssignSeat(activeBattle, seat, aircraftId);
        }
        else if (player.TryGetComponent(out LobbyNetworkPlayer lobbyPlayer))
        {
            lobbyPlayer.SetAircraftOnServer(aircraftId);
        }

        if (!NetworkServer.AddPlayerForConnection(connection, player))
        {
            Destroy(player);
            return;
        }
        if (battlePlayer != null)
        {
            activeBattle.RegisterPlayer(battlePlayer);
        }
        else if (reservation == null)
        {
            // 只让成功生成玩家的已认证连接成为成员。顺序同时决定房主移交。
            room.Join(connection.connectionId, aircraftId);
        }
        if (reservation != null)
        {
            RestoreSeat(admission.GuestId, reservation, connection);
        }
        else if (admission != null)
        {
            activeGuests[admission.GuestId] = connection.connectionId;
        }
        if (player.TryGetComponent(out LobbyNetworkPlayer restoredLobbyPlayer))
        {
            restoredLobbyPlayer.SetReadyOnServer(room.IsReady(connection.connectionId));
        }
        PublishSession();
    }

    private void RestoreSeat(Guid guest, ReservedSeat reservation, NetworkConnectionToClient connection)
    {
        int connectionId = connection.connectionId;
        int previous = reservation.PreviousConnection;
        room.Reconnect(previous, connectionId);
        chatServer.Reconnect(previous, connectionId);
        reservedSeats.Remove(guest);
        activeGuests[guest] = connectionId;
        room.TransferOwner(IsAttachedMember);
        if (activeBattle != null)
        {
            activeBattle.SendBattleSnapshot(connection);
        }
    }
}
