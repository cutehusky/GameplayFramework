using GrcpAPI.Services;
using Service;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddGrpc();
builder.Services.AddSingleton<JwkService>();
var timeoutOptions = builder.Configuration.GetSection(TimeoutOptions.SectionName).Get<TimeoutOptions>()
    ?? new TimeoutOptions();
timeoutOptions.Validate();
builder.Services.AddSingleton(timeoutOptions);
builder.Services.AddSingleton<ConnectionTokenService>();

var app = builder.Build();

// Validate signing configuration before accepting requests.
_ = app.Services.GetRequiredService<JwkService>();
_ = app.Services.GetRequiredService<ConnectionTokenService>();

// Configure the HTTP request pipeline.
app.MapGrpcService<GreeterService>();
app.MapGrpcService<JwksService>();
app.MapGet("/",
    () =>
        "Communication with gRPC endpoints must be made through a gRPC client. To learn how to create a client, visit: https://go.microsoft.com/fwlink/?linkid=2086909");

app.Run();
