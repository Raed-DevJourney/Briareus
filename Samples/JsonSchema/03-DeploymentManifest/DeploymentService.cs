using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Briareus.Samples.DeploymentManifest;

/// <summary>Describes how many instances of a service run and how their health is checked.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class DeploymentService
{
    /// <summary>Gets the number of service instances to run.</summary>
    [JsonPropertyName("replicas")]
    [Range(1, 20)]
    public required int Replicas { get; init; }

    /// <summary>Gets the service's optional health probe.</summary>
    [JsonPropertyName("health-check")]
    public DeploymentProbe? HealthCheck { get; init; }
}
