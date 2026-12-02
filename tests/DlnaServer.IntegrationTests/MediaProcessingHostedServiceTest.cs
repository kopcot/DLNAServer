using DlnaServer.Core.Hosting;
using DlnaServer.Core.Configuration;
using DlnaServer.Core.Contracts;
using DlnaServer.Core.Dlna;
using DlnaServer.Host.Indexing;
using DlnaServer.Media.Processing;
using DlnaServer.Persistence;
using DlnaServer.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DlnaServer.IntegrationTests
{
    /// <summary>
    /// Proves that one unprocessable file cannot stop media processing, and that a file which throws is
    /// counted as a failed attempt rather than retried forever.
    /// </summary>
    /// <remarks>
    /// Both properties were absent before 2026-09-02. A throw from the metadata or thumbnail call passed
    /// the loop's cancellation-only filter and left <c>ExecuteAsync</c>, and because
    /// <see cref="BackgroundServiceExceptionBehavior"/> defaults to <c>StopHost</c> - which calls
    /// <c>StopApplication</c> instead of rethrowing - the whole server exited with code 0, looking for
    /// all the world like a clean shutdown.
    /// <para>
    /// The assertion that carries the most weight is
    /// <see cref="RecordingMediaFileRepository.PendingRequestedTwice"/>: a service that died never asks
    /// for a second batch, so a regression here times out rather than reporting a wrong value.
    /// </para>
    /// </remarks>
    [TestFixture]
    internal sealed class MediaProcessingHostedServiceTest
    {
        private static readonly TimeSpan _signalTimeout = TimeSpan.FromSeconds(30);

        private static readonly string _failingPath = Path.Combine(Path.GetTempPath(), "Corrupt.mkv");
        private static readonly string _healthyPath = Path.Combine(Path.GetTempPath(), "Healthy.mkv");

        [Test]
        public async Task ExecuteAsync_WhenTheProcessorThrows_KeepsProcessingAndRecordsTheFailure()
        {
            // Arrange
            var file = CreateFile(_failingPath);
            var repository = new RecordingMediaFileRepository(file);
            var processor = new ThrowingMediaProcessor(_failingPath);

            using var service = CreateService(repository, processor);

            // Act
            await service.StartAsync(CancellationToken.None);
            await repository.PendingRequestedTwice.WaitAsync(_signalTimeout);
            await service.StopAsync(CancellationToken.None);

            // Assert
            repository.RecordedFailures.Should().ContainSingle(
                "because a throw must be recorded as one failed attempt, so MaxFailureCount can retire "
                + "the file instead of the pass re-probing it forever");
            repository.RecordedFailures[0].PublicId.Should().Be(file.PublicId,
                "because the failure belongs to the file that threw");
            repository.RecordedFailures[0].MetadataFailed.Should().BeTrue(
                "because the metadata call is the one that threw");
            repository.SavedMetadata.Should().BeEmpty(
                "because nothing could be read from a file that cannot be probed");
        }

        [Test]
        public async Task ExecuteAsync_WhenOneFileThrows_StillProcessesTheRestOfTheBatch()
        {
            // Arrange
            var failing = CreateFile(_failingPath);
            var healthy = CreateFile(_healthyPath);
            var repository = new RecordingMediaFileRepository(failing, healthy);
            var processor = new ThrowingMediaProcessor(_failingPath);

            using var service = CreateService(repository, processor);

            // Act
            await service.StartAsync(CancellationToken.None);
            await repository.PendingRequestedTwice.WaitAsync(_signalTimeout);
            await service.StopAsync(CancellationToken.None);

            // Assert
            repository.SavedMetadata.Should().Equal([healthy.PublicId],
                "because the guard is scoped to one file - the bad file must not abandon the files "
                + "queued behind it, which a catch around the whole loop would do");
            repository.SavedThumbnails.Should().Equal([healthy.PublicId],
                "because the healthy file's thumbnail is generated in the same pass");
            repository.RecordedFailures.Should().ContainSingle(
                "because only the corrupt file failed");
        }

        /// <summary>
        /// A file that just failed is not offered again on the next pass, a second later.
        /// </summary>
        /// <remarks>
        /// All three attempts used to land within about three seconds on the NAS, because passes run a
        /// second apart while work is queued: three decodes and three identical warnings per broken file,
        /// and nothing transient given time to clear.
        /// </remarks>
        [Test]
        public async Task ExecuteAsync_AfterAFailure_LeavesTheFileOutOfTheNextClaim()
        {
            // Arrange
            var file = CreateFile(_failingPath);
            var repository = new RecordingMediaFileRepository(file);
            var processor = new ThrowingMediaProcessor(_failingPath);

            using var service = CreateService(repository, processor);

            // Act
            await service.StartAsync(CancellationToken.None);
            await repository.PendingRequestedTwice.WaitAsync(_signalTimeout);
            await service.StopAsync(CancellationToken.None);

            // Assert
            repository.ExcludedPerRequest[0].Should().BeEmpty(
                "because nothing had failed before the first claim");

            repository.ExcludedPerRequest[1].Should().Equal([file.PublicId],
                "because the file that just failed must wait out its retry delay rather than be tried again");
        }

        /// <summary>
        /// A half that <c>MaxFailureCount</c> has retired stays retired when the other half is claimed.
        /// </summary>
        /// <remarks>
        /// The claim is an OR across the two halves, so a file still owed its metadata came back with a
        /// thumbnail that had already failed three times - and the thumbnail was attempted again.
        /// </remarks>
        [Test]
        public async Task ExecuteAsync_ForARetiredThumbnail_DoesNotAttemptItAgain()
        {
            // Arrange
            var file = CreateFile(_failingPath) with { ThumbnailFailureCount = 3 };
            var repository = new RecordingMediaFileRepository(file);
            var processor = new ThrowingMediaProcessor(_failingPath);

            using var service = CreateService(repository, processor);

            // Act
            await service.StartAsync(CancellationToken.None);
            await repository.PendingRequestedTwice.WaitAsync(_signalTimeout);
            await service.StopAsync(CancellationToken.None);

            // Assert
            repository.RecordedFailures.Should().ContainSingle(
                "because the metadata half was still owed and was attempted");
            repository.RecordedFailures[0].MetadataFailed.Should().BeTrue(
                "because the metadata call is the one that was made, and it threw");
            repository.RecordedFailures[0].ThumbnailFailed.Should().BeFalse(
                "because a thumbnail retired by MaxFailureCount must not be attempted again");
            repository.SavedThumbnails.Should().BeEmpty(
                "because nothing was generated for the retired thumbnail");
        }

        [TestCase(1, 5)]
        [TestCase(2, 30)]
        [TestCase(3, 30)]
        public void ResolveRetryDelay_WaitsLongerAfterEachFailure(int failuresSoFar, int expectedMinutes)
        {
            // Act
            var delay = MediaProcessingHostedService.ResolveRetryDelay(failuresSoFar);

            // Assert
            delay.Should().Be(TimeSpan.FromMinutes(expectedMinutes),
                $"because a file that has failed {failuresSoFar} time(s) waits {expectedMinutes} minutes before the next attempt");
        }

        private static MediaProcessingHostedService CreateService(
            IMediaFileRepository repository,
            IMediaProcessor processor,
            ILogger<MediaProcessingHostedService>? logger = null)
        {
            var services = new ServiceCollection();
            _ = services.AddSingleton(repository);
            _ = services.AddSingleton(processor);

            var provider = services.BuildServiceProvider();

            // Already ready: the service now waits for a schema before its first batch, and this fixture
            // supplies the repository directly rather than a database.
            var readySignal = new DatabaseReadySignal();
            readySignal.MarkReady();

            return new MediaProcessingHostedService(
                provider.GetRequiredService<IServiceScopeFactory>(),
                new StaticOptionsMonitor<DlnaOptions>(new DlnaOptions()),
                new MutableTimeProvider(DateTimeOffset.UnixEpoch),
                new NoOpServedFileCache(),
                readySignal,
                logger ?? NullLogger<MediaProcessingHostedService>.Instance);
        }

        /// <summary>
        /// One file processed and the queue drained is the trickle-import edge, which no longer settles on its own.
        /// </summary>
        [Test]
        public async Task ExecuteAsync_AfterARunOfOneFile_DefersTheSettle()
        {
            // Arrange
            var repository = new RecordingMediaFileRepository(CreateFile(_healthyPath));
            var processor = new ThrowingMediaProcessor(_failingPath);
            using var logs = new RecordingLoggerProvider();
            using var factory = LoggerFactory.Create(b => b.AddProvider(logs));

            using var service = CreateService(
                repository: repository,
                processor: processor,
                logger: factory.CreateLogger<MediaProcessingHostedService>());

            // Act
            await service.StartAsync(CancellationToken.None);
            await repository.PendingRequestedTwice.WaitAsync(_signalTimeout);
            var deadline = DateTime.UtcNow + _signalTimeout;

            while (!logs.Entries.Any(static e => e.EventId.Id == 12) && DateTime.UtcNow < deadline)
            {
                await Task.Delay(20);
            }

            await service.StopAsync(CancellationToken.None);

            // Assert
            logs.Entries.Should().Contain(static e => e.EventId.Id == 12,
                "because one file is below both settle thresholds, so the idle edge says it is not settling");
            logs.Entries.Should().NotContain(static e => e.EventId.Id == 8,
                "because no forced collection pair is spent on what one preview borrowed");
        }

        /// <summary>
        /// The idle wait holds at 15 s while work might still arrive, then steps up to a 30-second cap.
        /// </summary>
        /// <remarks>
        /// The cap was four minutes while each empty poll walked every row of Files. The partial index
        /// IX_Files_PendingProcessing makes an empty poll read an empty index, so the cap came down to
        /// 30 s on purpose (ADR 0051): a new file waits at most that long for its thumbnail on an idle server.
        /// </remarks>
        [TestCase(0, 15)]
        [TestCase(4, 15)]
        [TestCase(5, 30)]
        [TestCase(6, 30)]
        [TestCase(8, 30)]
        [TestCase(5_000, 30)]
        public void ResolveIdleDelay_HoldsThenStepsToTheCap(int emptyPasses, int expectedSeconds)
        {
            // Arrange
            var expected = TimeSpan.FromSeconds(expectedSeconds);

            // Act
            var delay = MediaProcessingHostedService.ResolveIdleDelay(emptyPasses);

            // Assert
            delay.Should().Be(expected,
                $"because {emptyPasses} consecutive empty pass(es) must wait {expectedSeconds}s before the next one");
        }

        /// <summary>
        /// Every working-to-idle edge settled with two forced full collections, so a download client dropping a
        /// file every few minutes cost a collection pair per file for memory one preview never borrowed.
        /// </summary>
        [TestCase(1, 0L, false)]
        [TestCase(MediaProcessingHostedService.SettleAfterFiles - 1, 0L, false)]
        [TestCase(MediaProcessingHostedService.SettleAfterFiles, 0L, true)]
        [TestCase(1, MediaProcessingHostedService.SettleAfterGrowthInBytes - 1, false)]
        [TestCase(1, MediaProcessingHostedService.SettleAfterGrowthInBytes, true)]
        [TestCase(1, -MediaProcessingHostedService.SettleAfterGrowthInBytes, false)]
        public void IsSettleWorthwhile_SettlesOnlyAfterEnoughFilesOrGrowth(int processedSinceSettle, long growthInBytes, bool expected)
        {
            // Arrange
            var description = $"{processedSinceSettle} file(s) and {growthInBytes} bytes of growth";

            // Act
            var isWorthwhile = MediaProcessingHostedService.IsSettleWorthwhile(
                processedSinceSettle: processedSinceSettle,
                workingSetGrowthInBytes: growthInBytes);

            // Assert
            isWorthwhile.Should().Be(expected,
                $"because {description} must {(expected ? string.Empty : "not ")}be worth two forced collections");
        }

        /// <summary>
        /// The failure cap written into the partial index's filter is the cap this service claims with.
        /// </summary>
        /// <remarks>
        /// The claim emits the cap as a literal, and SQLite uses the index only when that text matches the
        /// filter. A cap changed here alone would still claim correctly, but every poll would walk Files again.
        /// </remarks>
        [Test]
        public void MaxFailureCount_IsTheCapInThePendingIndexFilter()
        {
            // Arrange
            var contextOptions = new DbContextOptionsBuilder<DlnaDbContext>()
                .UseSqlite("Data Source=:memory:")
                .Options;
            using var context = new DlnaDbContext(contextOptions);

            // Act
            var filter = context.Model.GetEntityTypes()
                .SelectMany(static e => e.GetIndexes())
                .Single(static i => i.GetDatabaseName() == "IX_Files_PendingProcessing")
                .GetFilter();

            // Assert
            filter.Should().Contain($"\"MetadataFailureCount\" < {MediaProcessingHostedService.MaxFailureCount})",
                "because the metadata half of the filter must retire rows at the cap the service claims with");
            filter.Should().Contain($"\"ThumbnailFailureCount\" < {MediaProcessingHostedService.MaxFailureCount})",
                "because the thumbnail half of the filter must retire rows at the cap the service claims with");
        }

        /// <summary>
        /// A video file whose stamps do not match, so both metadata and a thumbnail are wanted.
        /// </summary>
        private static MediaFileDto CreateFile(string fullPath)
        {
            return new MediaFileDto
            {
                PublicId = Guid.NewGuid(),
                FullPath = fullPath,
                FileName = Path.GetFileName(fullPath),
                Title = Path.GetFileNameWithoutExtension(fullPath),
                Extension = Path.GetExtension(fullPath),
                DirectoryPublicId = Guid.NewGuid(),
                Mime = DlnaMime.VideoXMatroska,
                UpnpClass = DlnaItemClass.VideoItem,
                SizeInBytes = 1024,
                FileCreatedUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                FileModifiedUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                CreatedUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                IsExcludedFromCache = false,
                HasSubtitleTracks = false,
                HasSubtitleFiles = false,
                ContentStamp = "1024:638000000000000000",
            };
        }
    }
}
