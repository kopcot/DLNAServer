using System.Net;
using DlnaServer.Core.Configuration;
using DlnaServer.Host.Controllers;
using DlnaServer.Host.Upnp;
using DlnaServer.Upnp.Description;
using DlnaServer.Upnp.Ssdp;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace DlnaServer.IntegrationTests
{
    /// <summary>
    /// Covers <c>description.xml</c> as the controller sends it: the document a renderer fetches first.
    /// </summary>
    [TestFixture]
    internal sealed class MediaControllerTest
    {
        /// <remarks>
        /// Written by <see cref="GetDescription_SendsTheRecordedBytes"/> at <c>6c71193</c>, before the document was
        /// cached (perf batch B3, M-27); the device identifier is masked.
        /// </remarks>
        private const string RecordedDescription =
            "<?xml version=\"1.0\" encoding=\"utf-8\"?>"
            + "<root xmlns=\"urn:schemas-upnp-org:device-1-0\" xmlns:dlna=\"urn:schemas-dlna-org:device-1-0\" xmlns:sec=\"http://www.sec.co.kr/dlna\">"
            + "<specVersion><major>1</major><minor>0</minor></specVersion><device><dlna:X_DLNACAP />"
            + "<dlna:X_DLNADOC>DMS-1.50</dlna:X_DLNADOC><dlna:X_DLNADOC>M-DMS-1.50</dlna:X_DLNADOC>"
            + "<deviceType>urn:schemas-upnp-org:device:MediaServer:1</deviceType>"
            + "<friendlyName>ZEN DLNA Server (TESTBOX)</friendlyName><manufacturer>Kopco</manufacturer>"
            + "<manufacturerURL>https://github.com/kopcot/DLNAServer</manufacturerURL><modelName>1.0.0.0</modelName>"
            + "<UDN>uuid:DEVICE-ID</UDN><modelURL /><modelDescription /><modelNumber /><serialNumber />"
            + "<sec:ProductCap>smi,DCM10,getMediaInfo.sec,getCaptionInfo.sec</sec:ProductCap>"
            + "<sec:X_ProductCap>smi,DCM10,getMediaInfo.sec,getCaptionInfo.sec</sec:X_ProductCap><iconList><icon>"
            + "<mimetype>image/jpeg</mimetype><width>500</width><height>500</height><depth>24</depth>"
            + "<url>/icon/extraLarge.jpg</url></icon><icon><mimetype>image/png</mimetype><width>500</width>"
            + "<height>500</height><depth>24</depth><url>/icon/extraLarge.png</url></icon><icon>"
            + "<mimetype>image/jpeg</mimetype><width>120</width><height>120</height><depth>24</depth>"
            + "<url>/icon/large.jpg</url></icon><icon><mimetype>image/png</mimetype><width>120</width><height>120</height>"
            + "<depth>24</depth><url>/icon/large.png</url></icon><icon><mimetype>image/jpeg</mimetype><width>48</width>"
            + "<height>48</height><depth>24</depth><url>/icon/small.jpg</url></icon><icon><mimetype>image/png</mimetype>"
            + "<width>48</width><height>48</height><depth>24</depth><url>/icon/small.png</url></icon></iconList><serviceList>"
            + "<service><serviceType>urn:schemas-upnp-org:service:ConnectionManager:1</serviceType>"
            + "<serviceId>urn:upnp-org:serviceId:ConnectionManager</serviceId>"
            + "<eventSubURL>/event/eventAction/ConnectionManager</eventSubURL>"
            + "<controlURL>/ConnectionManagerService.asmx</controlURL><SCPDURL>/SCPD/connectionManager.xml</SCPDURL>"
            + "</service><service><serviceType>urn:schemas-upnp-org:service:X_MS_MediaReceiverRegistrar:1</serviceType>"
            + "<serviceId>urn:microsoft.com:serviceId:X_MS_MediaReceiverRegistrar</serviceId>"
            + "<eventSubURL>/event/eventAction/X_MS_MediaReceiverRegistrar</eventSubURL>"
            + "<controlURL>/MediaReceiverRegistrarService.asmx</controlURL>"
            + "<SCPDURL>/SCPD/MediaReceiverRegistrar.xml</SCPDURL></service><service>"
            + "<serviceType>urn:schemas-upnp-org:service:AVTransport:1</serviceType>"
            + "<serviceId>urn:upnp-org:serviceId:AVTransport</serviceId>"
            + "<eventSubURL>/event/eventAction/AVTransport</eventSubURL><controlURL>/AVTransportService.asmx</controlURL>"
            + "<SCPDURL>/SCPD/avTransport.xml</SCPDURL></service><service>"
            + "<serviceType>urn:schemas-upnp-org:service:ContentDirectory:1</serviceType>"
            + "<serviceId>urn:upnp-org:serviceId:ContentDirectory</serviceId>"
            + "<eventSubURL>/event/eventAction/ContentDirectory</eventSubURL>"
            + "<controlURL>/ContentDirectoryService.asmx</controlURL><SCPDURL>/SCPD/contentDirectory.xml</SCPDURL></service>"
            + "</serviceList></device></root>\n";

        private static readonly IPAddress _address = IPAddress.Parse("192.168.1.50");
        private static readonly IPAddress _secondAddress = IPAddress.Parse("10.0.0.7");

        /// <summary>
        /// The bytes and content type a renderer receives, asked by identity and by the address it arrived on.
        /// </summary>
        [Test]
        public void GetDescription_SendsTheRecordedBytes()
        {
            // Arrange
            var devices = CreateRegistry();
            var options = new DlnaOptions();
            options.Server.FriendlyName = "ZEN DLNA Server (TESTBOX)";
            var controller = CreateController(
                devices: devices,
                options: new StaticOptionsMonitor<DlnaOptions>(options),
                descriptions: new DeviceDescriptionCache(NullLogger<DeviceDescriptionCache>.Instance));

            // Act
            var byIdentity = (ContentResult)controller.GetDescription(uuid: devices.Identities[0].DeviceId);
            var byAddress = (ContentResult)controller.GetDescription(uuid: null);

            // Assert
            byIdentity.ContentType.Should().Be("text/xml; charset=\"utf-8\"",
                "because the reference sends the charset quoted and renderers were validated against it");
            byIdentity.Content!.Replace(devices.Identities[0].DeviceId.ToString(), "DEVICE-ID", StringComparison.Ordinal)
                .Should().Be(RecordedDescription,
                    "because description.xml must reach a renderer exactly as it did before it was cached");
            byAddress.Content.Should().Be(byIdentity.Content,
                "because the address the request arrived on resolves to the same, only identity");
        }

        private static UpnpDeviceRegistry CreateRegistry()
        {
            var registry = new UpnpDeviceRegistry(new FixedAddressProvider(), "TESTBOX", 26851);
            _ = registry.Refresh();

            return registry;
        }

        /// <summary>
        /// A second fetch is served the document the first one built, and it is what a fresh build makes.
        /// </summary>
        [Test]
        public void GetDescription_FetchedTwice_ServesTheDocumentBuiltForTheFirst()
        {
            // Arrange
            var devices = CreateRegistry();
            var options = new DlnaOptions();
            var controller = CreateController(
                devices: devices,
                options: new StaticOptionsMonitor<DlnaOptions>(options),
                descriptions: new DeviceDescriptionCache(NullLogger<DeviceDescriptionCache>.Instance));

            // Act
            var first = (ContentResult)controller.GetDescription(uuid: null);
            var second = (ContentResult)controller.GetDescription(uuid: null);

            // Assert
            second.Content.Should().BeSameAs(first.Content,
                "because a document whose inputs have not changed is not built again");
            second.Content.Should().Be(DeviceDescriptionBuilder.Build(Describe(devices.Identities[0], options)),
                "because the cached document is exactly what the builder returns, round trip included");
        }

        /// <summary>
        /// A settings save that renames the server is in the very next fetch.
        /// </summary>
        [Test]
        public void GetDescription_AfterTheSettingsChange_ServesTheNewDocument()
        {
            // Arrange
            var devices = CreateRegistry();
            var monitor = new MutableOptionsMonitor<DlnaOptions>(new DlnaOptions());
            var controller = CreateController(
                devices: devices,
                options: monitor,
                descriptions: new DeviceDescriptionCache(NullLogger<DeviceDescriptionCache>.Instance));
            _ = controller.GetDescription(uuid: null);

            var renamed = new DlnaOptions();
            renamed.Server.FriendlyName = "Renamed";
            monitor.CurrentValue = renamed;

            // Act
            var after = (ContentResult)controller.GetDescription(uuid: null);

            // Assert
            after.Content.Should().Be(DeviceDescriptionBuilder.Build(Describe(devices.Identities[0], renamed)),
                "because a renderer must see a new name as soon as it is saved");
            after.Content.Should().Contain("<friendlyName>Renamed</friendlyName>",
                "because the rebuilt document carries the saved name");
        }

        /// <summary>
        /// Each identity is served its own document, however the fetches interleave.
        /// </summary>
        [Test]
        public void GetDescription_ForEachIdentity_ServesThatIdentitysDocument()
        {
            // Arrange
            var devices = new UpnpDeviceRegistry(new FixedAddressProvider(_address, _secondAddress), "TESTBOX", 26851);
            _ = devices.Refresh();
            var options = new DlnaOptions();
            var controller = CreateController(
                devices: devices,
                options: new StaticOptionsMonitor<DlnaOptions>(options),
                descriptions: new DeviceDescriptionCache(NullLogger<DeviceDescriptionCache>.Instance));

            // Act
            var first = (ContentResult)controller.GetDescription(uuid: devices.Identities[0].DeviceId);
            var second = (ContentResult)controller.GetDescription(uuid: devices.Identities[1].DeviceId);
            var firstAgain = (ContentResult)controller.GetDescription(uuid: devices.Identities[0].DeviceId);

            // Assert
            second.Content.Should().Be(DeviceDescriptionBuilder.Build(Describe(devices.Identities[1], options)),
                "because the second identity's UDN is its own");
            firstAgain.Content.Should().Be(first.Content,
                "because the first identity's document is still its own after another identity was served");
            first.Content.Should().NotBe(second.Content, "because the two identities advertise different UDNs");
        }

        private static DeviceDescription Describe(UpnpDeviceIdentity identity, DlnaOptions options)
        {
            return new DeviceDescription(
                identity.DeviceId,
                options.Server.FriendlyName,
                options.Server.ManufacturerName,
                options.Server.ManufacturerUrl,
                options.Server.ModelName);
        }

        private static MediaController CreateController(
            IUpnpDeviceRegistry devices,
            IOptionsMonitor<DlnaOptions> options,
            DeviceDescriptionCache descriptions)
        {
            var context = new DefaultHttpContext();
            context.Connection.LocalIpAddress = _address;

            return new MediaController(devices, options, descriptions)
            {
                ControllerContext = new ControllerContext { HttpContext = context },
            };
        }

        private sealed class FixedAddressProvider : ILocalAddressProvider
        {
            private readonly IPAddress[] _addresses;

            public FixedAddressProvider(params IPAddress[] addresses)
            {
                _addresses = addresses.Length == 0
                    ? [_address]
                    : addresses;
            }

            public IReadOnlyList<IPAddress> GetBroadcastableAddresses()
            {
                return _addresses;
            }
        }
    }
}
