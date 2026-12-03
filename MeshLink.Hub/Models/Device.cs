namespace MeshLink.Hub.Models;

public class Device
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string HardwareId { get; set; } = "";
    public string Name { get; set; } = "";
    public string Model { get; set; } = "";
    public string Type { get; set; } = "";
    public string FirmwareVersion { get; set; } = "";

    public DateTime RegisteredAt { get; set; } = DateTime.UtcNow;
    public DateTime? LastSeen { get; set; }

    public List<Capability> Capabilities { get; set; } = [];

    public bool? IsOnline { get; set; }

    public List<DeviceState> States { get; set; } = [];

    public int ReportInterval { get; set; } = 5000;

    public int ConfigRevision { get; set; }

    public int? AppliedConfigRevision { get; set; }
}