using System.Globalization;
using System.Xml;
using DlnaServer.Upnp.Constants;

namespace DlnaServer.Host.Upnp.Control
{
    /// <summary>
    /// The six arguments of a SOAP <c>Browse</c> request, read only when they bind exactly as SoapCore binds them.
    /// </summary>
    /// <remarks>
    /// Strict by design: anything whose binding is not certain is refused with a reason, and the caller hands the
    /// request to SoapCore unchanged. What is accepted was checked against SoapCore 1.2.1.18 by posting each shape to
    /// it: arguments bind by local name, in any order, and an unknown element is skipped; an empty element binds as an
    /// empty string and a missing one as null. Refused, because SoapCore does something less obvious or untested
    /// with it: a missing, repeated or namespaced argument, whitespace-only or padded text, an attribute, a comment,
    /// a SOAP header, a non-ASCII byte, and an integer that is not a plain optionally negative number.
    /// </remarks>
    internal readonly record struct BrowseSoapRequest(
        string ObjectID,
        string BrowseFlag,
        string Filter,
        int StartingIndex,
        int RequestedCount,
        string SortCriteria)
    {
        private const string SoapEnvelopeNamespace = "http://schemas.xmlsoap.org/soap/envelope/";

        // Where each argument's text is kept while the arguments are read, in whatever order they arrive.
        private const int ObjectIdSlot = 0;
        private const int BrowseFlagSlot = 1;
        private const int FilterSlot = 2;
        private const int StartingIndexSlot = 3;
        private const int RequestedCountSlot = 4;
        private const int SortCriteriaSlot = 5;
        private const int ArgumentCount = 6;
        private const int UnknownArgument = -1;

        private static readonly XmlReaderSettings _settings = new()
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            IgnoreComments = false,
            IgnoreProcessingInstructions = false,
            IgnoreWhitespace = false,
            CloseInput = true,
        };

        /// <summary>
        /// Reads the first <paramref name="length"/> bytes of <paramref name="buffer"/> as a SOAP 1.1 envelope
        /// carrying one <c>Browse</c>, or says why not.
        /// </summary>
        public static bool TryParse(byte[] buffer, int length, out BrowseSoapRequest request, out string refusal)
        {
            request = default;

            if (buffer.AsSpan(0, length).IndexOfAnyExceptInRange((byte)0, (byte)0x7F) >= 0)
            {
                refusal = "the body is not plain ASCII";

                return false;
            }

            try
            {
                using var stream = new MemoryStream(buffer, 0, length, writable: false);
                using var reader = XmlReader.Create(stream, _settings);

                return TryRead(reader, out request, out refusal);
            }
            catch (XmlException exception)
            {
                refusal = "the body is not well-formed XML: " + exception.Message;

                return false;
            }
        }

        private static bool TryRead(XmlReader reader, out BrowseSoapRequest request, out string refusal)
        {
            request = default;

            if (!TryEnter(reader, "Envelope", SoapEnvelopeNamespace, allowAttributes: true, isDocumentElement: true, out refusal)
                || !TryEnter(reader, "Body", SoapEnvelopeNamespace, allowAttributes: false, isDocumentElement: false, out refusal)
                || !TryEnter(
                    reader,
                    "Browse",
                    UpnpServices.ServiceType.ContentDirectory,
                    allowAttributes: false,
                    isDocumentElement: false,
                    out refusal))
            {
                return false;
            }

            var values = new string?[ArgumentCount];
            ElementStep step;

            while ((step = NextElement(reader, out refusal)) == ElementStep.Element)
            {
                var index = reader.LocalName switch
                {
                    nameof(ObjectID) => ObjectIdSlot,
                    nameof(BrowseFlag) => BrowseFlagSlot,
                    nameof(Filter) => FilterSlot,
                    nameof(StartingIndex) => StartingIndexSlot,
                    nameof(RequestedCount) => RequestedCountSlot,
                    nameof(SortCriteria) => SortCriteriaSlot,
                    _ => UnknownArgument,
                };

                if (index == UnknownArgument)
                {
                    SkipToEndOfElement(reader);

                    continue;
                }

                if (reader.NamespaceURI.Length != 0 || HasAttributes(reader) || values[index] is not null)
                {
                    refusal = $"the argument {reader.LocalName} is namespaced, carries an attribute or repeats";

                    return false;
                }

                if (!TryReadText(reader, out values[index], out refusal))
                {
                    return false;
                }
            }

            if (step == ElementStep.Unexpected || !TryLeaveDocument(reader, out refusal))
            {
                return false;
            }

            if (Array.IndexOf(values, null) >= 0)
            {
                refusal = "an argument is missing";

                return false;
            }

            if (!TryParseInteger(values[StartingIndexSlot]!, out var startingIndex)
                || !TryParseInteger(values[RequestedCountSlot]!, out var requestedCount))
            {
                refusal = "StartingIndex or RequestedCount is not a plain integer";

                return false;
            }

            request = new BrowseSoapRequest(
                values[ObjectIdSlot]!,
                values[BrowseFlagSlot]!,
                values[FilterSlot]!,
                startingIndex,
                requestedCount,
                values[SortCriteriaSlot]!);

            return true;
        }

        // Moves onto the next element child of the open element, past whitespace. The refusal says what was found
        // instead, and is empty unless the step is Unexpected.
        private static ElementStep NextElement(XmlReader reader, out string refusal)
        {
            refusal = string.Empty;

            while (reader.Read())
            {
                switch (reader.NodeType)
                {
                    case XmlNodeType.Whitespace:
                        continue;
                    case XmlNodeType.Element:
                        return ElementStep.Element;
                    case XmlNodeType.EndElement:
                        return ElementStep.EndOfParent;
                    default:
                        refusal = $"unexpected {reader.NodeType} inside {reader.LocalName}";

                        return ElementStep.Unexpected;
                }
            }

            refusal = "the body ends early";

            return ElementStep.Unexpected;
        }

        private static bool TryEnter(
            XmlReader reader,
            string localName,
            string namespaceUri,
            bool allowAttributes,
            bool isDocumentElement,
            out string refusal)
        {
            var step = isDocumentElement
                ? FirstElement(reader, out refusal)
                : NextElement(reader, out refusal);

            if (step != ElementStep.Element)
            {
                refusal = step == ElementStep.EndOfParent
                    ? $"no {localName} element"
                    : refusal;

                return false;
            }

            if (reader.LocalName != localName || reader.NamespaceURI != namespaceUri)
            {
                refusal = $"expected {localName}, found {reader.LocalName} in '{reader.NamespaceURI}'";

                return false;
            }

            if ((!allowAttributes && HasAttributes(reader)) || reader.IsEmptyElement)
            {
                refusal = $"the {localName} element carries an attribute or is empty";

                return false;
            }

            return true;
        }

        // The document's first element, past the declaration and whitespace; EndOfParent when the document has none.
        private static ElementStep FirstElement(XmlReader reader, out string refusal)
        {
            refusal = string.Empty;

            while (reader.Read())
            {
                if (reader.NodeType is XmlNodeType.XmlDeclaration or XmlNodeType.Whitespace)
                {
                    continue;
                }

                if (reader.NodeType == XmlNodeType.Element)
                {
                    return ElementStep.Element;
                }

                refusal = $"unexpected {reader.NodeType} before the envelope";

                return ElementStep.Unexpected;
            }

            return ElementStep.EndOfParent;
        }

        // After Browse's end tag: nothing but whitespace up to Body's and Envelope's end tags, then the end.
        private static bool TryLeaveDocument(XmlReader reader, out string refusal)
        {
            var step = NextElement(reader, out refusal);

            if (step == ElementStep.EndOfParent)
            {
                step = NextElement(reader, out refusal);
            }

            if (step != ElementStep.EndOfParent)
            {
                refusal = step == ElementStep.Element
                    ? "the body carries more than one action"
                    : refusal;

                return false;
            }

            while (reader.Read())
            {
                if (reader.NodeType != XmlNodeType.Whitespace)
                {
                    refusal = $"unexpected {reader.NodeType} after the envelope";

                    return false;
                }
            }

            return true;
        }

        // An empty element, or one plain text node with no XML whitespace at either end.
        private static bool TryReadText(XmlReader reader, out string? value, out string refusal)
        {
            var name = reader.LocalName;
            value = null;
            refusal = string.Empty;

            if (reader.IsEmptyElement)
            {
                value = string.Empty;

                return true;
            }

            if (!reader.Read())
            {
                refusal = "the body ends early";

                return false;
            }

            if (reader.NodeType == XmlNodeType.EndElement)
            {
                value = string.Empty;

                return true;
            }

            var text = reader.NodeType == XmlNodeType.Text ? reader.Value : null;

            if (text is null || IsXmlWhitespace(text[0]) || IsXmlWhitespace(text[^1])
                || !reader.Read() || reader.NodeType != XmlNodeType.EndElement)
            {
                refusal = $"the argument {name} is not one plain text value";

                return false;
            }

            value = text;

            return true;
        }

        // Leaves the reader on the element's own end tag, as reading an argument does, rather than past it as
        // XmlReader.Skip does - the next read then lands on the following sibling, not inside it.
        private static void SkipToEndOfElement(XmlReader reader)
        {
            if (reader.IsEmptyElement)
            {
                return;
            }

            var depth = reader.Depth;

            while (reader.Read() && reader.Depth > depth)
            {
            }
        }

        private static bool HasAttributes(XmlReader reader)
        {
            if (!reader.MoveToFirstAttribute())
            {
                return false;
            }

            do
            {
                if (reader.Prefix != "xmlns" && !(reader.Prefix.Length == 0 && reader.LocalName == "xmlns"))
                {
                    _ = reader.MoveToElement();

                    return true;
                }
            }
            while (reader.MoveToNextAttribute());

            _ = reader.MoveToElement();

            return false;
        }

        private static bool TryParseInteger(string text, out int value)
        {
            var digits = text.StartsWith('-') ? text.AsSpan(1) : text.AsSpan();
            value = 0;

            return digits.Length != 0
                && digits.IndexOfAnyExceptInRange('0', '9') < 0
                && int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);
        }

        private static bool IsXmlWhitespace(char value)
        {
            return value is ' ' or '\t' or '\r' or '\n';
        }

        // What moving to the next element found.
        private enum ElementStep
        {
            None = 0,
            Element = 1,
            EndOfParent = 2,
            Unexpected = 3,
        }
    }
}
