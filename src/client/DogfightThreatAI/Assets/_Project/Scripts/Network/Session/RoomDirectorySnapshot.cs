using System;

[Serializable]
internal sealed class RoomDirectorySnapshot
{
    public RoomListing[] rooms;
    public bool managed;
    public int protocolVersion;
    public string instanceId;
    public int processId;
}

[Serializable]
internal sealed class RoomListing
{
    public string id;
    public string name;
    public int players;
    public int capacity;
    public string stage;
    public bool locked;
    public int spectators;
    public int spectatorCapacity;

    public bool CanJoin => stage == "lobby" && players < capacity;
    public bool CanWatch => players > 0 && (stage == "lobby" || stage == "battle") &&
        spectators < spectatorCapacity;
}
