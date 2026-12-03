namespace MeshLink.Hub.Models;

public class DeviceState
{
    public Guid DeviceId { get; set; }

    public string Key { get; set; } = "";

    public string Value { get; set; } = "";

    public DateTime UpdatedAt { get; set; }
}