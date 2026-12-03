using MeshLink.Hub.Data;
using MeshLink.Hub.Services;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using MeshLink.Hub.Models;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDbContext<HubDbContext>(options =>
    options.UseSqlite(
        builder.Configuration.GetConnectionString("Default")));

builder.Services.AddSingleton<MqttService>();

builder.Services.AddHostedService<MqttService>(sp =>
    sp.GetRequiredService<MqttService>());

builder.Services.AddSingleton<PairingService>();

builder.Services.AddSingleton<DeviceService>();

builder.Services.AddSingleton<CommandService>();

builder.Services.AddSingleton<ConfigurationService>();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider
        .GetRequiredService<HubDbContext>();

    db.Database.Migrate();

    db.Devices.ExecuteUpdate(setters =>
    setters.SetProperty(d => d.IsOnline, (bool?)null));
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

app.MapGet("/api/devices/{uid:guid}/state",
    async (Guid uid, HubDbContext db) =>
    {
        var device = await db.Devices
            .Include(d => d.States)
            .FirstOrDefaultAsync(d => d.Id == uid);

        if (device == null)
            return Results.NotFound();

        return Results.Ok(new
        {
            uid = device.Id,
            name = device.Name,
            online = device.IsOnline,
            lastSeen = device.LastSeen,

            state = device.States.ToDictionary(
                s => s.Key,
                s => JsonSerializer.Deserialize<JsonElement>(s.Value))
        });
    });

app.MapPost("/api/devices/{uid:guid}/set",
    async (
        Guid uid,
        JsonElement values,
        CommandService commands,
        MqttService mqtt) =>
    {
        return await commands.SendAsync(uid, values, mqtt);
    });

app.MapPut("/api/devices/{uid:guid}/config",
    async (
        Guid uid,
        ConfigurationRequest request,
        ConfigurationService configuration,
        MqttService mqtt) =>
    {
        return await configuration.UpdateAsync(
            uid, request, mqtt);
    });

app.MapGet("/api/devices/{uid:guid}/config",
    async (Guid uid, HubDbContext db) =>
    {
        var device = await db.Devices.FindAsync(uid);

        if (device == null)
            return Results.NotFound();

        return Results.Ok(new
        {
            name = device.Name,
            reportInterval = device.ReportInterval,
            revision = device.ConfigRevision,
            appliedRevision = device.AppliedConfigRevision,

            synchronized =
                device.ConfigRevision ==
                device.AppliedConfigRevision
        });
    });

app.Run();