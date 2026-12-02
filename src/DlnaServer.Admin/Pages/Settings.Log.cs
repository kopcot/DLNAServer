using Microsoft.Extensions.Logging;

namespace DlnaServer.Admin.Pages
{
    public partial class Settings
    {
        /// <summary>
        /// Debug: a folder Check was refused because the previous one has not finished.
        /// </summary>
        [LoggerMessage(
            EventId = 1,
            Level = LogLevel.Debug,
            Message = "Folder check refused: the previous check is still running")]
        private static partial void LogCheckRefusedWhileRunning(ILogger logger);
    }
}
