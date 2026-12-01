using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Briareus.Samples.RecursiveCatalog;

/// <summary>Describes discoverability and ownership for a catalog asset.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class AssetDetails
{
    /// <summary>Gets the team responsible for the asset.</summary>
    [JsonPropertyName("ownerTeam")]
    public required string OwnerTeam { get; init; }

    /// <summary>Gets searchable labels for the asset.</summary>
    [JsonPropertyName("tags")]
    public required List<string> Tags { get; init; }

    /// <summary>Gets free-form annotations keyed by their names.</summary>
    [JsonPropertyName("annotations")]
    public required Dictionary<string, string> Annotations { get; init; }
}
