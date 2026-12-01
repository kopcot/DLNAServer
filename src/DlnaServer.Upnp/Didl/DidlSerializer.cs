using System.Text;
using System.Xml;
using System.Xml.Serialization;

namespace DlnaServer.Upnp.Didl
{
    /// <summary>
    /// Serialises a DIDL-Lite document to the compact form carried inside a SOAP Browse response.
    /// </summary>
    /// <remarks>
    /// The result is embedded as escaped text inside the <c>Result</c> element, so it must carry no XML
    /// declaration and no indentation. The serializer is cached: constructing an
    /// <see cref="XmlSerializer"/> generates and compiles an assembly, which is far too expensive to
    /// repeat per Browse call.
    /// </remarks>
    public static class DidlSerializer
    {
        // A film with every optional property, four subtitles and a preview serialises to 1,330-1,720 characters,
        // depending on its title and path, so a full page of them fits the buffer without growing.
        private const int CharactersPerObject = 2_048;

        // Only a starting size, so it is capped: MaxBrowseRequestedCount allows 10,000 objects, which would otherwise
        // rent fifteen million characters before a single one is written.
        private const int MaximumCapacityHint = 1_048_576;

        private static readonly XmlSerializer _serializer = new(typeof(DidlDocument));

        private static readonly XmlWriterSettings _settings = new()
        {
            Indent = false,
            OmitXmlDeclaration = true,
            NamespaceHandling = NamespaceHandling.OmitDuplicates,
            Encoding = Encoding.UTF8,
        };

        /// <remarks>
        /// The returned string is the document's only copy. A Browse reply does not go through here - it keeps
        /// the pooled buffer <see cref="SerializeToPool"/> returns - because a subtitled 32-item page passes
        /// 42,500 characters, which puts this string on the large object heap.
        /// </remarks>
        public static string Serialize(DidlDocument document)
        {
            using var text = SerializeToPool(document);

            return new string(text.WrittenSpan);
        }

        /// <summary>
        /// Serialises <paramref name="document"/> into a buffer rented from the shared pool, which the caller
        /// returns by disposing the writer.
        /// </summary>
        /// <remarks>
        /// Never a plain buffer reserved up front: a reservation sized per object asked for one 49,152-character
        /// array - 98 KB on the large object heap - on every full Browse page, which on a 2-4 GB NAS is exactly
        /// the churn section 3 of docs/decisions.md rules out. A rented array is allocated once and reused, so the
        /// same per-object size is used here only to choose which pooled array to rent.
        /// </remarks>
        internal static PooledStringWriter SerializeToPool(DidlDocument document)
        {
            ArgumentNullException.ThrowIfNull(document);

            var text = new PooledStringWriter(CapacityFor(document));

            try
            {
                using (var writer = XmlWriter.Create(text, _settings))
                {
                    _serializer.Serialize(writer, document, document.Namespaces);
                }

                return text;
            }
            catch
            {
                text.Dispose();

                throw;
            }
        }

        /// <summary>
        /// How many characters <paramref name="document"/> is expected to serialise to, so the pooled buffer is
        /// rented once rather than grown through every size on the way.
        /// </summary>
        internal static int CapacityFor(DidlDocument document)
        {
            var objects = (long)document.Containers.Length + document.Items.Length;

            return (int)Math.Min(objects * CharactersPerObject, MaximumCapacityHint);
        }
    }
}
