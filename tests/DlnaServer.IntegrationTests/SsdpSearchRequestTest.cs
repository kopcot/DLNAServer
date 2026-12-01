using System.Text;
using DlnaServer.Host.Upnp.Discovery;

namespace DlnaServer.IntegrationTests
{
    /// <summary>
    /// Pins how an incoming datagram is read. Every expectation is what the string parser this replaced
    /// returned for the same bytes, so a renderer that was answered before is answered the same way now.
    /// </summary>
    [TestFixture]
    internal sealed class SsdpSearchRequestTest
    {
        private const string Search =
            "M-SEARCH * HTTP/1.1\r\nHOST: 239.255.255.250:1900\r\nMAN: \"ssdp:discover\"\r\n";

        [TestCase(Search + "MX: 3\r\nST: ssdp:all\r\n\r\n", "ssdp:all", 3, TestName = "A typical search")]
        [TestCase("m-search * HTTP/1.1\r\nman: \"SSDP:Discover\"\r\nmx: 2\r\nst: upnp:rootdevice\r\n\r\n",
            "upnp:rootdevice", 2, TestName = "Method, header names and MAN in any case")]
        [TestCase(Search + "MX:   4 \t\r\nST:   urn:x  \t\r\n\r\n", "urn:x", 4, TestName = "Whitespace around values")]
        [TestCase(Search + "MX:5\r\nST:ssdp:all\r\n\r\n", "ssdp:all", 5, TestName = "No space after the colon")]
        [TestCase("M-SEARCH * HTTP/1.1\nMAN: \"ssdp:discover\"\nMX: 1\nST: ssdp:all\n\n", "ssdp:all", 1,
            TestName = "Bare LF line endings")]
        [TestCase("M-SEARCH * HTTP/1.1\rMAN: \"ssdp:discover\"\rMX: 1\rST: ssdp:all\r\r", "ssdp:all", 1,
            TestName = "Bare CR line endings")]
        [TestCase(Search + "ST: ssdp:all\r\n\r\n", "ssdp:all", null, TestName = "No MX")]
        [TestCase(Search + "MX: soon\r\nST: ssdp:all\r\n\r\n", "ssdp:all", null, TestName = "MX that is not a number")]
        [TestCase(Search + "MX: -1\r\nST: ssdp:all\r\n\r\n", "ssdp:all", -1, TestName = "Negative MX is read as sent")]
        [TestCase(Search + "MX: +2\r\nST: ssdp:all\r\n\r\n", "ssdp:all", 2, TestName = "MX with a plus sign")]
        [TestCase(Search + "MX: 120\r\nST: ssdp:all\r\n\r\n", "ssdp:all", 120, TestName = "MX above the cap is read as sent")]
        [TestCase(Search + "MX:\u00A03\u00A0\r\nST:\u00A0ssdp:all\u00A0\r\n\r\n", "ssdp:all", 3,
            TestName = "Non-breaking spaces are trimmed as string.Trim does")]
        [TestCase(Search + "MX: 1\r\nST: one\r\nST: two\r\nMX: 4\r\n\r\n", "one", 1, TestName = "The first ST and MX win")]
        [TestCase(Search + "ST: one\r\nST: two\r\n\r\n", "one", null,
            TestName = "The first ST wins when no MX ends the scan early")]
        [TestCase(Search + "MX : 3\r\nST : ssdp:all\r\n\r\n", null, null, TestName = "A space before the colon is no header")]
        [TestCase(Search + " MX: 3\r\n ST: ssdp:all\r\n\r\n", null, null, TestName = "Leading whitespace is no header")]
        [TestCase(Search + "STX: x\r\nMXX: 3\r\n\r\n", null, null, TestName = "A longer header name is not ST or MX")]
        [TestCase(Search + "MX: 2\r\n\r\n", null, 2, TestName = "No ST")]
        [TestCase(Search + "ST:\r\n\r\n", "", null, TestName = "An empty ST is empty, not missing")]
        [TestCase(Search + "ST: urn:caf\u00E9\r\n\r\n", "urn:caf\u00E9", null, TestName = "Non-ASCII in ST is decoded as UTF-8")]
        [TestCase("M-SEARCHING\r\nMAN: x \"SSDP:DISCOVER\" y\r\nST: a\r\n", "a", null,
            TestName = "Only the method prefix and the quoted MAN value are checked")]
        public void Parse_ASearch_ReadsTheTargetAndTheWait(string datagram, string? searchTarget, int? maxWaitSeconds)
        {
            // Arrange
            var bytes = Encoding.UTF8.GetBytes(datagram);

            // Act
            var request = SsdpSearchRequest.Parse(datagram: bytes);

            // Assert
            request.Should().Be(new SsdpSearchRequest(SearchTarget: searchTarget, MaxWaitSeconds: maxWaitSeconds),
                "because the string parser this replaced read exactly these values from the same datagram");
        }

        [Test]
        public void Parse_AnMxTooLongForTheStack_IsStillTrimmedAndRead()
        {
            // Arrange
            var bytes = Encoding.UTF8.GetBytes(Search + "MX:" + new string('\u00A0', 100) + "3\r\nST: ssdp:all\r\n\r\n");

            // Act
            var request = SsdpSearchRequest.Parse(datagram: bytes);

            // Assert
            request.Should().Be(new SsdpSearchRequest(SearchTarget: "ssdp:all", MaxWaitSeconds: 3),
                "because a value past the stack buffer falls back to a string and must read the same");
        }

        [TestCase("NOTIFY * HTTP/1.1\r\nHOST: 239.255.255.250:1900\r\nNT: upnp:rootdevice\r\nNTS: ssdp:alive\r\n\r\n",
            TestName = "A NOTIFY")]
        [TestCase("HTTP/1.1 200 OK\r\nST: ssdp:all\r\nMAN: \"ssdp:discover\"\r\n\r\n", TestName = "A search reply")]
        [TestCase("M-SEARCH * HTTP/1.1\r\nMX: 1\r\nST: ssdp:all\r\n\r\n", TestName = "An M-SEARCH without MAN")]
        [TestCase("M-SEARCH * HTTP/1.1\r\nMAN: ssdp:discover\r\nST: ssdp:all\r\n\r\n", TestName = "A MAN value without quotes")]
        [TestCase(" M-SEARCH * HTTP/1.1\r\nMAN: \"ssdp:discover\"\r\nST: ssdp:all\r\n\r\n",
            TestName = "Whitespace before the method")]
        [TestCase("M-SEARC", TestName = "A datagram shorter than the method")]
        [TestCase("", TestName = "An empty datagram")]
        [TestCase("M-SEARCH * HTTP/1.1\r\nMAN: \"ssdp:discove", TestName = "MAN cut off before its closing quote")]
        public void Parse_AnythingElse_IsNotASearch(string datagram)
        {
            // Arrange
            var bytes = Encoding.UTF8.GetBytes(datagram);

            // Act
            var request = SsdpSearchRequest.Parse(datagram: bytes);

            // Assert
            request.Should().BeNull(
                "because only an M-SEARCH carrying \"ssdp:discover\" was ever answered, and nothing else may take a reply slot");
        }
    }
}
