namespace DlnaServer.Host.Upnp
{
    public sealed partial class DeviceDescriptionCache
    {
        // Debug: once per identity and per settings change, which is what tells a stale document from a cached one.
        [LoggerMessage(
            EventId = 1,
            Level = LogLevel.Debug,
            Message = "description.xml built for device {DeviceId}; it is served from memory until the settings or "
                + "the identity change")]
        private partial void LogDescriptionBuilt(Guid deviceId);

        [LoggerMessage(
            EventId = 2,
            Level = LogLevel.Debug,
            Message = "description.xml rebuilt for device {DeviceId}: the settings or the identity changed since it "
                + "was last built")]
        private partial void LogDescriptionRebuilt(Guid deviceId);
    }
}
