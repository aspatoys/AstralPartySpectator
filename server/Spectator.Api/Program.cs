using Microsoft.Extensions.Caching.Memory;
using Spectator.Api.Engine;
using Spectator.Api.Middleware;
using Spectator.Api.Services;
using Spectator.Shared;
using Spectator.Shared.Analytics;
using Spectator.Shared.Controllers;

var builder = WebApplication.CreateBuilder(args);

builder.AddSpectatorServiceDefaults("astralparty-spectator-api");
builder.AddSpectatorWebIngress();
builder.AddSpectatorStorageAndAnalytics(collectRequests: true);

builder.Services.AddMemoryCache(options => options.SizeLimit = 2048);
builder.Services.AddSingleton<ProtocolMessages>();
builder.Services.AddSingleton<SpectatorCatalog>();
builder.Services.AddSingleton<PolicyCacheService>();
builder.Services.AddSingleton<AccountPoolService>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<AccountPoolService>());
builder.Services.AddSingleton<QueryService>();

builder.Services
    .AddControllers()
    .AddApplicationPart(typeof(ApiFallbackController).Assembly);

var app = builder.Build();

app.UseSpectatorServiceDefaults();
app.UseSpectatorAnalytics();
app.UseMiddleware<PublicProtectionMiddleware>();
app.UseSpectatorWebIngress();

app.MapSpectatorServiceEndpoints();
app.MapControllers();

app.Run();

public partial class Program;
