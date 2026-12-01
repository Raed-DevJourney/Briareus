using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Briareus.Samples.RecursiveCatalog;

/// <summary>Contains the top-level nodes in an engineering asset catalog.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class AssetCatalog
{
    /// <summary>Gets the catalog's display name.</summary>
    [JsonPropertyName("name")]
    public required string Name { get; init; }

    /// <summary>Gets the catalog tree's starting nodes.</summary>
    [JsonPropertyName("roots")]
    public required List<AssetNode> Roots { get; init; }
}
