using DlnaServer.Host.Upnp.Control;
using DlnaServer.Upnp.Didl;
using DlnaServer.Upnp.Soap.ContentDirectory;

namespace DlnaServer.IntegrationTests
{
    /// <summary>
    /// Covers that copying the DIDL out of its pooled buffer escapes it exactly as writing the string does - the one
    /// part of the envelope whose bytes depend on what the library holds.
    /// </summary>
    [TestFixture]
    internal sealed class BrowseSoapEnvelopeTest
    {
        // Every character class XmlWriter treats specially in text: markup, both quotes, a CDATA terminator, each
        // newline form, a tab, a character outside the BMP and one outside ASCII.
        private const string Awkward = "A & B <C> \"D\" 'E' ]]> F\r\nG\nH\rI\tJ \U0001F600 \u00E9";

        [Test]
        public void Write_TheResultFromItsPooledBuffer_WritesTheBytesWritingItsStringWrites()
        {
            // Arrange
            using var response = new BrowseResponse
            {
                // Enough objects to pass the pooled writer's first buffer, so a regrowth is covered as well.
                Didl = new DidlDocument
                {
                    Containers = [.. Enumerable.Range(0, 200).Select(static i => new DidlContainer
                    {
                        ObjectId = i.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        ParentId = "0",
                        Title = Awkward,
                    })],
                },
                NumberReturned = 200,
                TotalMatches = 4_000_000_000,
                UpdateID = 1,
            };
            using var fromBuffer = new MemoryStream();
            using var fromString = new MemoryStream();

            // Act
            BrowseSoapEnvelope.Write(response: response, output: fromBuffer);
            _ = response.Result;
            BrowseSoapEnvelope.Write(response: response, output: fromString);

            // Assert
            response.ResultLength.Should().BeGreaterThan(8_192,
                "because the document must outgrow the pooled writer's first buffer for the regrowth to be covered");
            fromBuffer.ToArray().Should().Equal(fromString.ToArray(),
                "because the pooled buffer must reach the wire escaped exactly as SoapCore escapes the Result string");
        }
    }
}
