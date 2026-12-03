using System.Text.Json;
using MeshLink.Hub.Data;
using MeshLink.Hub.Models;
using Microsoft.EntityFrameworkCore;

namespace MeshLink.Hub.Services;

public class ConfigurationService(
    IServiceScopeFactory scopeFactory)
{
    private readonly SemaphoreSlim _lock = new(1, 1);

    public async Task<IResult> UpdateAsync(
        Guid uid,
        ConfigurationRequest request,
        MqttService mqtt)
    {
        if (request.Name != null &&
            (string.IsNullOrWhiteSpace(request.Name) ||
             request.Name.Length > 64))
        {
            return Results.BadRequest("Invalid device name");
        }

        if (request.ReportInterval is < 1000 or > 3600000)
        {
            return Results.BadRequest("Invalid report interval");
        }

        if (!mqtt.IsConnected)
            return Results.StatusCode(503);

        await _lock.WaitAsync();

        try
        {
            using var scope = scopeFactory.CreateScope();

            var db = scope.ServiceProvider
                .GetRequiredService<HubDbContext>();

            var device = await db.Devices
                .FirstOrDefaultAsync(d => d.Id == uid);

            if (device == null)
                return Results.NotFound();

            if (request.Name != null)
                device.Name = request.Name.Trim();

            if (request.ReportInterval.HasValue)
                device.ReportInterval =
                    request.ReportInterval.Value;

            device.ConfigRevision++;

            await db.SaveChangesAsync();

            var configuration = new
            {
                revision = device.ConfigRevision,
                name = device.Name,
                reportInterval = device.ReportInterval
            };

            try
            {
                await mqtt.PublishAsync(
                    $"meshlink/v1/devices/{uid}/config",
                    JsonSerializer.Serialize(configuration),
                    retained: true);
            }
            catch
            {
                return Results.Json(new
                {
                    status = "pending",
                    message = "Saved but MQTT publication failed"
                }, statusCode: 503);
            }

            return Results.Accepted(
                $"/api/devices/{uid}/config",
                configuration);
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task HandleAcknowledgmentAsync(
        string topic,
        string payload)
    {
        var parts = topic.Split('/');

        if (parts.Length != 5 ||
            !Guid.TryParse(parts[3], out var uid))
            return;

        using var doc = JsonDocument.Parse(payload);
        var root = doc.RootElement;

        if (!root.TryGetProperty("revision", out var revision) ||
            !revision.TryGetInt32(out int applied) ||
            !root.TryGetProperty("status", out var status) ||
            status.GetString() != "success")
            return;

        using var scope = scopeFactory.CreateScope();

        var db = scope.ServiceProvider
            .GetRequiredService<HubDbContext>();

        await db.Devices
            .Where(d => d.Id == uid &&
                        d.ConfigRevision == applied)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(
                    d => d.AppliedConfigRevision,
                    (int?)applied));
    }
}