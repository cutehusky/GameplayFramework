using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using Service.ChatModule.Policies;
using Service.ChatModule.Services;
using Service.GameServerModule.Services;
using Service.MatchmakingModule.Policies;
using Service.MatchmakingModule.Services;
using Service.PlayerModule.Policies;
using Service.PlayerModule.Repositories;
using Service.PlayerModule.Services;
using Service.Shared;
using Service.SocialModule.Policies;
using Service.SocialModule.Services;
using StackExchange.Redis;

namespace Service.Hosting;

// Host setup shared by the player-facing APIs (RestfulAPI and GrcpAPI), so both expose the same services,
// options and authentication.
public static class GameplayHostSetup
{
    public static WebApplicationBuilder AddGameplayServices(this WebApplicationBuilder builder)
    {
        var services = builder.Services;
        var configuration = builder.Configuration;

        services.AddSingleton<JwkService>();
        var timeoutOptions = configuration.GetSection(TimeoutOptions.SectionName).Get<TimeoutOptions>()
            ?? new TimeoutOptions();
        timeoutOptions.Validate();
        services.AddSingleton(timeoutOptions);
        services.AddSingleton<ConnectionTokenService>();
        var matchmakingOptions = configuration.GetSection("Matchmaking").Get<MatchmakingServiceOptions>()
            ?? new MatchmakingServiceOptions();
        matchmakingOptions.Validate();
        services.AddSingleton(matchmakingOptions);

        services.AddSingleton<NpgsqlDataSource>(_ =>
        {
            var dataSource = new NpgsqlDataSourceBuilder(configuration.GetConnectionString("Postgres")
                ?? throw new InvalidOperationException("ConnectionStrings:Postgres is required."));
            dataSource.EnableDynamicJson();
            return dataSource.Build();
        });
        services.AddDbContext<AppDbContext>((provider, options) =>
            options.UseNpgsql(provider.GetRequiredService<NpgsqlDataSource>()));
        services.AddSingleton<IConnectionMultiplexer>(_ =>
        {
            var redis = ConfigurationOptions.Parse(configuration.GetConnectionString("Redis")
                ?? throw new InvalidOperationException("ConnectionStrings:Redis is required."));
            redis.AbortOnConnectFail = false;
            return ConnectionMultiplexer.Connect(redis);
        });
        services.AddSingleton(sp => sp.GetRequiredService<IConnectionMultiplexer>().GetDatabase());
        services.AddSingleton<IMatchmakingStore, RedisMatchmakingStore>();
        services.AddSingleton<GameServerHeartbeatStore>();
        services.TryAddScoped<IQueueSelector, DefaultQueueSelector>();
        services.TryAddSingleton<IMatchmaking, RandomMatchmaking>();
        services.TryAddSingleton<IMatchStartPolicy, MinimumPlayersMatchStartPolicy>();
        services.TryAddScoped<IServerAllocator, DockerServerAllocator>();
        services.AddScoped<GameServerManager>();
        services.AddScoped<MatchmakingService>();
        services.AddScoped<MatchLifecycleService>();
        services.AddScoped<IPlayerRepository, PlayerRepository>();
        var appearanceOptions = configuration.GetSection(DefaultPlayerAppearanceOptions.SectionName)
            .Get<DefaultPlayerAppearanceOptions>() ?? new DefaultPlayerAppearanceOptions();
        appearanceOptions.Validate();
        services.AddSingleton(appearanceOptions);
        services.TryAddSingleton<IUserProfilePolicy, DefaultUserProfilePolicy>();
        services.AddScoped<PlayerService>();
        services.AddSingleton<FriendMembershipCache>();
        var friendOptions = configuration.GetSection(DefaultFriendPolicyOptions.SectionName)
            .Get<DefaultFriendPolicyOptions>() ?? new DefaultFriendPolicyOptions();
        friendOptions.Validate();
        services.AddSingleton(friendOptions);
        services.TryAddScoped<IFriendPolicy, DefaultFriendPolicy>();
        services.AddScoped<FriendService>();
        var groupOptions = configuration.GetSection(DefaultGroupPolicyOptions.SectionName).Get<DefaultGroupPolicyOptions>()
            ?? new DefaultGroupPolicyOptions();
        groupOptions.Validate();
        services.AddSingleton(groupOptions);
        // Replace before calling AddGameplayServices (or register your own IGroupPolicy first) for custom limits.
        services.TryAddScoped<IGroupPolicy, DefaultGroupPolicy>();
        services.AddScoped<GroupService>();
        services.TryAddSingleton<IChatPolicy, DefaultChatPolicy>();
        services.AddSingleton<ChatRoomMembershipCache>();
        services.AddScoped<ChatRoomCounterCache>();
        services.AddSingleton(sp => new ChatRecentMessageCache(sp.GetRequiredService<IDatabase>(),
            sp.GetRequiredService<ILogger<ChatRecentMessageCache>>(),
            configuration.GetValue("Chat:RecentMessageLimit", Paging.MaxLimit)));
        var reactionOptions = configuration.GetSection("Chat:ReactionCache").Get<ChatReactionCacheOptions>()
            ?? new ChatReactionCacheOptions();
        reactionOptions.Validate();
        services.AddSingleton(reactionOptions);
        services.AddSingleton<ChatReactionCache>();
        services.AddScoped<ChatService>();
        return builder;
    }

    // Player authentication with GoTrue access tokens (JWKS from Auth:JwksUrl).
    public static WebApplicationBuilder AddGoTrueAuthentication(this WebApplicationBuilder builder)
    {
        builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
        {
            var auth = builder.Configuration.GetSection("Auth");
            var issuer = auth["Issuer"] ?? throw new InvalidOperationException("Auth:Issuer is required.");
            var audience = auth["Audience"] ?? throw new InvalidOperationException("Auth:Audience is required.");
            var jwksUrl = auth["JwksUrl"] ?? throw new InvalidOperationException("Auth:JwksUrl is required.");
            options.MapInboundClaims = false;
            options.IncludeErrorDetails = false;
            options.ConfigurationManager = new ConfigurationManager<OpenIdConnectConfiguration>(
                jwksUrl, new JwksConfigurationRetriever(),
                new HttpDocumentRetriever
                {
                    RequireHttps = !builder.Environment.IsDevelopment() && !auth.GetValue<bool>("AllowHttpMetadata")
                });
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidIssuer = issuer,
                ValidateAudience = true,
                ValidAudience = audience,
                ValidateIssuerSigningKey = true,
                ValidateLifetime = true,
                RequireSignedTokens = true,
                NameClaimType = "sub"
            };
            options.Events = new JwtBearerEvents
            {
                OnTokenValidated = context =>
                {
                    if (!Guid.TryParse(context.Principal?.FindFirstValue("sub"), out var playerId)
                        || playerId == Guid.Empty)
                        context.Fail("A valid player subject is required.");
                    return Task.CompletedTask;
                }
            };
        });
        builder.Services.AddAuthorization();
        return builder;
    }

    // Validates signing configuration and, when Database:Initialize is set, applies pending EF Core migrations
    // (Service/Migrations) before accepting requests. Migrations take a database lock, so concurrent starts are safe.
    public static async Task PrepareGameplayAsync(this WebApplication app)
    {
        _ = app.Services.GetRequiredService<JwkService>();
        _ = app.Services.GetRequiredService<ConnectionTokenService>();
        if (app.Configuration.GetValue<bool>("Database:Initialize"))
        {
            await using var scope = app.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();
        }
    }
}

internal sealed class JwksConfigurationRetriever : IConfigurationRetriever<OpenIdConnectConfiguration>
{
    public async Task<OpenIdConnectConfiguration> GetConfigurationAsync(
        string address, IDocumentRetriever retriever, CancellationToken cancel)
    {
        // GoTrue publishes a JWKS document, not an OpenID discovery document.
        var jwks = new JsonWebKeySet(await retriever.GetDocumentAsync(address, cancel));
        var configuration = new OpenIdConnectConfiguration();
        foreach (var key in jwks.GetSigningKeys())
            configuration.SigningKeys.Add(key);
        return configuration;
    }
}
