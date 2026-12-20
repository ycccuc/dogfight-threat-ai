using System;
using System.Collections;
using System.Collections.Generic;
using System.Net.Http;
using System.Net;
using System.Text;
using Mirror;
using DogfightThreatAI.Core.Session;
using DogfightThreatAI.UI.Menu;
using UnityEngine;

public sealed class RoomAdmissionAuthenticator : NetworkAuthenticator
{
    public struct TicketMessage : NetworkMessage
    {
        public int ProtocolVersion;
        public string Ticket;
        public string Guest;
    }
    public struct AcceptedMessage : NetworkMessage
    {
        public bool WaitForScene;
        public bool Spectator;
    }
    public struct RejectedMessage : NetworkMessage { public bool VersionMismatch; }

    [Serializable]
    private sealed class AdmissionRequest
    {
        public int port;
        public string ticket;
        public string instanceId;
        public int protocolVersion;
        public string guest;
    }

    [Serializable]
    private sealed class AdmittedGuest
    {
        public string guestId;
        public bool reconnect;
        public bool spectator;
    }

    internal sealed class Admission
    {
        public Guid GuestId { get; }
        public bool Reconnect { get; }
        public bool Spectator { get; }

        public Admission(Guid guestId, bool reconnect, bool spectator)
        {
            GuestId = guestId;
            Reconnect = reconnect;
            Spectator = spectator;
        }
    }

    private static readonly HttpClient VerifyClient = new HttpClient(
        new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(3)
    };
    private readonly HashSet<NetworkConnectionToClient> verifying = new HashSet<NetworkConnectionToClient>();
    private int serverPort;
    private string serverKey;
    private string serverInstance;
    private string clientTicket;
    private string clientGuest;
    private bool reconnecting;

    internal void ConfigureServer(int port, string key)
    {
        serverPort = port;
        serverKey = key;
    }

    internal void ConfigureClient(string ticket, string guest, bool reconnect)
    {
        clientTicket = ticket;
        clientGuest = guest;
        reconnecting = reconnect;
    }

    internal void SetServerInstance(string instanceId)
    {
        serverInstance = instanceId;
    }

    public override void OnStartServer() =>
        NetworkServer.RegisterHandler<TicketMessage>(VerifyTicket, false);

    public override void OnStopServer()
    {
        NetworkServer.UnregisterHandler<TicketMessage>();
        StopAllCoroutines();
        verifying.Clear();
    }

    public override void OnStartClient()
    {
        NetworkClient.RegisterHandler<AcceptedMessage>(message =>
        {
            if (NetworkManager.singleton is DogfightNetworkManager manager)
            {
                manager.SetAdmissionRole(message.WaitForScene, message.Spectator);
            }
            ClientAccept();
        }, false);
        NetworkClient.RegisterHandler<RejectedMessage>(ShowRejection, false);
    }

    public override void OnStopClient()
    {
        clientTicket = null;
        clientGuest = null;
        reconnecting = false;
        NetworkClient.UnregisterHandler<AcceptedMessage>();
        NetworkClient.UnregisterHandler<RejectedMessage>();
    }

    public override void OnClientAuthenticate() =>
        NetworkClient.Send(new TicketMessage
        {
            ProtocolVersion = RoomAdmissionProtocol.Version, Ticket = clientTicket, Guest = clientGuest
        });

    private void ShowRejection(RejectedMessage rejection)
    {
        MainMenuController.NotifyNetworkIssue(
            rejection.VersionMismatch ? "联机版本不一致" : reconnecting ? "无法重连" : "入场验证失败",
            rejection.VersionMismatch ? "请使用与战斗服相同版本的客户端。"
                : reconnecting ? "原席位已过期、仍在连接中，或房间已结束。请返回联机大厅。"
                : "入场凭证无效或已过期。请重新进入联机大厅获取入场资格。");
        ClientReject();
    }

    public override void OnServerAuthenticate(NetworkConnectionToClient conn) =>
        StartCoroutine(ExpireHandshake(conn));

    private IEnumerator ExpireHandshake(NetworkConnectionToClient conn)
    {
        yield return new WaitForSecondsRealtime(7);
        if (IsPending(conn))
        {
            ServerReject(conn);
        }
    }

    private async void VerifyTicket(NetworkConnectionToClient conn, TicketMessage message)
    {
        if (!IsPending(conn) || !verifying.Add(conn))
        {
            return;
        }
        bool versionMismatch = message.ProtocolVersion != RoomAdmissionProtocol.Version;
        Admission admission = null;
        try
        {
            if (!versionMismatch && message.Ticket?.Length == 48 && message.Guest?.Length == 64)
            {
                using (var request = new HttpRequestMessage(HttpMethod.Post, "http://127.0.0.1:7780/admit"))
                {
                    request.Headers.Add("X-Room-Key", serverKey);
                    string json = JsonUtility.ToJson(new AdmissionRequest
                    {
                        port = serverPort,
                        ticket = message.Ticket,
                        instanceId = serverInstance,
                        protocolVersion = message.ProtocolVersion,
                        guest = message.Guest
                    });
                    request.Content = new StringContent(json, Encoding.UTF8, "application/json");
                    using (var result = await VerifyClient.SendAsync(request))
                    {
                        if (result.StatusCode == HttpStatusCode.OK)
                        {
                            string body = await result.Content.ReadAsStringAsync();
                            var guest = JsonUtility.FromJson<AdmittedGuest>(body);
                            if (Guid.TryParse(guest?.guestId, out Guid id) && id != Guid.Empty)
                            {
                                admission = new Admission(id, guest.reconnect, guest.spectator);
                            }
                        }
                        versionMismatch = (int)result.StatusCode == 426;
                    }
                }
            }
        }
        catch (HttpRequestException) { }
        catch (OperationCanceledException) { }
        catch (ArgumentException) { }
        if (!IsPending(conn))
        {
            verifying.Remove(conn);
            return;
        }
        if (admission != null && NetworkManager.singleton is DogfightNetworkManager manager &&
            manager.CanAdmit(conn, admission))
        {
            verifying.Remove(conn);
            conn.authenticationData = admission;
            conn.Send(new AcceptedMessage
            {
                WaitForScene = !string.IsNullOrEmpty(NetworkManager.networkSceneName) &&
                    NetworkManager.networkSceneName != manager.offlineScene,
                Spectator = admission.Spectator
            });
            ServerAccept(conn);
        }
        else
        {
            conn.Send(new RejectedMessage { VersionMismatch = versionMismatch });
            StartCoroutine(RejectAfterResponse(conn));
        }
    }

    private IEnumerator RejectAfterResponse(NetworkConnectionToClient conn)
    {
        yield return new WaitForSecondsRealtime(.25f);
        verifying.Remove(conn);
        if (IsPending(conn))
        {
            ServerReject(conn);
        }
    }

    private static bool IsPending(NetworkConnectionToClient conn) =>
        !conn.isAuthenticated && NetworkServer.connections.TryGetValue(conn.connectionId, out var current) &&
        ReferenceEquals(conn, current);
}
