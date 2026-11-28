using Microsoft.Extensions.Logging;

namespace DlnaServer.Admin.Pages
{
    public partial class Maintenance
    {
        /// <summary>
        /// Warning, like the same act through <c>/manage</c>: the next scan may remove past the removal limit.
        /// A circuit has no caller address to name.
        /// </summary>
        [LoggerMessage(
            EventId = 1,
            Level = LogLevel.Warning,
            Message = "Removal override armed from the Maintenance page: the next scan may remove past the "
                + "removal limit once. Scan requested")]
        private static partial void LogDeletionOverrideArmed(ILogger logger);
    }
}
