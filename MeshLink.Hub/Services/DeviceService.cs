using System.Text.Json;
using MeshLink.Hub.Data;
using Microsoft.EntityFrameworkCore;

namespace MeshLink.Hub.Services;

public class DeviceService(
    IServiceScopeFactory scopeFactory,
    ILogger<DeviceService> logger)
{
    public async Task HandleAsync(string topic, string payload)
    {
        var parts = topic.Split('/');

        if (parts.Length != 5 ||
            parts[0] != "meshlink" ||
            parts[1] != "v1" ||
            parts[2] != "devices" ||
            !Guid.TryParse(parts[3], out var uid))
            return;

        var messageType = parts[4];

        if (messageType is not
            ("telemetry" or "state" or "availability"))
            return;

        using var scope = scopeFactory.CreateScope();

        var db = scope.ServiceProvider
            .GetRequiredService<HubDbContext>();

        var device = await db.Devices
            .Include(d => d.Capabilities)
            .Include(d => d.States)
            .FirstOrDefaultAsync(d => d.Id == uid);

        if (device == null)
        {
            logger.LogWarning("Unknown device: {Uid}", uid);
            return;
        }

        using var document = JsonDocument.Parse(payload);
        var root = document.RootElement;

        if (root.ValueKind != JsonValueKind.Object)
            return;

        if (messageType == "availability")
        {
            if (!root.TryGetProperty("online", out var online) ||
                online.ValueKind is not
                    (JsonValueKind.True or JsonValueKind.False))
                return;

            device.IsOnline = online.GetBoolean();

            if (device.IsOnline == true)
                device.LastSeen = DateTime.UtcNow;
        }
        else
        {
            bool accepted = false;

            foreach (var property in root.EnumerateObject())
            {
                var capability = device.Capabilities
                    .FirstOrDefault(c => c.Key == property.Name);

                if (capability == null ||
                    capability.Access == "write" ||
                    !IsValidValue(capability.Type, property.Value))
                    continue;

                var state = device.States
                    .FirstOrDefault(s => s.Key == property.Name);

                if (state == null)
                {
                    state = new Models.DeviceState
                    {
                        DeviceId = uid,
                        Key = property.Name
                    };

                    device.States.Add(state);
                }

                state.Value = property.Value.GetRawText();
                state.UpdatedAt = DateTime.UtcNow;

                accepted = true;
            }

            if (accepted)
            {
                device.IsOnline = true;
                device.LastSeen = DateTime.UtcNow;
            }
        }

        await db.SaveChangesAsync();
    }

    public static bool IsValidValue(
        string type, JsonElement value)
    {
        return type switch
        {
            "number" =>
                value.ValueKind == JsonValueKind.Number,

            "integer" =>
                value.ValueKind == JsonValueKind.Number &&
                value.TryGetInt64(out _),

            "boolean" =>
                value.ValueKind is
                    JsonValueKind.True or JsonValueKind.False,

            "string" or "enum" =>
                value.ValueKind == JsonValueKind.String,

            _ => false
        };
    }
}