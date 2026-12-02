using YamlDotNet.Core;
using YamlDotNet.Core.Tokens;

namespace Briareus.Tools.YamlEditor;

/// <summary>Adapts stream boundaries that YamlDotNet 18.1.0 cannot accept directly.</summary>
internal sealed class YamlStreamScanner(Scanner scanner) : IScanner
{
    private bool seenDocumentContent;
    private bool afterExplicitEnd;
    private bool insertedDocumentStart;

    /// <inheritdoc />
    public Mark CurrentPosition => scanner.CurrentPosition;

    /// <inheritdoc />
    public Token? Current { get; private set; }

    /// <inheritdoc />
    public bool MoveNext()
    {
        if (Current is not null)
        {
            ConsumeCurrent();
        }

        return MoveNextWithoutConsuming();
    }

    /// <inheritdoc />
    public bool MoveNextWithoutConsuming()
    {
        if (insertedDocumentStart)
        {
            insertedDocumentStart = false;
            Current = scanner.Current;
            return Current is not null;
        }

        while (scanner.MoveNextWithoutConsuming())
        {
            var token = scanner.Current!;
            if (!seenDocumentContent && token is DocumentEnd)
            {
                // A stream may have standalone suffix markers before its first document.
                scanner.ConsumeCurrent();
                continue;
            }

            if (afterExplicitEnd && token is BlockSequenceStart or FlowSequenceStart or FlowMappingStart or Anchor or AnchorAlias or Tag)
            {
                // For these kinds of bare roots, the parser needs the separation that the explicit
                // end marker already provided. Keep the actual root token and its original position.
                insertedDocumentStart = true;
                afterExplicitEnd = false;
                Current = new DocumentStart(token.Start, token.Start);
                return true;
            }

            seenDocumentContent = token is not StreamStart;
            afterExplicitEnd = token is DocumentEnd;
            Current = token;
            return true;
        }

        Current = null;
        return false;
    }

    /// <inheritdoc />
    public void ConsumeCurrent()
    {
        if (!insertedDocumentStart)
        {
            scanner.ConsumeCurrent();
        }

        Current = null;
    }
}
