using Backend.Shared;
using GrcpAPI.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddGrpc(options => options.Interceptors.Add<ServiceExceptionInterceptor>());
builder.AddGameplayServices();
builder.AddGoTrueAuthentication();

var app = builder.Build();
await app.PrepareGameplayAsync();

app.UseAuthentication();
app.UseAuthorization();

// Same API surface as RestfulAPI: players and matchmaking need a GoTrue token ([Authorize]);
// game server callbacks authenticate with the match's server key instead.
app.MapGrpcService<JwksService>();
app.MapGrpcService<PlayersService>();
app.MapGrpcService<MatchmakingGrpcService>();
app.MapGrpcService<GameServerMatchesService>();
app.MapGet("/",
    () =>
        "Communication with gRPC endpoints must be made through a gRPC client. To learn how to create a client, visit: https://go.microsoft.com/fwlink/?linkid=2086909");

app.Run();
