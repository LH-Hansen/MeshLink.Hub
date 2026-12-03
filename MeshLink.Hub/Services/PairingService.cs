using System.Text.Json;
using MeshLink.Hub.Data;
using MeshLink.Hub.Models;
using Microsoft.EntityFrameworkCore;

namespace MeshLink.Hub.Services;

public class PairingService(
    IServiceScopeFactory scopeFactory,
    ILogger<PairingService> logger)
{
    private readonly Dictionary<string, PendingRegistration>
        _pending = new();

    private readonly JsonSerializerOptions _json =
        new(JsonSerializerDefaults.Web);

    private long _pairingUntil;

    public bool IsEnabled =>
        DateTime.UtcNow.Ticks < Interlocked.Read(ref _pairingUntil);

    public void Enable(int seconds = 60)
    {
        Interlocked.Exchange(
            ref _pairingUntil,
            DateTime.UtcNow.AddSeconds(seconds).Ticks);
    }

    public void Disable()
    {
        Interlocked.Exchange(ref _pairingUntil, 0);
    }

    public async Task<(string Topic, string Payload)?> HandleAsync(
        string topic, string payload)
    {
        if (topic == "meshlink/v1/pairing/request")
        {
            var request = JsonSerializer.Deserialize
                <RegistrationRequest>(payload, _json);

            if (request != null)
                return HandleRequest(request);
        }

        var parts = topic.Split('/');

        if (parts.Length != 5 ||
            parts[0] != "meshlink" ||
            parts[1] != "v1" ||
            parts[2] != "pairing")
            return null;

        var hardwareId = parts[3];

        if (parts[4] == "descriptor")
        {
            var descriptor = JsonSerializer.Deserialize
                <DeviceDescriptor>(payload, _json);

            if (descriptor != null)
                return await HandleDescriptorAsync(
                    hardwareId, descriptor);
        }

        if (parts[4] == "ack")
        {
            logger.LogInformation(
                "Pairing acknowledgment from {HardwareId}: {Payload}",
                hardwareId, payload);
        }

        return null;
    }

    private (string, string)? HandleRequest(
        RegistrationRequest request)
    {
        if (request.HardwareId.Length != 12 ||
            !request.HardwareId.All(Uri.IsHexDigit) ||
            string.IsNullOrWhiteSpace(request.RequestId))
            return null;

        request.HardwareId = request.HardwareId.ToUpperInvariant();

        var hardwareId = request.HardwareId;

        if (!IsEnabled)
            return Error(hardwareId, request.RequestId,
                "PAIRING_DISABLED");

        if (request.ProtocolVersion != 1)
            return Error(hardwareId, request.RequestId,
                "UNSUPPORTED_VERSION");

        _pending[hardwareId] = new PendingRegistration
        {
            Request = request,
            ExpiresAt = DateTime.UtcNow.AddSeconds(120)
        };

        logger.LogInformation(
            "Interviewing device {HardwareId}", hardwareId);

        return (
            $"meshlink/v1/pairing/{hardwareId}/interview",
            JsonSerializer.Serialize(new
            {
                requestId = request.RequestId,
                action = "describe"
            }));
    }

    private async Task<(string, string)> HandleDescriptorAsync(
        string hardwareId, DeviceDescriptor descriptor)
    {
        if (!IsEnabled)
            return Error(hardwareId, descriptor.RequestId,
                "PAIRING_DISABLED");

        if (!_pending.TryGetValue(hardwareId, out var pending) ||
            pending.Request.RequestId != descriptor.RequestId ||
            pending.ExpiresAt < DateTime.UtcNow)
            return Error(hardwareId, descriptor.RequestId,
                "INVALID_SESSION");

        if (descriptor.Capabilities.Count == 0 ||
            descriptor.Capabilities.Any(c =>
                string.IsNullOrWhiteSpace(c.Key) ||
                c.Type is not ("number" or "integer" or
                    "boolean" or "enum" or "string") ||
                c.Access is not ("read" or "write" or "read_write")) ||
            descriptor.Capabilities.Select(c => c.Key)
                .Distinct().Count() != descriptor.Capabilities.Count)
            return Error(hardwareId, descriptor.RequestId,
                "INVALID_DESCRIPTOR");

        using var scope = scopeFactory.CreateScope();

        var db = scope.ServiceProvider
            .GetRequiredService<HubDbContext>();

        var device = await db.Devices
            .FirstOrDefaultAsync(d => d.HardwareId == hardwareId);

        if (device == null)
        {
            device = new Device
            {
                HardwareId = hardwareId,
                Name = $"{pending.Request.Model}-{hardwareId[^4..]}",
                Model = pending.Request.Model,
                Type = descriptor.Type,
                FirmwareVersion = pending.Request.FirmwareVersion,

                Capabilities = descriptor.Capabilities.Select(c =>
                    new Capability
                    {
                        Key = c.Key,
                        Label = c.Label,
                        Type = c.Type,
                        Access = c.Access,
                        Unit = c.Unit
                    }).ToList()
            };

            db.Devices.Add(device);
        }

        device.LastSeen = DateTime.UtcNow;

        await db.SaveChangesAsync();

        _pending.Remove(hardwareId);

        logger.LogInformation(
            "Registered {Name} with UID {Id}",
            device.Name, device.Id);

        return (
            $"meshlink/v1/pairing/{hardwareId}/response",
            JsonSerializer.Serialize(new
            {
                requestId = descriptor.RequestId,
                status = "accepted",
                uid = device.Id,
                name = device.Name,
                config = new
                {
                    reportInterval = device.ReportInterval
                }
            }));
    }

    private static (string, string) Error(
        string hardwareId, string requestId, string code)
    {
        return (
            $"meshlink/v1/pairing/{hardwareId}/response",
            JsonSerializer.Serialize(new
            {
                requestId,
                status = "error",
                error = new { code }
            }));
    }
}