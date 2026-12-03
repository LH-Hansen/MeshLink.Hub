using MeshLink.Hub.Data;
using MeshLink.Hub.Services;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDbContext<HubDbContext>(options =>
    options.UseSqlite(
        builder.Configuration.GetConnectionString("Default")));

builder.Services.AddSingleton<MqttService>();

builder.Services.AddHostedService<MqttService>(sp =>
    sp.GetRequiredService<MqttService>());

builder.Services.AddSingleton<PairingService>();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider
        .GetRequiredService<HubDbContext>();

    db.Database.Migrate();
}

app.MapGet("/api/hub/status", (MqttService mqtt) => new
{
    Name = "MeshLink Hub",
    ProtocolVersion = 1,
    MqttConnected = mqtt.IsConnected
});

app.MapGet("/api/devices", async (HubDbContext db) =>
    await db.Devices
        .Include(d => d.Capabilities)
        .ToListAsync());

app.MapPost("/api/pairing/enable", (PairingService pairing) =>
{
    const int duration = 300;

    pairing.Enable(duration);

    return Results.Ok(new
    {
        enabled = true,
        durationSeconds = duration
    });
});

app.MapPost("/api/pairing/disable", (PairingService pairing) =>
{
    pairing.Disable();

    return Results.Ok(new { enabled = false });
});

app.MapGet("/api/pairing/status", (PairingService pairing) =>
    new { enabled = pairing.IsEnabled });

app.Run();