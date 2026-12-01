using System.Text.Json.Serialization;

namespace Briareus.Samples.JsonSchema.GettingStarted;

/// <summary>Describes the availability and version of a developer service.</summary>
public sealed class ServiceStatus
{
    /// <summary>Gets the name of the service.</summary>
    [JsonPropertyName("serviceName")]
    public required string ServiceName { get; init; }

    /// <summary>Gets the version currently running.</summary>
    [JsonPropertyName("version")]
    public required string Version { get; init; }

    /// <summary>Gets whether the service is healthy.</summary>
    [JsonPropertyName("healthy")]
    public required bool Healthy { get; init; }

    /// <summary>Gets the number of running instances.</summary>
    [JsonPropertyName("instanceCount")]
    public required int InstanceCount { get; init; }
}
