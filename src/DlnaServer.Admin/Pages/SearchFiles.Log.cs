using Microsoft.Extensions.Logging;

namespace DlnaServer.Admin.Pages
{
    public partial class SearchFiles
    {
        [LoggerMessage(
            EventId = 1,
            Level = LogLevel.Debug,
            Message = "File search refused: a number box is not a whole number (size from '{MinSize}', size to '{MaxSize}', width '{MinWidth}')")]
        private static partial void LogSearchRefused(ILogger logger, string? minSize, string? maxSize, string? minWidth);

        /// <summary>
        /// Debug: the circuit took the languages the prerendered page had read, instead of reading them again.
        /// </summary>
        [LoggerMessage(
            EventId = 2,
            Level = LogLevel.Debug,
            Message = "File search languages taken from the prerender: {AudioCount} audio, {SubtitleCount} subtitle")]
        private static partial void LogLanguagesRestored(ILogger logger, int audioCount, int subtitleCount);
    }
}
