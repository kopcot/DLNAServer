using Microsoft.Extensions.Logging;

namespace DlnaServer.Admin.Pages
{
    public partial class Library
    {
        /// <summary>
        /// Trace: a refresh tick found nothing that could change <em>Recently added</em>, so it read nothing.
        /// </summary>
        [LoggerMessage(
            EventId = 1,
            Level = LogLevel.Trace,
            Message = "Recently added left as it is: nothing changed since generation {Generation}")]
        private static partial void LogRecentRefreshSkipped(ILogger logger, long generation);

        /// <summary>
        /// Debug: <em>Recently added</em> is read again, and why.
        /// </summary>
        [LoggerMessage(
            EventId = 2,
            Level = LogLevel.Debug,
            Message = "Re-reading Recently added because {Reason}")]
        private static partial void LogRecentRefreshing(ILogger logger, string reason);
    }
}
