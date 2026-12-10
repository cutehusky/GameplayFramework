using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using RestfulAPI;
using Service;
using Service.GameServerModule.Services;
using Service.MatchmakingModule.Services;
using Service.PlayerModule.Repositories;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();
builder.Services.AddSingleton<JwkService>();
var timeoutOptions = builder.Configuration.GetSection(TimeoutOptions.SectionName).Get<TimeoutOptions>()
    ?? new TimeoutOptions();
timeoutOptions.Validate();
builder.Services.AddSingleton(timeoutOptions);
builder.Services.AddSingleton<ConnectionTokenService>();
var matchmakingOptions = builder.Configuration.GetSection("Matchmaking").Get<MatchmakingServiceOptions>()
    ?? new MatchmakingServiceOptions();
matchmakingOptions.Validate();
builder.Services.AddSingleton(matchmakingOptions);
builder.Services.AddSingleton<NpgsqlDataSource>(_ =>
{
    var dataSource = new NpgsqlDataSourceBuilder(builder.Configuration.GetConnectionString("Postgres")
        ?? throw new InvalidOperationException("ConnectionStrings:Postgres is required."));
    dataSource.EnableDynamicJson();
    return dataSource.Build();
});
builder.Services.AddDbContext<AppDbContext>((services, options) =>
    options.UseNpgsql(services.GetRequiredService<NpgsqlDataSource>()));
builder.Services.AddRedisMatchmakingQueue(builder.Configuration);
builder.Services.TryAddScoped<IQueueSelector, DefaultQueueSelector>();
builder.Services.TryAddSingleton<IMatchmaking, RandomMatchmaking>();
builder.Services.TryAddSingleton<IMatchStart, MinimumPlayersMatchStart>();
builder.Services.TryAddScoped<IServerAllocator, DockerServerAllocator>();
builder.Services.AddScoped<GameServerManager>();
builder.Services.AddScoped<MatchmakingService>();
builder.Services.AddScoped<MatchLifecycleService>();
builder.Services.AddScoped<IPlayerRepository, PlayerRepository>();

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
        new HttpDocumentRetriever { RequireHttps = !builder.Environment.IsDevelopment() && !auth.GetValue<bool>("AllowHttpMetadata") });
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

var app = builder.Build();

// Validate signing configuration before accepting requests.
_ = app.Services.GetRequiredService<JwkService>();
_ = app.Services.GetRequiredService<ConnectionTokenService>();

if (builder.Configuration.GetValue<bool>("Database:Initialize"))
{
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.EnsureCreatedAsync();
}

app.UseExceptionHandler();
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/.well-known/jwks.json", (HttpContext context, JwkService jwkService) =>
{
    context.Response.Headers.CacheControl = "public,max-age=300";
    return Results.Json(jwkService.PublicJwks);
});

app.MapMatchmakingEndpoints();
app.MapPlayerEndpoints();
app.MapGameServerMatchEndpoints();
app.Run();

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
