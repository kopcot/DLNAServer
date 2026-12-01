using System.Collections.Concurrent;
using DlnaServer.Upnp.Description;

namespace DlnaServer.Host.Upnp
{
    /// <summary>
    /// Holds the built <c>description.xml</c> per device identity, so a renderer's fetch does not rebuild a
    /// document that changes only on a settings save or an identity change.
    /// </summary>
    /// <remarks>
    /// Singleton. Keyed on the device identifier and compared on the whole <see cref="DeviceDescription"/>,
    /// which is every input the document has - so a changed name, manufacturer or model, or a new identity,
    /// builds it again through <see cref="DeviceDescriptionBuilder.Build"/>, round trip and all. The cached
    /// string is exactly what that call returned.
    /// </remarks>
    public sealed partial class DeviceDescriptionCache
    {
        // One per network interface; past this, identities that came and went are dropped together.
        private const int MaxIdentities = 16;

        private readonly ConcurrentDictionary<Guid, Entry> _byDevice = new();
        private readonly ILogger<DeviceDescriptionCache> _logger;

        public DeviceDescriptionCache(ILogger<DeviceDescriptionCache> logger)
        {
            _logger = logger;
        }

        /// <summary>
        /// The document for <paramref name="description"/>, built on the first ask and after any of its
        /// inputs changes.
        /// </summary>
        public string Get(DeviceDescription description)
        {
            ArgumentNullException.ThrowIfNull(description);

            var hasEntry = _byDevice.TryGetValue(description.DeviceId, out var entry);

            if (hasEntry && entry!.Description == description)
            {
                return entry.Xml;
            }

            var xml = DeviceDescriptionBuilder.Build(description);

            // ponytail: dropping every identity at the cap rebuilds the live ones once; fine for a handful.
            if (!hasEntry && _byDevice.Count >= MaxIdentities)
            {
                _byDevice.Clear();
            }

            _byDevice[description.DeviceId] = new Entry(description, xml);

            if (hasEntry)
            {
                LogDescriptionRebuilt(description.DeviceId);
            }
            else
            {
                LogDescriptionBuilt(description.DeviceId);
            }

            return xml;
        }

        private sealed record Entry(DeviceDescription Description, string Xml);
    }
}
