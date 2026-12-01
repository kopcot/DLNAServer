using System.Net;
using DlnaServer.Upnp.Ssdp;

namespace DlnaServer.IntegrationTests
{
    /// <summary>
    /// A device registry whose interfaces change when a test says so, counting how often they are re-read.
    /// </summary>
    internal sealed class ScriptedDeviceRegistry : IUpnpDeviceRegistry
    {
        public ScriptedDeviceRegistry(IReadOnlyList<UpnpDeviceIdentity> identities)
        {
            Identities = identities;
        }

        public IReadOnlyList<UpnpDeviceIdentity> Identities { get; set; }

        /// <summary>
        /// What the next <see cref="Refresh"/> finds; null when the interfaces have not changed.
        /// </summary>
        public IReadOnlyList<UpnpDeviceIdentity>? NextIdentities { get; set; }

        public int RefreshCount { get; private set; }

        public bool Refresh()
        {
            RefreshCount++;

            if (NextIdentities is null)
            {
                return false;
            }

            Identities = NextIdentities;
            NextIdentities = null;

            return true;
        }

        public UpnpDeviceIdentity Resolve(IPAddress? localAddress)
        {
            return Identities[0];
        }
    }
}
