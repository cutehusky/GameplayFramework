using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Service.GameServerModule.Services;
using StackExchange.Redis;

namespace Service.MatchmakingModule.Services;

public static class MatchmakingRegistration
{
    public static IServiceCollection AddRedisMatchmakingQueue(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<IConnectionMultiplexer>(_ =>
        {
            var options = ConfigurationOptions.Parse(configuration.GetConnectionString("Redis")
                ?? throw new InvalidOperationException("ConnectionStrings:Redis is required."));
            options.AbortOnConnectFail = false;
            return ConnectionMultiplexer.Connect(options);
        });
        services.AddSingleton(sp => sp.GetRequiredService<IConnectionMultiplexer>().GetDatabase());
        services.AddSingleton<IMatchmakingStore, RedisMatchmakingStore>();
        services.AddSingleton<GameServerHeartbeatStore>();
        return services;
    }
}
