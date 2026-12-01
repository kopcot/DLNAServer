using System.Net;
using System.Net.Sockets;
using System.Text;
using DlnaServer.Core.Configuration;
using DlnaServer.Host.Upnp.Discovery;
using DlnaServer.Upnp.Ssdp;
using Microsoft.Extensions.Logging;

namespace DlnaServer.IntegrationTests
{
    /// <summary>
    /// Covers the notifier's reused datagrams and sockets, and when it re-reads the network interfaces.
    /// </summary>
    /// <remarks>
    /// The service is never started and nothing here sends a datagram that leaves the machine: the one test
    /// that sends does so from a loopback socket whose sending side has been shut down.
    /// </remarks>
    [TestFixture]
    internal sealed class SsdpNotifierHostedServiceTest
    {
        private const string Signature = "Linux/64bit/5.10 UPnP/1.0 DLNADOC/1.5 zen_dlna/1.0/26851";

        private static readonly UpnpDeviceIdentity _identity = new(
            DeviceId: new Guid("11111111-2222-3333-4444-555555555555"),
            Address: IPAddress.Parse("192.168.1.50"),
            Port: 26_851);

        private RecordingLoggerProvider _logs = null!;
        private ILoggerFactory _loggerFactory = null!;
        private MutableTimeProvider _clock = null!;

        [SetUp]
        public void SetUp()
        {
            _logs = new RecordingLoggerProvider();
            _loggerFactory = LoggerFactory.Create(b => b.AddProvider(_logs).SetMinimumLevel(LogLevel.Trace));
            _clock = new MutableTimeProvider(utcNow: new DateTimeOffset(2026, 12, 1, 7, 5, 9, TimeSpan.Zero));
        }

        [TearDown]
        public void TearDown()
        {
            _loggerFactory.Dispose();
            _logs.Dispose();
        }

        private static IEnumerable<TestCaseData> Advertisements()
        {
            foreach (var subtype in new[] { SsdpNotifierHostedService.AliveSubtype, SsdpNotifierHostedService.ByebyeSubtype })
            {
                foreach (var multicast in new[] { true, false })
                {
                    yield return new TestCaseData(subtype, multicast).SetArgDisplayNames(subtype, multicast ? "multicast" : "broadcast");
                }
            }
        }

        /// <summary>
        /// The cached bytes are the builder's - and the builder's are pinned literally in
        /// <c>SsdpMessageBuilderTest</c> - for every advertisement the notifier sends.
        /// </summary>
        [TestCaseSource(nameof(Advertisements))]
        public void SsdpAnnouncementTarget_ForEveryAdvertisement_HoldsTheBuilderBytes(string subtype, bool multicast)
        {
            // Arrange
            var host = multicast
                ? "239.255.255.250:1900"
                : "255.255.255.255:1900";
            var notificationTypes = SsdpAdvertisement.NotificationTypesFor(identity: _identity);

            // Act
            var datagrams = new SsdpAnnouncementTarget(identity: _identity, serverSignature: Signature)
                .Datagrams(subtype: subtype, multicast: multicast);

            // Assert
            datagrams.Should().HaveCount(notificationTypes.Count, "because every notification type is announced");

            for (var index = 0; index < notificationTypes.Count; index++)
            {
                var expected = SsdpMessageBuilder.CreateNotify(
                    hostEndpoint: host,
                    descriptionUrl: _identity.DescriptionUrl,
                    serverSignature: Signature,
                    notificationSubtype: subtype,
                    notificationType: notificationTypes[index],
                    uniqueServiceName: SsdpMessageBuilder.CreateUniqueServiceName(
                        deviceId: _identity.DeviceId,
                        notificationType: notificationTypes[index]));

                datagrams[index].Should().Equal(Encoding.UTF8.GetBytes(expected),
                    $"because the cached {subtype} for {notificationTypes[index]} must be the bytes the builder makes");
            }
        }

        [Test]
        public void PrepareTargets_KeepsTheTargetsUntilTheIdentitiesChange()
        {
            // Arrange
            var registry = new ScriptedDeviceRegistry(identities: [Loopback(port: 26_851)]);
            var notifier = CreateNotifier(registry: registry);

            // Act
            var first = notifier.PrepareTargets()[0];
            var firstClient = first.Client;
            var again = notifier.PrepareTargets()[0];
            var againClient = again.Client;
            registry.Identities = [Loopback(port: 26_852)];
            var changed = notifier.PrepareTargets()[0];

            // Assert
            firstClient.Should().NotBeNull("because a loopback address can always be bound");
            again.Should().BeSameAs(first, "because nothing changed, so neither the datagrams nor the socket are rebuilt");
            againClient.Should().BeSameAs(firstClient, "because one socket per identity is reused across announcements");
            changed.Should().NotBeSameAs(first, "because a changed identity announces a different LOCATION and USN");
            firstClient!.Client.Should().BeNull("because the replaced identity's socket is closed rather than leaked");

            DisposeClients(notifier: notifier);
        }

        [Test]
        public async Task SendAllAsync_AfterAFailedSend_ReopensTheSocketAndWarnsOncePerFault()
        {
            // Arrange
            var notifier = CreateNotifier(registry: new ScriptedDeviceRegistry(identities: [Loopback(port: 26_851)]));
            var target = notifier.PrepareTargets()[0];
            var broken = target.Client!;
            BreakSending(client: broken);

            // Act
            await notifier.SendAllAsync(subtype: SsdpNotifierHostedService.AliveSubtype, cancellationToken: CancellationToken.None);
            var afterFault = target.Client;
            var reopened = notifier.PrepareTargets()[0].Client;
            BreakSending(client: reopened!);
            await notifier.SendAllAsync(subtype: SsdpNotifierHostedService.AliveSubtype, cancellationToken: CancellationToken.None);

            // Assert
            afterFault.Should().BeNull("because a socket whose send failed is closed rather than reused");
            broken.Client.Should().BeNull("because the failed socket is disposed, not left open");
            reopened.Should().NotBeSameAs(broken, "because the next announcement goes out on a fresh socket");
            _logs.Entries.Count(static e => e.EventId.Id == 9).Should().Be(1,
                "because a fault that lasts two announcements is one Warning, not one per announcement or per datagram");
            _logs.Entries.Count(static e => e.EventId.Id == 3).Should().Be(28,
                "because every one of the 7 x 2 datagrams of both announcements was still attempted and logged at Debug");
            _logs.Entries.Should().Contain(static e => e.EventId.Id == 11,
                "because reopening a socket after a fault is recorded for debugging");

            DisposeClients(notifier: notifier);
        }

        [Test]
        public void RereadInterfacesIfDue_WithoutAnEvent_WaitsForTheFiveMinuteCheck()
        {
            // Arrange
            var registry = new ScriptedDeviceRegistry(identities: [_identity]);
            var notifier = CreateNotifier(registry: registry);

            // Act
            _clock.Advance(TimeSpan.FromMinutes(5) - TimeSpan.FromSeconds(1));
            notifier.RereadInterfacesIfDue();
            var beforeFiveMinutes = registry.RefreshCount;
            _clock.Advance(TimeSpan.FromSeconds(1));
            notifier.RereadInterfacesIfDue();
            notifier.RereadInterfacesIfDue();

            // Assert
            beforeFiveMinutes.Should().Be(0,
                "because with interfaces found and no address-change event there is nothing to re-read yet");
            registry.RefreshCount.Should().Be(1,
                "because the five-minute check re-reads once and then starts the next five minutes");
        }

        [Test]
        public void RereadInterfacesIfDue_AfterAnAddressChange_RereadsOnTheNextPass()
        {
            // Arrange
            var registry = new ScriptedDeviceRegistry(identities: [_identity]);
            var notifier = CreateNotifier(registry: registry);

            // Act
            notifier.OnNetworkAddressChanged(sender: null, e: EventArgs.Empty);
            notifier.RereadInterfacesIfDue();
            notifier.RereadInterfacesIfDue();

            // Assert
            registry.RefreshCount.Should().Be(1,
                "because an address-change event triggers one re-read at once and is then consumed");
            _logs.Entries.Should().Contain(static e => e.EventId.Id == 13 && e.Message.Contains("an address changed"),
                "because each re-read is logged at Debug with its reason");
        }

        /// <summary>
        /// The late-DHCP recovery: a server that started before its lease keeps looking every interval.
        /// </summary>
        [Test]
        public void RereadInterfacesIfDue_WithNoInterface_RereadsEveryPass()
        {
            // Arrange
            var registry = new ScriptedDeviceRegistry(identities: []);
            var notifier = CreateNotifier(registry: registry);

            // Act
            notifier.RereadInterfacesIfDue();
            notifier.RereadInterfacesIfDue();
            registry.NextIdentities = [_identity];
            notifier.RereadInterfacesIfDue();
            notifier.RereadInterfacesIfDue();

            // Assert
            registry.RefreshCount.Should().Be(3,
                "because with no interface the server re-reads every announce interval until a lease arrives, "
                + "and once one has, it waits for an event or the five-minute check again");
            _logs.Entries.Should().ContainSingle(static e => e.EventId.Id == 8 && e.Level == LogLevel.Information,
                "because the change in the advertised address set is logged at Information");
        }

        /// <summary>
        /// An address that can no longer be bound is usually one that has just gone; the interfaces are re-read on
        /// the next pass rather than after the five-minute check, in case the address-change event was missed.
        /// </summary>
        [Test]
        public void PrepareTargets_WhenASocketCannotBeOpened_RereadsTheInterfacesOnTheNextPass()
        {
            // Arrange
            var unbindable = new UpnpDeviceIdentity(
                DeviceId: new Guid("11111111-2222-3333-4444-555555555555"),
                Address: IPAddress.Parse("203.0.113.7"),
                Port: 26_851);
            var registry = new ScriptedDeviceRegistry(identities: [unbindable]);
            var notifier = CreateNotifier(registry: registry);

            // Act
            var target = notifier.PrepareTargets()[0];
            notifier.RereadInterfacesIfDue();

            // Assert
            target.Client.Should().BeNull("because 203.0.113.7 is a documentation address no interface here carries");
            registry.RefreshCount.Should().Be(1,
                "because a socket that cannot be opened re-reads the interfaces at once, not five minutes later");
        }

        /// <summary>
        /// A failed send is the other sign of an address that went away, and re-reads the interfaces the same way -
        /// once per streak of failures, so a network that always refuses one copy is not re-read every pass.
        /// </summary>
        [Test]
        public async Task SendAllAsync_AfterAFailedSend_RereadsTheInterfacesOncePerStreak()
        {
            // Arrange
            var registry = new ScriptedDeviceRegistry(identities: [Loopback(port: 26_851)]);
            var notifier = CreateNotifier(registry: registry);
            BreakSending(client: notifier.PrepareTargets()[0].Client!);

            // Act
            notifier.RereadInterfacesIfDue();
            var beforeTheFailure = registry.RefreshCount;
            await notifier.SendAllAsync(subtype: SsdpNotifierHostedService.AliveSubtype, cancellationToken: CancellationToken.None);
            notifier.RereadInterfacesIfDue();
            var afterTheFirstFailure = registry.RefreshCount;
            BreakSending(client: notifier.PrepareTargets()[0].Client!);
            await notifier.SendAllAsync(subtype: SsdpNotifierHostedService.AliveSubtype, cancellationToken: CancellationToken.None);
            notifier.RereadInterfacesIfDue();

            // Assert
            beforeTheFailure.Should().Be(0, "because nothing has failed yet and no event or five-minute check is due");
            afterTheFirstFailure.Should().Be(1,
                "because a failed send re-reads the interfaces on the next pass, not five minutes later");
            registry.RefreshCount.Should().Be(1,
                "because a second failing announcement in the same streak re-reads nothing more");

            DisposeClients(notifier: notifier);
        }

        private static UpnpDeviceIdentity Loopback(int port)
        {
            return new UpnpDeviceIdentity(
                DeviceId: new Guid("11111111-2222-3333-4444-555555555555"),
                Address: IPAddress.Loopback,
                Port: port);
        }

        // Shutting down an unconnected datagram socket fails on Linux, so it is connected to itself first;
        // every send after that raises a real SocketException without anything reaching the network.
        private static void BreakSending(UdpClient client)
        {
            client.Client.Connect(client.Client.LocalEndPoint!);
            client.Client.Shutdown(SocketShutdown.Send);
        }

        private static void DisposeClients(SsdpNotifierHostedService notifier)
        {
            foreach (var target in notifier.PrepareTargets())
            {
                target.Client?.Dispose();
            }
        }

        private SsdpNotifierHostedService CreateNotifier(ScriptedDeviceRegistry registry)
        {
            return new SsdpNotifierHostedService(
                devices: registry,
                options: new StaticOptionsMonitor<DlnaOptions>(value: new DlnaOptions()),
                timeProvider: _clock,
                logger: _loggerFactory.CreateLogger<SsdpNotifierHostedService>());
        }
    }
}
