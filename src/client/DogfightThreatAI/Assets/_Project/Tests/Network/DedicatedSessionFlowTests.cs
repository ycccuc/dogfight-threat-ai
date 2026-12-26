using System;
using System.Collections;
using System.Collections.Generic;
using System.Net.Http;
using System.Reflection;
using DogfightThreatAI.Core.Combat;
using DogfightThreatAI.UI.Navigation;
using kcp2k;
using Mirror;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using UnityEngine.EventSystems;

/// <summary>两个真实 UDP 端点连接 server-only Mirror，验证没有 Host 本地连接的控制流程。</summary>
public sealed class DedicatedSessionFlowTests
{
    private readonly List<RemotePeer> peers = new List<RemotePeer>();
    private DogfightNetworkManager manager;

#if UNITY_EDITOR
    [UnityTest]
    public IEnumerator EditorLobbyPreviewStartsHostOnAnAutomaticPort()
    {
        UnityEditor.SessionState.SetBool(DogfightNetworkManager.EditorLobbyPreviewKey, true);
        yield return SceneManager.LoadSceneAsync(SceneNavigation.LobbyScenePath);
        manager = UnityEngine.Object.FindObjectOfType<DogfightNetworkManager>();
        Assert.That(manager, Is.Not.Null);
        yield return WaitFor(() => NetworkClient.localPlayer != null);
        Assert.That(manager.mode, Is.EqualTo(NetworkManagerMode.Host));
        Assert.That(((PortTransport)manager.transport).Port, Is.Zero);
        Assert.That(NetworkClient.localPlayer.GetComponent<LobbyNetworkPlayer>(), Is.Not.Null);
        Assert.That(UnityEditor.SessionState.GetBool(DogfightNetworkManager.EditorLobbyPreviewKey, false), Is.False);

        yield return WaitFor(() => GameObject.Find("PreviousAircraft") != null && GameObject.Find("NextAircraft") != null);
        var previous = GameObject.Find("PreviousAircraft").GetComponent<Button>();
        var next = GameObject.Find("NextAircraft").GetComponent<Button>();
        Assert.That(previous.transform.Find("Aircraft arrow").GetComponentsInChildren<Image>(), Has.Length.EqualTo(2));
        Assert.That(next.transform.Find("Aircraft arrow").GetComponentsInChildren<Image>(), Has.Length.EqualTo(2));
        var aircraft = NetworkClient.localPlayer.GetComponent<LobbyNetworkPlayer>();
        byte firstAircraft = aircraft.AircraftId;
        next.onClick.Invoke();
        yield return WaitFor(() => aircraft.AircraftId != firstAircraft);
        previous.onClick.Invoke();
        yield return WaitFor(() => aircraft.AircraftId == firstAircraft);
        manager.SetLobbyReady(NetworkServer.localConnection, aircraft, true);
        yield return WaitFor(() => !previous.interactable && !next.interactable);
    }
#endif

    [UnityTest]
    public IEnumerator RemoteOwnerStartsCoopTransfersOwnershipAndReturnsToLobby()
    {
        yield return SceneManager.LoadSceneAsync(SceneNavigation.LobbyScenePath);
        manager = UnityEngine.Object.FindObjectOfType<DogfightNetworkManager>();
        Assert.That(manager, Is.Not.Null);
        // 房间状态和战斗共用端口号，先找 TCP 可绑定的端口。
        var transport = (KcpTransport)manager.transport;
        var statusPort = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        statusPort.Start();
        try
        {
            transport.Port = (ushort)((System.Net.IPEndPoint)statusPort.LocalEndpoint).Port;
            using (var socket = new System.Net.Sockets.UdpClient(transport.Port)) { }
        }
        finally
        {
            statusPort.Stop();
        }
        manager.StartServer();
        Assert.That(NetworkServer.localConnection, Is.Null);
        Assert.That(NetworkClient.active, Is.False);
        yield return ExpectRoom(transport.Port, 0, "lobby");

        var owner = Connect(transport.Port);
        yield return WaitFor(() => owner.State.PlayerCount == 1);
        Assert.That(owner.State.IsRoomOwner, Is.True);
        var member = Connect(transport.Port);
        yield return WaitFor(() => member.State.PlayerCount == 2 && owner.State.PlayerCount == 2);
        Assert.That(member.State.IsRoomOwner, Is.False);
        yield return ExpectRoom(transport.Port, 2, "lobby");

        var ownerAircraft = NetworkServer.spawned[owner.PlayerId].GetComponent<LobbyNetworkPlayer>();
        var memberAircraft = NetworkServer.spawned[member.PlayerId].GetComponent<LobbyNetworkPlayer>();
        Assert.That(ownerAircraft.AircraftId, Is.Not.EqualTo(memberAircraft.AircraftId));
        owner.SelectAircraft(ownerAircraft, 2);
        member.SelectAircraft(memberAircraft, 3);
        yield return WaitFor(() => ownerAircraft.AircraftId == 2 && memberAircraft.AircraftId == 3);
        owner.SelectAircraft(ownerAircraft, byte.MaxValue);
        yield return Pump(.2f);
        Assert.That(ownerAircraft.AircraftId, Is.EqualTo(2));

        foreach (var connection in NetworkServer.connections.Values)
        {
            var player = connection.identity.GetComponent<LobbyNetworkPlayer>();
            manager.SetLobbyReady(connection, player, true);
        }
        yield return WaitFor(() => owner.State.CanStartMatch);
        owner.SelectAircraft(ownerAircraft, 0);
        member.Send(new SessionRequestMessage { Action = SessionAction.StartCoop });
        yield return Pump(.4f);
        Assert.That(SceneManager.GetActiveScene().name, Is.EqualTo(SceneNavigation.LobbyScene));
        Assert.That(ownerAircraft.AircraftId, Is.EqualTo(2));

        owner.Send(new SessionRequestMessage { Action = SessionAction.StartCoop });
        yield return WaitFor(() => SceneManager.GetActiveScene().name == "NetworkPatrol" &&
            UnityEngine.Object.FindObjectOfType<NetworkBattleMatch>() != null &&
            UnityEngine.Object.FindObjectOfType<NetworkBattleMatch>().Phase == NetworkRoundPhase.Fighting);
        Assert.That(NetworkServer.localConnection, Is.Null);
        Assert.That(NetworkServer.spawned.Count, Is.GreaterThanOrEqualTo(3));
        yield return ExpectRoom(transport.Port, 2, "battle");
        yield return WaitFor(() =>
            NetworkServer.spawned.TryGetValue(owner.PlayerId, out var ownerIdentity) &&
            ownerIdentity.GetComponent<BattleNetworkPlayer>() != null &&
            NetworkServer.spawned.TryGetValue(member.PlayerId, out var memberIdentity) &&
            memberIdentity.GetComponent<BattleNetworkPlayer>() != null);
        Assert.That(NetworkServer.spawned[owner.PlayerId].GetComponent<BattleNetworkPlayer>().AircraftId, Is.EqualTo(2));
        Assert.That(NetworkServer.spawned[member.PlayerId].GetComponent<BattleNetworkPlayer>().AircraftId, Is.EqualTo(3));

        owner.Disconnect();
        yield return WaitFor(() => member.State.IsRoomOwner && member.State.PlayerCount == 1);
        var battle = UnityEngine.Object.FindObjectOfType<NetworkBattleMatch>();
        // 结束战斗的测试前置条件，不通过客户端修改血量或胜负。
        typeof(NetworkBattleMatch).GetMethod("FinishRound", BindingFlags.NonPublic | BindingFlags.Instance)
            .Invoke(battle, null);
        member.Send(new SessionRequestMessage { Action = SessionAction.ReturnToLobby });
        yield return Pump(.15f);
        Assert.That(battle.Phase, Is.EqualTo(NetworkRoundPhase.Finished));
        Assert.That(SceneManager.GetActiveScene().name, Is.EqualTo("NetworkPatrol"));
        yield return WaitFor(() => SceneManager.GetActiveScene().name == SceneNavigation.LobbyScene &&
            !NetworkServer.isLoadingScene && NetworkServer.connections.Count == 1 &&
            member.State.ReadyCount == 0 && !member.State.CanStartMatch);
        Assert.That(member.State.IsRoomOwner, Is.True);
        yield return WaitFor(() => NetworkServer.spawned.TryGetValue(member.PlayerId, out var identity) &&
            identity.GetComponent<LobbyNetworkPlayer>() != null);
        Assert.That(NetworkServer.spawned[member.PlayerId].GetComponent<LobbyNetworkPlayer>().AircraftId, Is.EqualTo(3));
        member.Disconnect();
        yield return WaitFor(() => NetworkServer.connections.Count == 0);
        Assert.That(NetworkServer.active, Is.True);
        yield return ExpectRoom(transport.Port, 0, "lobby");

        var replacement = Connect(transport.Port);
        yield return WaitFor(() => replacement.State.IsRoomOwner && replacement.State.PlayerCount == 1);
        Assert.That(replacement.State.ReadyCount, Is.Zero);

        // 新的一批成员能打完自由对战并自动返回同一个大厅。
        var teammate = Connect(transport.Port);
        yield return WaitFor(() => replacement.State.PlayerCount == 2);
        foreach (var connection in NetworkServer.connections.Values)
        {
            manager.SetLobbyReady(connection, connection.identity.GetComponent<LobbyNetworkPlayer>(), true);
        }
        yield return WaitFor(() => replacement.State.CanStartMatch);
        replacement.Send(new SessionRequestMessage { Action = SessionAction.StartVersus });
        yield return WaitFor(() => SceneManager.GetActiveScene().name == "NetworkBattle" &&
            UnityEngine.Object.FindObjectOfType<NetworkBattleMatch>() != null &&
            UnityEngine.Object.FindObjectOfType<NetworkBattleMatch>().Phase == NetworkRoundPhase.Fighting);
        var duel = UnityEngine.Object.FindObjectOfType<NetworkBattleMatch>();
        yield return WaitFor(() => NetworkServer.spawned.TryGetValue(teammate.PlayerId, out var identity) &&
            identity.GetComponent<BattleNetworkPlayer>() != null);
        int losingSeat = NetworkServer.spawned[teammate.PlayerId].GetComponent<BattleNetworkPlayer>().Seat;
        duel.Forfeit(losingSeat);
        yield return WaitFor(() => duel.Phase == NetworkRoundPhase.Finished);
        yield return WaitFor(() => SceneManager.GetActiveScene().name == SceneNavigation.LobbyScene &&
            !NetworkServer.isLoadingScene && replacement.State.PlayerCount == 2 && teammate.State.PlayerCount == 2 &&
            replacement.State.ReadyCount == 0 && teammate.State.ReadyCount == 0 &&
            NetworkServer.spawned.TryGetValue(replacement.PlayerId, out var first) &&
            first.GetComponent<LobbyNetworkPlayer>() != null &&
            NetworkServer.spawned.TryGetValue(teammate.PlayerId, out var second) &&
            second.GetComponent<LobbyNetworkPlayer>() != null);

        // 同一批成员可以再开一局，全员退出后独立服继续等待。
        foreach (var connection in NetworkServer.connections.Values)
        {
            manager.SetLobbyReady(connection, connection.identity.GetComponent<LobbyNetworkPlayer>(), true);
        }
        yield return WaitFor(() => replacement.State.CanStartMatch);
        replacement.Send(new SessionRequestMessage { Action = SessionAction.StartVersus });
        yield return WaitFor(() => SceneManager.GetActiveScene().name == "NetworkBattle" &&
            UnityEngine.Object.FindObjectOfType<NetworkBattleMatch>()?.Phase == NetworkRoundPhase.Fighting);
        replacement.Disconnect();
        teammate.Disconnect();
        yield return WaitFor(() => SceneManager.GetActiveScene().name == SceneNavigation.LobbyScene &&
            !NetworkServer.isLoadingScene && NetworkServer.connections.Count == 0);
        Assert.That(NetworkServer.active, Is.True);
    }

    [UnityTest]
    public IEnumerator OnlyDuelPilotSeesMatchingOpponentDarkened()
    {
        yield return SceneManager.LoadSceneAsync(SceneNavigation.LobbyScenePath);
        manager = UnityEngine.Object.FindObjectOfType<DogfightNetworkManager>();
        var transport = (KcpTransport)manager.transport;
        using (var socket = new System.Net.Sockets.UdpClient(0))
        {
            transport.Port = (ushort)((System.Net.IPEndPoint)socket.Client.LocalEndPoint).Port;
        }
        manager.StartHost();
        var peer = Connect(transport.Port);
        var other = Connect(transport.Port);
        yield return WaitFor(() => peer.State.PlayerCount == 3 && other.State.PlayerCount == 3);
        var pilot = NetworkClient.localPlayer.GetComponent<LobbyNetworkPlayer>();
        var lobby = NetworkServer.spawned[peer.PlayerId].GetComponent<LobbyNetworkPlayer>();
        var different = NetworkServer.spawned[other.PlayerId].GetComponent<LobbyNetworkPlayer>();
        pilot.RequestAircraft(1);
        peer.SelectAircraft(lobby, 1);
        other.SelectAircraft(different, 0);
        yield return WaitFor(() => pilot.AircraftId == 1 && lobby.AircraftId == 1 && different.AircraftId == 0);
        foreach (var connection in NetworkServer.connections.Values)
        {
            manager.SetLobbyReady(connection, connection.identity.GetComponent<LobbyNetworkPlayer>(), true);
        }
        yield return WaitFor(manager.CanStartMatch);
        manager.StartMatch();
        yield return WaitFor(() => NetworkClient.spawned.TryGetValue(peer.PlayerId, out var identity) &&
            identity.GetComponent<BattleNetworkPlayer>() != null &&
            NetworkClient.spawned.TryGetValue(other.PlayerId, out var otherIdentity) &&
            otherIdentity.GetComponent<BattleNetworkPlayer>() != null &&
            UnityEngine.Object.FindObjectOfType<NetworkBattleMatch>()?.Phase == NetworkRoundPhase.Fighting);
        yield return null;
        var remote = NetworkClient.spawned[peer.PlayerId].GetComponent<BattleNetworkPlayer>();
        var otherPlane = NetworkClient.spawned[other.PlayerId].GetComponent<BattleNetworkPlayer>();
        var local = NetworkClient.localPlayer.GetComponent<BattleNetworkPlayer>();
        var art = remote.transform.Find("Art").GetComponent<SpriteRenderer>();
        var original = remote.GetComponent<SpriteRenderer>().color;
        var sprite = art.sprite;
        Assert.That(remote.AircraftId, Is.EqualTo(1));
        Assert.That(sprite, Is.Not.Null);
        Assert.That(local.transform.Find("Art").GetComponent<SpriteRenderer>().color,
            Is.EqualTo(local.GetComponent<SpriteRenderer>().color));
        Assert.That(otherPlane.transform.Find("Art").GetComponent<SpriteRenderer>().color,
            Is.EqualTo(otherPlane.GetComponent<SpriteRenderer>().color));
        Assert.That(art.color.grayscale, Is.LessThan(original.grayscale));
        Assert.That(art.color.a, Is.EqualTo(original.a));

        // 同一架金翼只切换观看身份，避免把换机或重生误当成颜色恢复。
        var role = typeof(DogfightNetworkManager).GetMethod("SetAdmissionRole",
            BindingFlags.Instance | BindingFlags.NonPublic);
        role.Invoke(manager, new object[] { false, true });
        yield return null;
        Assert.That(art.sprite, Is.SameAs(sprite));
        Assert.That(art.color, Is.EqualTo(original));
        role.Invoke(manager, new object[] { false, false });
        yield return null;
        Assert.That(art.color, Is.Not.EqualTo(original));
    }

    [UnityTest]
    public IEnumerator EliminatedCoopPlayerWatchesSurvivingTeammatesUntilResults()
    {
        yield return SceneManager.LoadSceneAsync(SceneNavigation.LobbyScenePath);
        manager = UnityEngine.Object.FindObjectOfType<DogfightNetworkManager>();
        var transport = (KcpTransport)manager.transport;
        using (var socket = new System.Net.Sockets.UdpClient(0))
        {
            transport.Port = (ushort)((System.Net.IPEndPoint)socket.Client.LocalEndPoint).Port;
        }
        manager.StartHost();
        var one = Connect(transport.Port);
        var two = Connect(transport.Port);
        yield return WaitFor(() => one.State.PlayerCount == 3 && two.State.PlayerCount == 3);
        foreach (var connection in NetworkServer.connections.Values)
        {
            manager.SetLobbyReady(connection, connection.identity.GetComponent<LobbyNetworkPlayer>(), true);
        }
        yield return WaitFor(manager.CanStartMatch);
        manager.StartCoop();
        NetworkBattleMatch match = null;
        BattleNetworkPlayer local = null;
        yield return WaitFor(() =>
        {
            match = UnityEngine.Object.FindObjectOfType<NetworkBattleMatch>();
            local = NetworkClient.localPlayer != null
                ? NetworkClient.localPlayer.GetComponent<BattleNetworkPlayer>() : null;
            return match != null && match.Phase == NetworkRoundPhase.Fighting && local != null &&
                NetworkClient.spawned.TryGetValue(one.PlayerId, out var first) &&
                first.GetComponent<BattleNetworkPlayer>() != null &&
                NetworkClient.spawned.TryGetValue(two.PlayerId, out var second) &&
                second.GetComponent<BattleNetworkPlayer>() != null;
        });

        const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
        var camera = Camera.main.GetComponent("CameraFollow");
        var target = camera.GetType().GetField("target", fields);
        var renderTarget = typeof(BattleNetworkPlayer).GetProperty("RenderTarget", fields);
        Assert.That(target.GetValue(camera), Is.SameAs(renderTarget.GetValue(local)));
        var teammates = new[]
        {
            NetworkClient.spawned[one.PlayerId].GetComponent<BattleNetworkPlayer>(),
            NetworkClient.spawned[two.PlayerId].GetComponent<BattleNetworkPlayer>()
        };
        var round = (AirCombatRound)typeof(NetworkBattleMatch).GetField("round", fields).GetValue(match);
        object patrolView = typeof(NetworkBattleMatch).GetField("patrolView", fields).GetValue(match);
        object spectatorCamera = patrolView.GetType().GetField("spectatorCamera", fields).GetValue(patrolView);
        var observe = spectatorCamera.GetType().GetMethod("Present");
        var observed = spectatorCamera.GetType().GetProperty("Target");

        round.Forfeit(local.Seat);
        yield return WaitFor(() => local.Health == 0 && observed.GetValue(spectatorCamera) != null);
        Assert.That(match.Phase, Is.EqualTo(NetworkRoundPhase.Fighting));
        var firstWatched = (BattleNetworkPlayer)observed.GetValue(spectatorCamera);
        Assert.That(teammates, Does.Contain(firstWatched));
        Assert.That(target.GetValue(camera), Is.SameAs(renderTarget.GetValue(firstWatched)));
        var secondWatched = teammates[0] == firstWatched ? teammates[1] : teammates[0];
        // 模拟客户端先收到飞机、稍后才拿到对局对象的顺序。
        typeof(BattleNetworkPlayer).GetField("match", fields).SetValue(firstWatched, null);
        yield return null;
        var watchedArt = firstWatched.transform.Find("Art").GetComponent<SpriteRenderer>();
        var originalColor = firstWatched.GetComponent<SpriteRenderer>().color;
        Assert.That(watchedArt.color, Is.EqualTo(originalColor), "等待对局对象期间也应保留原色");
        // 让下一轮 Update 重新绑定对局，LateUpdate 再按合作模式刷新队友标记。
        yield return null;
        Assert.That(watchedArt.color, Is.EqualTo(originalColor));
        Assert.That(firstWatched.transform.Find("AllyMarker").GetComponent<SpriteRenderer>().enabled, Is.True);
        Assert.That(observe.Invoke(spectatorCamera, new object[] { local, true, 1 }), Is.SameAs(secondWatched));
        Assert.That(observe.Invoke(spectatorCamera, new object[] { local, true, -1 }), Is.SameAs(firstWatched));

        round.Forfeit(firstWatched.Seat);
        yield return WaitFor(() => ReferenceEquals(observed.GetValue(spectatorCamera), secondWatched));
        Assert.That(target.GetValue(camera), Is.SameAs(renderTarget.GetValue(secondWatched)));
        round.Forfeit(secondWatched.Seat);
        yield return WaitFor(() => match.Phase == NetworkRoundPhase.Finished && target.GetValue(camera) == null);
        yield return WaitFor(() => GameObject.Find("Return to lobby notice") != null);
        Assert.That(GameObject.Find("Panel actions"), Is.Null);
    }

    [UnityTest]
    public IEnumerator RoomChatUsesServerIdentityAndRejectsInvalidOrFrequentMessages()
    {
        yield return SceneManager.LoadSceneAsync(SceneNavigation.LobbyScenePath);
        manager = UnityEngine.Object.FindObjectOfType<DogfightNetworkManager>();
        var transport = (KcpTransport)manager.transport;
        using (var socket = new System.Net.Sockets.UdpClient(0))
        {
            transport.Port = (ushort)((System.Net.IPEndPoint)socket.Client.LocalEndPoint).Port;
        }
        manager.StartHost();
        var first = Connect(transport.Port);
        yield return WaitFor(() => first.State.PlayerCount == 2);
        yield return WaitFor(() => NetworkClient.spawned.TryGetValue(first.PlayerId, out var remote) &&
            remote.GetComponent<LobbyNetworkPlayer>() != null);
        var practiceAircraft = NetworkClient.spawned[first.PlayerId].GetComponent<LobbyNetworkPlayer>();
        Vector3 parked = practiceAircraft.transform.position;
        first.SetLobbyInput(practiceAircraft, -1f, dash: true, fire: true);
        yield return WaitFor(() => practiceAircraft.GetComponentInChildren<LineRenderer>().enabled);
        yield return WaitFor(() => Array.Exists(practiceAircraft.GetComponentsInChildren<LineRenderer>(),
            line => line.enabled && line.name.StartsWith("Cannon round")));
        Assert.That(Vector3.Distance(practiceAircraft.transform.position, parked), Is.GreaterThan(.05f));
        first.SetLobbyInput(practiceAircraft, 1f, dash: true, brake: true);
        yield return WaitFor(() => !practiceAircraft.GetComponentInChildren<LineRenderer>().enabled);
        Vector3 stopped = practiceAircraft.transform.position;
        yield return Pump(.25f);
        Assert.That(Vector3.Distance(practiceAircraft.transform.position, stopped), Is.LessThan(.01f));
        var second = Connect(transport.Port);
        var unseated = Connect(transport.Port, join: false);
        yield return WaitFor(() => second.State.PlayerCount == 3 && unseated.Connected);

        first.Send(new RoomChatRequest { Text = "  河谷集合  " });
        first.Send(new RoomChatRequest { Text = "发送太快" });
        second.Send(new RoomChatRequest { Text = new string('长', 121) });
        unseated.Send(new RoomChatRequest { Text = "未入房" });
        yield return WaitFor(() => first.Chat.Count > 0 && second.Chat.Count > 0);
        yield return Pump(.2f);
        Assert.That(first.Chat, Has.Count.EqualTo(1));
        Assert.That(second.Chat, Has.Count.EqualTo(1));
        Assert.That(unseated.Chat, Is.Empty);
        Assert.That(first.Chat[0].IsLocalSender, Is.True);
        Assert.That(second.Chat[0].IsLocalSender, Is.False);
        Assert.That(second.Chat[0].SenderNumber, Is.EqualTo(2));
        Assert.That(second.Chat[0].Text, Is.EqualTo("河谷集合"));

        var chat = manager.GetComponentInChildren<DogfightThreatAI.UI.RoomChatView>();
        var preview = GameObject.Find("Chat preview line 1").GetComponent<Text>();
        Assert.That(preview.text, Is.EqualTo("队员 2 · 河谷集合"));
        Assert.That(preview.raycastTarget, Is.False);
        Assert.That(chat.BlocksGameplay, Is.False);
        var open = GameObject.Find("Open room chat").GetComponent<Button>();
        open.onClick.Invoke();
        var field = GameObject.Find("Chat message input").GetComponent<InputField>();
        Assert.That(chat.BlocksGameplay, Is.True);
        Assert.That(preview.gameObject.activeInHierarchy, Is.False);
        Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(field.gameObject));
        Assert.That(GameObject.Find("Chat messages").GetComponent<Text>().text, Does.Contain("队员 2 · 河谷集合"));
        yield return null;
        field.text = "收到";
        GameObject.Find("Send room message").GetComponent<Button>().onClick.Invoke();
        yield return WaitFor(() => first.Chat.Count == 2 && second.Chat.Count == 2);
        Assert.That(first.Chat[1].SenderNumber, Is.EqualTo(1));
        Assert.That(first.Chat[1].Text, Is.EqualTo("收到"));
        yield return WaitFor(() => !chat.BlocksGameplay);
        Assert.That(GameObject.Find("Chat panel"), Is.Null);
        Assert.That(preview.text, Is.EqualTo("你 · 收到"));
        Assert.That(preview.gameObject.activeInHierarchy, Is.True);

        unseated.Disconnect();
        yield return WaitFor(() => NetworkServer.connections.Count == 3);
        foreach (var connection in NetworkServer.connections.Values)
        {
            manager.SetLobbyReady(connection, connection.identity.GetComponent<LobbyNetworkPlayer>(), true);
        }
        yield return WaitFor(manager.CanStartMatch);
        manager.StartCoop();
        yield return WaitFor(() => SceneManager.GetActiveScene().name == "NetworkPatrol" &&
            UnityEngine.Object.FindObjectOfType<NetworkBattleMatch>()?.Phase == NetworkRoundPhase.Fighting);
        Assert.That(manager.GetComponentInChildren<DogfightThreatAI.UI.RoomChatView>(), Is.SameAs(chat));
        yield return Pump(.8f);
        first.Send(new RoomChatRequest { Text = "开始清剿" });
        yield return WaitFor(() => second.Chat.Count == 3);
        Assert.That(second.Chat[2].SenderNumber, Is.EqualTo(2));
        Assert.That(second.Chat[2].Text, Is.EqualTo("开始清剿"));
        yield return WaitFor(() => preview.text == "队员 2 · 开始清剿" && preview.gameObject.activeInHierarchy);
        yield return WaitFor(() => !preview.gameObject.activeInHierarchy);
    }

    private RemotePeer Connect(ushort port, bool join = true)
    {
        var peer = new RemotePeer(port, join);
        peers.Add(peer);
        return peer;
    }

    private IEnumerator ExpectRoom(ushort port, int players, string stage)
    {
        // The room snapshot is published at the end of the Unity frame.
        yield return null;
        using (var http = new HttpClient(new HttpClientHandler { UseProxy = false }))
        {
            http.Timeout = TimeSpan.FromSeconds(5);
            var request = http.GetStringAsync($"http://127.0.0.1:{port}/rooms");
            yield return WaitFor(() => request.IsCompleted);
            Assert.That(request.IsFaulted, Is.False, request.Exception?.ToString());
            StringAssert.Contains("\"id\":\"100001\"", request.Result);
            StringAssert.Contains($"\"players\":{players}", request.Result);
            StringAssert.Contains($"\"capacity\":{manager.maxConnections}", request.Result);
            StringAssert.Contains($"\"stage\":\"{stage}\"", request.Result);
        }
    }

    private IEnumerator WaitFor(Func<bool> condition)
    {
        float deadline = Time.realtimeSinceStartup + 20f;
        while (!condition())
        {
            Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline), "UDP 联机流程超时");
            TickPeers();
            yield return null;
        }
    }

    private IEnumerator Pump(float seconds)
    {
        float until = Time.realtimeSinceStartup + seconds;
        while (Time.realtimeSinceStartup < until)
        {
            TickPeers();
            yield return null;
        }
    }

    private void TickPeers()
    {
        foreach (var peer in peers)
        {
            peer.Tick();
        }
    }

    [UnityTearDown]
    public IEnumerator Cleanup()
    {
        foreach (var peer in peers)
        {
            peer.Disconnect();
        }
        peers.Clear();
        if (manager != null && NetworkServer.active)
        {
            if (NetworkClient.active)
            {
                manager.StopHost();
            }
            else
            {
                manager.StopServer();
            }
        }
#if UNITY_EDITOR
        UnityEditor.SessionState.EraseBool(DogfightNetworkManager.EditorLobbyPreviewKey);
#endif
        yield return null;
    }

    private sealed class RemotePeer
    {
        private readonly KcpClient client;
        private readonly Unbatcher incoming = new Unbatcher();
        private readonly bool join;
        private bool spawnPending;
        private bool stopped;
        private string joinedScene;
        public SessionStateMessage State { get; private set; }
        public uint PlayerId { get; private set; }
        public bool Connected => client.connected;
        public List<RoomChatMessage> Chat { get; } = new List<RoomChatMessage>();

        public RemotePeer(ushort port, bool join)
        {
            this.join = join;
            client = new KcpClient(() => spawnPending = true, Receive, () => { },
                (code, message) => Assert.Fail($"KCP {code}: {message}"), new KcpConfig());
            client.Connect("127.0.0.1", port);
        }

        public void Send<T>(T message) where T : struct, NetworkMessage
        {
            using (var writer = NetworkWriterPool.Get())
            using (var batch = NetworkWriterPool.Get())
            {
                NetworkMessages.Pack(message, writer);
                var batcher = new Batcher(1200);
                batcher.AddMessage(writer.ToArraySegment(), NetworkTime.time);
                while (batcher.GetBatch(batch))
                {
                    client.Send(batch.ToArraySegment(), KcpChannel.Reliable);
                    batch.Reset();
                }
            }
        }

        public void SelectAircraft(LobbyNetworkPlayer player, byte id)
        {
            using (var payload = NetworkWriterPool.Get())
            {
                payload.WriteByte(id);
                Send(new CommandMessage
                {
                    netId = PlayerId,
                    componentIndex = player.ComponentIndex,
                    functionHash = "System.Void LobbyNetworkPlayer::CmdSelectAircraft(System.Byte)".GetStableHashCode16(),
                    payload = payload.ToArraySegment()
                });
            }
        }

        public void SetLobbyInput(LobbyNetworkPlayer player, float throttle, bool dash = false,
            bool brake = false, bool fire = false)
        {
            using (var payload = NetworkWriterPool.Get())
            {
                payload.WriteFloat(throttle);
                payload.WriteFloat(0f);
                payload.WriteBool(dash);
                payload.WriteBool(false);
                payload.WriteBool(brake);
                payload.WriteBool(fire);
                Send(new CommandMessage
                {
                    netId = PlayerId,
                    componentIndex = player.ComponentIndex,
                    functionHash = "System.Void LobbyNetworkPlayer::CmdSetInput(System.Single,System.Single,System.Boolean,System.Boolean,System.Boolean,System.Boolean)"
                        .GetStableHashCode16(),
                    payload = payload.ToArraySegment()
                });
            }
        }

        private void Receive(ArraySegment<byte> data, KcpChannel channel)
        {
            Assert.That(incoming.AddBatch(data), Is.True);
            while (incoming.GetNextMessage(out var message, out _))
            {
                using (var reader = NetworkReaderPool.Get(message))
                {
                    Assert.That(NetworkMessages.UnpackId(reader, out ushort id), Is.True);
                    if (id == NetworkMessages.GetId<SessionStateMessage>())
                    {
                        State = reader.Read<SessionStateMessage>();
                    }
                    else if (id == NetworkMessages.GetId<RoomChatMessage>())
                    {
                        Chat.Add(reader.Read<RoomChatMessage>());
                    }
                    else if (id == NetworkMessages.GetId<SpawnMessage>())
                    {
                        var spawn = reader.Read<SpawnMessage>();
                        if (spawn.isLocalPlayer)
                        {
                            PlayerId = spawn.netId;
                        }
                    }
                    else if (id == NetworkMessages.GetId<SceneMessage>())
                    {
                        var scene = reader.Read<SceneMessage>();
                        // 首次连接也会收到当前场景通知，不能重复 AddPlayer。
                        string target = System.IO.Path.GetFileNameWithoutExtension(scene.sceneName);
                        if (target != joinedScene)
                        {
                            spawnPending = true;
                        }
                    }
                }
            }
        }

        public void Tick()
        {
            if (stopped)
            {
                return;
            }
            client.TickIncoming();
            if (join && spawnPending && client.connected && !NetworkServer.isLoadingScene)
            {
                spawnPending = false;
                joinedScene = SceneManager.GetActiveScene().name;
                Send(new ReadyMessage());
                Send(new AddPlayerMessage());
            }
            client.TickOutgoing();
        }

        public void Disconnect()
        {
            if (!stopped)
            {
                client.Disconnect();
                incoming.Clear();
                stopped = true;
            }
        }
    }
}
