using System.ServiceModel;
using System.Xml;
using System.Xml.Serialization;
using DlnaServer.Upnp.Didl;

namespace DlnaServer.Upnp.Soap.ContentDirectory
{
    /// <summary>
    /// Reply to a <c>Browse</c> action.
    /// </summary>
    /// <remarks>
    /// Disposable because the serialised document is held in a buffer rented from the shared pool; disposing
    /// returns it. A reply that is never disposed only loses the pool that array.
    /// </remarks>
    [MessageContract(WrapperName = "BrowseResponse")]
    [XmlRoot(ElementName = "BrowseResponse")]
    public sealed class BrowseResponse : IDisposable
    {
        // Serialised once per process rather than per response: every Browse assigns Didl, so a
        // per-instance initializer serialised an empty document only to throw the result away.
        private static readonly string _emptyResult = DidlSerializer.Serialize(new DidlDocument());

        // Built on first read for the same reason: every Browse replaces it.
        private DidlDocument? _didl;

        // The Result is in the pooled buffer from assignment until it is read as a string, in the string otherwise.
        private PooledStringWriter? _serialized;
        private string? _result = _emptyResult;

        /// <summary>
        /// The document that will be serialised into <see cref="Result"/>.
        /// </summary>
        /// <remarks>
        /// <b>Assign this once the document is complete.</b> Serialising here rather than when
        /// <see cref="Result"/> is read is what keeps a failure recoverable: the XML serializer reads
        /// that property while writing the response body, so anything thrown from it arrives after the
        /// status line and the first bytes have gone - the connection tears and the renderer gets no
        /// SOAP fault, on the hottest path in the service. Doing it on assignment puts the failure back
        /// inside the service call, where it can still become a fault.
        /// <para>
        /// The serialised text is held in a buffer rented from the shared pool rather than as a string: a
        /// subtitled 32-item page passes 42,500 characters, where a string lands on the large object heap.
        /// <see cref="WriteResult"/> copies it out and <see cref="Dispose"/> returns it.
        /// </para>
        /// </remarks>
        [XmlIgnore]
        public DidlDocument Didl
        {
            get => _didl ??= new DidlDocument();
            set
            {
                var serialized = DidlSerializer.SerializeToPool(value);
                ReleaseBuffer();
                _didl = value;
                _serialized = serialized;
                _result = null;
            }
        }

        /// <summary>
        /// <b>Result</b><br />
        /// The DIDL-Lite document, carried as escaped XML inside this element.
        /// </summary>
        /// <remarks>
        /// Produced from <see cref="Didl"/> when that is assigned, so callers only ever build the object
        /// model. The setter exists because XML serialization requires one; nothing should call it.
        /// <para>
        /// Reading it turns the pooled buffer into a string and returns the buffer - the path SoapCore takes when
        /// it answers a Browse itself. A Browse answered outside SoapCore never reads it.
        /// </para>
        /// </remarks>
        [XmlElement(ElementName = "Result")]
        public string Result
        {
            get
            {
                if (_result is null)
                {
                    _result = new string(Serialized.WrittenSpan);
                    ReleaseBuffer();
                }

                return _result;
            }
            set => throw new NotSupportedException("Result is produced from the DIDL-Lite document.");
        }

        /// <summary>
        /// The length of <see cref="Result"/> in characters, before an envelope escapes it.
        /// </summary>
        [XmlIgnore]
        public int ResultLength => _result?.Length ?? Serialized.Length;

        /// <summary>
        /// <b>NumberReturned</b><br />
        /// How many objects this response carries.
        /// </summary>
        [XmlElement(ElementName = "NumberReturned")]
        public uint NumberReturned { get; set; }

        /// <summary>
        /// <b>TotalMatches</b><br />
        /// How many exist in total, so the renderer knows whether to ask for another page.
        /// </summary>
        [XmlElement(ElementName = "TotalMatches")]
        public uint TotalMatches { get; set; }

        /// <summary>
        /// <b>UpdateID</b><br />
        /// Changes when the library changes, letting a renderer discard a cached listing.
        /// </summary>
        [XmlElement(ElementName = "UpdateID")]
        public uint UpdateID { get; set; }

        private PooledStringWriter Serialized => _serialized ?? throw new ObjectDisposedException(nameof(BrowseResponse));

        /// <summary>
        /// Writes <see cref="Result"/> as the text of the element <paramref name="writer"/> has open, escaped
        /// exactly as <see cref="XmlWriter.WriteString(string)"/> escapes it, without making a string of it.
        /// </summary>
        public void WriteResult(XmlWriter writer)
        {
            ArgumentNullException.ThrowIfNull(writer);

            if (_result is not null)
            {
                writer.WriteString(_result);
            }
            else
            {
                Serialized.WriteTo(writer);
            }
        }

        /// <summary>
        /// Returns the pooled buffer, if it still holds <see cref="Result"/>. A <see cref="Result"/> not read before
        /// is gone: reading it, <see cref="ResultLength"/> or <see cref="WriteResult"/> afterwards throws
        /// <see cref="ObjectDisposedException"/>. One read before keeps its string.
        /// </summary>
        public void Dispose()
        {
            ReleaseBuffer();
        }

        private void ReleaseBuffer()
        {
            _serialized?.Dispose();
            _serialized = null;
        }
    }
}
