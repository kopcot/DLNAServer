using DlnaServer.Admin.Components;
using DlnaServer.Core.Contracts;
using Microsoft.Extensions.Logging.Abstractions;

namespace DlnaServer.IntegrationTests
{
    /// <summary>
    /// The Dashboard re-reads the whole Files table only when this says the stored counts are no longer
    /// current, so each way they can go stale has to be seen here.
    /// </summary>
    [TestFixture]
    internal sealed class LibraryCountsCacheTest
    {
        private static readonly DateTimeOffset _takenAt = new(2026, 9, 24, 8, 0, 0, TimeSpan.Zero);

        private static readonly LibraryCountsDto _counts =
            new() { Total = 10, Video = 4, Audio = 3, Image = 2, Other = 1, Subtitles = 0 };

        [Test]
        public void Find_ForTheSameGenerationAndHiddenFolders_ReturnsTheStoredCounts()
        {
            // Arrange
            var cache = CreateCacheHolding(generation: 7, hiddenFolders: "@Recycle");

            // Act
            var found = cache.Find(generation: 7, hiddenFolders: "@Recycle", now: _takenAt.AddMinutes(9));

            // Assert
            found.Should().NotBeNull("because nothing that decides the counts has changed since they were taken");
            found!.Counts.Should().Be(_counts, "because the stored counts are the ones handed back");
        }

        [Test]
        public void Find_AfterTheLibraryChanged_ReturnsNothing()
        {
            // Arrange
            var cache = CreateCacheHolding(generation: 7, hiddenFolders: "@Recycle");

            // Act
            var found = cache.Find(generation: 8, hiddenFolders: "@Recycle", now: _takenAt.AddSeconds(5));

            // Assert
            found.Should().BeNull("because a scan or an edit marked the library as changed since the count");
        }

        [Test]
        public void Find_AfterTheHiddenFoldersChanged_ReturnsNothing()
        {
            // Arrange
            var cache = CreateCacheHolding(generation: 7, hiddenFolders: "@Recycle");

            // Act
            var found = cache.Find(generation: 7, hiddenFolders: "@Recycle\nPrivate", now: _takenAt.AddSeconds(5));

            // Assert
            found.Should().BeNull(
                "because hiding a folder changes the counts without writing anything to the library");
        }

        [Test]
        public void Find_OnceTheSnapshotIsTooOld_ReturnsNothing()
        {
            // Arrange
            var cache = CreateCacheHolding(generation: 7, hiddenFolders: "@Recycle");

            // Act
            var found = cache.Find(
                generation: 7,
                hiddenFolders: "@Recycle",
                now: _takenAt + LibraryCountsCache.MaxAge);

            // Assert
            found.Should().BeNull("because the age limit is the safety net for a writer that forgot to mark");
        }

        [Test]
        public void Find_BeforeAnythingWasStored_ReturnsNothing()
        {
            // Arrange
            var cache = CreateCache();

            // Act
            var found = cache.Find(generation: 0, hiddenFolders: string.Empty, now: _takenAt);

            // Assert
            found.Should().BeNull("because the first Dashboard to open has to count");
        }

        [Test]
        public void Find_WithinADayOfTheCount_ReturnsTheStoredCounts()
        {
            // Arrange
            var cache = CreateCacheHolding(generation: 7, hiddenFolders: "@Recycle");

            // Act
            var found = cache.Find(generation: 7, hiddenFolders: "@Recycle", now: _takenAt.AddHours(23));

            // Assert
            found.Should().NotBeNull(
                "because every writer marks the library, so the age limit is a day rather than the ten minutes "
                + "that recounted an idle library six times an hour");
        }

        [Test]
        public async Task GetOrCountAsync_WhileTheCountsAreCurrent_DoesNotCount()
        {
            // Arrange
            var cache = CreateCacheHolding(generation: 7, hiddenFolders: "@Recycle");
            var counted = 0;

            // Act
            var snapshot = await cache.GetOrCountAsync(
                generation: 7,
                hiddenFolders: "@Recycle",
                now: _takenAt.AddMinutes(1),
                count: _ =>
                {
                    counted++;

                    return Task.FromResult((_counts, 3));
                },
                cancellationToken: CancellationToken.None);

            // Assert
            counted.Should().Be(0, "because a Dashboard that lost the race to another one takes its counts");
            snapshot.Counts.Should().Be(_counts, "because the stored counts are handed back");
        }

        [Test]
        public async Task GetOrCountAsync_AfterTheLibraryChanged_CountsAndStoresTheResult()
        {
            // Arrange
            var cache = CreateCacheHolding(generation: 7, hiddenFolders: "@Recycle");
            var fresh = _counts with { Total = 11, Video = 5 };

            // Act
            var snapshot = await cache.GetOrCountAsync(
                generation: 8,
                hiddenFolders: "@Recycle",
                now: _takenAt.AddMinutes(1),
                count: _ => Task.FromResult((fresh, 4)),
                cancellationToken: CancellationToken.None);

            // Assert
            snapshot.Counts.Should().Be(fresh, "because the library moved on since the stored count");
            cache.Find(generation: 8, hiddenFolders: "@Recycle", now: _takenAt.AddMinutes(2))!.DirectoryCount
                .Should().Be(4, "because the new count is stored for the next Dashboard");
        }

        [Test]
        public async Task GetOrCountAsync_WhenNewerCountsAreStored_TakesThemInsteadOfCountingAnOlderGeneration()
        {
            // Arrange
            var cache = CreateCacheHolding(generation: 8, hiddenFolders: "@Recycle");
            var counted = 0;

            // Act
            var snapshot = await cache.GetOrCountAsync(
                generation: 7,
                hiddenFolders: "@Recycle",
                now: _takenAt.AddMinutes(1),
                count: _ =>
                {
                    counted++;

                    return Task.FromResult((_counts with { Total = 1 }, 1));
                },
                cancellationToken: CancellationToken.None);

            // Assert
            counted.Should().Be(0,
                "because a Dashboard that read its generation before waiting would count an older library");
            snapshot.Generation.Should().Be(8, "because the newer snapshot stays stored and is handed back");
        }

        [Test]
        public async Task GetOrCountAsync_TwoDashboardsMissingTogether_CountOnce()
        {
            // Arrange
            var cache = CreateCache();
            var counted = 0;
            var firstEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            async Task<(LibraryCountsDto, int)> SlowCountAsync(CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                _ = Interlocked.Increment(ref counted);
                firstEntered.TrySetResult();
                await release.Task;

                return (_counts, 3);
            }

            // Act
            var first = cache.GetOrCountAsync(
                generation: 1,
                hiddenFolders: string.Empty,
                now: _takenAt,
                count: SlowCountAsync,
                cancellationToken: CancellationToken.None);
            await firstEntered.Task;
            var second = cache.GetOrCountAsync(
                generation: 1,
                hiddenFolders: string.Empty,
                now: _takenAt,
                count: SlowCountAsync,
                cancellationToken: CancellationToken.None);
            release.SetResult();
            var snapshots = await Task.WhenAll(first, second);

            // Assert
            counted.Should().Be(1,
                "because the second Dashboard waits for the first one's count instead of reading every row again");
            snapshots[1].Should().BeSameAs(snapshots[0], "because the waiter takes the snapshot the first one stored");
        }

        [Test]
        public async Task GetOrCountAsync_AfterACountFailed_LetsTheNextCallerCount()
        {
            // Arrange
            var cache = CreateCache();
            var failing = async () => await cache.GetOrCountAsync(
                generation: 1,
                hiddenFolders: string.Empty,
                now: _takenAt,
                count: _ => throw new InvalidOperationException("database is locked"),
                cancellationToken: CancellationToken.None);
            await failing.Should().ThrowAsync<InvalidOperationException>(
                "because the failure belongs to the caller that counted");

            // Act
            var countTask = cache.GetOrCountAsync(
                generation: 1,
                hiddenFolders: string.Empty,
                now: _takenAt,
                count: _ => Task.FromResult((_counts, 3)),
                cancellationToken: CancellationToken.None);
            var finished = await Task.WhenAny(countTask, Task.Delay(TimeSpan.FromSeconds(10)));

            // Assert
            finished.Should().BeSameAs(countTask,
                "because a failed count must give the lock back, or every Dashboard would hang");
            (await countTask).Counts.Should().Be(_counts, "because the next caller counts for itself");
        }

        private static LibraryCountsCache CreateCache()
        {
            return new LibraryCountsCache(NullLogger<LibraryCountsCache>.Instance);
        }

        private static LibraryCountsCache CreateCacheHolding(long generation, string hiddenFolders)
        {
            var cache = CreateCache();
            cache.Store(new LibraryCountsCache.Snapshot(generation, hiddenFolders, _takenAt, _counts, DirectoryCount: 3));

            return cache;
        }
    }
}
