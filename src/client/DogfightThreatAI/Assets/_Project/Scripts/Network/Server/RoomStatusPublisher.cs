using System;
using System.Net.Sockets;
using DogfightThreatAI.Core.Session;
using UnityEngine;

/// <summary>管理独立房间的状态端口，只在对外展示的数据改变时重新序列化。</summary>
internal sealed class RoomStatusPublisher : IDisposable
{
    private readonly RoomListing listing;
    private readonly int processId;
    private RoomDirectoryEndpoint endpoint;

    public string InstanceId { get; } = Guid.NewGuid().ToString();

    public RoomStatusPublisher(string id, string name)
    {
        listing = new RoomListing { id = id, name = name };
        using (var process = System.Diagnostics.Process.GetCurrentProcess())
        {
            processId = process.Id;
        }
    }

    public void Start(int port)
    {
        try
        {
            endpoint = new RoomDirectoryEndpoint(port, Serialize());
        }
        catch (SocketException ex)
        {
            Debug.LogWarning($"房间列表状态端口 {port}/TCP 无法开启。{ex.Message}");
        }
    }

    public void Update(int players, int capacity, int spectators, string stage)
    {
        if (listing.players == players && listing.capacity == capacity &&
            listing.spectators == spectators && listing.stage == stage)
        {
            return;
        }
        listing.players = players;
        listing.capacity = capacity;
        listing.spectators = spectators;
        listing.stage = stage;
        endpoint?.Publish(Serialize());
    }

    private string Serialize()
    {
        return JsonUtility.ToJson(new RoomDirectorySnapshot
        {
            rooms = new[] { listing },
            protocolVersion = RoomAdmissionProtocol.Version,
            instanceId = InstanceId,
            processId = processId
        });
    }

    public void Dispose()
    {
        endpoint?.Dispose();
        endpoint = null;
    }
}
