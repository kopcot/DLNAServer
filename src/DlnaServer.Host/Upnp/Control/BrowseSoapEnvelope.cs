using System.Globalization;
using System.Text;
using System.Xml;
using DlnaServer.Upnp.Constants;
using DlnaServer.Upnp.Soap;
using DlnaServer.Upnp.Soap.ContentDirectory;

namespace DlnaServer.Host.Upnp.Control
{
    /// <summary>
    /// Writes a <see cref="BrowseResponse"/> as the SOAP envelope SoapCore writes for it, byte for byte.
    /// </summary>
    /// <remarks>
    /// The writer settings are the ones SoapCore 1.2.1.18's <c>SoapMessageEncoder.WriteMessageAsync</c> builds from
    /// its defaults, read from its IL: no declaration (UTF-8 with <c>OmitXmlDeclaration</c> on), indented with the
    /// platform's newline, UTF-8 without a byte order mark, characters checked, newlines replaced. The elements are
    /// the ones <see cref="CustomEnvelopeMessage"/> and SoapCore's message-contract body writer emit, in their order.
    /// <c>ContentDirectoryWireCaptureTest</c> holds the proof: the whole HTTP response, captured from SoapCore.
    /// </remarks>
    internal static class BrowseSoapEnvelope
    {
        private const string EnvelopeNamespace = "http://schemas.xmlsoap.org/soap/envelope/";
        private const string EncodingStyle = "http://schemas.xmlsoap.org/soap/encoding/";
        private const string SchemaNamespace = "http://www.w3.org/2001/XMLSchema";
        private const string SchemaInstanceNamespace = "http://www.w3.org/2001/XMLSchema-instance";
        private const string ServiceNamespace = UpnpServices.ServiceType.ContentDirectory;

        private static readonly XmlWriterSettings _settings = new()
        {
            OmitXmlDeclaration = true,
            Indent = true,
            Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            CloseOutput = false,
            CheckCharacters = true,
            NewLineHandling = NewLineHandling.Replace,
        };

        public static void Write(BrowseResponse response, Stream output)
        {
            using var writer = XmlWriter.Create(output, _settings);

            writer.WriteStartDocument();
            writer.WriteStartElement("s", "Envelope", EnvelopeNamespace);
            writer.WriteAttributeString("xmlns", "s", null, EnvelopeNamespace);
            writer.WriteAttributeString("s", "encodingStyle", null, EncodingStyle);
            writer.WriteAttributeString("xmlns", "xsd", null, SchemaNamespace);
            writer.WriteAttributeString("xmlns", "xsi", null, SchemaInstanceNamespace);
            writer.WriteStartElement("s", "Body", EnvelopeNamespace);
            writer.WriteStartElement("BrowseResponse", ServiceNamespace);

            writer.WriteStartElement("Result", ServiceNamespace);
            response.WriteResult(writer);
            writer.WriteEndElement();

            writer.WriteElementString("NumberReturned", ServiceNamespace, ToText(response.NumberReturned));
            writer.WriteElementString("TotalMatches", ServiceNamespace, ToText(response.TotalMatches));
            writer.WriteElementString("UpdateID", ServiceNamespace, ToText(response.UpdateID));

            writer.WriteEndElement();
            writer.WriteEndElement();
            writer.WriteEndElement();
            writer.WriteEndDocument();
            writer.Flush();
        }

        private static string ToText(uint value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }
    }
}
