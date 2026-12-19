using DogfightThreatAI.Core.Session;

internal sealed class BattleStatusPoller(RoomRegistry registry) : BackgroundService
{
    private readonly string battleHost = Environment.GetEnvironmentVariable("DOGFIGHT_BATTLE_HOST") ?? "127.0.0.1";
    private readonly HttpClient http = new(new HttpClientHandler { UseProxy = false })
    {
        Timeout = TimeSpan.FromSeconds(1),
        MaxResponseContentBufferSize = 4096
    };

    private sealed record StatusSnapshot(BattleStatus[] Rooms, Guid InstanceId, int ProtocolVersion);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        do
        {
            await Task.WhenAll(registry.BattlePorts
                .Select(port => Refresh(port, stoppingToken)));
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task Refresh(int port, CancellationToken cancellation)
    {
        BattleStatus? status = null;
        try
        {
            var snapshot = await http.GetFromJsonAsync<StatusSnapshot>($"http://{battleHost}:{port}/rooms", cancellation);
            if (snapshot?.Rooms?.Length == 1 && snapshot.InstanceId != Guid.Empty &&
                snapshot.ProtocolVersion == RoomAdmissionProtocol.Version && snapshot.Rooms[0] != null)
            {
                status = snapshot.Rooms[0] with { InstanceId = snapshot.InstanceId };
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException)
        {
            // An unreachable slot cannot be assigned or joined.
        }
        registry.Update(port, status);
    }

    public override void Dispose()
    {
        http.Dispose();
        base.Dispose();
    }
}

