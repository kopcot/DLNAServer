using Microsoft.Extensions.Logging;

namespace DlnaServer.Admin.Components
{
    internal sealed partial class LibraryCountsCache
    {
        /// <summary>
        /// Trace: a Dashboard took the stored counts without touching the database.
        /// </summary>
        [LoggerMessage(
            EventId = 1,
            Level = LogLevel.Trace,
            Message = "Library counts reused for generation {Generation}")]
        private partial void LogReused(long generation);

        /// <summary>
        /// Debug: the library is about to be counted, and why the stored counts no longer answer.
        /// </summary>
        [LoggerMessage(
            EventId = 2,
            Level = LogLevel.Debug,
            Message = "Counting the library for generation {Generation} because {Reason}")]
        private partial void LogRecounting(long generation, string reason);

        /// <summary>
        /// Debug: once this caller held the count lock the stored counts already answered, so it did not count.
        /// </summary>
        [LoggerMessage(
            EventId = 3,
            Level = LogLevel.Debug,
            Message = "Library counts for generation {Generation} were already stored, taken for generation "
                + "{StoredGeneration}, when the count lock was taken - not counted again")]
        private partial void LogAlreadyCurrent(long generation, long storedGeneration);
    }
}
