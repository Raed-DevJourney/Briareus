using System.Text;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace Briareus.Tools.YamlEditor;

/// <summary>Tracks mapping keys and anchors for one parsed document without expanding alias graphs.</summary>
internal sealed class YamlDocumentStructure(List<YamlDiagnostic> diagnostics)
{
    private readonly Stack<CollectionFrame> collections = new();
    private readonly Dictionary<AnchorName, int> anchors = new();
    private readonly Dictionary<NodeShape, int> identities = new();
    private int nextIdentity;

    /// <summary>Gets the number of open collections at the current parser position.</summary>
    public int CollectionDepth => collections.Count;

    /// <summary>Starts a new YAML document with its own anchor and key namespace.</summary>
    public void Reset()
    {
        collections.Clear();
        anchors.Clear();
        identities.Clear();
        nextIdentity = 0;
    }

    /// <summary>Updates structural state from a parser event.</summary>
    public void Read(ParsingEvent current)
    {
        switch (current)
        {
            case Scalar scalar:
                ReadScalar(scalar);
                break;

            case AnchorAlias alias:
                ReadAlias(alias);
                break;

            case MappingStart mapping:
                OpenCollection(new MappingFrame(mapping, GetCollectionTag(mapping, "map")));
                break;

            case SequenceStart sequence:
                OpenCollection(new SequenceFrame(sequence, GetCollectionTag(sequence, "seq")));
                break;

            case MappingEnd or SequenceEnd:
                CompleteCollection();
                break;
        }
    }

    /// <summary>Resolves a parsed scalar to its core schema identity and stores its anchor, if present.</summary>
    private void ReadScalar(Scalar scalar)
    {
        var identity = YamlScalarIdentity.Create(scalar);
        if (identity.Error is { } error)
        {
            diagnostics.Add(YamlValidator.CreateDiagnostic(scalar.Start, error));
        }

        var node = Intern(new(NodeKind.Scalar, identity.Tag, identity.Content));
        if (!scalar.Anchor.IsEmpty)
        {
            anchors[scalar.Anchor] = node;
        }

        AddChild(node, scalar.Start);
    }

    /// <summary>Adds an alias using only the identity of a previously anchored node.</summary>
    private void ReadAlias(AnchorAlias alias)
    {
        if (!anchors.TryGetValue(alias.Value, out var node))
        {
            diagnostics.Add(YamlValidator.CreateDiagnostic(alias.Start, "The alias refers to an anchor that has not appeared earlier in this document."));
            node = ++nextIdentity;
        }

        AddChild(node, alias.Start);
    }

    /// <summary>Registers an anchor before parsing children so recursive references can be recognized.</summary>
    private void OpenCollection(CollectionFrame collection)
    {
        if (!collection.Opening.Anchor.IsEmpty)
        {
            collection.OpenIdentity = ++nextIdentity;
            anchors[collection.Opening.Anchor] = collection.OpenIdentity;
        }

        collections.Push(collection);
    }

    /// <summary>Computes the closed collection's identity and attaches it to its parent.</summary>
    private void CompleteCollection()
    {
        var collection = collections.Pop();
        var node = Intern(collection.GetShape());
        var anchor = collection.Opening.Anchor;
        if (!anchor.IsEmpty && anchors[anchor] == collection.OpenIdentity)
        {
            anchors[anchor] = node;
        }

        AddChild(node, collection.Opening.Start);
    }

    /// <summary>Attaches the node to its parent collection and records a duplicate key when present.</summary>
    private void AddChild(int node, Mark position)
    {
        if (collections.TryPeek(out var parent) && parent.Add(node, position) is { } firstUse)
        {
            diagnostics.Add(YamlValidator.CreateDiagnostic(position, $"Duplicate mapping key. First used at line {firstUse.Line}, column {firstUse.Column}."));
        }
    }

    /// <summary>Uses a shared identity for equal nodes without storing transitive child graphs.</summary>
    private int Intern(NodeShape shape)
    {
        if (!identities.TryGetValue(shape, out var identity))
        {
            identity = ++nextIdentity;
            identities.Add(shape, identity);
        }

        return identity;
    }

    /// <summary>Resolves the collection tag and detects a core tag applied to the wrong node kind.</summary>
    private string GetCollectionTag(NodeEvent node, string kind)
    {
        var expectedTag = YamlScalarIdentity.CoreTagPrefix + kind;
        if (node.Tag.IsEmpty || node.Tag.IsNonSpecific)
        {
            return expectedTag;
        }

        var tag = node.Tag.Value;
        if (tag != expectedTag && YamlScalarIdentity.IsCoreTag(tag))
        {
            diagnostics.Add(YamlValidator.CreateDiagnostic(node.Start, $"The tag !!{tag[YamlScalarIdentity.CoreTagPrefix.Length..]} cannot be used on this collection."));
        }

        return tag;
    }

    /// <summary>Distinguishes scalar and collection identities with otherwise equal tag and content.</summary>
    private enum NodeKind { Scalar, Mapping, Sequence }

    /// <summary>Represents a node using its own resolved tag and value or immediate child identities.</summary>
    /// <param name="Kind">The node kind.</param>
    /// <param name="Tag">The resolved node tag.</param>
    /// <param name="Content">The canonical scalar text or encoded child identities.</param>
    private readonly record struct NodeShape(NodeKind Kind, string Tag, string Content);

    /// <summary>Collects a node's children as parser events close them.</summary>
    private abstract class CollectionFrame(NodeEvent opening, string tag)
    {
        /// <summary>Gets the collection opening event and position.</summary>
        public NodeEvent Opening { get; } = opening;

        /// <summary>Gets the tag associated with the collection.</summary>
        protected string Tag { get; } = tag;

        /// <summary>Gets or sets the temporary anchor identity for an open collection.</summary>
        public int OpenIdentity { get; set; }

        /// <summary>Records a child and returns the first use of a duplicate mapping key.</summary>
        public abstract Mark? Add(int node, Mark position);

        /// <summary>Builds the collection shape from its immediate child identities.</summary>
        public abstract NodeShape GetShape();
    }

    /// <summary>Tracks the YAML sequence's ordered children.</summary>
    private sealed class SequenceFrame(NodeEvent opening, string tag) : CollectionFrame(opening, tag)
    {
        private readonly List<int> children = new();

        /// <inheritdoc />
        public override Mark? Add(int node, Mark position)
        {
            children.Add(node);
            return null;
        }

        /// <inheritdoc />
        public override NodeShape GetShape() => new(NodeKind.Sequence, Tag, string.Join(',', children));
    }

    /// <summary>Checks the YAML mapping's alternating keys and values.</summary>
    private sealed class MappingFrame(NodeEvent opening, string tag) : CollectionFrame(opening, tag)
    {
        private readonly Dictionary<int, MappingValue> entries = new();
        private int pendingKey;
        private Mark pendingKeyPosition;

        /// <inheritdoc />
        public override Mark? Add(int node, Mark position)
        {
            if (pendingKey != 0)
            {
                entries.TryAdd(pendingKey, new(node, pendingKeyPosition));
                pendingKey = 0;
                return null;
            }

            pendingKey = node;
            pendingKeyPosition = position;
            return entries.TryGetValue(node, out var first) ? first.KeyPosition : null;
        }

        /// <inheritdoc />
        public override NodeShape GetShape()
        {
            var content = new StringBuilder();
            foreach (var (key, value) in entries.OrderBy(static entry => entry.Key))
            {
                content.Append(key).Append('=').Append(value.Identity).Append(';');
            }

            return new(NodeKind.Mapping, Tag, content.ToString());
        }

        /// <summary>Captures the value identity and position where the key was first declared.</summary>
        /// <param name="Identity">The value's document-scoped identity.</param>
        /// <param name="KeyPosition">The position of the first occurrence of the key.</param>
        private readonly record struct MappingValue(int Identity, Mark KeyPosition);
    }
}
