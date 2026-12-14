using Spectator.Admin.Api.Services;
using Spectator.Shared;
using Spectator.Shared.Analytics;
using Spectator.Shared.Controllers;

var builder = WebApplication.CreateBuilder(args);

builder.AddSpectatorServiceDefaults("astralparty-spectator-admin-api");
builder.AddSpectatorWebIngress();
builder.AddSpectatorStorageAndAnalytics(collectRequests: false);

builder.Services.AddHttpClient<PublicApiBridge>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(25);
});

builder.Services
    .AddControllers()
    .AddApplicationPart(typeof(ApiFallbackController).Assembly);

var app = builder.Build();

app.UseSpectatorServiceDefaults();
app.Use(async (context, next) =>
{
    context.Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
    await next();
});
app.UseSpectatorWebIngress();

app.MapSpectatorServiceEndpoints();
app.MapControllers();

app.Run();

public partial class Program;
