namespace MeshLink.Hub.Models;

public class RegistrationRequest
{
    public string RequestId { get; set; } = "";
    public string HardwareId { get; set; } = "";
    public int ProtocolVersion { get; set; }
    public string Model { get; set; } = "";
    public string FirmwareVersion { get; set; } = "";
}

public class DeviceDescriptor
{
    public string RequestId { get; set; } = "";
    public string Type { get; set; } = "";

    public List<Capability> Capabilities { get; set; } = [];
}

public class PendingRegistration
{
    public RegistrationRequest Request { get; set; } = new();
    public DateTime ExpiresAt { get; set; }
}