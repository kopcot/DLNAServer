namespace DlnaServer.Persistence.Repositories
{
    internal sealed partial class UploadDeviceRepository
    {
        /// <summary>
        /// Information: the table reached its cap, so the devices that uploaded least recently were
        /// forgotten. At most once per new device, and only once a thousand are known.
        /// </summary>
        [LoggerMessage(
            EventId = 1,
            Level = LogLevel.Information,
            Message = "Forgot {EvictedCount} upload device(s) that uploaded least recently, keeping the newest {MaxDevices}")]
        private partial void LogDevicesEvicted(int evictedCount, int maxDevices);

        /// <summary>
        /// Warning: the device was saved, but forgetting the least recent ones failed, so the table may hold
        /// more than the cap until the next new device runs the delete again.
        /// </summary>
        [LoggerMessage(
            EventId = 2,
            Level = LogLevel.Warning,
            Message = "Remembered the upload device, but could not forget the ones beyond the newest {MaxDevices}; the next new device retries")]
        private partial void LogEvictionFailed(int maxDevices, Exception exception);
    }
}
