using System;
using DogfightThreatAI.Core.Session;
using DogfightThreatAI.UI;
using Mirror;
using UnityEngine;

/// <summary>随 Mirror 客户端创建和销毁聊天视图。主机的服务端监听独立管理。</summary>
internal sealed class RoomChatChannel
{
    private RoomChatView chatView;
    private Func<bool> canSend;

    public bool BlocksInput => chatView != null && chatView.BlocksGameplay;

    public void StartClient(Transform parent, Func<bool> canSend)
    {
        this.canSend = canSend;
        NetworkClient.RegisterHandler<RoomChatMessage>(OnRoomChat, true);
        var chat = new GameObject("Room chat", typeof(RectTransform));
        chat.transform.SetParent(parent, false);
        chatView = chat.AddComponent<RoomChatView>();
        chatView.Build(RoomChatPolicy.CharacterLimit, canSend, SendRoomChat);
    }

    public void StopClient()
    {
        NetworkClient.UnregisterHandler<RoomChatMessage>();
        if (chatView != null)
        {
            chatView.gameObject.SetActive(false);
            UnityEngine.Object.Destroy(chatView.gameObject);
            chatView = null;
        }
    }

    private bool SendRoomChat(string message)
    {
        if (!canSend() || !RoomChatPolicy.TryNormalize(message, out string text))
        {
            return false;
        }
        NetworkClient.Send(new RoomChatRequest { Text = text });
        return true;
    }

    private void OnRoomChat(RoomChatMessage message)
    {
        if (chatView != null)
        {
            chatView.AddMessage(message.SenderNumber, message.IsLocalSender, message.Text, message.IsSpectator);
        }
    }
}

/// <summary>只给当前房间中已就绪的成员和观众转发消息。</summary>
internal sealed class RoomChatServer
{
    private readonly RoomSession room;
    private readonly Func<int, bool> isSpectator;
    private readonly Func<int, bool> isAttached;
    private readonly Func<bool> stopping;
    private readonly RoomChatPolicy policy = new RoomChatPolicy();

    public RoomChatServer(RoomSession room, Func<int, bool> isSpectator, Func<int, bool> isAttached, Func<bool> stopping)
    {
        this.room = room;
        this.isSpectator = isSpectator;
        this.isAttached = isAttached;
        this.stopping = stopping;
        NetworkServer.RegisterHandler<RoomChatRequest>(OnRoomChatRequest, true);
    }

    public void Stop() => NetworkServer.UnregisterHandler<RoomChatRequest>();
    public void Forget(int sender) => policy.Forget(sender);
    public void Reconnect(int previous, int current) => policy.Reconnect(previous, current);

    private void OnRoomChatRequest(NetworkConnectionToClient sender, RoomChatRequest request)
    {
        int id = sender.connectionId;
        bool watching = isSpectator(id);
        int senderNumber = 0;
        if (stopping() || NetworkServer.isLoadingScene || !sender.isReady ||
            (!watching && (sender.identity == null || !isAttached(id) ||
                !room.TryGetMemberNumber(id, out senderNumber))))
        {
            return;
        }
        if (!policy.TryAccept(id, request.Text, NetworkTime.time, out string text))
        {
            return;
        }
        foreach (var recipient in NetworkServer.connections.Values)
        {
            int recipientId = recipient.connectionId;
            if (recipient.isReady && (isSpectator(recipientId) ||
                (recipient.identity != null && room.Contains(recipientId) && isAttached(recipientId))))
            {
                recipient.Send(new RoomChatMessage
                {
                    SenderNumber = senderNumber, Text = text, IsLocalSender = recipient == sender,
                    IsSpectator = watching
                });
            }
        }
    }
}
