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
    /// Covers what the SSDP listener admits, how it reports a flood, and the bytes of its replies.
    /// </summary>
    /// <remarks>
    /// Replies go over loopback only: the listener is never started, so nothing joins the multicast group.
    /// </remarks>
    [TestFixture]
    internal sealed class SsdpListenerHostedServiceTest
    {
        private const int ReplySlots = 64;

        private static readonly IPEndPoint _television = new(IPAddress.Parse("192.168.1.77"), 50_000);

        private static readonly UpnpDeviceIdentity _identity = new(
            new Guid("11111111-2222-3333-4444-555555555555"),
            IPAddress.Parse("192.168.1.50"),
            26_851);

        private static readonly byte[] _search = Encoding.UTF8.GetBytes(
            "M-SEARCH * HTTP/1.1\r\nHOST: 239.255.255.250:1900\r\nMAN: \"ssdp:discover\"\r\nMX: 1\r\nST: ssdp:all\r\n\r\n");

        private static readonly byte[] _notify = Encoding.UTF8.GetBytes(
            "NOTIFY * HTTP/1.1\r\nHOST: 239.255.255.250:1900\r\nNT: upnp:rootdevice\r\nNTS: ssdp:alive\r\n\r\n");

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

        [Test]
        public void Admit_ANotify_TakesNoReplySlot()
        {
            // Arrange
            var listener = CreateListener(identity: _identity);

            // Act
            var request = listener.Admit(received: new UdpReceiveResult(buffer: _notify, remoteEndPoint: _television));

            // Assert
            request.Should().BeNull("because a NOTIFY is not a search and gets no reply");
            listener.AvailableReplySlots.Should().Be(ReplySlots,
                "because classification runs before the slot is taken, so a NOTIFY never competes with a search");
        }

        [Test]
        public void Admit_ASearchWithoutTarget_TakesNoReplySlot()
        {
            // Arrange
            var listener = CreateListener(identity: _identity);
            var noTarget = Encoding.UTF8.GetBytes("M-SEARCH * HTTP/1.1\r\nMAN: \"ssdp:discover\"\r\nMX: 3\r\n\r\n");

            // Act
            var request = listener.Admit(received: new UdpReceiveResult(buffer: noTarget, remoteEndPoint: _television));

            // Assert
            request.Should().BeNull("because a search naming no target can match nothing and was never answered");
            listener.AvailableReplySlots.Should().Be(ReplySlots,
                "because holding a slot through the MX wait for a reply that is never sent only starves real searches");
        }

        [Test]
        public void Admit_ASearch_TakesOneReplySlot()
        {
            // Arrange
            var listener = CreateListener(identity: _identity);

            // Act
            var request = listener.Admit(received: new UdpReceiveResult(buffer: _search, remoteEndPoint: _television));

            // Assert
            request.Should().Be(new SsdpSearchRequest(SearchTarget: "ssdp:all", MaxWaitSeconds: 1),
                "because the search's target and wait are what the reply is built from");
            listener.AvailableReplySlots.Should().Be(ReplySlots - 1,
                "because an admitted search holds its slot until its reply has gone out");
        }

        [Test]
        public void Admit_AHundredDropsInAMinute_LogsTheFirstAndOneCount()
        {
            // Arrange
            var listener = CreateListener(identity: _identity);
            FillReplySlots(listener: listener);

            // Act
            for (var drop = 0; drop < 100; drop++)
            {
                _ = listener.Admit(received: new UdpReceiveResult(buffer: _search, remoteEndPoint: _television));
            }

            var duringTheMinute = WarningIds();
            _clock.Advance(TimeSpan.FromSeconds(61));
            _ = listener.Admit(received: new UdpReceiveResult(buffer: _notify, remoteEndPoint: _television));

            // Assert
            duringTheMinute.Should().Equal([9],
                "because only the first drop of a flood is logged on its own - one Warning per datagram used to "
                + "roll a week of logs out within hours");
            WarningIds().Should().Equal([9, 11],
                "because the rest of the minute's drops are reported as one count");
            _logs.Entries.Single(static e => e.EventId.Id == 11).Message.Should().Contain("Dropped 99 more")
                .And.Contain("from 1 source(s)",
                    "because the count covers every drop after the first, and names how many senders caused them");
        }

        [Test]
        public void Admit_AMinuteWithoutDrops_EndsTheFloodSoTheNextDropIsLoggedAgain()
        {
            // Arrange
            var listener = CreateListener(identity: _identity);
            FillReplySlots(listener: listener);
            _ = listener.Admit(received: new UdpReceiveResult(buffer: _search, remoteEndPoint: _television));

            // Act
            _clock.Advance(TimeSpan.FromSeconds(61));
            _ = listener.Admit(received: new UdpReceiveResult(buffer: _notify, remoteEndPoint: _television));
            _ = listener.Admit(received: new UdpReceiveResult(buffer: _search, remoteEndPoint: _television));

            // Assert
            _logs.Entries.Where(static e => e.Category.EndsWith(nameof(SsdpListenerHostedService), StringComparison.Ordinal))
                .Select(static e => e.EventId.Id)
                .Where(static id => id is 9 or 11 or 12)
                .Should().Equal([9, 12, 9],
                    "because a quiet minute ends the flood, and a later drop is news again rather than part of a count");
        }

        /// <summary>
        /// The bytes of every reply, sent over a real socket, against what the builder produces.
        /// </summary>
        [Test]
        public async Task HandleSafeAsync_ForSsdpAll_SendsEveryReplyAsTheBuilderBuildsIt()
        {
            // Arrange
            using var server = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
            using var television = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
            var televisionEndPoint = (IPEndPoint)television.Client.LocalEndPoint!;
            var search = Encoding.UTF8.GetBytes(
                "M-SEARCH * HTTP/1.1\r\nMAN: \"ssdp:discover\"\r\nMX: 1\r\nST: ssdp:all\r\n\r\n");
            var listener = CreateListener(identity: _identity);
            var received = new UdpReceiveResult(buffer: search, remoteEndPoint: televisionEndPoint);
            var request = listener.Admit(received: received)!.Value;
            var signature = UpnpServerSignature.Create(
                serverVersion: typeof(SsdpListenerHostedService).Assembly.GetName().Version!,
                port: new DlnaOptions().Server.Port);
            var expected = SsdpAdvertisement.NotificationTypesFor(identity: _identity)
                .Select(notificationType => SsdpMessageBuilder.CreateSearchResponse(
                    nowUtc: _clock.GetUtcNow().UtcDateTime,
                    descriptionUrl: _identity.DescriptionUrl,
                    serverSignature: signature,
                    searchTarget: notificationType,
                    uniqueServiceName: SsdpMessageBuilder.CreateUniqueServiceName(
                        deviceId: _identity.DeviceId,
                        notificationType: notificationType)))
                .ToArray();

            // Act
            await listener.HandleSafeAsync(
                client: server,
                received: received,
                request: request,
                cancellationToken: CancellationToken.None);

            var replies = new List<string>();

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));

            while (replies.Count < expected.Length)
            {
                var reply = await television.ReceiveAsync(timeout.Token);
                replies.Add(Encoding.UTF8.GetString(reply.Buffer));
            }

            // Assert
            replies.Should().Equal(expected,
                "because the cached halves and the formatted date must add up to the builder's reply byte for byte, "
                + "for every target, in announcement order");
            listener.AvailableReplySlots.Should().Be(ReplySlots,
                "because the slot taken when the search was admitted is released once its replies are out");
        }

        [Test]
        public void SsdpSearchReplyTemplates_ForEveryTarget_WriteTheBuilderBytes()
        {
            // Arrange
            const string signature = "Linux/64bit/5.10 UPnP/1.0 DLNADOC/1.5 zen_dlna/1.0/26851";
            var templates = new SsdpSearchReplyTemplates(identity: _identity, serverSignature: signature);
            var dates = new[]
            {
                new DateTime(2026, 12, 1, 7, 5, 9, DateTimeKind.Utc),
                new DateTime(2027, 2, 28, 23, 59, 59, DateTimeKind.Utc),
                new DateTime(1, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            };

            // Act & Assert
            foreach (var nowUtc in dates)
            {
                for (var index = 0; index < templates.NotificationTypes.Count; index++)
                {
                    var notificationType = templates.NotificationTypes[index];
                    var buffer = new byte[templates.MaxLength(index: index)];
                    var length = templates.Write(index: index, nowUtc: nowUtc, destination: buffer);
                    var expected = SsdpMessageBuilder.CreateSearchResponse(
                        nowUtc: nowUtc,
                        descriptionUrl: _identity.DescriptionUrl,
                        serverSignature: signature,
                        searchTarget: notificationType,
                        uniqueServiceName: SsdpMessageBuilder.CreateUniqueServiceName(
                            deviceId: _identity.DeviceId,
                            notificationType: notificationType));

                    buffer.AsSpan(0, length).ToArray().Should().Equal(Encoding.UTF8.GetBytes(expected),
                        $"because the reply for {notificationType} at {nowUtc:O} must be the builder's, byte for byte");
                }
            }
        }

        [Test]
        public void GetReplyTemplates_AreBuiltOncePerIdentity()
        {
            // Arrange
            var listener = CreateListener(identity: _identity);
            var other = new UpnpDeviceIdentity(
                DeviceId: _identity.DeviceId,
                Address: IPAddress.Parse("192.168.1.51"),
                Port: _identity.Port);

            // Act
            var first = listener.GetReplyTemplates(identity: _identity);
            var again = listener.GetReplyTemplates(identity: _identity);
            var changed = listener.GetReplyTemplates(identity: other);

            // Assert
            again.Should().BeSameAs(first, "because nothing in a reply but DATE changes while the identity stays");
            changed.Should().NotBeSameAs(first,
                "because a changed identity has another LOCATION and USN, so its replies are built again");
            changed.Identity.Should().Be(other, "because the rebuilt templates belong to the identity asked for");
        }

        private SsdpListenerHostedService CreateListener(UpnpDeviceIdentity identity)
        {
            return new SsdpListenerHostedService(
                devices: new ScriptedDeviceRegistry(identities: [identity]),
                options: new StaticOptionsMonitor<DlnaOptions>(value: new DlnaOptions()),
                timeProvider: _clock,
                logger: _loggerFactory.CreateLogger<SsdpListenerHostedService>());
        }

        private static void FillReplySlots(SsdpListenerHostedService listener)
        {
            for (var slot = 0; slot < ReplySlots; slot++)
            {
                _ = listener.Admit(received: new UdpReceiveResult(buffer: _search, remoteEndPoint: _television));
            }
        }

        private int[] WarningIds()
        {
            return _logs.Entries
                .Where(static e => e.Level == LogLevel.Warning)
                .Select(static e => e.EventId.Id)
                .ToArray();
        }
    }
}
