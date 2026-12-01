using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Briareus.Samples.DeploymentManifest;

/// <summary>Describes a release and its services.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class DeploymentManifest
{
    /// <summary>Gets the name readers use to identify the release.</summary>
    [JsonPropertyName("release-name")]
    [StringLength(40, MinimumLength = 3)]
    public required string ReleaseName { get; init; }

    /// <summary>Gets the date and time when the release was published.</summary>
    [JsonPropertyName("published-at")]
    public required DateTimeOffset PublishedAt { get; init; }

    /// <summary>Gets deployment settings keyed by service name.</summary>
    [JsonPropertyName("services")]
    public required Dictionary<string, DeploymentService> Services { get; init; }

    /// <summary>Gets optional deployment notes.</summary>
    [JsonPropertyName("notes")]
    public string? Notes { get; init; }
}
