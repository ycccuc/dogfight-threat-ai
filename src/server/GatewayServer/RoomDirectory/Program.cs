using System.Security.Cryptography;
using System.Text;
using System.Globalization;
using DogfightThreatAI.Core.Session;

string key = Environment.GetEnvironmentVariable("DOGFIGHT_ROOM_KEY")
    ?? throw new InvalidOperationException("Set DOGFIGHT_ROOM_KEY before starting the room directory.");
if (key.Length < 32)
{
    throw new InvalidOperationException("DOGFIGHT_ROOM_KEY must contain at least 32 characters.");
}

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls("http://0.0.0.0:7780");
builder.WebHost.ConfigureKestrel(options =>
{
    options.AddServerHeader = false;
    options.Limits.MaxRequestBodySize = 4096;
});
var routes = builder.Configuration.GetRequiredSection("BattleRoutes").Get<BattleRoute[]>()
    ?? throw new InvalidOperationException("BattleRoutes is empty.");
builder.Services.AddSingleton(new RoomRegistry(routes, TimeProvider.System));
builder.Services.AddHostedService<BattleStatusPoller>();
var app = builder.Build();

app.MapGet("/rooms", (RoomRegistry rooms) => Results.Ok(new
{
    managed = true,
    protocolVersion = RoomAdmissionProtocol.Version,
    rooms = rooms.List()
}));
app.MapPost("/sessions/guest", (HttpRequest http, RoomRegistry rooms) =>
{
    if (!Compatible(http)) return InvalidVersion();
    var guest = rooms.OpenGuest();
    return guest == null ? Error("guest_limit", 503) : Results.Ok(new { token = guest });
});
app.MapPost("/rooms", (HttpRequest http, CreateRequest request, RoomRegistry rooms) =>
{
    if (!Compatible(http)) return InvalidVersion();
    string name = request.Name?.Trim() ?? "";
    string password = request.Password ?? "";
    if (name.Length is < 1 or > 24 || name.Any(char.IsControl) ||
        password.Length > 32 || password.Any(char.IsControl) ||
        (password.Length > 0 && string.IsNullOrWhiteSpace(password)))
    {
        return Error("invalid_room", 400);
    }
    var (route, error) = rooms.Create(name, password, GuestToken(http), request.AllowSpectators);
    return RoomResult(route, error);
});
app.MapPost("/rooms/{id}/join", (HttpRequest http, string id, JoinRequest request, RoomRegistry rooms) =>
{
    if (!Compatible(http)) return InvalidVersion();
    if (request.Password?.Length > 32)
    {
        return Error("wrong_password", 403);
    }
    var (route, error) = rooms.Join(id, request.Password ?? "", GuestToken(http), request.Spectator);
    return RoomResult(route, error);
});
app.MapPost("/rooms/{id}/reconnect", (HttpRequest http, string id, RoomRegistry rooms) =>
{
    if (!Compatible(http)) return InvalidVersion();
    var (route, error) = rooms.Reconnect(id, GuestToken(http));
    return RoomResult(route, error);
});
app.MapPost("/admit", (HttpRequest http, AdmitRequest request, RoomRegistry rooms) =>
{
    if (!CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(http.Headers["X-Room-Key"].ToString()), Encoding.UTF8.GetBytes(key)))
    {
        return Results.StatusCode(403);
    }
    if (request.ProtocolVersion != RoomAdmissionProtocol.Version) return InvalidVersion();
    var guest = rooms.Admit(request.Port, request.InstanceId, request.Ticket, request.Guest);
    return guest != null ? Results.Ok(guest) : Results.StatusCode(403);
});

app.Run();

static IResult Error(string code, int status) => Results.Json(new { error = code }, statusCode: status);

static bool Compatible(HttpRequest http) =>
    http.Headers[RoomAdmissionProtocol.VersionHeader].ToString() ==
        RoomAdmissionProtocol.Version.ToString(CultureInfo.InvariantCulture);

static string GuestToken(HttpRequest http) => http.Headers[RoomAdmissionProtocol.GuestHeader].ToString();

static IResult InvalidVersion() => Results.Json(
    new { error = "protocol_mismatch", protocolVersion = RoomAdmissionProtocol.Version }, statusCode: 426);

static IResult RoomResult(RoomRoute? route, string error) => route != null ? Results.Ok(route) : error switch
{
    "session_required" => Error(error, 401),
    "wrong_password" => Error(error, 403),
    "room_not_found" => Error(error, 404),
    "room_unavailable" or "no_battle_slot" => Error(error, 503),
    _ => Error(error, 409)
};

sealed record CreateRequest(string? Name, string? Password, bool AllowSpectators);
sealed record JoinRequest(string? Password, bool Spectator);
sealed record AdmitRequest(int Port, Guid InstanceId, int ProtocolVersion, string? Ticket, string? Guest);
