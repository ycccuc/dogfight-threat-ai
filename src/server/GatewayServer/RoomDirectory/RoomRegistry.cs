using System.Security.Cryptography;
using System.Text;
using DogfightThreatAI.Core.Session;

internal sealed record BattleRoute(int BattlePort, int GatewayPort);
internal sealed record BattleStatus(int Players, int Capacity, string Stage, int Spectators, Guid InstanceId = default);
internal sealed record RoomListing(string Id, string Name, int Players, int Capacity, string Stage, bool Locked,
    int Spectators, int SpectatorCapacity);
internal sealed record RoomRoute(string Id, int Port, string Ticket);
internal sealed record AdmittedGuest(Guid GuestId, bool Reconnect, bool Spectator);

internal sealed class RoomRegistry
{
    private readonly TimeProvider clock;
    private readonly Dictionary<int, Slot> slotsByPort;
    public IEnumerable<int> BattlePorts => slotsByPort.Keys;
    private static readonly TimeSpan TicketLifetime = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan GuestLifetime = TimeSpan.FromHours(2);
    private const int MaxGuests = 2048;
    private static readonly TimeSpan EmptyGrace = TimeSpan.FromSeconds(5);
    private readonly object gate = new();
    private readonly Slot[] slots;

    public RoomRegistry(BattleRoute[] routes, TimeProvider clock)
    {
        if (routes.Length == 0 || routes.Any(route => route.BattlePort is < 1024 or > 65535 ||
                route.GatewayPort is < 1024 or > 65535) ||
            routes.Select(route => route.BattlePort).Distinct().Count() != routes.Length ||
            routes.Select(route => route.GatewayPort).Distinct().Count() != routes.Length)
        {
            throw new ArgumentException("BattleRoutes must contain unique, valid battle and gateway ports.", nameof(routes));
        }
        this.clock = clock;
        slots = routes.Select(route => new Slot(route.BattlePort, route.GatewayPort)).ToArray();
        slotsByPort = slots.ToDictionary(slot => slot.BattlePort);
    }

    private readonly Dictionary<string, Ticket> tickets = new(StringComparer.Ordinal);
    private readonly Dictionary<string, GuestSession> guests = new(StringComparer.Ordinal);

    private sealed class Slot(int battlePort, int gatewayPort)
    {
        public int BattlePort { get; } = battlePort;
        public int GatewayPort { get; } = gatewayPort;
        public BattleStatus? Status { get; set; }
        public Guid LastInstanceId { get; set; }
        public Room? Room { get; set; }
    }

    private sealed class Room(string id, string name, byte[] salt, byte[] passwordHash, DateTimeOffset expires,
        bool allowSpectators)
    {
        public string Id { get; } = id;
        public string Name { get; } = name;
        public byte[] Salt { get; } = salt;
        public byte[] PasswordHash { get; } = passwordHash;
        public DateTimeOffset KeepUntil { get; set; } = expires;
        public Queue<DateTimeOffset> Admitted { get; } = new();
        public Queue<DateTimeOffset> AdmittedSpectators { get; } = new();
        public bool AllowSpectators { get; } = allowSpectators;
        public HashSet<Guid> Guests { get; } = new();
        public bool Opened { get; set; }
    }

    private sealed record GuestSession(Guid Id, DateTimeOffset Expires);
    private sealed record Ticket(Slot Slot, GuestSession Guest, DateTimeOffset Expires, bool Reconnect, bool Spectator);

    public string? OpenGuest()
    {
        lock (gate)
        {
            var now = clock.GetUtcNow();
            foreach (string token in guests.Where(pair => pair.Value.Expires <= now).Select(pair => pair.Key).ToArray())
            {
                guests.Remove(token);
            }
            if (guests.Count >= MaxGuests)
            {
                return null;
            }
            string tokenValue = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            guests.Add(tokenValue, new GuestSession(Guid.NewGuid(), now + GuestLifetime));
            return tokenValue;
        }
    }

    public RoomListing[] List()
    {
        lock (gate)
        {
            Sweep(clock.GetUtcNow());
            return slots.Where(slot => slot.Room?.Opened == true && slot.Status is { Players: > 0 })
                .Select(slot => new RoomListing(slot.Room!.Id, slot.Room.Name, slot.Status!.Players,
                    slot.Status.Capacity, slot.Status.Stage, slot.Room.PasswordHash.Length != 0,
                    slot.Status.Spectators, slot.Room.AllowSpectators ? RoomAdmissionProtocol.SpectatorCapacity : 0)).ToArray();
        }
    }

    public (RoomRoute? Route, string Error) Create(string name, string password, string? guestToken,
        bool allowSpectators)
    {
        GuestSession? guest;
        lock (gate)
        {
            guest = FindGuest(guestToken, clock.GetUtcNow());
        }
        if (guest == null)
        {
            return (null, "session_required");
        }
        byte[] salt = password.Length == 0 ? [] : RandomNumberGenerator.GetBytes(16);
        byte[] hash = password.Length == 0 ? [] : Hash(password, salt);
        lock (gate)
        {
            var now = clock.GetUtcNow();
            if (guest.Expires <= now)
            {
                return (null, "session_required");
            }
            Sweep(now);
            Slot? slot = slots.FirstOrDefault(slot => slot.Room == null &&
                slot.Status is { Stage: "lobby", Players: 0, Capacity: > 0 });
            if (slot == null)
            {
                return (null, "no_battle_slot");
            }

            string id;
            do
            {
                id = RandomNumberGenerator.GetInt32(100000, 1000000).ToString();
            }
            while (slots.Any(slot => slot.Room?.Id == id));
            slot.Room = new Room(id, name, salt, hash, now + TicketLifetime + EmptyGrace, allowSpectators);
            return (Issue(slot, guest, now), "");
        }
    }

    public (RoomRoute? Route, string Error) Join(string id, string password, string? guestToken, bool spectator)
    {
        Room room;
        Slot slot;
        GuestSession? guest;
        lock (gate)
        {
            var now = clock.GetUtcNow();
            guest = FindGuest(guestToken, now);
            if (guest == null)
            {
                return (null, "session_required");
            }
            Sweep(now);
            var candidate = slots.FirstOrDefault(slot => slot.Room?.Id == id && slot.Room.Opened);
            if (candidate == null)
            {
                return (null, "room_not_found");
            }
            slot = candidate;
            room = slot.Room!;
        }

        if (room.PasswordHash.Length != 0 &&
            !CryptographicOperations.FixedTimeEquals(room.PasswordHash, Hash(password, room.Salt)))
        {
            return (null, "wrong_password");
        }

        lock (gate)
        {
            var now = clock.GetUtcNow();
            if (guest.Expires <= now)
            {
                return (null, "session_required");
            }
            Sweep(now);
            if (slot.Room != room)
            {
                return (null, "room_not_found");
            }
            if (slot.Status == null)
            {
                return (null, "room_unavailable");
            }
            var status = slot.Status;
            if (spectator && !room.AllowSpectators)
            {
                return (null, "spectator_disabled");
            }
            int pending = tickets.Values.Count(ticket => ticket.Slot == slot && !ticket.Reconnect &&
                ticket.Spectator == spectator);
            if (spectator)
            {
                if (status.Stage == "loading" || status.Players == 0 ||
                    status.Spectators + room.AdmittedSpectators.Count + pending >= RoomAdmissionProtocol.SpectatorCapacity)
                {
                    return (null, "spectator_unavailable");
                }
            }
            else if (status.Stage != "lobby" || status.Players == 0 ||
                status.Players + room.Admitted.Count + pending >= status.Capacity)
            {
                return (null, "room_closed");
            }
            return (Issue(slot, guest, now, spectator: spectator), "");
        }
    }

    public (RoomRoute? Route, string Error) Reconnect(string id, string? guestToken)
    {
        lock (gate)
        {
            var now = clock.GetUtcNow();
            var guest = FindGuest(guestToken, now);
            if (guest == null)
            {
                return (null, "session_required");
            }
            Sweep(now);
            var slot = slots.FirstOrDefault(slot => slot.Room?.Id == id && slot.Room.Guests.Contains(guest.Id));
            if (slot == null)
            {
                return (null, "room_not_found");
            }
            if (slot.Status == null)
            {
                return (null, "room_unavailable");
            }
            return (Issue(slot, guest, now, reconnect: true), "");
        }
    }

    public AdmittedGuest? Admit(int port, Guid instanceId, string? token, string? guestToken)
    {
        lock (gate)
        {
            var now = clock.GetUtcNow();
            Sweep(now);
            var guest = FindGuest(guestToken, now);
            if (token == null || !tickets.TryGetValue(token, out var ticket) ||
                guest == null || !ReferenceEquals(ticket.Guest, guest) ||
                ticket.Slot.BattlePort != port || ticket.Slot.Room == null ||
                ticket.Slot.Status is not BattleStatus status || status.InstanceId != instanceId)
            {
                return null;
            }
            var room = ticket.Slot.Room;
            if (ticket.Spectator && (!room.AllowSpectators || status.Stage == "loading" || status.Players == 0 ||
                status.Spectators >= RoomAdmissionProtocol.SpectatorCapacity))
            {
                return null;
            }
            if (!ticket.Spectator && !ticket.Reconnect && (status.Stage != "lobby" || status.Players >= status.Capacity ||
                (room.Opened && status.Players == 0)))
            {
                return null;
            }
            tickets.Remove(token);
            if (ticket.Spectator)
            {
                room.AdmittedSpectators.Enqueue(now + EmptyGrace);
            }
            else if (!ticket.Reconnect)
            {
                room.Admitted.Enqueue(now + EmptyGrace);
                room.Guests.Add(guest.Id);
            }
            return new AdmittedGuest(guest.Id, ticket.Reconnect, ticket.Spectator);
        }
    }

    public void Update(int port, BattleStatus? status)
    {
        lock (gate)
        {
            Slot slot = slotsByPort[port];
            int previousPlayers = slot.Status?.Players ?? 0;
            int previousSpectators = slot.Status?.Spectators ?? 0;
            if (status != null)
            {
                if (slot.LastInstanceId != Guid.Empty && slot.LastInstanceId != status.InstanceId)
                {
                    ReleaseRoom(slot);
                }
                slot.LastInstanceId = status.InstanceId;
            }
            slot.Status = status;
            if (slot.Room != null && status != null)
            {
                if (status.Players > 0)
                {
                    slot.Room.Opened = true;
                    slot.Room.KeepUntil = clock.GetUtcNow() + EmptyGrace;
                }
                for (int i = previousPlayers; i < status.Players && slot.Room.Admitted.Count > 0; i++)
                {
                    slot.Room.Admitted.Dequeue();
                }
                for (int i = previousSpectators; i < status.Spectators && slot.Room.AdmittedSpectators.Count > 0; i++)
                {
                    slot.Room.AdmittedSpectators.Dequeue();
                }
            }
            Sweep(clock.GetUtcNow());
        }
    }

    private GuestSession? FindGuest(string? token, DateTimeOffset now) =>
        token?.Length == 64 && guests.TryGetValue(token, out var guest) && guest.Expires > now ? guest : null;

    private RoomRoute Issue(Slot slot, GuestSession guest, DateTimeOffset now, bool reconnect = false,
        bool spectator = false)
    {
        if (reconnect)
        {
            foreach (string previous in tickets.Where(pair => pair.Value.Reconnect && pair.Value.Slot == slot &&
                         ReferenceEquals(pair.Value.Guest, guest)).Select(pair => pair.Key).ToArray())
            {
                tickets.Remove(previous);
            }
        }
        string token = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        tickets.Add(token, new Ticket(slot, guest, now + TicketLifetime, reconnect, spectator));
        return new RoomRoute(slot.Room!.Id, slot.GatewayPort, token);
    }

    private void Sweep(DateTimeOffset now)
    {
        foreach (string token in tickets.Where(pair => pair.Value.Expires <= now || pair.Value.Guest.Expires <= now)
                     .Select(pair => pair.Key).ToArray())
        {
            tickets.Remove(token);
        }
        foreach (Slot slot in slots)
        {
            if (slot.Room is not Room room)
            {
                continue;
            }
            while (room.Admitted.TryPeek(out DateTimeOffset expires) && expires <= now)
            {
                room.Admitted.Dequeue();
            }
            while (room.AdmittedSpectators.TryPeek(out DateTimeOffset spectatorExpiry) && spectatorExpiry <= now)
            {
                room.AdmittedSpectators.Dequeue();
            }
            // 轮询中断只暂停入场。实例变化由 Update 撤销，只有确认空闲才可复用。
            if (slot.Status is { Players: 0, Stage: "lobby" } &&
                room.KeepUntil <= now && room.Admitted.Count == 0)
            {
                ReleaseRoom(slot);
            }
        }
    }

    private void ReleaseRoom(Slot slot)
    {
        foreach (string token in tickets.Where(pair => pair.Value.Slot == slot).Select(pair => pair.Key).ToArray())
        {
            tickets.Remove(token);
        }
        slot.Room = null;
    }

    private static byte[] Hash(string password, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, 120_000, HashAlgorithmName.SHA256, 32);
}
