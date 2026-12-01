using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Briareus.Samples.RecursiveCatalog;

/// <summary>Represents a catalog asset or group with a recursive collection of children.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class AssetNode
{
    /// <summary>Gets the stable identifier of the node.</summary>
    [JsonPropertyName("key")]
    public required string Key { get; init; }

    /// <summary>Gets the label displayed to catalog readers.</summary>
    [JsonPropertyName("label")]
    public required string Label { get; init; }

    /// <summary>Gets the child nodes. The list is empty for an asset with no children.</summary>
    [JsonPropertyName("children")]
    public required List<AssetNode> Children { get; init; }

    /// <summary>Gets optional ownership, tags, and metadata for the asset.</summary>
    [JsonPropertyName("details")]
    public AssetDetails? Details { get; init; }
}
