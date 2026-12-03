using System.Collections.Concurrent;
using System.Text.Json;
using MeshLink.Hub.Data;
using Microsoft.EntityFrameworkCore;

namespace MeshLink.Hub.Services;

public class CommandService(
    IServiceScopeFactory scopeFactory,
    ILogger<CommandService> logger)
{
    private readonly ConcurrentDictionary<
        (Guid Uid, string RequestId),
        TaskCompletionSource<JsonElement>> _pending = new();

    public async Task<IResult> SendAsync(
        Guid uid,
        JsonElement values,
        MqttService mqtt)
    {
        if (values.ValueKind != JsonValueKind.Object)
            return Results.BadRequest("Invalid command payload.");

        if (!mqtt.IsConnected)
            return Results.Problem(
                "MQTT disconnected.",
                statusCode: 503);

        using var scope = scopeFactory.CreateScope();

        var db = scope.ServiceProvider
            .GetRequiredService<HubDbContext>();

        var device = await db.Devices
            .Include(d => d.Capabilities)
            .FirstOrDefaultAsync(d => d.Id == uid);

        if (device == null)
            return Results.NotFound("Device not found.");

        if (device.IsOnline != true)
            return Results.Conflict("Device is offline.");

        if (device.IsOnline == null)
            return Results.Conflict("Device availability is unknown.");

        var properties = values.EnumerateObject().ToList();

        if (properties.Count != 1)
            return Results.BadRequest(
                "Exactly one capability must be specified.");

        foreach (var property in properties)
        {
            var capability = device.Capabilities
                .FirstOrDefault(c => c.Key == property.Name);

            if (capability == null)
                return Results.BadRequest(
                    $"Unknown capability: {property.Name}");

            if (capability.Access is not ("write" or "read_write"))
                return Results.BadRequest(
                    $"Capability is not writable: {property.Name}");

            if (!DeviceService.IsValidValue(
                    capability.Type, property.Value))
                return Results.BadRequest(
                    $"Invalid value for: {property.Name}");
        }

        var requestId = Guid.NewGuid().ToString();
        var requestKey = (uid, requestId);

        var completion = new TaskCompletionSource<JsonElement>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        _pending[requestKey] = completion;

        var payload = JsonSerializer.Serialize(new
        {
            requestId,
            values
        });

        try
        {
            await mqtt.PublishAsync(
                $"meshlink/v1/devices/{uid}/set",
                payload);

            var acknowledgment = await completion.Task
                .WaitAsync(TimeSpan.FromSeconds(5));

            return Results.Ok(acknowledgment);
        }
        catch (TimeoutException)
        {
            return Results.Problem(
                "Device acknowledgment timed out.",
                statusCode: 504);
        }
        finally
        {
            _pending.TryRemove(requestKey, out _);
        }
    }

    public void HandleAcknowledgment(
        string topic,
        string payload)
    {
        var parts = topic.Split('/');

        if (parts.Length != 5 ||
            parts[0] != "meshlink" ||
            parts[1] != "v1" ||
            parts[2] != "devices" ||
            parts[4] != "ack" ||
            !Guid.TryParse(parts[3], out var uid))
            return;

        using var document = JsonDocument.Parse(payload);
        var root = document.RootElement;

        if (root.ValueKind != JsonValueKind.Object)
            return;

        if (!root.TryGetProperty("requestId", out var id) ||
            id.ValueKind != JsonValueKind.String)
            return;

        var requestId = id.GetString();

        if (string.IsNullOrEmpty(requestId))
            return;

        if (_pending.TryRemove(
                (uid, requestId), out var completion))
        {
            completion.TrySetResult(root.Clone());

            logger.LogInformation(
                "Command acknowledged: {RequestId}",
                requestId);
        }
    }
}