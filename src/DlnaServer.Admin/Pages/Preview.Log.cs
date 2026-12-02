using Microsoft.Extensions.Logging;

namespace DlnaServer.Admin.Pages
{
    public partial class Preview
    {
        /// <summary>
        /// Debug: the prerendered page read the file's details only; the rest waits for the circuit.
        /// </summary>
        [LoggerMessage(
            EventId = 1,
            Level = LogLevel.Debug,
            Message = "Preview of {FileId} prerendered with its details only; tags, subtitles and neighbours wait for the circuit")]
        private static partial void LogPrerenderedWithDetailsOnly(ILogger logger, Guid fileId);

        /// <summary>
        /// Debug: after a subtitle edit only the details and the subtitle count were read again.
        /// </summary>
        [LoggerMessage(
            EventId = 2,
            Level = LogLevel.Debug,
            Message = "Preview of {FileId} re-read its details after a subtitle edit: {SubtitleCount} usable subtitle file(s)")]
        private static partial void LogReloadedAfterSubtitleEdit(ILogger logger, Guid fileId, int subtitleCount);
    }
}
