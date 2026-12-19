using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Globalization;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DogfightThreatAI.Core.Session;
using DogfightThreatAI.UI;
using Mirror;
using UnityEngine;

public sealed class LobbyConnectionPanel : MonoBehaviour
{
    private const int GatewayPort = 7777;
    private const string LocalAddress = "127.0.0.1";
    private static readonly HttpClient RoomDirectory = new HttpClient(
        new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false })
    {
        Timeout = TimeSpan.FromSeconds(5),
        MaxResponseContentBufferSize = 16384
    };
    private static Uri guestOrigin;
    private static string guestToken;
    private static (Uri Directory, string RoomId, string Guest)? queuedReconnect;

    [SerializeField] private RoomBrowserView browser;
    [SerializeField, Min(1f)] private float refreshIntervalSeconds = 3f;

    private readonly Dictionary<string, RoomBrowserRowView> rows =
        new Dictionary<string, RoomBrowserRowView>(StringComparer.Ordinal);
    private RoomListing[] listings = Array.Empty<RoomListing>();
    private RoomListing selected;
    private CancellationTokenSource lookup;
    private CancellationTokenSource poll;
    private float nextRefresh;
    private string lastRoomList;
    private string gatewayAddress = LocalAddress;
    private Uri directoryAddress = new Uri("http://127.0.0.1:7777");
    private bool managedRooms;
    private string listStatus;
    private bool waitingForConnection;
    private bool wasVisible;

    [Serializable]
    private sealed class RoomInput
    {
        public string name;
        public string password;
        public bool allowSpectators;
        public bool spectator;
    }

    [Serializable]
    private sealed class Route
    {
        public string id;
        public int port;
        public string ticket;
    }

    [Serializable]
    private sealed class GuestResponse { public string token; }

    [Serializable]
    private sealed class ProtocolResponse { public int protocolVersion; }

    private bool CanAct => NetworkManager.singleton != null &&
        !NetworkServer.active && !NetworkClient.active && lookup == null;

    private void Start()
    {
        if (browser == null)
        {
            Debug.LogError("请绑定房间列表预制体。", this);
            enabled = false;
            return;
        }

        browser.Bind(RenderRooms, RefreshRooms, () => JoinSelected(false), () => JoinSelected(true),
            ApplyAddress, ConnectDirect, StartHost, CreateRoom);
    }

    private void Update()
    {
        bool watching = NetworkClient.isConnected &&
            NetworkManager.singleton is DogfightNetworkManager manager && manager.IsSpectating;
        bool visible = NetworkClient.localPlayer == null && !NetworkServer.active && !watching;
        if (browser.gameObject.activeSelf != visible)
        {
            browser.gameObject.SetActive(visible);
        }

        if (waitingForConnection && (!visible || !NetworkClient.active))
        {
            waitingForConnection = false;
            browser.SetStatus(visible ? "连接失败，请刷新房间列表后重试。" : string.Empty);
        }

        if (visible && !wasVisible)
        {
            if (queuedReconnect.HasValue)
            {
                var request = queuedReconnect.Value;
                queuedReconnect = null;
                directoryAddress = request.Directory;
                gatewayAddress = request.Directory.Host;
                SendRoomRequest("/rooms/" + Uri.EscapeDataString(request.RoomId) + "/reconnect",
                    new RoomInput(), request.Guest);
            }
            else
            {
                RefreshRooms();
            }
        }
        else if (visible && managedRooms && CanAct && !waitingForConnection && browser.IsBrowsing &&
            poll == null && Time.unscaledTime >= nextRefresh)
        {
            QueryRooms(null, background: true);
        }
        wasVisible = visible;
        browser.SetActions(CanAct, selected != null && selected.CanJoin,
            managedRooms && selected != null && selected.CanWatch, managedRooms);
    }

    private void RefreshRooms()
    {
        QueryRooms(null);
    }

    internal static void QueueReconnect(Uri directory, string roomId, string guest) =>
        queuedReconnect = (directory, roomId, guest);

    private void JoinSelected(bool watching)
    {
        RoomListing room = selected;
        if (!CanAct || room == null || (watching ? !managedRooms || !room.CanWatch : !room.CanJoin))
        {
            return;
        }
        if (!managedRooms)
        {
            QueryRooms(room.id);
        }
        else if (room.locked)
        {
            browser.AskRoomPassword(watching, password => JoinRoom(room.id, password, watching));
        }
        else
        {
            JoinRoom(room.id, string.Empty, watching);
        }
    }

    private void CreateRoom(string name, string password, bool allowSpectators)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            browser.SetStatus("请输入房间名称。");
            return;
        }
        SendRoomRequest("/rooms", new RoomInput { name = name, password = password, allowSpectators = allowSpectators });
    }

    private void JoinRoom(string id, string password, bool watching) =>
        SendRoomRequest("/rooms/" + Uri.EscapeDataString(id) + "/join",
            new RoomInput { password = password, spectator = watching });

    private async void SendRoomRequest(string path, RoomInput input, string reconnectGuest = null)
    {
        bool reconnect = reconnectGuest != null;
        if (!CanAct || (!managedRooms && !reconnect))
        {
            return;
        }
        poll?.Cancel();
        var request = new CancellationTokenSource();
        lookup = request;
        browser.SetStatus(reconnect ? "正在申请恢复原席位……" : "正在申请进入房间……");
        try
        {
            string json = JsonUtility.ToJson(input);
            using (var response = reconnect
                ? await PostManaged(path, json, reconnectGuest, request.Token)
                : await SendWithGuest(path, json, request.Token))
            {
                string body = await response.Content.ReadAsStringAsync();
                if (request.IsCancellationRequested)
                {
                    return;
                }
                if (!response.IsSuccessStatusCode)
                {
                    if (response.StatusCode == HttpStatusCode.Conflict || response.StatusCode == HttpStatusCode.NotFound)
                    {
                        nextRefresh = 0f;
                    }
                    browser.SetStatus(reconnect && response.StatusCode == HttpStatusCode.Unauthorized
                        ? "原游客会话已失效。请刷新房间列表，重新加入。"
                        : DescribeRoomError((int)response.StatusCode, body));
                    return;
                }
                Route route = JsonUtility.FromJson<Route>(body);
                if (route == null || route.port < 1 || route.port > ushort.MaxValue ||
                    route.ticket?.Length != 48 || string.IsNullOrEmpty(route.id) ||
                    !(NetworkManager.singleton is DogfightNetworkManager manager) ||
                    NetworkServer.active || NetworkClient.active)
                {
                    browser.SetStatus("无法使用网关返回的房间信息。");
                    return;
                }
                browser.CloseRoomForm();
                waitingForConnection = true;
                browser.SetStatus(reconnect ? "正在重连房间……" : "正在连接房间……");
                manager.ConnectRoom(new UriBuilder("kcp", gatewayAddress, route.port).Uri,
                    route.id, route.ticket, reconnectGuest ?? guestToken, directoryAddress, reconnect);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException || ex is HttpRequestException || ex is ArgumentException)
        {
            if (!request.IsCancellationRequested)
            {
                browser.SetStatus("房间请求失败，请检查网关后重试。");
            }
        }
        finally
        {
            lookup = null;
            request.Dispose();
        }
    }

    private async Task<HttpResponseMessage> SendWithGuest(string path, string body, CancellationToken token)
    {
        for (int attempt = 0; ; attempt++)
        {
            if (string.IsNullOrEmpty(guestToken) || guestOrigin != directoryAddress)
            {
                HttpResponseMessage login = await PostManaged("/sessions/guest", "{}", null, token);
                if (!login.IsSuccessStatusCode)
                {
                    return login;
                }
                using (login)
                {
                    string content = await login.Content.ReadAsStringAsync();
                    token.ThrowIfCancellationRequested();
                    var guest = JsonUtility.FromJson<GuestResponse>(content);
                    if (guest?.token?.Length != 64)
                    {
                        throw new ArgumentException("Invalid guest response");
                    }
                    guestOrigin = directoryAddress;
                    guestToken = guest.token;
                }
            }
            HttpResponseMessage response = await PostManaged(path, body, guestToken, token);
            if (response.StatusCode != HttpStatusCode.Unauthorized || attempt != 0)
            {
                return response;
            }
            response.Dispose();
            guestToken = null;
        }
    }

    private async Task<HttpResponseMessage> PostManaged(string path, string body, string guest, CancellationToken token)
    {
        using (var request = new HttpRequestMessage(HttpMethod.Post, new Uri(directoryAddress, path)))
        {
            request.Headers.Add(RoomAdmissionProtocol.VersionHeader,
                RoomAdmissionProtocol.Version.ToString(CultureInfo.InvariantCulture));
            if (guest != null)
            {
                request.Headers.Add(RoomAdmissionProtocol.GuestHeader, guest);
            }
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
            return await RoomDirectory.SendAsync(request, token);
        }
    }

    private static string DescribeRoomError(int status, string body)
    {
        if (status == 426)
        {
            return VersionNotice(JsonUtility.FromJson<ProtocolResponse>(body)?.protocolVersion ?? 0);
        }
        if (status == 401) return "游客会话已失效，请重试。";
        if (status == 403) return "房间密码错误，请重试。";
        if (status == 404) return "房间已关闭，请刷新列表。";
        if (status == 409 && body.Contains("spectator_disabled")) return "房主未开放旁观。";
        if (status == 409 && body.Contains("spectator_unavailable")) return "旁观席暂不可用，请刷新列表。";
        if (status == 409) return "房间已满或正在开战，请刷新列表。";
        if (status == 400) return "请检查房间名称和密码。";
        if (status == 429) return "操作过于频繁，请稍后再试。";
        if (status == 503 && body.Contains("no_battle_slot")) return "没有空闲战斗服，请稍后再建房。";
        if (status == 503 && body.Contains("room_unavailable")) return "该房间的战斗服暂不可用，请刷新房间列表。";
        return "房间服务暂不可用。";
    }

    private static string VersionNotice(int required) => required > 0
        ? $"联机版本不一致（本机协议 {RoomAdmissionProtocol.Version}，网关协议 {required}）。请更新客户端。"
        : "联机版本不一致。请使用与网关匹配的客户端。";

    private void ApplyAddress()
    {
        if (!CanAct)
        {
            return;
        }
        if (Uri.TryCreate(browser.Address, UriKind.Absolute, out Uri endpoint) &&
            (endpoint.Scheme == "http" || endpoint.Scheme == "https") &&
            endpoint.AbsolutePath == "/" && string.IsNullOrEmpty(endpoint.Query) &&
            string.IsNullOrEmpty(endpoint.Fragment) && string.IsNullOrEmpty(endpoint.UserInfo))
        {
            directoryAddress = endpoint;
            gatewayAddress = endpoint.Host;
        }
        else if (TryReadAddress(out string address))
        {
            gatewayAddress = address;
            directoryAddress = new UriBuilder("http", address, GatewayPort).Uri;
        }
        else
        {
            return;
        }
        RefreshRooms();
    }

    private void ConnectDirect()
    {
        if (CanAct && TryReadAddress(out string address))
        {
            NetworkManager manager = NetworkManager.singleton;
            manager.networkAddress = address;
            waitingForConnection = true;
            browser.SetStatus("正在直连服务器……");
            manager.StartClient();
        }
    }

    private void StartHost()
    {
        if (CanAct)
        {
            NetworkManager.singleton.StartHost();
        }
    }

    private bool TryReadAddress(out string address)
    {
        address = browser.Address;
        if (string.IsNullOrEmpty(address))
        {
            address = LocalAddress;
        }
        if (Uri.CheckHostName(address) != UriHostNameType.Unknown)
        {
            return true;
        }
        browser.SetStatus("请输入有效的 IP 或域名。");
        return false;
    }

    private async void QueryRooms(string joinId, bool background = false)
    {
        if (!CanAct)
        {
            return;
        }

        var request = new CancellationTokenSource();
        // 自动刷新不锁住按钮。主动操作优先，过期的响应不能覆盖新地址或进房状态。
        if (background)
        {
            poll = request;
        }
        else
        {
            poll?.Cancel();
            lookup = request;
            browser.SetStatus(joinId == null ? "正在刷新房间列表……" : "正在确认房间状态……");
        }
        string address = gatewayAddress;
        NetworkManager manager = NetworkManager.singleton;
        try
        {
            Uri endpoint = new Uri(directoryAddress, "/rooms");
            using (HttpResponseMessage response = await RoomDirectory.GetAsync(endpoint, request.Token))
            {
                if (request.IsCancellationRequested || (background && (!CanAct || !browser.IsBrowsing)))
                {
                    return;
                }
                if (response.StatusCode == HttpStatusCode.ServiceUnavailable)
                {
                    UpdateList(Array.Empty<RoomListing>(), "战斗服暂不可用。请启动多房间服务后刷新。");
                    return;
                }
                if (response.StatusCode == HttpStatusCode.BadGateway || response.StatusCode == HttpStatusCode.GatewayTimeout)
                {
                    UpdateList(Array.Empty<RoomListing>(), "网关已响应，房间目录暂不可用。");
                    return;
                }
                response.EnsureSuccessStatusCode();
                string json = await response.Content.ReadAsStringAsync();
                if (request.IsCancellationRequested ||
                    (background && (!CanAct || !browser.IsBrowsing || json == lastRoomList)))
                {
                    return;
                }

                RoomDirectorySnapshot snapshot = JsonUtility.FromJson<RoomDirectorySnapshot>(json);
                if (snapshot?.rooms == null)
                {
                    managedRooms = false;
                    UpdateList(Array.Empty<RoomListing>(), "网关返回的房间列表格式无效。");
                    return;
                }
                if (snapshot.managed && snapshot.protocolVersion != RoomAdmissionProtocol.Version)
                {
                    UpdateList(Array.Empty<RoomListing>(), VersionNotice(snapshot.protocolVersion));
                    return;
                }
                managedRooms = snapshot.managed;
                lastRoomList = json;
                UpdateList(snapshot.rooms, null);
                if (joinId != null && manager != null && NetworkManager.singleton == manager &&
                    !NetworkServer.active && !NetworkClient.active)
                {
                    RoomListing room = Array.Find(listings, entry => entry != null && entry.id == joinId);
                    if (room == null || !room.CanJoin)
                    {
                        browser.SetStatus("该房间暂不可加入，请选择其他房间。");
                        return;
                    }
                    waitingForConnection = true;
                    browser.SetStatus("正在连接房间……");
                    manager.StartClient(new UriBuilder("kcp", address, GatewayPort).Uri);
                }
            }
        }
        catch (OperationCanceledException)
        {
            if (!request.IsCancellationRequested)
            {
                UpdateList(Array.Empty<RoomListing>(), "查询超时。请检查多房间网关后刷新。");
            }
        }
        catch (HttpRequestException)
        {
            if (!request.IsCancellationRequested)
            {
                UpdateList(Array.Empty<RoomListing>(), "未连接房间服务。建房和旁观需启动多房间网关。");
            }
        }
        catch (ArgumentException)
        {
            if (!request.IsCancellationRequested)
            {
                UpdateList(Array.Empty<RoomListing>(), "网关返回的房间列表格式无效。");
            }
        }
        finally
        {
            if (background)
            {
                poll = null;
            }
            else
            {
                lookup = null;
            }
            if (!request.IsCancellationRequested)
            {
                nextRefresh = Time.unscaledTime + refreshIntervalSeconds;
            }
            request.Dispose();
        }
    }

    private void UpdateList(RoomListing[] rooms, string status)
    {
        listings = rooms;
        listStatus = status;
        if (status != null)
        {
            managedRooms = false;
        }
        RenderRooms();
        ShowListStatus();
    }

    private void RenderRooms()
    {
        string previousId = selected?.id;
        selected = null;
        rows.Clear();
        browser.ClearRows();
        string search = browser.Search;
        foreach (RoomListing room in listings)
        {
            if (room == null || string.IsNullOrEmpty(room.id) || string.IsNullOrEmpty(room.name) ||
                room.players < 0 || room.capacity < 1 || rows.ContainsKey(room.id) ||
                (room.id.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0 &&
                 room.name.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0))
            {
                continue;
            }
            string stage = (room.locked ? "密·" : "") + GetStageLabel(room);
            if (managedRooms)
            {
                stage += "\n" + DescribeWatch(room).Label;
            }
            rows.Add(room.id, browser.AddRow(room.id, room.name, $"{room.players}/{room.capacity}", stage,
                () => SelectRoom(room)));
            if (selected == null || room.id == previousId)
            {
                selected = room;
            }
        }

        if (selected != null)
        {
            rows[selected.id].SetSelected(true);
        }
        if (lookup == null && !waitingForConnection)
        {
            ShowListStatus();
        }
    }

    private void ShowListStatus()
    {
        if (listStatus != null)
        {
            browser.SetStatus(listStatus);
        }
        else if (!managedRooms)
        {
            browser.SetStatus("当前为固定房间入口。建房和旁观需多房间网关。");
        }
        else if (rows.Count == 0)
        {
            browser.SetStatus(browser.Search.Length == 0 ? "多房间网关已连接，暂无房间。" : "未找到匹配的房间。");
        }
        else
        {
            browser.SetStatus(DescribeWatch(selected).Hint);
        }
    }

    private void SelectRoom(RoomListing room)
    {
        if (selected != null)
        {
            rows[selected.id].SetSelected(false);
        }
        selected = room;
        rows[room.id].SetSelected(true);
        if (CanAct) ShowListStatus();
    }

    internal static (string Label, string Hint) DescribeWatch(RoomListing room)
    {
        if (room.spectatorCapacity <= 0) return ("旁观关闭", "房主未开放旁观，需在创建房间时开启。");
        if (room.spectators >= room.spectatorCapacity) return ("旁观已满", "旁观席已满，请等待空位。");
        if (!room.CanWatch) return ("旁观暂停", "房间切换中，请稍候。");
        return ("可旁观", "点击「旁观」进入，对局中按 Q / E 切换视角。");
    }

    private static string GetStageLabel(RoomListing room)
    {
        switch (room.stage)
        {
            case "lobby":
                return room.CanJoin ? "等待加入" : "已满员";
            case "battle":
                return "对局中";
            default:
                return "切换中";
        }
    }

    private void OnDisable()
    {
        lookup?.Cancel();
        poll?.Cancel();
        wasVisible = false;
    }
}
