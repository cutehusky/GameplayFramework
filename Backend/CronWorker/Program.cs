using CronWorker;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Service;
using Service.GameServerModule.Services;
using Service.MatchmakingModule.Policies;
using Service.MatchmakingModule.Services;
using StackExchange.Redis;

var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory
});

var options = builder.Configuration.GetSection("Matchmaking").Get<MatchmakingServiceOptions>()
    ?? new MatchmakingServiceOptions();
options.Validate();

builder.Services.AddSingleton(options);
var timeoutOptions = builder.Configuration.GetSection(TimeoutOptions.SectionName).Get<TimeoutOptions>()
    ?? new TimeoutOptions();
timeoutOptions.Validate();
builder.Services.AddSingleton(timeoutOptions);
builder.Services.AddSingleton<NpgsqlDataSource>(_ =>
{
    var dataSource = new NpgsqlDataSourceBuilder(builder.Configuration.GetConnectionString("Postgres")
        ?? throw new InvalidOperationException("ConnectionStrings:Postgres is required."));
    dataSource.EnableDynamicJson();
    return dataSource.Build();
});
builder.Services.AddDbContext<AppDbContext>((services, settings) =>
    settings.UseNpgsql(services.GetRequiredService<NpgsqlDataSource>()));
builder.Services.AddSingleton<IConnectionMultiplexer>(_ =>
{
    var redis = ConfigurationOptions.Parse(builder.Configuration.GetConnectionString("Redis")
        ?? throw new InvalidOperationException("ConnectionStrings:Redis is required."));
    redis.AbortOnConnectFail = false;
    return ConnectionMultiplexer.Connect(redis);
});
builder.Services.AddSingleton(sp => sp.GetRequiredService<IConnectionMultiplexer>().GetDatabase());
builder.Services.AddSingleton<IMatchmakingStore, RedisMatchmakingStore>();
builder.Services.AddSingleton<GameServerHeartbeatStore>();
builder.Services.AddSingleton<IQueueSelector, DefaultQueueSelector>();
builder.Services.AddSingleton<IMatchmaking, RandomMatchmaking>();
// Scoped like in the APIs (it uses AppDbContext); MatchmakingScanner creates a scope per tick.
builder.Services.AddScoped<MatchmakingService>();
builder.Services.AddScoped<IServerAllocator, DockerServerAllocator>();
builder.Services.AddScoped<GameServerManager>();
builder.Services.AddScoped<MatchStartService>();
builder.Services.TryAddSingleton<IMatchStartPolicy, MinimumPlayersMatchStartPolicy>();
builder.Services.AddScoped<MatchLifecycleService>();
builder.Services.AddHostedService<MatchmakingScanner>();
builder.Services.AddHostedService<MatchStartWorker>();
builder.Services.AddHostedService<MatchCleanupWorker>();
builder.Services.AddHostedService<MatchCompleteDeadlineWorker>();
builder.Services.AddHostedService<GameServerStaleCleanupWorker>();
builder.Services.AddHostedService<GameServerOrphanCleanupWorker>();

await builder.Build().RunAsync();
