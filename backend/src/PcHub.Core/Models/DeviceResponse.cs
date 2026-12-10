namespace PcHub.Core.Models;

/// <summary>
/// Represents a Spotify Connect device.
/// </summary>
public class DeviceResponse
{
    /// <summary>
    /// The device ID. May be null for privacy reasons.
    /// </summary>
    public string? Id { get; set; }

    /// <summary>
    /// The name of the device.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// The device type.
    /// </summary>
    public string Type { get; set; } = string.Empty;

    /// <summary>
    /// Whether this device is the currently active device.
    /// </summary>
    public bool IsActive { get; set; }

    /// <summary>
    /// The current volume percentage (0–100).
    /// </summary>
    public int VolumePercent { get; set; }

    /// <summary>
    /// Whether the volume can be set from here. Spotify refuses volume changes on some
    /// devices, such as its app on an iPhone.
    /// </summary>
    public bool SupportsVolume { get; set; } = true;
}
