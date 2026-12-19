using DlnaServer.Host.Diagnostics;

namespace DlnaServer.IntegrationTests
{
    /// <summary>
    /// A value a client sent reaches a log line as one line of bounded length.
    /// </summary>
    [TestFixture]
    internal sealed class LogTextTest
    {
        [Test]
        public void Untrusted_WithALineBreak_WritesItAsAnEscape()
        {
            // Arrange
            const string value = "a\r\nb";

            // Act
            var logged = LogText.Untrusted(value);

            // Assert
            logged.Should().Be(@"a\u000D\u000Ab",
                "because a line break the sender wrote must not end the log line and start a forged one");
        }

        [Test]
        public void Untrusted_LongerThanTheMaximum_IsCutAndMarked()
        {
            // Arrange
            var value = new string('a', LogText.MaximumLength) + "\nb";

            // Act
            var logged = LogText.Untrusted(value);

            // Assert
            logged.Should().Be(new string('a', LogText.MaximumLength) + LogText.TruncatedMarker,
                "because the log keeps the start of a long value and says that the rest was cut");
        }

        [Test]
        public void Untrusted_CutInsideASurrogatePair_DropsTheWholePair()
        {
            // Arrange
            var value = new string('a', LogText.MaximumLength - 1) + "\U0001F600" + "tail";

            // Act
            var logged = LogText.Untrusted(value);

            // Assert
            logged.Should().Be(new string('a', LogText.MaximumLength - 1) + LogText.TruncatedMarker,
                "because half a surrogate pair is not a character, and a sink would write it as garbage");
        }

        [Test]
        public void Untrusted_ShortAndClean_ReturnsTheSameInstance()
        {
            // Arrange
            const string value = "/admin/settings";

            // Act
            var logged = LogText.Untrusted(value);

            // Assert
            logged.Should().BeSameAs(value,
                "because the common case is a clean value, and it should cost no allocation");
        }

        [Test]
        public void Untrusted_Null_StaysNull()
        {
            // Arrange
            // Act
            var logged = LogText.Untrusted(null);

            // Assert
            logged.Should().BeNull(
                "because a missing value is logged as missing, not as an empty string");
        }
    }
}
