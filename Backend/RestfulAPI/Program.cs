using Service.Hosting;
using RestfulAPI;
using RestfulAPI.Chat;
using RestfulAPI.Friends;
using RestfulAPI.GameServerMatches;
using RestfulAPI.Matchmaking;
using RestfulAPI.Players;
using RestfulAPI.Groups;
using Service;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();
// Every ServiceException becomes a problem response with its status code (see app.UseExceptionHandler).
builder.Services.AddExceptionHandler<ServiceExceptionHandler>();
builder.AddGameplayServices();
builder.AddGoTrueAuthentication();

var app = builder.Build();
await app.PrepareGameplayAsync();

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
app.MapFriendEndpoints();
app.MapGroupEndpoints();
app.MapChatEndpoints();
app.MapGameServerMatchEndpoints();
app.Run();
