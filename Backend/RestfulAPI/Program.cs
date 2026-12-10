using Backend.Shared;
using RestfulAPI;
using Service;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();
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
app.MapGameServerMatchEndpoints();
app.Run();
