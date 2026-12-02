using System.Diagnostics.CodeAnalysis;
using DlnaServer.Core.Contracts;
using Microsoft.Extensions.Logging;

namespace DlnaServer.Admin.Components
{
    /// <summary>
    /// The Dashboard's library counts, shared by every Dashboard in the process and kept until the
    /// library changes.
    /// </summary>
    /// <remarks>
    /// Counting reads every row of <c>Files</c> - about 70 ms on the NAS, and a disc that can never spin
    /// down while a Dashboard sits open in a tab, because the page re-counted every 30 seconds whether
    /// anything had changed or not. A snapshot is reused while <see cref="Core.Hosting.ILibraryChangeSignal"/>
    /// has not moved and the hidden folders are the same ones it was counted under; <see cref="MaxAge"/>
    /// is the safety net for a writer that forgets to mark.
    /// <para>
    /// Shared rather than per page because each page load builds the Dashboard twice - once pre-rendered,
    /// once when the circuit connects - and both used to count, as does every other open tab.
    /// </para>
    /// <para>
    /// The safety net is a day, not minutes: at ten minutes it was the Dashboard's only recount on a quiet
    /// library, every ten minutes for as long as a tab stayed open. Every writer that changes a count marks
    /// the signal, and <c>LibraryWriterMarksTest</c> fails when a new one does not.
    /// </para>
    /// </remarks>
    [SuppressMessage(
        "Design",
        "CA1001:Types that own disposable fields should be disposable",
        Justification = "The semaphore never creates its wait handle, so disposing it releases nothing, and "
            + "disposing it at shutdown made a Dashboard still waiting, or a holder about to release, throw "
            + "ObjectDisposedException - the reason AdminPageBase leaves its token source undisposed.")]
    internal sealed partial class LibraryCountsCache
    {
        internal static readonly TimeSpan MaxAge = TimeSpan.FromHours(24);

        // One recount at a time: a second Dashboard that misses while the first is counting waits, then finds
        // the first one's snapshot instead of reading every row again. Each still counts on its own circuit's
        // DbContext, so nothing a circuit owns is shared with another.
        private readonly SemaphoreSlim _countLock = new(1, 1);
        private readonly ILogger<LibraryCountsCache> _logger;

        private Snapshot? _current;

        public LibraryCountsCache(ILogger<LibraryCountsCache> logger)
        {
            _logger = logger;
        }

        /// <summary>
        /// The stored counts when they are still current for these conditions, otherwise null.
        /// </summary>
        internal Snapshot? Find(long generation, string hiddenFolders, DateTimeOffset now)
        {
            var current = Volatile.Read(ref _current);

            if (StaleReason(current, generation, hiddenFolders, now) is not null)
            {
                return null;
            }

            LogReused(generation);

            return current;
        }

        /// <summary>
        /// The stored counts when they are still current, otherwise the result of <paramref name="count"/>,
        /// stored for the next caller.
        /// </summary>
        /// <remarks>
        /// <paramref name="generation"/> is read by the caller <b>before</b> counting, for the reason
        /// <see cref="Store"/> gives. A caller that waited for the lock may find counts taken for a newer
        /// generation than its own; those are fresher than anything it would count, so it takes them.
        /// </remarks>
        internal async Task<Snapshot> GetOrCountAsync(
            long generation,
            string hiddenFolders,
            DateTimeOffset now,
            Func<CancellationToken, Task<(LibraryCountsDto Counts, int DirectoryCount)>> count,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(hiddenFolders);
            ArgumentNullException.ThrowIfNull(count);

            await _countLock.WaitAsync(cancellationToken);

            try
            {
                var current = Volatile.Read(ref _current);

                if (StaleReason(current, generation, hiddenFolders, now) is not { } reason)
                {
                    LogAlreadyCurrent(generation, current!.Generation);

                    return current;
                }

                LogRecounting(generation, reason);

                var (counts, directoryCount) = await count(cancellationToken);
                var snapshot = new Snapshot(generation, hiddenFolders, now, counts, directoryCount);

                Store(snapshot);

                return snapshot;
            }
            finally
            {
                _ = _countLock.Release();
            }
        }

        /// <remarks>
        /// The caller reads the generation <b>before</b> counting and stores it with the result, so a
        /// change landing mid-count leaves the snapshot one generation behind and the next look recounts.
        /// </remarks>
        internal void Store(Snapshot snapshot)
        {
            ArgumentNullException.ThrowIfNull(snapshot);

            Volatile.Write(ref _current, snapshot);
        }

        // Null while the snapshot still answers for these conditions; otherwise why it does not, for the log.
        private static string? StaleReason(Snapshot? current, long generation, string hiddenFolders, DateTimeOffset now)
        {
            if (current is null)
            {
                return "nothing was counted yet";
            }

            // Newer counts answer for an older generation too: they can only be closer to the library.
            if (current.Generation < generation)
            {
                return "the library changed";
            }

            if (!string.Equals(current.HiddenFolders, hiddenFolders, StringComparison.Ordinal))
            {
                return "the hidden folders changed";
            }

            return now - current.TakenAt >= MaxAge
                ? "the counts reached their age limit"
                : null;
        }

        /// <summary>
        /// One set of counts and the conditions they were taken under.
        /// </summary>
        internal sealed record Snapshot(
            long Generation,
            string HiddenFolders,
            DateTimeOffset TakenAt,
            LibraryCountsDto Counts,
            int DirectoryCount);
    }
}
