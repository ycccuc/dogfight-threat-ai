using Microsoft.Extensions.Configuration;
using NUnit.Framework;

public sealed class RoomRegistryTests
{
    private sealed class ManualClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private readonly BattleRoute route = new(8107, 9107);
    private readonly BattleStatus empty = new(0, 4, "lobby", 0, Guid.NewGuid());
    private ManualClock clock = null!;
    private RoomRegistry rooms = null!;
    private RoomRoute room = null!;
    private string guest = null!;

    [SetUp]
    public void OpenRoom()
    {
        clock = new ManualClock();
        rooms = new RoomRegistry(new[] { route }, clock);
        rooms.Update(route.BattlePort, empty);
        guest = rooms.OpenGuest()!;
        room = rooms.Create("test", "", guest, true).Route!;
        Assert.That(room.Port, Is.EqualTo(route.GatewayPort));
        Assert.That(rooms.Admit(route.BattlePort, empty.InstanceId, room.Ticket, guest), Is.Not.Null);
        rooms.Update(route.BattlePort, empty with { Players = 1 });
    }

    [Test]
    public void BattleAllowsOneSpectatorEvenWhenPlayerEntryIsClosed()
    {
        string viewer = rooms.OpenGuest()!;
        var battle = empty with { Stage = "battle", Players = 2 };
        rooms.Update(route.BattlePort, battle with { Stage = "loading" });
        Assert.That(rooms.Join(room.Id, "", viewer, true).Error, Is.EqualTo("spectator_unavailable"));
        rooms.Update(route.BattlePort, battle);
        Assert.That(rooms.List().Single().SpectatorCapacity, Is.EqualTo(1));
        Assert.That(rooms.Join(room.Id, "", viewer, false).Error, Is.EqualTo("room_closed"));
        var ticket = rooms.Join(room.Id, "", viewer, true).Route!;
        string other = rooms.OpenGuest()!;
        Assert.That(rooms.Join(room.Id, "", other, true).Error, Is.EqualTo("spectator_unavailable"));
        Assert.That(rooms.Admit(route.BattlePort, battle.InstanceId, ticket.Ticket, viewer)?.Spectator, Is.True);
        rooms.Update(route.BattlePort, battle with { Spectators = 1 });
        Assert.That(rooms.Join(room.Id, "", other, true).Error, Is.EqualTo("spectator_unavailable"));
        rooms.Update(route.BattlePort, battle);
        Assert.That(rooms.Join(room.Id, "", other, true).Route, Is.Not.Null);
    }

    [Test]
    public void ClosedSpectatorOptionIsAdvertisedAndEnforced()
    {
        var fresh = empty with { InstanceId = Guid.NewGuid() };
        rooms.Update(route.BattlePort, fresh);
        var closed = rooms.Create("closed", "", guest, false).Route!;
        Assert.That(rooms.Admit(route.BattlePort, fresh.InstanceId, closed.Ticket, guest), Is.Not.Null);
        rooms.Update(route.BattlePort, fresh with { Players = 1 });
        Assert.That(rooms.List().Single().SpectatorCapacity, Is.Zero);
        Assert.That(rooms.Join(closed.Id, "", rooms.OpenGuest(), true).Error, Is.EqualTo("spectator_disabled"));
    }

    [Test]
    public void MissingPollsHideRoomButSameInstanceCanResume()
    {
        rooms.Update(route.BattlePort, null);
        clock.Now += TimeSpan.FromSeconds(10);
        Assert.That(rooms.List(), Is.Empty);
        Assert.That(rooms.Reconnect(room.Id, guest).Error, Is.EqualTo("room_unavailable"));
        rooms.Update(route.BattlePort, empty with { Players = 1 });
        Assert.That(rooms.List().Single().Id, Is.EqualTo(room.Id));
        Assert.That(rooms.Reconnect(room.Id, guest).Route, Is.Not.Null);
    }

    [Test]
    public void RestartInvalidatesRoomAndOutstandingTickets()
    {
        var ticket = rooms.Reconnect(room.Id, guest).Route!;
        var restarted = empty with { InstanceId = Guid.NewGuid() };
        rooms.Update(route.BattlePort, null);
        rooms.Update(route.BattlePort, restarted);
        Assert.That(rooms.Admit(route.BattlePort, restarted.InstanceId, ticket.Ticket, guest), Is.Null);
        Assert.That(rooms.Reconnect(room.Id, guest).Route, Is.Null);
        Assert.That(rooms.Create("next", "", guest, false).Route, Is.Not.Null);
    }

    [Test]
    public void ConfirmedEmptyLobbyReleasesSlotAfterGrace()
    {
        rooms.Update(route.BattlePort, empty);
        Assert.That(rooms.Create("next", "", guest, false).Route, Is.Null);
        clock.Now += TimeSpan.FromMinutes(1);
        Assert.That(rooms.Create("next", "", guest, false).Route, Is.Not.Null);
    }

    [Test]
    public void PublishedRoutesMatchGatewayAndContainerPorts()
    {
        var directory = TestContext.CurrentContext.TestDirectory;
        var config = new ConfigurationBuilder().SetBasePath(directory).AddJsonFile("appsettings.json").Build();
        var routes = config.GetRequiredSection("BattleRoutes").Get<BattleRoute[]>()!;
        var registry = new RoomRegistry(routes, clock);
        string nginx = File.ReadAllText(Path.Combine(directory, "nginx.rooms.conf"));
        string compose = File.ReadAllText(Path.Combine(directory, "compose.rooms.yaml"));
        foreach (var pair in routes)
        {
            Assert.That(registry.BattlePorts, Does.Contain(pair.BattlePort));
            Assert.That(nginx, Does.Match($@"listen\s+{pair.GatewayPort}\s+udp\b[^}}]*host\.docker\.internal:{pair.BattlePort};"));
            Assert.That(compose, Does.Contain($":{pair.GatewayPort}:{pair.GatewayPort}/udp"));
        }
    }

    [Test]
    public void DuplicateOrEmptyRoutesAreRejected()
    {
        Assert.Throws<ArgumentException>(() => new RoomRegistry(Array.Empty<BattleRoute>(), clock));
        Assert.Throws<ArgumentException>(() => new RoomRegistry(new[] { route, route with { GatewayPort = 9108 } }, clock));
        Assert.Throws<ArgumentException>(() => new RoomRegistry(new[] { route, route with { BattlePort = 8108 } }, clock));
    }
}
