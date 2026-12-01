using System.Globalization;
using System.Text;
using DlnaServer.Upnp.Ssdp;

namespace DlnaServer.Host.Upnp.Discovery
{
    /// <summary>
    /// The M-SEARCH replies for one identity as bytes, with a gap where <c>DATE</c> goes.
    /// </summary>
    /// <remarks>
    /// <c>DATE</c> is the only field that changes between two replies to the same target, so everything
    /// before and after it is encoded once. Both halves are cut out of what
    /// <see cref="SsdpMessageBuilder.CreateSearchResponse"/> builds, so the bytes sent stay that method's
    /// output by construction; the builder remains the one place the reply's layout is written down.
    /// Immutable after construction, so concurrent replies may share an instance.
    /// </remarks>
    internal sealed class SsdpSearchReplyTemplates
    {
        private const string DateHeader = "DATE: ";
        private const string LineEnd = "\r\n";

        // RFC 1123 is "ddd, dd MMM yyyy HH:mm:ss GMT", 29 bytes for any DateTime; slack costs nothing.
        private const int MaxDateLength = 32;

        private readonly byte[][] _heads;
        private readonly byte[][] _tails;

        public SsdpSearchReplyTemplates(UpnpDeviceIdentity identity, string serverSignature)
        {
            ArgumentNullException.ThrowIfNull(identity);

            Identity = identity;
            NotificationTypes = SsdpAdvertisement.NotificationTypesFor(identity);
            _heads = new byte[NotificationTypes.Count][];
            _tails = new byte[NotificationTypes.Count][];

            for (var index = 0; index < NotificationTypes.Count; index++)
            {
                var notificationType = NotificationTypes[index];
                var template = SsdpMessageBuilder.CreateSearchResponse(
                    DateTime.UnixEpoch,
                    identity.DescriptionUrl,
                    serverSignature,
                    notificationType,
                    SsdpMessageBuilder.CreateUniqueServiceName(identity.DeviceId, notificationType));

                var dateStart = template.IndexOf(DateHeader, StringComparison.Ordinal) + DateHeader.Length;
                var dateEnd = template.IndexOf(LineEnd, dateStart, StringComparison.Ordinal);

                _heads[index] = Encoding.UTF8.GetBytes(template[..dateStart]);
                _tails[index] = Encoding.UTF8.GetBytes(template[dateEnd..]);
            }
        }

        public UpnpDeviceIdentity Identity { get; }

        /// <summary>
        /// The targets a reply can be for, in announcement order; an index into this selects the reply.
        /// </summary>
        public IReadOnlyList<string> NotificationTypes { get; }

        /// <summary>
        /// A buffer at least this long holds the reply at <paramref name="index"/>.
        /// </summary>
        public int MaxLength(int index)
        {
            return _heads[index].Length + MaxDateLength + _tails[index].Length;
        }

        /// <summary>
        /// Writes the reply at <paramref name="index"/> dated <paramref name="nowUtc"/>, returning its length.
        /// </summary>
        public int Write(int index, DateTime nowUtc, Span<byte> destination)
        {
            var head = _heads[index];
            var tail = _tails[index];

            head.CopyTo(destination);

            if (!nowUtc.TryFormat(destination[head.Length..], out var dateLength, "R", CultureInfo.InvariantCulture))
            {
                throw new ArgumentException("The destination is shorter than MaxLength.", nameof(destination));
            }

            tail.CopyTo(destination[(head.Length + dateLength)..]);

            return head.Length + dateLength + tail.Length;
        }
    }
}
