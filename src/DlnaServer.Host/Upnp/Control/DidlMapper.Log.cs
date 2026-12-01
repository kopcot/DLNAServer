using DlnaServer.Core.Dlna;

namespace DlnaServer.Host.Upnp.Control
{
    internal static partial class DidlMapper
    {
        /// <summary>
        /// A resource's protocolInfo was built for one item and not kept, because the cache for profiles the
        /// catalogue does not know is full - the value is right, it is only rebuilt on every Browse.
        /// </summary>
        [LoggerMessage(
            EventId = 1,
            Level = LogLevel.Debug,
            Message = "protocolInfo for {Mime} with profile {DlnaProfileName} and extension {Extension} was built "
                + "for this item only: the cache for profiles outside the catalogue is full at {Limit} entries")]
        private static partial void LogProtocolInfoNotCached(
            ILogger logger,
            DlnaMime mime,
            string? dlnaProfileName,
            string extension,
            int limit);
    }
}
