using DlnaServer.Core.Configuration;
using DlnaServer.Core.Dlna;
using DlnaServer.Host.Upnp.Control;
using DlnaServer.Upnp.Constants;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace DlnaServer.IntegrationTests
{
    /// <summary>
    /// Covers <c>GetProtocolInfo</c>, which tells a renderer what this server can serve before it browses.
    /// </summary>
    [TestFixture]
    internal sealed class ConnectionManagerServiceTest
    {
        /// <summary>
        /// The source list is the configured extensions' MIMEs and every servable catalogue MIME, the same
        /// string on every ask while the configuration stands.
        /// </summary>
        [Test]
        public void GetProtocolInfo_AskedTwice_AnswersTheBuiltListBothTimes()
        {
            // Arrange
            var options = new DlnaOptions();
            options.Library.MediaFileExtensions[".xyz"] = new MediaExtensionOptions { Mime = "VideoMsvideo" };
            var service = CreateService(new StaticOptionsMonitor<DlnaOptions>(options));

            // Act
            var first = service.GetProtocolInfo().Source;
            var second = service.GetProtocolInfo().Source;

            // Assert
            first.Should().Be(ExpectedSourceList(options),
                "because the list is every configured and every servable catalogue MIME, sorted, once each");
            second.Should().BeSameAs(first, "because an unchanged configuration is answered from the list already built");
        }

        /// <summary>
        /// A new configuration - a reload or a settings save - is in the very next answer.
        /// </summary>
        [Test]
        public void GetProtocolInfo_AfterTheConfigurationChanges_AnswersTheNewList()
        {
            // Arrange
            var monitor = new MutableOptionsMonitor<DlnaOptions>(new DlnaOptions());
            var service = CreateService(monitor);
            var before = service.GetProtocolInfo().Source;

            var changed = new DlnaOptions();
            changed.Library.MediaFileExtensions[".xyz"] = new MediaExtensionOptions { Mime = "VideoAvi" };
            monitor.CurrentValue = changed;

            // Act
            var after = service.GetProtocolInfo().Source;

            // Assert
            after.Should().Be(ExpectedSourceList(changed), "because the list follows the configuration in force");
            after.Should().NotBe(before, "because the new configuration names a MIME the catalogue alone does not serve");
            before.Should().Be(ExpectedSourceList(new DlnaOptions()), "because the first answer followed the first one");
        }

        /// <summary>
        /// An extension added to the same map is seen too, by the count guard.
        /// </summary>
        [Test]
        public void GetProtocolInfo_AfterAnExtensionIsAddedInPlace_AnswersTheNewList()
        {
            // Arrange
            var options = new DlnaOptions();
            var service = CreateService(new StaticOptionsMonitor<DlnaOptions>(options));
            _ = service.GetProtocolInfo();

            options.Library.MediaFileExtensions[".xyz"] = new MediaExtensionOptions { Mime = "AudioXWav" };

            // Act
            var after = service.GetProtocolInfo().Source;

            // Assert
            after.Should().Contain("http-get:*:audio/x-wav:*",
                "because a map grown in place is not the map the list was built from");
            after.Should().Be(ExpectedSourceList(options), "because the rebuilt list is the fresh one");
        }

        private static ConnectionManagerService CreateService(IOptionsMonitor<DlnaOptions> options)
        {
            return new ConnectionManagerService(options, NullLogger<ConnectionManagerService>.Instance);
        }

        // Built here from the inputs rather than through the service, so a cached list is compared with a fresh one.
        private static string ExpectedSourceList(DlnaOptions options)
        {
            var mimes = options.Library.MediaFileExtensions.Values
                .Select(static configured => Enum.Parse<DlnaMime>(configured.Mime, ignoreCase: true))
                .Concat(DlnaMimeCatalog.All.Where(static info => info.Mime.IsServable()).Select(static info => info.Mime));

            return DlnaProtocolInfo.BuildSourceList(mimes);
        }
    }
}
