using Microsoft.Extensions.Logging;

namespace DlnaServer.Admin.Pages
{
    public partial class Dashboard
    {
        /// <summary>
        /// Trace: a refresh tick found nothing the page shows had changed, so it sent no render.
        /// </summary>
        [LoggerMessage(
            EventId = 1,
            Level = LogLevel.Trace,
            Message = "Dashboard tick changed nothing on screen; render skipped")]
        private static partial void LogRenderSkipped(ILogger logger);
    }
}
