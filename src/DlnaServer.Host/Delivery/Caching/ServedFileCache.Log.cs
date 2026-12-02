using DlnaServer.Core.Delivery;
using Microsoft.Extensions.Caching.Memory;

namespace DlnaServer.Host.Delivery.Caching
{
    internal sealed partial class ServedFileCache
    {
        // Reports the configured value and the machine alongside the result, because the clamp is the
        // whole point: a 2 GB box silently gets an eighth of itself rather than whatever was configured,
        // and without all three numbers a surprising budget looks like a bug in the setting.
        [LoggerMessage(
            EventId = 1,
            Level = LogLevel.Information,
            Message = "Served-bytes cache holds up to {BudgetInMegabytes} MB "
                + "(configured {ConfiguredInMegabytes} MB, machine reports {AvailableInMegabytes} MB)")]
        private partial void LogBudget(
            long budgetInMegabytes,
            int configuredInMegabytes,
            long availableInMegabytes);

        [LoggerMessage(
            EventId = 2,
            Level = LogLevel.Debug,
            Message = "Cached {SizeInBytes} bytes of '{FilePath}' as {ContentClass}")]
        private partial void LogStored(string filePath, int sizeInBytes, CachedContentClass contentClass);

        [LoggerMessage(
            EventId = 3,
            Level = LogLevel.Warning,
            Message = "Could not read '{FilePath}' into the served-bytes cache; it will be served from disc")]
        private partial void LogReadFailed(string filePath, Exception exception);

        [LoggerMessage(
            EventId = 4,
            Level = LogLevel.Information,
            Message = "File caching was switched off; cached bytes released")]
        private partial void LogClearedAfterDisable();

        [LoggerMessage(
            EventId = 5,
            Level = LogLevel.Information,
            Message = "Served-bytes cache cleared on request; {EntryCount} entr(ies) dropped")]
        private partial void LogCleared(int entryCount);

        [LoggerMessage(
            EventId = 6,
            Level = LogLevel.Debug,
            Message = "Evicted '{FilePath}' because its content was rewritten. The cache is keyed by "
                + "path, so without this the previous bytes were served until their own expiry.")]
        private partial void LogEvicted(string filePath);

        [LoggerMessage(
            EventId = 7,
            Level = LogLevel.Debug,
            Message = "Served-bytes cache disposed; {EntryCount} entr(ies) released")]
        private partial void LogDisposed(int entryCount);

        [LoggerMessage(
            EventId = 8,
            Level = LogLevel.Debug,
            Message = "Did not cache '{FilePath}': {Reason}")]
        private partial void LogNotCached(string filePath, string reason);

        // Static, with the logger passed in: the eviction callback and the collection it queues hold no store.
        [LoggerMessage(
            EventId = 9,
            Level = LogLevel.Debug,
            Message = "Evicted {EvictedBytes} media bytes ({Reason}); not enough evicted since the last garbage collection "
                + "to force one, so the runtime frees them with its next own garbage collection")]
        private static partial void LogEvictionCollectionNotDue(ILogger logger, long evictedBytes, EvictionReason reason);

        // Information: forced collections are rare by design now, and each one is the answer to "why a gen2?".
        // Committed memory beside the heap: it is what a non-compacting collection may keep (ADR 0054).
        [LoggerMessage(
            EventId = 10,
            Level = LogLevel.Information,
            Message = "Forced a garbage collection for evicted media: paused {PauseMilliseconds:F1} ms, compacted {Compacted}, "
                + "managed heap {BeforeMegabytes} MB -> {AfterMegabytes} MB, committed {CommittedBeforeMegabytes} MB "
                + "at the previous garbage collection -> {CommittedAfterMegabytes} MB")]
        private static partial void LogEvictionCollected(
            ILogger logger,
            double pauseMilliseconds,
            bool compacted,
            long beforeMegabytes,
            long afterMegabytes,
            long committedBeforeMegabytes,
            long committedAfterMegabytes);
    }
}
