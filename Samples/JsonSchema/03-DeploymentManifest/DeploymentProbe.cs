using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Briareus.Samples.DeploymentManifest;

/// <summary>Describes a health check endpoint and its polling interval.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class DeploymentProbe
{
    /// <summary>Gets the path polled to check the service's health.</summary>
    [JsonPropertyName("path")]
    [StringLength(80, MinimumLength = 1)]
    public required string Path { get; init; }

    /// <summary>Gets the number of seconds between health checks.</summary>
    [JsonPropertyName("interval-seconds")]
    [JsonRequired]
    [Range(5, 300)]
    public int IntervalSeconds { get; init; }
}
