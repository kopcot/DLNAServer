using System.Net;
using System.Net.Sockets;
using System.Text;
using DlnaServer.Upnp.Ssdp;

namespace DlnaServer.Host.Upnp.Discovery
{
    /// <summary>
    /// Everything the notifier sends from one identity: its socket and every NOTIFY datagram, encoded once.
    /// </summary>
    /// <remarks>
    /// A NOTIFY has no field that changes between announcements, so each one - per subtype, destination
    /// and notification type - is built by <see cref="SsdpMessageBuilder.CreateNotify"/> when the identity
    /// is first seen and sent as the same bytes every interval after. A changed identity is a new target.
    /// Owned by the notifier's announce loop, which is the only thing that reads or writes it.
    /// </remarks>
    internal sealed class SsdpAnnouncementTarget
    {
        private readonly byte[][] _aliveMulticast;
        private readonly byte[][] _aliveBroadcast;
        private readonly byte[][] _byebyeMulticast;
        private readonly byte[][] _byebyeBroadcast;

        public SsdpAnnouncementTarget(UpnpDeviceIdentity identity, string serverSignature)
        {
            ArgumentNullException.ThrowIfNull(identity);

            Identity = identity;

            var types = SsdpAdvertisement.NotificationTypesFor(identity);
            const string alive = SsdpNotifierHostedService.AliveSubtype;
            const string byebye = SsdpNotifierHostedService.ByebyeSubtype;

            _aliveMulticast = Build(identity, serverSignature, alive, MulticastEndpoint, types);
            _aliveBroadcast = Build(identity, serverSignature, alive, BroadcastEndpoint, types);
            _byebyeMulticast = Build(identity, serverSignature, byebye, MulticastEndpoint, types);
            _byebyeBroadcast = Build(identity, serverSignature, byebye, BroadcastEndpoint, types);
        }

        /// <summary>
        /// The SSDP multicast group, which every announcement is sent to.
        /// </summary>
        public static IPEndPoint MulticastEndpoint { get; } =
            new(IPAddress.Parse(SsdpMessageBuilder.MulticastAddress), SsdpMessageBuilder.Port);

        /// <summary>
        /// The limited broadcast address, which announcements also go to when the compatibility setting asks.
        /// </summary>
        public static IPEndPoint BroadcastEndpoint { get; } = new(IPAddress.Broadcast, SsdpMessageBuilder.Port);

        public UpnpDeviceIdentity Identity { get; }

        /// <summary>
        /// The socket bound to this identity's address, or <see langword="null"/> until one is opened.
        /// </summary>
        public UdpClient? Client { get; set; }

        /// <summary>
        /// Whether the last announcement from this identity had a send fail.
        /// </summary>
        public bool IsFaulted { get; set; }

        public int DatagramCount => _aliveMulticast.Length * 4;

        /// <summary>
        /// The datagrams for one subtype and destination, in announcement order.
        /// </summary>
        public byte[][] Datagrams(string subtype, bool multicast)
        {
            return subtype switch
            {
                SsdpNotifierHostedService.AliveSubtype => multicast
                    ? _aliveMulticast
                    : _aliveBroadcast,
                SsdpNotifierHostedService.ByebyeSubtype => multicast
                    ? _byebyeMulticast
                    : _byebyeBroadcast,
                _ => throw new ArgumentOutOfRangeException(nameof(subtype), subtype, null),
            };
        }

        private static byte[][] Build(
            UpnpDeviceIdentity identity,
            string serverSignature,
            string subtype,
            IPEndPoint destination,
            IReadOnlyList<string> notificationTypes)
        {
            var datagrams = new byte[notificationTypes.Count][];

            for (var index = 0; index < datagrams.Length; index++)
            {
                var notificationType = notificationTypes[index];
                var message = SsdpMessageBuilder.CreateNotify(
                    $"{destination.Address}:{destination.Port}",
                    identity.DescriptionUrl,
                    serverSignature,
                    subtype,
                    notificationType,
                    SsdpMessageBuilder.CreateUniqueServiceName(identity.DeviceId, notificationType));

                datagrams[index] = Encoding.UTF8.GetBytes(message);
            }

            return datagrams;
        }
    }
}
