namespace MeshLink.Hub.Models;

public class Capability
{
    public int Id { get; set; }
    public Guid DeviceId { get; set; }

    public string Key { get; set; } = "";
    public string Label { get; set; } = "";
    public string Type { get; set; } = "";
    public string Access { get; set; } = "";
    public string? Unit { get; set; }
}