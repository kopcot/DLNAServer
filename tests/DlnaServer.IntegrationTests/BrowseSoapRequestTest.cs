using System.Text;
using DlnaServer.Host.Upnp.Control;

namespace DlnaServer.IntegrationTests
{
    /// <summary>
    /// Covers which Browse bodies are read outside SoapCore and what they bind to, against SoapCore 1.2.1.18's own
    /// binding of the same bodies (recorded in <see cref="BrowseSoapRequest"/>'s remarks).
    /// </summary>
    [TestFixture]
    internal sealed class BrowseSoapRequestTest
    {
        private const string Arguments = "<ObjectID>0</ObjectID><BrowseFlag>BrowseDirectChildren</BrowseFlag><Filter>*</Filter>"
            + "<StartingIndex>1</StartingIndex><RequestedCount>2</RequestedCount><SortCriteria>+dc:title</SortCriteria>";

        [TestCase(Arguments, "0|BrowseDirectChildren|*|1|2|+dc:title", TestName = "{m}(the usual request)")]
        [TestCase(
            "<SortCriteria/><RequestedCount>2</RequestedCount><Filter></Filter><StartingIndex>-1</StartingIndex>"
                + "<Extra>x</Extra><BrowseFlag>BrowseMetadata</BrowseFlag><ObjectID>a&amp;b c</ObjectID>",
            "a&b c|BrowseMetadata||-1|2|",
            TestName = "{m}(any order, an unknown element, empty elements and an entity)")]
        [TestCase(
            "<ObjectID>0</ObjectID><BrowseFlag>BrowseDirectChildren</BrowseFlag><Filter>*</Filter>"
                + "<StartingIndex>007</StartingIndex><RequestedCount>-0</RequestedCount><SortCriteria>x</SortCriteria>",
            "0|BrowseDirectChildren|*|7|0|x",
            TestName = "{m}(integers with leading zeros and a negative zero)")]
        public void TryParse_ABodySoapCoreBindsPlainly_ReadsTheSameArguments(string arguments, string expected)
        {
            // Arrange
            var body = Encoding.ASCII.GetBytes(BrowseSoapBodies.BrowseWith(arguments: arguments));

            // Act
            var isRead = BrowseSoapRequest.TryParse(buffer: body, length: body.Length, request: out var request, refusal: out var refusal);

            // Assert
            isRead.Should().BeTrue($"because this body binds plainly in SoapCore, but it was refused: {refusal}");
            $"{request.ObjectID}|{request.BrowseFlag}|{request.Filter}|{request.StartingIndex}|{request.RequestedCount}|{request.SortCriteria}"
                .Should().Be(expected, "because the arguments must be what SoapCore would bind from the same body");
        }

        [Test]
        public void TryParse_AnIndentedEnvelopeWithADeclaration_ReadsIt()
        {
            // Arrange
            var body = Encoding.ASCII.GetBytes("<?xml version=\"1.0\"?>\r\n<s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\">\r\n"
                + " <s:Body>\r\n  <u:Browse xmlns:u=\"urn:schemas-upnp-org:service:ContentDirectory:1\">\r\n   "
                + Arguments.Replace("><", ">\r\n   <", StringComparison.Ordinal)
                + "\r\n  </u:Browse>\r\n </s:Body>\r\n</s:Envelope>\r\n");

            // Act
            var isRead = BrowseSoapRequest.TryParse(buffer: body, length: body.Length, request: out var request, refusal: out var refusal);

            // Assert
            isRead.Should().BeTrue($"because whitespace between elements means nothing, but it was refused: {refusal}");
            request.SortCriteria.Should().Be("+dc:title", "because the indentation is not part of any argument");
        }

        [TestCase("<ObjectID>0</ObjectID><BrowseFlag>B</BrowseFlag><Filter>*</Filter><StartingIndex>1</StartingIndex>"
            + "<RequestedCount>2</RequestedCount>", TestName = "{m}(a missing argument, which SoapCore binds as null)")]
        [TestCase(Arguments + "<ObjectID>1</ObjectID>", TestName = "{m}(a repeated argument)")]
        [TestCase("<u:ObjectID>0</u:ObjectID><BrowseFlag>B</BrowseFlag><Filter>*</Filter><StartingIndex>1</StartingIndex>"
            + "<RequestedCount>2</RequestedCount><SortCriteria/>", TestName = "{m}(a namespaced argument)")]
        [TestCase("<ObjectID a=\"1\">0</ObjectID><BrowseFlag>B</BrowseFlag><Filter>*</Filter><StartingIndex>1</StartingIndex>"
            + "<RequestedCount>2</RequestedCount><SortCriteria/>", TestName = "{m}(an argument with an attribute)")]
        [TestCase("<ObjectID>0</ObjectID><BrowseFlag>B</BrowseFlag><Filter> </Filter><StartingIndex>1</StartingIndex>"
            + "<RequestedCount>2</RequestedCount><SortCriteria/>", TestName = "{m}(whitespace-only text, which SoapCore drops)")]
        [TestCase("<ObjectID> 0</ObjectID><BrowseFlag>B</BrowseFlag><Filter>*</Filter><StartingIndex>1</StartingIndex>"
            + "<RequestedCount>2</RequestedCount><SortCriteria/>", TestName = "{m}(padded text)")]
        [TestCase("<ObjectID><![CDATA[0]]></ObjectID><BrowseFlag>B</BrowseFlag><Filter>*</Filter><StartingIndex>1</StartingIndex>"
            + "<RequestedCount>2</RequestedCount><SortCriteria/>", TestName = "{m}(a CDATA section)")]
        [TestCase("<ObjectID>0<!-- c --></ObjectID><BrowseFlag>B</BrowseFlag><Filter>*</Filter><StartingIndex>1</StartingIndex>"
            + "<RequestedCount>2</RequestedCount><SortCriteria/>", TestName = "{m}(a comment)")]
        [TestCase("<ObjectID>0</ObjectID><BrowseFlag>B</BrowseFlag><Filter>*</Filter><StartingIndex>+1</StartingIndex>"
            + "<RequestedCount>2</RequestedCount><SortCriteria/>", TestName = "{m}(a signed integer)")]
        [TestCase("<ObjectID>0</ObjectID><BrowseFlag>B</BrowseFlag><Filter>*</Filter><StartingIndex> 1 </StartingIndex>"
            + "<RequestedCount>2</RequestedCount><SortCriteria/>", TestName = "{m}(a padded integer)")]
        [TestCase("<ObjectID>0</ObjectID><BrowseFlag>B</BrowseFlag><Filter>*</Filter><StartingIndex>9999999999</StartingIndex>"
            + "<RequestedCount>2</RequestedCount><SortCriteria/>", TestName = "{m}(an integer that overflows)")]
        [TestCase("<ObjectID>0</ObjectID><BrowseFlag>B</BrowseFlag><Filter>*</Filter><StartingIndex>abc</StartingIndex>"
            + "<RequestedCount>2</RequestedCount><SortCriteria/>", TestName = "{m}(a word for an integer)")]
        [TestCase("<ObjectID>\u00E9</ObjectID><BrowseFlag>B</BrowseFlag><Filter>*</Filter><StartingIndex>1</StartingIndex>"
            + "<RequestedCount>2</RequestedCount><SortCriteria/>", TestName = "{m}(a non-ASCII byte)")]
        public void TryParse_ABodyOutsideWhatWasChecked_RefusesIt(string arguments)
        {
            // Arrange
            var body = Encoding.UTF8.GetBytes(BrowseSoapBodies.BrowseWith(arguments: arguments));

            // Act
            var isRead = BrowseSoapRequest.TryParse(buffer: body, length: body.Length, request: out _, refusal: out var refusal);

            // Assert
            isRead.Should().BeFalse("because a body whose binding was not checked against SoapCore is left to SoapCore");
            refusal.Should().NotBeEmpty("because the hand-over is logged with its reason");
        }

        [TestCase("<s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\"><s:Header/><s:Body>"
            + "<u:Browse xmlns:u=\"urn:schemas-upnp-org:service:ContentDirectory:1\">" + Arguments + "</u:Browse></s:Body></s:Envelope>",
            TestName = "{m}(a SOAP header)")]
        [TestCase("<s:Envelope xmlns:s=\"http://www.w3.org/2003/05/soap-envelope\"><s:Body>"
            + "<u:Browse xmlns:u=\"urn:schemas-upnp-org:service:ContentDirectory:1\">" + Arguments + "</u:Browse></s:Body></s:Envelope>",
            TestName = "{m}(SOAP 1.2)")]
        [TestCase("<s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\"><s:Body>"
            + "<u:Browse xmlns:u=\"urn:schemas-upnp-org:service:ContentDirectory:2\">" + Arguments + "</u:Browse></s:Body></s:Envelope>",
            TestName = "{m}(another service version)")]
        [TestCase("<s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\"><s:Body>"
            + "<u:Browse xmlns:u=\"urn:schemas-upnp-org:service:ContentDirectory:1\">" + Arguments + "</u:Browse>"
            + "<u:Browse xmlns:u=\"urn:schemas-upnp-org:service:ContentDirectory:1\"/></s:Body></s:Envelope>",
            TestName = "{m}(two actions)")]
        [TestCase("<s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\"><s:Body>"
            + "<u:Browse xmlns:u=\"urn:schemas-upnp-org:service:ContentDirectory:1\">" + Arguments,
            TestName = "{m}(a truncated body)")]
        [TestCase("<!DOCTYPE x [<!ENTITY e \"0\">]><s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\"><s:Body>"
            + "<u:Browse xmlns:u=\"urn:schemas-upnp-org:service:ContentDirectory:1\">" + Arguments + "</u:Browse></s:Body></s:Envelope>",
            TestName = "{m}(a document type)")]
        public void TryParse_AnEnvelopeOutsideWhatWasChecked_RefusesIt(string envelope)
        {
            // Arrange
            var body = Encoding.UTF8.GetBytes(envelope);

            // Act
            var isRead = BrowseSoapRequest.TryParse(buffer: body, length: body.Length, request: out _, refusal: out var refusal);

            // Assert
            isRead.Should().BeFalse("because only a plain SOAP 1.1 envelope carrying one Browse is read here");
            refusal.Should().NotBeEmpty("because the hand-over is logged with its reason");
        }
    }
}
