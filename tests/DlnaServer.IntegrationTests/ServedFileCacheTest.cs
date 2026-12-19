using System.Collections.Concurrent;
using System.Diagnostics.Tracing;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using DlnaServer.Core.Configuration;
using DlnaServer.Host.Delivery;
using DlnaServer.Host.Delivery.Caching;
using DlnaServer.Host.Delivery.Prefetch;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using DlnaServer.Core.Delivery;

namespace DlnaServer.IntegrationTests
{
    /// <summary>
    /// Exercises the served-bytes cache against real files. The cache exists for an acoustic reason -
    /// a file already sent must not wake a spun-down disc again - so what matters here is that a second
    /// read never reaches the file system, and that the byte budget is honoured in real bytes.
    /// </summary>
    [TestFixture]
    internal sealed class ServedFileCacheTest
    {
        private const int BytesPerMegabyte = 1024 * 1024;

        private string _root = null!;

        [SetUp]
        public void SetUp()
        {
            _root = Directory.CreateTempSubdirectory("dlna-cache-").FullName;
        }

        [TearDown]
        public void TearDown()
        {
            Directory.Delete(_root, recursive: true);
        }

        [Test]
        public async Task LoadAsync_ThenTryGet_ServesTheSameBytesFromMemory()
        {
            // Arrange
            var path = CreateFile("media.bin", sizeInBytes: 2048);
            using var cache = CreateCache(new FileCacheOptions());

            // Act
            var loaded = (await cache.LoadAsync(path, CachedContentClass.Media, CancellationToken.None)).Content;
            var isCached = cache.TryGet(path, out var cached);

            // Assert
            loaded.IsEmpty.Should().BeFalse("because the file is well within the per-file size limit");
            loaded.Length.Should().Be(2048, "because the whole file is read, not a prefix of it");
            isCached.Should().BeTrue("because a loaded file must be servable from memory afterwards");
            // Array identity, not value equality: BeSameAs cannot express this for a struct, and the
            // point of holding ReadOnlyMemory is precisely that a hit hands back a view over the same
            // buffer rather than a copy - which is what lets a response stream it through AsStream.
            MemoryMarshal.TryGetArray(cached, out var cachedSegment).Should().BeTrue(
                "because the payload is backed by an array the cache owns");
            MemoryMarshal.TryGetArray(loaded, out var loadedSegment).Should().BeTrue(
                "because the loaded payload is backed by that same array");
            cachedSegment.Array.Should().BeSameAs(loadedSegment.Array,
                "because the payload is handed out as a view rather than copied per request");
        }

        /// <summary>
        /// Deleting the file after caching it is how the test proves the second read never touches the disc.
        /// </summary>
        [Test]
        public async Task TryGet_AfterTheFileIsDeleted_StillServesTheCachedBytes()
        {
            // Arrange
            var path = CreateFile("gone.bin", sizeInBytes: 512);
            using var cache = CreateCache(new FileCacheOptions());
            _ = await cache.LoadAsync(path, CachedContentClass.Media, CancellationToken.None);

            // Act
            File.Delete(path);
            var isCached = cache.TryGet(path, out var cached);

            // Assert
            isCached.Should().BeTrue("because a cache hit must not consult the file system at all");
            cached.Length.Should().Be(512, "because the cached payload is the file as it was when read");
        }

        [Test]
        public async Task LoadAsync_ForAFileOverThePerFileLimit_DoesNotCacheIt()
        {
            // Arrange
            var path = CreateFile("big.bin", sizeInBytes: 4096);
            using var cache = CreateCache(new FileCacheOptions { MaxFileSizeInMegabytes = 0 });

            // Act
            var loaded = (await cache.LoadAsync(path, CachedContentClass.Media, CancellationToken.None)).Content;

            // Assert
            loaded.IsEmpty.Should().BeTrue(
                "because a file over MaxFileSizeInMegabytes always streams from disc, by design");
            cache.TryGet(path, out _).Should().BeFalse("because nothing was stored");
        }

        /// <summary>
        /// The reference gave every entry <c>Size = 1</c>, so its byte-denominated limit was really a
        /// count of files - 1240 megabytes became 1240 payloads of any size. Entries are sized by their
        /// real length here, and this is the test that says so.
        /// </summary>
        [Test]
        public async Task LoadAsync_WithAPerFileLimitLargerThanTheBudget_ClampsItAndReadsNothing()
        {
            // Arrange
            var path = CreateFile("over-budget.bin", sizeInBytes: 2 * BytesPerMegabyte);

            using var cache = CreateCache(new FileCacheOptions
            {
                MaxTotalSizeInMegabytes = 1,
                MaxFileSizeInMegabytes = 512,
            });

            // Act
            var loaded = (await cache.LoadAsync(path, CachedContentClass.Media, CancellationToken.None)).Content;

            // Assert
            loaded.IsEmpty.Should().BeTrue(
                "because the per-file limit is clamped to a share of the budget, so a 2 MB payload is "
                + "refused before it is read - the previous behaviour read the whole file and then threw "
                + "the bytes away when the store rejected them");
            cache.TryGet(path, out _).Should().BeFalse(
                "because nothing was stored");
        }

        [Test]
        public async Task LoadAsync_ForAMissingFile_ReturnsNullWithoutThrowing()
        {
            // Arrange
            using var cache = CreateCache(new FileCacheOptions());

            // Act
            var loaded = (await cache.LoadAsync(
                Path.Combine(_root, "not-there.bin"),
                CachedContentClass.Media,
                CancellationToken.None)).Content;

            // Assert
            loaded.IsEmpty.Should().BeTrue(
                "because a missing file is a 404 for the caller to decide on, not an exception here");
        }

        [Test]
        public async Task LoadAsync_ForAnEmptyFile_DoesNotCacheIt()
        {
            // Arrange
            var path = CreateFile("empty.bin", sizeInBytes: 0);
            using var cache = CreateCache(new FileCacheOptions());

            // Act
            var loaded = (await cache.LoadAsync(path, CachedContentClass.Media, CancellationToken.None)).Content;

            // Assert
            loaded.IsEmpty.Should().BeTrue(
                "because there is nothing to hold and a zero-length entry has no size");
        }

        [Test]
        public async Task LoadAsync_ForAMissingFile_SaysTheFileIsMissing()
        {
            // Arrange
            using var cache = CreateCache(new FileCacheOptions());

            // Act
            var loaded = await cache.LoadAsync(
                Path.Combine(_root, "not-there.bin"),
                CachedContentClass.Thumbnail,
                CancellationToken.None);

            // Assert
            loaded.IsMissing.Should().BeTrue(
                "because the cache has just looked, and a caller told so need not stat the path again");
        }

        /// <remarks>
        /// Each of these says nothing about whether the file exists, so reporting one as missing would
        /// turn a servable file into a 404.
        /// </remarks>
        [TestCase(0, true)]
        [TestCase(2 * 1024 * 1024, true)]
        [TestCase(256, false)]
        public async Task LoadAsync_ForAFileThatIsThereButNotCached_DoesNotSayItIsMissing(int sizeInBytes, bool isEnabled)
        {
            // Arrange
            var path = CreateFile($"present-{sizeInBytes}-{isEnabled}.bin", sizeInBytes: sizeInBytes);
            using var cache = CreateCache(new FileCacheOptions
            {
                Enabled = isEnabled,
                MaxTotalSizeInMegabytes = 4,
                MaxFileSizeInMegabytes = 1,
            });

            // Act
            var loaded = await cache.LoadAsync(path, CachedContentClass.Media, CancellationToken.None);

            // Assert
            loaded.Content.IsEmpty.Should().BeTrue("because an empty, too large or uncached file is not held");
            loaded.IsMissing.Should().BeFalse("because the file is on disc, whatever kept it out of memory");
        }

        /// <remarks>
        /// The marker is retired by the shared read itself, once, rather than by a continuation every
        /// waiter attached - so it must still go when the read is over.
        /// </remarks>
        [Test]
        public async Task LoadAsync_AfterManyCallersShareOneRead_RetiresTheReadInFlight()
        {
            // Arrange
            var path = CreateFile("shared.bin", sizeInBytes: 4 * 1024 * 1024);
            using var cache = CreateCache(new FileCacheOptions());

            // Act
            var loads = await Task.WhenAll(Enumerable
                .Range(0, 16)
                .Select(_ => cache.LoadAsync(path, CachedContentClass.Media, CancellationToken.None)));

            // Assert
            loads.Should().OnlyContain(static l => l.Content.Length == 4 * 1024 * 1024,
                "because every caller gets the whole payload");
            cache.Describe().ReadsInFlight.Should().Be(0,
                "because a finished read must not stay registered, or the next caller would wait on a stale one");
        }

        /// <remarks>
        /// The read is held open until the waiter has given up. A real read that finished first handed the
        /// already-cancelled waiter its result instead - <c>WaitAsync</c> returns a completed task before it
        /// looks at the token - which failed this test once in 30 runs.
        /// </remarks>
        [Test]
        public async Task LoadAsync_WhenEveryWaiterHasGivenUp_StillRetiresTheReadOnceItFinishes()
        {
            // Arrange
            var path = CreateFile("abandoned.bin", sizeInBytes: 4 * 1024 * 1024);
            var readGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            using var cache = new ServedFileCache(
                new StaticOptionsMonitor<DlnaOptions>(new DlnaOptions { FileCache = new FileCacheOptions() }),
                TimeProvider.System,
                NullLogger<ServedFileCache>.Instance,
                readFile: async (filePath, _) =>
                {
                    await readGate.Task;
                    return await File.ReadAllBytesAsync(filePath, CancellationToken.None);
                });

            using var cancelled = new CancellationTokenSource();
            await cancelled.CancelAsync();

            // Act
            var abandoned = () => cache.LoadAsync(path, CachedContentClass.Media, cancelled.Token);
            await abandoned.Should().ThrowAsync<OperationCanceledException>(
                "because the waiter's own token is honoured while the read is still running");
            cache.Describe().ReadsInFlight.Should().Be(1,
                "because a waiter giving up must not retire the read it was waiting on");

            readGate.SetResult();

            var deadline = DateTime.UtcNow.AddSeconds(10);

            while (cache.Describe().ReadsInFlight > 0 && DateTime.UtcNow < deadline)
            {
                await Task.Delay(10);
            }

            // Assert
            cache.Describe().ReadsInFlight.Should().Be(0,
                "because the read retires itself when it finishes, not when a waiter does");
            cache.TryGet(path, out _).Should().BeTrue(
                "because the shared read ran to completion although nobody was left waiting for it");
        }

        [Test]
        public async Task LoadAsync_WhenCachingIsDisabled_StoresNothing()
        {
            // Arrange
            var path = CreateFile("disabled.bin", sizeInBytes: 256);
            using var cache = CreateCache(new FileCacheOptions { Enabled = false });

            // Act
            var loaded = (await cache.LoadAsync(path, CachedContentClass.Media, CancellationToken.None)).Content;

            // Assert
            cache.IsEnabled.Should().BeFalse("because Enabled is the master switch");
            loaded.IsEmpty.Should().BeTrue("because with caching off every request reads the disc");
            cache.TryGet(path, out _).Should().BeFalse("because nothing was stored");
        }

        /// <summary>
        /// Switching the cache off is how an operator reclaims this memory, so the payloads must actually
        /// be released rather than held until their own expiry.
        /// </summary>
        [Test]
        public async Task IsEnabled_WhenCachingIsSwitchedOffAtRuntime_ReleasesWhatWasCached()
        {
            // Arrange
            var path = CreateFile("released.bin", sizeInBytes: 1024);
            var options = new DlnaOptions { FileCache = new FileCacheOptions() };
            var monitor = new MutableOptionsMonitor<DlnaOptions>(options);

            using var cache = new ServedFileCache(monitor, TimeProvider.System, NullLogger<ServedFileCache>.Instance);

            _ = await cache.LoadAsync(path, CachedContentClass.Media, CancellationToken.None);
            cache.TryGet(path, out _).Should().BeTrue("because the file was cached while caching was on");

            // Act
            monitor.CurrentValue = new DlnaOptions
            {
                FileCache = new FileCacheOptions { Enabled = false },
            };

            // Assert
            cache.IsEnabled.Should().BeFalse("because the monitor now reports the cache as switched off");

            monitor.CurrentValue = new DlnaOptions { FileCache = new FileCacheOptions() };
            cache.TryGet(path, out _).Should().BeFalse(
                "because switching the cache off must free the bytes, not merely stop adding to them");
        }

        [TestCase(CachedContentClass.Media)]
        [TestCase(CachedContentClass.Thumbnail)]
        [TestCase(CachedContentClass.StaticAsset)]
        public void Store_ForEveryContentClass_IsRetrievable(CachedContentClass contentClass)
        {
            // Arrange
            var path = Path.Combine(_root, $"{contentClass}.bin");
            using var cache = CreateCache(new FileCacheOptions());

            // Act
            cache.Store(path, contentClass, new byte[] { 1, 2, 3 });

            // Assert
            cache.TryGet(path, out var cached).Should().BeTrue(
                "because every content class must resolve to a retention policy, not throw");
            cached.ToArray().Should().Equal([1, 2, 3],
                "because the stored payload is served back unchanged");
        }

        /// <summary>
        /// The thumbnail endpoint stores a payload it read out of the database under the path of the file
        /// copy, so a later request hits memory whichever of the two sources filled it.
        /// </summary>
        [Test]
        public void Store_ForBytesThatNeverCameFromTheFile_IsRetrievableByThatPath()
        {
            // Arrange
            var path = Path.Combine(_root, "38", "16", "3816.jpg");
            using var cache = CreateCache(new FileCacheOptions());

            // Act
            cache.Store(path, CachedContentClass.Thumbnail, new byte[] { 9, 9 });

            // Assert
            cache.TryGet(path, out var cached).Should().BeTrue(
                "because the path is the key even when no file at that path was ever read");
            cached.ToArray().Should().Equal([9, 9], "because the database copy is what gets served");
        }

        /// <summary>
        /// The Recently-served page shows disc reads and database reads apart, and only this counter tells
        /// them apart - a payload taken from the database misses the memory cache on its way past, so
        /// without it the two are one number.
        /// </summary>
        [Test]
        public async Task Describe_CountsBytesHandedInSeparatelyFromBytesItReadItself()
        {
            // Arrange
            var fromDatabase = Path.Combine(_root, "from-database.jpg");
            var fromDisc = Path.Combine(_root, "from-disc.jpg");

            await File.WriteAllBytesAsync(fromDisc, [4, 5, 6], CancellationToken.None);

            using var cache = CreateCache(new FileCacheOptions());

            // Act
            cache.Store(fromDatabase, CachedContentClass.Thumbnail, new byte[] { 9, 9 });
            _ = await cache.LoadAsync(fromDisc, CachedContentClass.Thumbnail, CancellationToken.None);

            // Assert
            cache.Describe().DatabaseHits.Should().Be(1,
                "because exactly one payload was handed in already read, and the one the cache read from "
                + "the filesystem itself must not be counted as having come from the database");
        }

        [Test]
        public void Store_WithAnEmptyPayload_StoresNothing()
        {
            // Arrange
            var path = Path.Combine(_root, "nothing.jpg");
            using var cache = CreateCache(new FileCacheOptions());

            // Act
            cache.Store(path, CachedContentClass.Thumbnail, ReadOnlyMemory<byte>.Empty);

            // Assert
            cache.TryGet(path, out _).Should().BeFalse(
                "because an empty entry would occupy a key while serving an empty body");
        }

        /// <summary>
        /// The budget is clamped to a share of the machine, not just to the configured megabytes.
        /// </summary>
        /// <remarks>
        /// This is the defect the 2-4 GB production constraint exposed: the previous clamp was half of
        /// available memory, which permitted ~1024 MB of cache on a 2 GB box and never bound at all on
        /// the 40 GB test NAS. Asserted against the machine the test runs on rather than a fixed number,
        /// so it holds on a 2 GB server and a 40 GB workstation alike.
        /// </remarks>
        [Test]
        public void Budget_WhenTheConfiguredValueExceedsTheMachine_IsClampedToAShareOfIt()
        {
            // Arrange
            var affordable = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / FileCacheOptions.AvailableMemoryDivisor;

            // Act
            using var cache = CreateCache(new FileCacheOptions
            {
                MaxTotalSizeInMegabytes = 65_536,
                MaxFileSizeInMegabytes = 65_536,
            });

            // Assert
            cache.BudgetInBytes.Should().Be(affordable,
                "because a request for 64 GB must resolve to the machine's share rather than being granted");

            // int.MaxValue is a third clamp, below the share on any machine with more than ~4 GB. A
            // payload is held in one array and the read casts the file length to int, so a limit above
            // this could not be honoured - it overflowed to a negative length, and OverflowException is
            // not something the read catches, so it faulted every waiter and did so again on every later
            // playback of that file. On the machine this test runs on the share alone resolves well
            // above 2 GB, which is what makes the overflow reachable rather than theoretical.
            var expected = Math.Min(
                affordable / FileCacheOptions.MaxFileShareOfBudgetDivisor,
                int.MaxValue);

            cache.MaxFileSizeInBytes.Should().Be(expected,
                "because one file may never occupy the whole cache, however large the configured limit, "
                + "and never more than a single array can hold");
        }

        [Test]
        public void Budget_WhenTheConfiguredValueFitsTheMachine_IsHonouredExactly()
        {
            // Arrange
            // Act
            using var cache = CreateCache(new FileCacheOptions
            {
                MaxTotalSizeInMegabytes = 8,
                MaxFileSizeInMegabytes = 1,
            });

            // Assert
            cache.BudgetInBytes.Should().Be(8L * BytesPerMegabyte,
                "because the clamp is a ceiling, not an override - a modest setting is taken as written");
            cache.MaxFileSizeInBytes.Should().Be(1L * BytesPerMegabyte,
                "because 1 MB is below the 2 MB quarter-of-budget share, so the configured value wins");
        }

        /// <summary>
        /// Simultaneous callers for one path share a single read.
        /// </summary>
        /// <remarks>
        /// The reference achieves this with a per-path <c>SemaphoreSlim</c> and a re-check inside the
        /// lock; this proves the lock-free equivalent. Without it, every renderer browsing a folder reads
        /// the same thumbnail from the disc at the same moment - and on a 2-4 GB machine those duplicate
        /// payloads multiply the transient peak, which is what such a box cannot absorb.
        /// </remarks>
        [Test]
        public async Task LoadAsync_WhenCalledConcurrentlyForOnePath_SharesOneReadAndOneBuffer()
        {
            // Arrange
            var path = CreateFile("contended.bin", sizeInBytes: 4096);
            using var cache = CreateCache(new FileCacheOptions());

            // Act
            var callers = Enumerable
                .Range(0, 32)
                .Select(_ => Task.Run(async () => (await cache.LoadAsync(path, CachedContentClass.Thumbnail, CancellationToken.None)).Content))
                .ToArray();

            var payloads = await Task.WhenAll(callers);

            // Assert
            payloads.Should().OnlyContain(payload => !payload.IsEmpty,
                "because every caller gets the bytes, not just the one that happened to start the read");

            var arrays = payloads
                .Select(static payload =>
                {
                    _ = MemoryMarshal.TryGetArray(payload, out var segment);
                    return segment.Array;
                })
                .Distinct()
                .ToArray();

            arrays.Should().HaveCount(1,
                "because all 32 callers must await the same read and receive a view over one buffer - "
                + "a distinct array per caller would mean 32 disc reads and 32 allocations for one file");
        }

        /// <summary>
        /// The cache is keyed by path and knows nothing about content, so something has to tell it when
        /// the bytes behind a path have been rewritten. Thumbnail paths are deterministic and every
        /// browse refreshes the sliding window, so without this a regenerated image was served stale
        /// indefinitely in any folder someone was looking at - while the UI reported the rebuild as done.
        /// </summary>
        [Test]
        public async Task Evict_AfterTheContentIsRewritten_ServesTheNewBytes()
        {
            // Arrange
            using var cache = CreateCache(new FileCacheOptions());
            var path = CreateFile("thumb.jpg", sizeInBytes: 16);

            _ = await cache.LoadAsync(path, CachedContentClass.Thumbnail, CancellationToken.None);
            File.WriteAllBytes(path, new byte[32]);

            // Act
            var evicted = cache.Evict(path);
            var reloaded = (await cache.LoadAsync(path, CachedContentClass.Thumbnail, CancellationToken.None)).Content;

            // Assert
            evicted.Should().BeTrue("because the path was held before the file was rewritten");
            reloaded.Length.Should().Be(32,
                "because the next read must see the regenerated content, not the payload cached from "
                + "before it was replaced");
        }

        [Test]
        public void Evict_ForAPathThatIsNotHeld_ReportsNothingDropped()
        {
            // Arrange
            using var cache = CreateCache(new FileCacheOptions());

            // Act
            var evicted = cache.Evict(Path.Combine(_root, "never-cached.jpg"));

            // Assert
            evicted.Should().BeFalse(
                "because callers evict on every regeneration and most files are not in the cache");
        }

        /// <summary>
        /// <see cref="Microsoft.Extensions.Caching.Memory.MemoryCache"/> removes an expired entry only when
        /// it is read or written, so a server nobody was using held every expired payload - 1.09 GB on the
        /// NAS, 12.5 hours after the last request. The sweep is what removes them now.
        /// </summary>
        [Test]
        public async Task RemoveExpired_OnACacheNobodyIsUsing_DropsOnlyTheEntriesPastTheirExpiry()
        {
            // Arrange
            var time = new MutableTimeProvider(new DateTimeOffset(2026, 9, 26, 10, 0, 0, TimeSpan.Zero));
            var monitor = new MutableOptionsMonitor<DlnaOptions>(
                new DlnaOptions { FileCache = new FileCacheOptions { ThumbnailSlidingExpirationInMinutes = 10 } });
            using var cache = new ServedFileCache(monitor, time, NullLogger<ServedFileCache>.Instance);
            var keptPath = Path.Combine(_root, "kept.jpg");

            // Both stored before the clock moves: a write after it would let the cache start its own scan.
            cache.Store(Path.Combine(_root, "expired.jpg"), CachedContentClass.Thumbnail, new byte[16]);
            monitor.CurrentValue = new DlnaOptions
            {
                FileCache = new FileCacheOptions { ThumbnailSlidingExpirationInMinutes = 60 },
            };
            cache.Store(keptPath, CachedContentClass.Thumbnail, new byte[16]);
            time.Advance(TimeSpan.FromMinutes(11));

            var heldBeforeSweep = cache.Describe().EntryCount;

            // Act
            cache.RemoveExpired();
            var isSwept = await WaitUntilAsync(() => cache.Describe().EntryCount == 1, TimeSpan.FromSeconds(10));

            // Assert
            heldBeforeSweep.Should().Be(2,
                "because nothing removes an expired entry while the cache is neither read nor written");
            isSwept.Should().BeTrue("because the sweep starts the cache's own scan for expired entries");
            cache.ListPaths().Should().Equal([keptPath],
                "because expired.jpg is a minute past its 10-minute sliding expiry and kept.jpg has 49 minutes left");
        }

        /// <summary>
        /// Switching the cache off is how an operator reclaims its memory, and only a request used to notice
        /// the switch - so on a server nobody was using, the payloads stayed until a television asked.
        /// </summary>
        [Test]
        public void RemoveExpired_AfterCachingIsSwitchedOff_EmptiesTheCache()
        {
            // Arrange
            var monitor = new MutableOptionsMonitor<DlnaOptions>(new DlnaOptions());
            using var cache = new ServedFileCache(monitor, TimeProvider.System, NullLogger<ServedFileCache>.Instance);

            cache.Store(Path.Combine(_root, "thumb.jpg"), CachedContentClass.Thumbnail, new byte[16]);
            monitor.CurrentValue = new DlnaOptions { FileCache = new FileCacheOptions { Enabled = false } };

            // Act
            cache.RemoveExpired();

            // Assert
            cache.Describe().EntryCount.Should().Be(0,
                "because a switched-off cache must give its memory back without waiting for a request");
        }

        /// <summary>
        /// The eviction callback forced a compacting collection from inside itself, while
        /// <see cref="Microsoft.Extensions.Caching.Memory.MemoryCache"/> still held the evicted entry - so the one buffer the collection was
        /// for survived it. On the NAS that left 264.9 MB on the large object heap with the cache empty.
        /// </summary>
        [Test]
        public async Task Evict_ForAFilm_TheCollectionItTriggersFreesItsBuffer()
        {
            // Arrange
            using var cache = CreateCache(new FileCacheOptions());
            var path = Path.Combine(_root, "film.mkv");

            // A collection still running for an earlier test would swallow this eviction's request.
            await WaitForNoEvictionCollectionAsync();

            // As large as one eviction may be and still force the collection on its own.
            var buffer = StoreFilm(cache, path, sizeInBytes: (int)ServedFileCache.EvictedBytesPerCollection);

            // Act
            cache.Evict(path);
            var isFreed = await WaitUntilAsync(() => !buffer.IsAlive, TimeSpan.FromSeconds(15));

            // Assert
            isFreed.Should().BeTrue(
                "because the collection an evicted film triggers must run once the cache has let go of it, "
                + "and nothing else here forces a full collection");
        }

        /// <summary>
        /// Every evicted photo and song forced a full blocking collection of its own, about one a minute through a
        /// slideshow, for payloads the runtime frees with its next collection anyway.
        /// </summary>
        [Test]
        public async Task Evict_ForPayloadsSmallerThanTheThreshold_ForcesNoCollection()
        {
            // Arrange
            using var cache = CreateCache(fileCache: new FileCacheOptions(), logger: null);
            await WaitForNoEvictionCollectionAsync();

            // A gen2 now starts the eviction tally afresh, so nothing an earlier test evicted is counted here.
            GC.Collect();
            var collectionsBefore = ServedFileCache.EvictionCollections;
            var paths = new string[10];

            for (var i = 0; i < paths.Length; i++)
            {
                paths[i] = Path.Combine(_root, $"photo{i}.jpg");
                _ = StoreFilm(cache, paths[i], sizeInBytes: BytesPerMegabyte);
            }

            // Act
            foreach (var path in paths)
            {
                cache.Evict(path);
            }

            await Task.Delay(TimeSpan.FromSeconds(2));

            // Assert
            ServedFileCache.EvictionCollections.Should().Be(collectionsBefore,
                "because 10 MB of evicted photos is below the 32 MB that asks for a forced collection");
        }

        [Test]
        public async Task Evict_ForAPayloadOfTheThreshold_ForcesOneCollection()
        {
            // Arrange
            using var cache = CreateCache(fileCache: new FileCacheOptions(), logger: null);
            var path = Path.Combine(_root, "film.mkv");
            await WaitForNoEvictionCollectionAsync();
            var collectionsBefore = ServedFileCache.EvictionCollections;
            _ = StoreFilm(cache, path, sizeInBytes: (int)ServedFileCache.EvictedBytesPerCollection);

            // Act
            cache.Evict(path);
            var hasCollected = await WaitUntilAsync(
                condition: () => ServedFileCache.EvictionCollections > collectionsBefore && !ServedFileCache.IsCollectingEvictedMedia,
                timeout: TimeSpan.FromSeconds(15));

            // Assert
            hasCollected.Should().BeTrue("because one evicted film of 32 MB is enough to force the collection");
            ServedFileCache.EvictionCollections.Should().Be(collectionsBefore + 1,
                "because one eviction asks for one collection, not one per callback or per retry");
        }

        /// <summary>
        /// The request flag was cleared before the one-second wait, so a second film evicted by the same sweep
        /// asked again and the loop ran a second full blocking collection that found nothing to free.
        /// </summary>
        [Test]
        public async Task Evict_TwoFilmsInOneSweep_ForcesOneCollection()
        {
            // Arrange
            using var cache = CreateCache(fileCache: new FileCacheOptions(), logger: null);
            var first = Path.Combine(_root, "first.mkv");
            var second = Path.Combine(_root, "second.mkv");
            await WaitForNoEvictionCollectionAsync();
            var collectionsBefore = ServedFileCache.EvictionCollections;
            _ = StoreFilm(cache, first, sizeInBytes: (int)ServedFileCache.EvictedBytesPerCollection);
            _ = StoreFilm(cache, second, sizeInBytes: (int)ServedFileCache.EvictedBytesPerCollection);

            // Act
            cache.Evict(first);

            // Inside the collection's one-second wait, after the first run has started.
            await Task.Delay(TimeSpan.FromMilliseconds(300));
            cache.Evict(second);
            var hasCollected = await WaitUntilAsync(
                condition: () => ServedFileCache.EvictionCollections > collectionsBefore && !ServedFileCache.IsCollectingEvictedMedia,
                timeout: TimeSpan.FromSeconds(15));

            // A second run would start straight after the first and wait its own second before collecting.
            await Task.Delay(TimeSpan.FromSeconds(2));

            // Assert
            hasCollected.Should().BeTrue("because two evicted films of 32 MB force a collection");
            ServedFileCache.EvictionCollections.Should().Be(collectionsBefore + 1,
                "because both films are released by the one collection their sweep waited a second for");
        }

        /// <summary>
        /// The in-progress flag is static and was cleared only at the end of the run, so one throw from the
        /// diagnostics after the collection disabled every later eviction collection and settle in the process.
        /// </summary>
        [Test]
        public async Task Evict_WhenTheCollectionsLogLineThrows_StillEndsTheCollection()
        {
            // Arrange
            using var cache = CreateCache(fileCache: new FileCacheOptions(), logger: new ThrowingLogger(throwOnEventId: 10));
            var path = Path.Combine(_root, "film.mkv");
            await WaitForNoEvictionCollectionAsync();
            var collectionsBefore = ServedFileCache.EvictionCollections;
            _ = StoreFilm(cache, path, sizeInBytes: (int)ServedFileCache.EvictedBytesPerCollection);

            // Act
            cache.Evict(path);
            var hasEnded = await WaitUntilAsync(
                condition: () => ServedFileCache.EvictionCollections > collectionsBefore && !ServedFileCache.IsCollectingEvictedMedia,
                timeout: TimeSpan.FromSeconds(15));

            // Assert
            hasEnded.Should().BeTrue(
                "because a collection that throws after collecting must still clear the flag every later one waits on");
        }

        /// <summary>
        /// What the code controls is what it asks the runtime for, so that is what is asserted: a forced collection with no
        /// compaction requested and no large-object-heap compaction pending. Whether the collection compacted is the
        /// runtime's choice: a sweep-only request still compacts when its own heuristics find the heap fragmented
        /// (ADR 0054, decisions.md 7b).
        /// </summary>
        [Test]
        public async Task Evict_ForcingACollection_DoesNotCompact()
        {
            // Arrange
            using var logs = new RecordingLoggerProvider();
            using var loggerFactory = LoggerFactory.Create(b => b.AddProvider(logs).SetMinimumLevel(LogLevel.Debug));
            using var cache = CreateCache(fileCache: new FileCacheOptions(), logger: loggerFactory.CreateLogger<ServedFileCache>());
            var path = Path.Combine(_root, "film.mkv");
            await WaitForNoEvictionCollectionAsync();
            using var collections = new InducedCollectionListener();
            GCSettings.LargeObjectHeapCompactionMode.Should().Be(GCLargeObjectHeapCompactionMode.Default,
                "because a large-object-heap compaction left pending by earlier code would be charged to this collection");
            _ = StoreFilm(cache, path, sizeInBytes: (int)ServedFileCache.EvictedBytesPerCollection);

            // Act
            cache.Evict(path);
            var hasCollected = await WaitUntilAsync(
                condition: () => logs.Entries.Any(static e => e.EventId.Id == 10) && collections.HasEnded,
                timeout: TimeSpan.FromSeconds(15));

            // Assert
            hasCollected.Should().BeTrue("because a forced eviction collection logs its pause and the runtime reports it ending");
            collections.Reasons.Should().OnlyContain(static r => r == InducedCollectionListener.InducedReason,
                "because the collection must be forced without asking for compaction, which would slide every live film (ADR 0054)");
            collections.CompactMechanisms.Should().NotBeEmpty(
                "because every heap reports the mechanisms a full collection used, so an empty list means none was read");
            collections.CompactMechanisms.Should().NotContain(static m => (m & InducedCollectionListener.LohForcedMechanism) != 0,
                "because the collection must not compact the large object heap, which only Empty the memory asks for");
        }

        [Test]
        public void IsCollectionDue_ForSmallPayloads_IsDueOnlyOnceTheyAddUpToTheThreshold()
        {
            // Arrange
            // A gen2 count no real collection has, so the tally starts empty.
            const int Gen2Count = -10;
            var dueBefore = 0;

            for (var i = 0; i < 31; i++)
            {
                dueBefore += ServedFileCache.IsCollectionDue(evictedBytes: BytesPerMegabyte, gen2Count: Gen2Count) ? 1 : 0;
            }

            // Act
            var isDue = ServedFileCache.IsCollectionDue(evictedBytes: BytesPerMegabyte, gen2Count: Gen2Count);

            // Assert
            dueBefore.Should().Be(0, "because 31 MB evicted is still below the threshold");
            isDue.Should().BeTrue("because the 32nd megabyte reaches the threshold, however it was made up");
            ServedFileCache.IsCollectionDue(evictedBytes: BytesPerMegabyte, gen2Count: Gen2Count).Should().BeFalse(
                "because a collection that is due starts the tally again");
        }

        [Test]
        public void IsCollectionDue_AfterAGen2_ForgetsWhatThatCollectionAlreadyFreed()
        {
            // Arrange
            for (var i = 0; i < 31; i++)
            {
                _ = ServedFileCache.IsCollectionDue(evictedBytes: BytesPerMegabyte, gen2Count: -20);
            }

            // Act
            var isDue = ServedFileCache.IsCollectionDue(evictedBytes: BytesPerMegabyte, gen2Count: -21);

            // Assert
            isDue.Should().BeFalse(
                "because a gen2 between the evictions has already freed the 31 MB counted before it");
        }

        [Test]
        public async Task IsCollectionDue_CalledConcurrently_IsDueOncePerThresholdReached()
        {
            // Arrange
            // Many rounds, each on a gen2 count of its own: one round lost the race about once in thirty runs.
            const int Rounds = 200;
            var dueByRound = new int[Rounds];

            // Act
            for (var round = 0; round < Rounds; round++)
            {
                var gen2Count = -1_000 - round;
                _ = ServedFileCache.IsCollectionDue(evictedBytes: 0, gen2Count: gen2Count);
                var due = 0;

                await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() =>
                {
                    for (var i = 0; i < 32; i++)
                    {
                        if (ServedFileCache.IsCollectionDue(evictedBytes: BytesPerMegabyte, gen2Count: gen2Count))
                        {
                            _ = Interlocked.Increment(ref due);
                        }
                    }
                })));

                dueByRound[round] = due;
            }

            // Assert
            dueByRound.Should().OnlyContain(static d => d >= 1 && d <= 8,
                "because 256 MB evicted from eight threads asks for at most one collection per 32 MB, never one per eviction");
        }

        [Test]
        public void Dispose_WhileTheStoreIsStillReachable_ReleasesItsPayloads()
        {
            // Arrange
            var cache = CreateCache(new FileCacheOptions());
            var payload = StoreThumbnail(cache, Path.Combine(_root, "thumb.jpg"));
            cache.Describe().EntryCount.Should().Be(1,
                "because the payload must be held before disposing, or its collection proves nothing");

            // Act
            cache.Dispose();
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);

            // Assert
            payload.IsAlive.Should().BeFalse(
                "because a disposed store that something still roots, such as a previous host the hot-reload release "
                + "could not free, must not keep the bytes it held");
            GC.KeepAlive(cache);
        }

        [Test]
        public void Dispose_CalledTwice_DoesNotThrow()
        {
            // Arrange
            var cache = CreateCache(new FileCacheOptions());
            cache.Dispose();

            // Act
            var act = cache.Dispose;

            // Assert
            act.Should().NotThrow(
                "because Dispose may be called more than once, and the second call must not reach the disposed store");
        }

        private static ServedFileCache CreateCache(FileCacheOptions fileCache, ILogger<ServedFileCache>? logger = null)
        {
            var monitor = new StaticOptionsMonitor<DlnaOptions>(new DlnaOptions { FileCache = fileCache });

            return new ServedFileCache(monitor, TimeProvider.System, logger ?? NullLogger<ServedFileCache>.Instance);
        }

        // A collection still running for an earlier test would swallow this test's eviction request.
        private static async Task WaitForNoEvictionCollectionAsync()
        {
            (await WaitUntilAsync(condition: static () => !ServedFileCache.IsCollectingEvictedMedia, timeout: TimeSpan.FromSeconds(30)))
                .Should().BeTrue("because an earlier eviction's collection finishes within seconds");
        }

        // Not inlined, so no local of the caller's frame keeps the payload reachable.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference StoreFilm(ServedFileCache cache, string path, int sizeInBytes)
        {
            var payload = new byte[sizeInBytes];

            cache.Store(path, CachedContentClass.Media, payload);

            return new WeakReference(payload);
        }

        // A thumbnail rather than a film, so no eviction-triggered collection runs alongside the test's own.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference StoreThumbnail(ServedFileCache cache, string path)
        {
            var payload = new byte[16 * 1024];

            cache.Store(path, CachedContentClass.Thumbnail, payload);

            return new WeakReference(payload);
        }

        private static async Task<bool> WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
        {
            var deadline = DateTime.UtcNow + timeout;

            while (!condition())
            {
                if (DateTime.UtcNow > deadline)
                {
                    return false;
                }

                await Task.Delay(50);
            }

            return true;
        }

        private string CreateFile(string name, int sizeInBytes)
        {
            var path = Path.Combine(_root, name);

            File.WriteAllBytes(path, new byte[sizeInBytes]);

            return path;
        }

        /// <summary>
        /// Records the runtime's own report of every forced full collection while it lives: the reason it was started
        /// with, and per heap the compaction mechanism the collector chose. Event ids, payloads and values are the
        /// runtime's GC events (<c>GCStart_V2</c>, <c>GCPerHeapHistory_V3</c>, <c>GCEnd_V1</c>) and its
        /// <c>gc_reason</c> and <c>gc_heap_compact_reason</c> enums.
        /// </summary>
        private sealed class InducedCollectionListener : EventListener
        {
            /// <summary><c>reason_induced</c>: forced, compaction left to the runtime.</summary>
            public const uint InducedReason = 1;

            /// <summary><c>1 &lt;&lt; compact_loh_forced</c>.</summary>
            public const uint LohForcedMechanism = 1u << 3;

            private const string RuntimeEventSourceName = "Microsoft-Windows-DotNETRuntime";
            private const EventKeywords GCKeyword = (EventKeywords)0x1;
            private const int GCStartEventId = 1;
            private const int GCEndEventId = 2;
            private const int GCPerHeapHistoryEventId = 204;

            // reason_induced_compacting and reason_induced_aggressive: the other ways GC.Collect can be asked.
            private const uint InducedCompactingReason = 10;
            private const uint InducedAggressiveReason = 17;

            private readonly ConcurrentQueue<uint> _reasons = new();
            private readonly ConcurrentQueue<uint> _compactMechanisms = new();
            private int _isInsideInducedCollection;
            private int _hasEnded;

            public IReadOnlyCollection<uint> Reasons => _reasons;

            public IReadOnlyCollection<uint> CompactMechanisms => _compactMechanisms;

            public bool HasEnded => Volatile.Read(ref _hasEnded) != 0;

            protected override void OnEventSourceCreated(EventSource eventSource)
            {
                if (eventSource.Name == RuntimeEventSourceName)
                {
                    EnableEvents(eventSource, EventLevel.Informational, GCKeyword);
                }
            }

            protected override void OnEventWritten(EventWrittenEventArgs eventData)
            {
                switch (eventData.EventId)
                {
                    case GCStartEventId:
                        var reason = ReadUInt32(eventData, "Reason");
                        var isInduced = reason is InducedReason or InducedCompactingReason or InducedAggressiveReason
                            && ReadUInt32(eventData, "Depth") == (uint)GC.MaxGeneration;
                        Volatile.Write(ref _isInsideInducedCollection, isInduced ? 1 : 0);

                        if (isInduced)
                        {
                            _reasons.Enqueue(reason);
                        }

                        break;
                    case GCPerHeapHistoryEventId when Volatile.Read(ref _isInsideInducedCollection) != 0:
                        _compactMechanisms.Enqueue(ReadUInt32(eventData, "CompactMechanisms"));
                        break;
                    case GCEndEventId when Volatile.Read(ref _isInsideInducedCollection) != 0:
                        Volatile.Write(ref _hasEnded, 1);
                        break;
                }
            }

            private static uint ReadUInt32(EventWrittenEventArgs eventData, string payloadName)
            {
                return Convert.ToUInt32(eventData.Payload![eventData.PayloadNames!.IndexOf(payloadName)]);
            }
        }

        // Throws for one event only, so storing and evicting still log normally and only that line fails.
        private sealed class ThrowingLogger : ILogger<ServedFileCache>
        {
            private readonly int _throwOnEventId;

            public ThrowingLogger(int throwOnEventId)
            {
                _throwOnEventId = throwOnEventId;
            }

            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull
            {
                return null;
            }

            public bool IsEnabled(LogLevel logLevel)
            {
                return true;
            }

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                if (eventId.Id == _throwOnEventId)
                {
                    throw new InvalidOperationException($"Logging event {eventId.Id} failed, as the test asks.");
                }
            }
        }
    }
}
