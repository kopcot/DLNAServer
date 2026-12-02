using System.Threading.Channels;
using DlnaServer.Core.Configuration;
using DlnaServer.Core.Contracts;
using DlnaServer.Core.Contracts.Watching;
using DlnaServer.Core.Hosting;
using DlnaServer.Host.Indexing;
using DlnaServer.Media.Watching;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DlnaServer.IntegrationTests
{
    /// <summary>
    /// Covers the settle and coalesce windows, which had no tests at all.
    /// </summary>
    /// <remarks>
    /// This service carries more recorded past defects than anything else in the indexing path and had
    /// the least coverage of any of them. The windows are driven directly rather than through
    /// <c>ExecuteAsync</c>: its loop is paced by <c>Task.Delay</c>, and <see cref="MutableTimeProvider"/>
    /// does not override <c>CreateTimer</c>, so the loop cannot be fast-forwarded. Testing the steps it
    /// calls is the same choice already made for <c>ResolveIdleDelay</c> and
    /// <c>FileSystemChangeWatcher.Publish</c>.
    /// </remarks>
    [TestFixture]
    internal sealed class FileWatcherHostedServiceTest
    {
        private const string MediaRoot = "/share/Media";
        private const int WatchTargetsReadEventId = 14;
        private const int PendingTrimmedEventId = 15;

        private static readonly DateTimeOffset _start = new(2026, 9, 8, 12, 0, 0, TimeSpan.Zero);

        private MutableTimeProvider _time = null!;
        private FakeChangeWatcher _watcher = null!;
        private FakeSourceFolderChecker _sourceFolders = null!;
        private RecordingIndexer _indexer = null!;
        private ServiceProvider _provider = null!;
        private DlnaOptions _options = null!;
        private FileWatcherHostedService _service = null!;

        [SetUp]
        public void SetUp()
        {
            _time = new MutableTimeProvider(_start);
            _watcher = new FakeChangeWatcher();
            _sourceFolders = new FakeSourceFolderChecker();
            _indexer = new RecordingIndexer();

            var services = new ServiceCollection();
            _ = services.AddScoped<ILibraryIndexer>(_ => _indexer);
            _provider = services.BuildServiceProvider();

            _options = new DlnaOptions();
            _options.Library.FileSettleSeconds = 30;
            _options.Library.SourceFolders = ["/share/Media"];

            _service = CreateService(NullLogger<FileWatcherHostedService>.Instance);
        }

        [TearDown]
        public void TearDown()
        {
            _service.Dispose();
            _provider.Dispose();
        }

        private FileWatcherHostedService CreateService(ILogger<FileWatcherHostedService> logger)
        {
            return new FileWatcherHostedService(
                _watcher,
                _provider.GetRequiredService<IServiceScopeFactory>(),
                new StaticOptionsMonitor<DlnaOptions>(_options),
                _time,
                new DatabaseReadySignal(),
                new ServerOwnedFiles(
                    configurationPath: InMediaRoot("config.json"),
                    databaseConnectionString: $"Data Source={InMediaRoot("dlna.sqlite")};Pooling=True"),
                _sourceFolders,
                logger);
        }

        // A service of its own that logs into the provider returned, for the tests that assert a decision's log line.
        private (FileWatcherHostedService Service, RecordingLoggerProvider Logs, ILoggerFactory Factory) CreateLoggingService()
        {
            var logs = new RecordingLoggerProvider();
            var factory = LoggerFactory.Create(builder => builder.AddProvider(logs).SetMinimumLevel(LogLevel.Trace));

            return (CreateService(factory.CreateLogger<FileWatcherHostedService>()), logs, factory);
        }

        private static int CountEvent(RecordingLoggerProvider logs, int eventId)
        {
            return logs.Entries.Count(entry =>
                entry.Category == typeof(FileWatcherHostedService).FullName && entry.EventId.Id == eventId);
        }

        // Full, as the watch reports paths: on Windows a rooted path without a drive gains one.
        private static string InMediaRoot(string name)
        {
            return Path.GetFullPath(Path.Combine(MediaRoot, name));
        }

        private void Raise(string path)
        {
            _watcher.Raise(new FileChangeEvent(path, null, FileChangeKind.CreatedOrChanged, _time.GetTimestamp()));
        }

        // ExecuteAsync builds the first watch without scheduling anything; here the first build moves the watch
        // off the fixture's empty one, so the pass that schedules is run now and not counted as the test's.
        private async Task<int> BuildTheWatchAsync()
        {
            _service.RefreshWatch();
            _time.Advance(TimeSpan.FromSeconds(11));
            _ = await _service.ScanIfDueAsync(cancellationToken: CancellationToken.None);

            return _indexer.Passes;
        }

        [Test]
        public async Task ScanIfDueAsync_WhileAFileIsStillSettling_DoesNotScan()
        {
            // Arrange
            Raise("/share/Media/film.mkv");
            _service.Drain(CancellationToken.None);

            // Act - short of the 30 second settle window.
            _time.Advance(TimeSpan.FromSeconds(20));
            _service.CollectSettled();

            var scanned = await _service.ScanIfDueAsync(cancellationToken: CancellationToken.None);

            // Assert
            scanned.Should().BeFalse(
                "because a file that is still being written must not be indexed at its current length");
            _indexer.Passes.Should().Be(0,
                "because nothing has settled, so there is nothing for a pass to do");
        }

        [Test]
        public async Task ScanIfDueAsync_OnceSettledAndQuiet_RunsOnePass()
        {
            // Arrange
            Raise("/share/Media/film.mkv");
            _service.Drain(CancellationToken.None);

            // Act - past the settle window, then past the quiet period with nothing further arriving.
            _time.Advance(TimeSpan.FromSeconds(31));
            _service.CollectSettled();
            _time.Advance(TimeSpan.FromSeconds(11));

            var scanned = await _service.ScanIfDueAsync(cancellationToken: CancellationToken.None);

            // Assert
            scanned.Should().BeTrue(
                "because the change has settled and the settling has gone quiet");
            _indexer.Passes.Should().Be(1,
                "because a batch of settled changes is answered by exactly one full pass");
        }

        [TestCase(2_000, 1)]
        [TestCase(10, 0)]
        public void CollectSettled_OnceEveryPendingChangeHasSettled_GivesBackOnlyTheRoomOfABulkImport(
            int changes,
            int expectedTrims)
        {
            // Arrange
            var (service, logs, factory) = CreateLoggingService();
            using var ownedFactory = factory;
            using var ownedService = service;

            for (var index = 0; index < changes; index++)
            {
                Raise($"/share/Media/import/film-{index}.mkv");
            }

            service.Drain(cancellationToken: CancellationToken.None);

            // Act
            _time.Advance(TimeSpan.FromSeconds(31));
            service.CollectSettled();

            // Assert
            CountEvent(logs, PendingTrimmedEventId).Should().Be(expectedTrims,
                "because a dictionary never shrinks on its own, so a bulk import kept its arrays for the life "
                + "of the process - but everyday changes must not pay for a regrow");
        }

        [Test]
        public void RefreshWatch_OnTicksOverUnchangedFolders_ReadsTheConfiguredFoldersOnlyWhenTheyChange()
        {
            // Arrange
            var (service, logs, factory) = CreateLoggingService();
            using var ownedFactory = factory;
            using var ownedService = service;

            // Act - three ticks over the same folders, then a folder added to the same options instance.
            service.RefreshWatch();
            service.RefreshWatch();
            service.RefreshWatch();

            _options.Library.SourceFolders.Add("/share/Music");
            service.RefreshWatch();

            // Assert
            CountEvent(logs, WatchTargetsReadEventId).Should().Be(2,
                "because a tick over the folders it already read reuses the resolved paths, every two seconds "
                + "for the life of the process, and only a change reads them again");
            _watcher.Restarts.Should().Be(2,
                "because the folder added in place, without a new options instance, must still move the watch");
        }

        /// <summary>
        /// The reason the windows moved off the wall clock.
        /// </summary>
        /// <remarks>
        /// A NAS without a battery-backed clock starts wrong and NTP steps it. Measured on
        /// <c>GetUtcNow</c>, a step of an hour would have marked every pending path settled at once and
        /// indexed files that were still being copied. Measured on the monotonic reading, the elapsed
        /// time is what it actually was.
        /// </remarks>
        [Test]
        public async Task ScanIfDueAsync_WhenTheClockIsCorrectedForwards_StillWaitsForTheFileToSettle()
        {
            // Arrange - the file has only just appeared.
            Raise("/share/Media/film.mkv");
            _service.Drain(CancellationToken.None);

            // Act - one second of real elapsed time. A wall-clock reading cannot tell this from an hour.
            _time.Advance(TimeSpan.FromSeconds(1));
            _service.CollectSettled();

            var scanned = await _service.ScanIfDueAsync(cancellationToken: CancellationToken.None);

            // Assert
            scanned.Should().BeFalse(
                "because only a second of elapsed time has passed, whatever the wall clock now reads");
            _indexer.Passes.Should().Be(0,
                "because indexing a file one second into its copy is exactly what FileSettleSeconds "
                + "exists to prevent");
        }

        [Test]
        public async Task ScanIfDueAsync_WhenChangesKeepArriving_HoldsUntilTheCeiling()
        {
            // Arrange - a bulk copy: something settles, then more keeps arriving.
            Raise("/share/Media/a.mkv");
            _service.Drain(CancellationToken.None);
            _time.Advance(TimeSpan.FromSeconds(31));
            _service.CollectSettled();

            // Act - never quiet for long enough, but past the two minute ceiling.
            for (var tick = 0; tick < 30; tick++)
            {
                _time.Advance(TimeSpan.FromSeconds(5));
                Raise($"/share/Media/b{tick}.mkv");
                _service.Drain(CancellationToken.None);
                _service.CollectSettled();
            }

            var scanned = await _service.ScanIfDueAsync(cancellationToken: CancellationToken.None);

            // Assert
            scanned.Should().BeTrue(
                "because the ceiling bounds how stale the library gets while an import is still running "
                + "- without it a long copy leaves nothing indexed until it finishes");
        }

        /// <summary>
        /// A failed pass keeps its settled changes, because nothing will raise them a second time.
        /// </summary>
        [Test]
        public async Task ScanIfDueAsync_WhenThePassFails_KeepsTheChangesAndRetries()
        {
            // Arrange
            _indexer.Fail = true;

            Raise("/share/Media/film.mkv");
            _service.Drain(CancellationToken.None);
            _time.Advance(TimeSpan.FromSeconds(31));
            _service.CollectSettled();
            _time.Advance(TimeSpan.FromSeconds(11));

            // Act
            var failed = await _service.ScanIfDueAsync(cancellationToken: CancellationToken.None);

            _indexer.Fail = false;
            _time.Advance(TimeSpan.FromSeconds(11));

            var recovered = await _service.ScanIfDueAsync(cancellationToken: CancellationToken.None);

            // Assert
            failed.Should().BeFalse("because the pass threw");
            recovered.Should().BeTrue(
                "because the watcher raises one event per change and a change already observed does not "
                + "happen again, so dropping it on a transient failure loses the file until something "
                + "unrelated touches the tree");
            _indexer.Passes.Should().Be(2, "because both attempts reached the indexer");
        }

        /// <summary>
        /// A watch that faults straight after every rebuild is rebuilt at a backing-off pace.
        /// </summary>
        /// <remarks>
        /// An exhausted inotify limit faults every rebuilt watch, and each fault also asks for a resync -
        /// so a rebuild per two-second tick meant a full pass per tick, back to back.
        /// </remarks>
        [Test]
        public void TryTakeFaultRestart_ForRepeatedFaults_BacksOff()
        {
            // Act
            var first = _service.TryTakeFaultRestart(isFaultRaised: true);
            var immediateRepeat = _service.TryTakeFaultRestart(isFaultRaised: true);

            _time.Advance(TimeSpan.FromSeconds(59));
            var beforeOneMinute = _service.TryTakeFaultRestart(isFaultRaised: false);

            _time.Advance(TimeSpan.FromSeconds(1));
            var afterOneMinute = _service.TryTakeFaultRestart(isFaultRaised: false);

            _time.Advance(TimeSpan.FromMinutes(1));
            var thirdTooSoon = _service.TryTakeFaultRestart(isFaultRaised: true);

            _time.Advance(TimeSpan.FromMinutes(1));
            var thirdOnTime = _service.TryTakeFaultRestart(isFaultRaised: false);

            // Assert
            first.Should().BeTrue("because a first fault is rebuilt at once - the watch is dead");
            immediateRepeat.Should().BeFalse(
                "because a fault straight after a rebuild waits out the first backoff step");
            beforeOneMinute.Should().BeFalse("because the first backoff step is one minute");
            afterOneMinute.Should().BeTrue(
                "because the fault consumed earlier is remembered and served once its wait is over");
            thirdTooSoon.Should().BeFalse("because the wait doubles to two minutes after the second rebuild");
            thirdOnTime.Should().BeTrue("because two minutes have passed since the second rebuild");
        }

        [Test]
        public void TryTakeFaultRestart_AfterAHealthyHour_RebuildsAtOnce()
        {
            // Arrange
            _ = _service.TryTakeFaultRestart(isFaultRaised: true);
            _time.Advance(TimeSpan.FromMinutes(1));
            _ = _service.TryTakeFaultRestart(isFaultRaised: true);

            // Act
            _time.Advance(TimeSpan.FromHours(1));
            var restarted = _service.TryTakeFaultRestart(isFaultRaised: true);

            // Assert
            restarted.Should().BeTrue(
                "because a watch that stayed up for an hour was healthy, so its next fault starts a new streak");
        }

        [Test]
        public void TryTakeFaultRestart_WithoutAFault_DoesNotRestart()
        {
            // Act
            var restarted = _service.TryTakeFaultRestart(isFaultRaised: false);

            // Assert
            restarted.Should().BeFalse("because nothing faulted");
        }

        /// <summary>
        /// A rebuild that throws backs off like a fault instead of retrying every minute.
        /// </summary>
        /// <remarks>
        /// A throwing Restart leaves nothing attached, and the unattached-folder retry used to rebuild it
        /// every minute regardless of the fault backoff.
        /// </remarks>
        [Test]
        public void RefreshWatch_WhenRestartKeepsThrowing_BacksOffLikeAFault()
        {
            // Arrange
            _watcher.FailRestart = true;

            // Act - the first build throws, the retry a minute later throws again, then one more minute.
            var first = FluentActions.Invoking(_service.RefreshWatch);
            _ = first.Should().Throw<IOException>("because the fake watcher refuses every rebuild");

            _time.Advance(TimeSpan.FromSeconds(61));
            var second = FluentActions.Invoking(_service.RefreshWatch);
            _ = second.Should().Throw<IOException>("because the fake watcher refuses every rebuild");

            _time.Advance(TimeSpan.FromSeconds(61));
            _service.RefreshWatch();

            // Assert
            _watcher.Restarts.Should().Be(2,
                "because two failed rebuilds in a row wait two minutes before the third, "
                + "and the one-minute retry for an unattached folder must not cut that short");
        }

        /// <summary>
        /// A QNAP share that fails to mount leaves its mountpoint as an empty folder, which attaches - and a
        /// watch on it sees nothing once the share mounts over it.
        /// </summary>
        [Test]
        public void RefreshWatch_WhenAnEmptySourceFolderFills_RebuildsAndRequestsAFullPass()
        {
            // Arrange - the watch is built while the folder is the bare mountpoint.
            _sourceFolders.IsEmpty = true;
            _service.RefreshWatch();

            _time.Advance(TimeSpan.FromSeconds(61));
            _service.RefreshWatch();

            var restartsWhileEmpty = _watcher.Restarts;

            // Act - the share mounts.
            _sourceFolders.IsEmpty = false;
            _time.Advance(TimeSpan.FromSeconds(61));
            _service.RefreshWatch();

            // Assert
            restartsWhileEmpty.Should().Be(1,
                "because a folder that stays empty must not tear every watcher down each minute");
            _watcher.Restarts.Should().Be(2,
                "because the watch on the bare mountpoint has to be rebuilt onto the mounted share");
            _watcher.Resyncs.Should().Be(1,
                "because the files already on the share raise no event, so only a full pass finds them");
        }

        [Test]
        public void RefreshWatch_WhenAMissingSourceFolderAttachesLater_RequestsAFullPass()
        {
            // Arrange - the folder is not there when the watch is built.
            _watcher.AttachNothing = true;
            _sourceFolders.IsMissing = true;
            _service.RefreshWatch();

            // Act - it appears, and the retry a minute later attaches it.
            _watcher.AttachNothing = false;
            _sourceFolders.IsMissing = false;
            _time.Advance(TimeSpan.FromSeconds(61));
            _service.RefreshWatch();

            _time.Advance(TimeSpan.FromSeconds(61));
            _service.RefreshWatch();

            // Assert
            _watcher.Restarts.Should().Be(2, "because the retry stops once the folder is watched");
            _watcher.Resyncs.Should().Be(1,
                "because one pass indexes what the folder held when it appeared, and it is asked for once");
        }

        /// <summary>
        /// A narrowed or split source folder is re-rooted only by a pass, and nothing else asks for one.
        /// </summary>
        [TestCase("/share/Media/Films")]
        [TestCase("/share/Media", "/share/Music")]
        public async Task RefreshWatch_ForASourceFolderChange_SchedulesOnePass(params string[] sourceFolders)
        {
            // Arrange
            var passesBefore = await BuildTheWatchAsync();

            // Act
            _options.Library.SourceFolders = sourceFolders;
            _service.RefreshWatch();
            _service.RefreshWatch();
            _time.Advance(TimeSpan.FromSeconds(11));
            var scanned = await _service.ScanIfDueAsync(cancellationToken: CancellationToken.None);

            // Assert
            scanned.Should().BeTrue(
                "because the settings change re-roots folders only through a pass, once the quiet period has passed");
            (_indexer.Passes - passesBefore).Should().Be(1,
                "because one settings change is answered by exactly one pass");
        }

        /// <summary>
        /// A narrowing done over several saves must not run a pass between them: one under the removal limit
        /// deletes a group and indexes it again with new PublicIds.
        /// </summary>
        [Test]
        public async Task RefreshWatch_ForTwoSavesInsideTheQuietPeriod_RunsOnePassOnceTheyStop()
        {
            // Arrange
            var passesBefore = await BuildTheWatchAsync();

            // Act - two saves six seconds apart, then the quiet period after the second.
            _options.Library.SourceFolders = ["/share/Media/Films", "/share/Media/Music"];
            _service.RefreshWatch();
            _time.Advance(TimeSpan.FromSeconds(6));
            var scannedAfterTheFirst = await _service.ScanIfDueAsync(cancellationToken: CancellationToken.None);

            _options.Library.SourceFolders = ["/share/Media/Films"];
            _service.RefreshWatch();
            _time.Advance(TimeSpan.FromSeconds(6));
            var scannedBetween = await _service.ScanIfDueAsync(cancellationToken: CancellationToken.None);

            _time.Advance(TimeSpan.FromSeconds(5));
            var scannedOnceQuiet = await _service.ScanIfDueAsync(cancellationToken: CancellationToken.None);

            // Assert
            scannedAfterTheFirst.Should().BeFalse(
                "because the first save is still inside the quiet period");
            scannedBetween.Should().BeFalse(
                "because the second save restarted the quiet period, so no pass runs between the two saves");
            scannedOnceQuiet.Should().BeTrue(
                "because the saves have gone quiet");
            (_indexer.Passes - passesBefore).Should().Be(1,
                "because both saves are answered by one pass");
        }

        /// <summary>
        /// A settings change made late in a long import must not let the import's two-minute cap run the pass
        /// before the next save can arrive.
        /// </summary>
        [Test]
        public async Task RefreshWatch_ForASaveWhileSettledChangesWait_RestartsTheCap()
        {
            // Arrange - a settled change has waited 115 seconds, with nothing calling for its pass yet.
            var passesBefore = await BuildTheWatchAsync();
            Raise("/share/Media/film.mkv");
            _service.Drain(CancellationToken.None);
            _time.Advance(TimeSpan.FromSeconds(31));
            _service.CollectSettled();
            _time.Advance(TimeSpan.FromSeconds(115));

            // Act - a save, then a check six seconds later, past the cap counted from the settled change.
            _options.Library.SourceFolders = ["/share/Media/Films"];
            _service.RefreshWatch();
            _time.Advance(TimeSpan.FromSeconds(6));
            var scanned = await _service.ScanIfDueAsync(cancellationToken: CancellationToken.None);

            // Assert
            scanned.Should().BeFalse(
                "because the save restarted the cap as well as the quiet period, so the next save still has time");
            (_indexer.Passes - passesBefore).Should().Be(0,
                "because no pass may run inside the quiet period after a save");
        }

        [Test]
        public async Task RefreshWatch_WhenTheRebuildForASettingsChangeThrows_StillRunsThePass()
        {
            // Arrange
            var passesBefore = await BuildTheWatchAsync();
            _watcher.FailRestart = true;

            // Act
            _options.Library.SourceFolders = ["/share/Media/Films"];
            var rebuild = FluentActions.Invoking(_service.RefreshWatch);
            _ = rebuild.Should().Throw<IOException>("because the fake watcher refuses every rebuild");
            _time.Advance(TimeSpan.FromSeconds(11));
            var scanned = await _service.ScanIfDueAsync(cancellationToken: CancellationToken.None);

            // Assert
            scanned.Should().BeTrue(
                "because the pass is scheduled before the rebuild, so a rebuild that throws does not lose it");
            (_indexer.Passes - passesBefore).Should().Be(1,
                "because the settings change is answered by exactly one pass");
        }

        [Test]
        public async Task RefreshWatch_ForReorderedSourceFoldersAndExclusions_SchedulesNoPass()
        {
            // Arrange
            _options.Library.SourceFolders = ["/share/Media", "/share/Music"];
            _options.Library.ExcludeFolders = ["Private", "Old"];
            var passesBefore = await BuildTheWatchAsync();

            // Act
            _options.Library.SourceFolders = ["/share/Music", "/share/Media"];
            _options.Library.ExcludeFolders = ["Old", "Private"];
            _service.RefreshWatch();
            _time.Advance(TimeSpan.FromSeconds(11));
            var scanned = await _service.ScanIfDueAsync(cancellationToken: CancellationToken.None);

            // Assert
            scanned.Should().BeFalse(
                "because a reorder changes nothing that is indexed or listed");
            (_indexer.Passes - passesBefore).Should().Be(0,
                "because no pass was scheduled");
        }

        [Test]
        public async Task RefreshWatch_ForAnAddedExclusion_MovesTheWatchButSchedulesNoPass()
        {
            // Arrange
            var passesBefore = await BuildTheWatchAsync();
            var restartsBefore = _watcher.Restarts;

            // Act
            _options.Library.ExcludeFolders = ["Private"];
            _service.RefreshWatch();
            _time.Advance(TimeSpan.FromSeconds(11));
            var scanned = await _service.ScanIfDueAsync(cancellationToken: CancellationToken.None);

            // Assert
            (_watcher.Restarts - restartsBefore).Should().Be(1,
                "because the watch still has to stop reporting changes under the newly excluded folder");
            scanned.Should().BeFalse(
                "because an added exclusion hides on read, so a pass has nothing to fix");
            (_indexer.Passes - passesBefore).Should().Be(0,
                "because no pass was scheduled");
        }

        [Test]
        public async Task RefreshWatch_ForARemovedExclusion_SchedulesOnePass()
        {
            // Arrange
            _options.Library.ExcludeFolders = ["Private"];
            var passesBefore = await BuildTheWatchAsync();

            // Act
            _options.Library.ExcludeFolders = [];
            _service.RefreshWatch();
            _time.Advance(TimeSpan.FromSeconds(11));
            var scanned = await _service.ScanIfDueAsync(cancellationToken: CancellationToken.None);

            // Assert
            scanned.Should().BeTrue(
                "because a folder no longer excluded holds files no event will ever announce");
            (_indexer.Passes - passesBefore).Should().Be(1,
                "because the change is answered by exactly one pass");
        }

        [Test]
        public async Task RefreshWatch_WithTheConfigurationUnchanged_SchedulesNoPass()
        {
            // Arrange
            var passesBefore = await BuildTheWatchAsync();

            // Act
            _service.RefreshWatch();
            _time.Advance(TimeSpan.FromSeconds(11));
            var scanned = await _service.ScanIfDueAsync(cancellationToken: CancellationToken.None);

            // Assert
            scanned.Should().BeFalse(
                "because a tick that rebuilds nothing has nothing new to index");
            (_indexer.Passes - passesBefore).Should().Be(0,
                "because no pass was scheduled");
        }

        [Test]
        public void RefreshWatch_ARebuildForAConfigurationChange_SatisfiesAFaultThatWasBackingOff()
        {
            // Arrange - a watch built, then a fault rebuild, then a second fault that has to wait.
            _service.RefreshWatch();

            _watcher.IsRestartRequested = true;
            _service.RefreshWatch();

            _watcher.IsRestartRequested = true;
            _service.RefreshWatch();

            // Act - the operator adds a folder, which rebuilds at once, and the fault's wait then ends.
            _options.Library.SourceFolders = ["/share/Media", "/share/Music"];
            _service.RefreshWatch();

            _time.Advance(TimeSpan.FromSeconds(61));
            _service.RefreshWatch();

            // Assert
            _watcher.Restarts.Should().Be(3,
                "because the configuration rebuild already replaced the faulted watch, "
                + "so the fault that was waiting must not tear down a healthy one a minute later");
        }

        [TestCase(1, 1)]
        [TestCase(2, 2)]
        [TestCase(3, 4)]
        [TestCase(5, 16)]
        [TestCase(6, 30)]
        [TestCase(5_000, 30)]
        public void ResolveFaultRestartDelay_DoublesToTheCap(int consecutiveFaultRestarts, int expectedMinutes)
        {
            // Act
            var delay = FileWatcherHostedService.ResolveFaultRestartDelay(consecutiveFaultRestarts);

            // Assert
            delay.Should().Be(TimeSpan.FromMinutes(expectedMinutes),
                $"because {consecutiveFaultRestarts} rebuild(s) in a row wait {expectedMinutes} minute(s) before the next");
        }

        /// <summary>
        /// With the application folder as the library, the database, its write-ahead log, the logs and
        /// config.json are all inside the watch - and every write to them scheduled a full pass.
        /// </summary>
        [TestCase("/share/Media/dlna.sqlite-wal")]
        [TestCase("/share/Media/dlna.sqlite-shm")]
        [TestCase("/share/Media/dlna.sqlite")]
        [TestCase("/share/Media/config.json")]
        [TestCase("/share/Media/logs/app20261114.log")]
        public async Task ScanIfDueAsync_AfterAChangeToAFileTheLibraryDoesNotIndex_DoesNotScan(string path)
        {
            // Arrange
            Raise(path);

            // Act
            _service.Drain(CancellationToken.None);
            _time.Advance(TimeSpan.FromSeconds(31));
            _service.CollectSettled();
            _time.Advance(TimeSpan.FromSeconds(11));
            var scanned = await _service.ScanIfDueAsync(cancellationToken: CancellationToken.None);

            // Assert
            scanned.Should().BeFalse(
                "because a file of a type the scanner skips cannot change the index, so it is no reason to scan");
            _indexer.Passes.Should().Be(0,
                "because the server's own files would otherwise keep the library rescanning itself");
        }

        [TestCase("/share/Media/song.flac", FileChangeKind.CreatedOrChanged, null)]
        [TestCase("/share/Media/film.en.srt", FileChangeKind.CreatedOrChanged, null)]
        [TestCase("/share/Media/Mr. Robot", FileChangeKind.Deleted, null)]
        [TestCase("/share/Media/film.mkv.bak", FileChangeKind.Renamed, "/share/Media/film.mkv")]
        [TestCase("/share/Media/film.idx", FileChangeKind.CreatedOrChanged, null)]
        public async Task ScanIfDueAsync_AfterAChangeThatCanReachTheIndex_Scans(string path, FileChangeKind kind, string? oldPath)
        {
            // Arrange
            _watcher.Raise(new FileChangeEvent(path, oldPath, kind, _time.GetTimestamp()));

            // Act
            _service.Drain(CancellationToken.None);
            _time.Advance(TimeSpan.FromSeconds(31));
            _service.CollectSettled();
            _time.Advance(TimeSpan.FromSeconds(11));
            var scanned = await _service.ScanIfDueAsync(cancellationToken: CancellationToken.None);

            // Assert
            scanned.Should().BeTrue(
                "because media, subtitles and the VobSub index that types them, a deleted path that may have "
                + "been a folder, and a rename away from a media type can all change what the library holds");
        }

        /// <summary>
        /// SQLite deletes its <c>-wal</c> and <c>-shm</c> whenever the last connection closes, and a delete is
        /// otherwise always kept - so with the application folder as the library, the pass each delete
        /// scheduled reopened the database and set up the next one.
        /// </summary>
        [TestCase("dlna.sqlite-wal", FileChangeKind.Deleted, null)]
        [TestCase("dlna.sqlite-shm", FileChangeKind.Deleted, null)]
        [TestCase("dlna.sqlite-journal", FileChangeKind.Deleted, null)]
        [TestCase("dlna.sqlite", FileChangeKind.Deleted, null)]
        [TestCase("config.json", FileChangeKind.Deleted, null)]
        [TestCase("config.json.saving", FileChangeKind.Deleted, null)]
        [TestCase("backup/config.json.saved-2026-11-14_1430", FileChangeKind.Deleted, null)]
        [TestCase("backup/dlna.sqlite.corrupt-2026-11-14_1430", FileChangeKind.Deleted, null)]
        [TestCase("dlna.sqlite-wal", FileChangeKind.CreatedOrChanged, null)]
        [TestCase("config.json", FileChangeKind.CreatedOrChanged, null)]
        [TestCase("config.json", FileChangeKind.Renamed, "config.json.saving")]
        public async Task ScanIfDueAsync_AfterAnyChangeToTheServersOwnFiles_DoesNotScan(
            string name,
            FileChangeKind kind,
            string? oldName)
        {
            // Arrange
            var oldPath = oldName is null
                ? null
                : InMediaRoot(oldName);

            _watcher.Raise(new FileChangeEvent(InMediaRoot(name), oldPath, kind, _time.GetTimestamp()));

            // Act
            _service.Drain(CancellationToken.None);
            _time.Advance(TimeSpan.FromSeconds(31));
            _service.CollectSettled();
            _time.Advance(TimeSpan.FromSeconds(11));
            var scanned = await _service.ScanIfDueAsync(cancellationToken: CancellationToken.None);

            // Assert
            scanned.Should().BeFalse(
                $"because a {kind} of the server's own '{name}' cannot change the library, whatever kind of change it is");
            _indexer.Passes.Should().Be(0,
                "because the pass it would schedule reopens the database and recreates the very files it reacted to");
        }

        [Test]
        public async Task ScanIfDueAsync_AfterAMediaFileIsRenamedOntoAServerFileName_Scans()
        {
            // Arrange
            _watcher.Raise(new FileChangeEvent(
                FullPath: InMediaRoot("config.json"),
                OldFullPath: InMediaRoot("film.mkv"),
                Kind: FileChangeKind.Renamed,
                OccurredTimestamp: _time.GetTimestamp()));

            // Act
            _service.Drain(CancellationToken.None);
            _time.Advance(TimeSpan.FromSeconds(31));
            _service.CollectSettled();
            _time.Advance(TimeSpan.FromSeconds(11));
            var scanned = await _service.ScanIfDueAsync(cancellationToken: CancellationToken.None);

            // Assert
            scanned.Should().BeTrue(
                "because the film left the library, and only an event whose both ends are the server's own is dropped");
        }

        /// <summary>
        /// A folder name with a dot reads as an extension, so a folder that still exists is kept by asking
        /// the filesystem rather than by its name.
        /// </summary>
        [Test]
        public async Task ScanIfDueAsync_AfterAFolderWithADotInItsNameAppears_Scans()
        {
            // Arrange
            var folder = Directory.CreateTempSubdirectory("dlna-watch-").FullName;
            var dotted = Directory.CreateDirectory(Path.Combine(folder, "Vol. 2")).FullName;

            try
            {
                Raise(dotted);

                // Act
                _service.Drain(CancellationToken.None);
                _time.Advance(TimeSpan.FromSeconds(31));
                _service.CollectSettled();
                _time.Advance(TimeSpan.FromSeconds(11));
                var scanned = await _service.ScanIfDueAsync(cancellationToken: CancellationToken.None);

                // Assert
                scanned.Should().BeTrue(
                    "because a new folder may hold media, and '. 2' is part of its name, not a file type");
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        }

        private sealed class RecordingIndexer : ILibraryIndexer
        {
            public int Passes { get; private set; }

            public bool Fail { get; set; }

            public Task<LibraryIndexResult> IndexAsync(CancellationToken cancellationToken = default)
            {
                Passes++;

                return Fail
                    ? throw new InvalidOperationException("the database is locked")
                    : Task.FromResult(new LibraryIndexResult(0, 0, 0, 0, 0, 0, 0, 0, 0));
            }
        }

        private sealed class FakeChangeWatcher : IFileSystemChangeWatcher
        {
            private readonly Channel<FileChangeEvent> _channel = Channel.CreateUnbounded<FileChangeEvent>();

            public ChannelReader<FileChangeEvent> Events => _channel.Reader;

            public void Raise(FileChangeEvent raised)
            {
                _ = _channel.Writer.TryWrite(raised);
            }

            public IReadOnlyList<string> Start(
                IReadOnlyList<string> sourceFolders,
                IReadOnlyList<string> excludedFolderNames)
            {
                return [.. sourceFolders];
            }

            public int Restarts { get; private set; }

            public bool FailRestart { get; set; }

            public bool IsRestartRequested { get; set; }

            public bool AttachNothing { get; set; }

            public int Resyncs { get; private set; }

            public IReadOnlyList<string> Restart(
                IReadOnlyList<string> sourceFolders,
                IReadOnlyList<string> excludedFolderNames)
            {
                Restarts++;

                return FailRestart
                    ? throw new IOException("the inotify watch limit is exhausted")
                    : AttachNothing
                        ? []
                        : [.. sourceFolders];
            }

            public bool ConsumeResyncRequest()
            {
                return false;
            }

            public bool ConsumeRestartRequest()
            {
                var isRequested = IsRestartRequested;
                IsRestartRequested = false;

                return isRequested;
            }

            public void RequestResync()
            {
                Resyncs++;
            }
        }

        private sealed class FakeSourceFolderChecker : ISourceFolderChecker
        {
            public bool IsEmpty { get; set; }

            public bool IsMissing { get; set; }

            public IReadOnlyList<SourceFolderCheck> Check(IReadOnlyCollection<string> paths)
            {
                return [.. paths.Select(path => new SourceFolderCheck
                {
                    Path = path,
                    Problem = IsMissing ? "No such folder." : null,
                    IsEmpty = IsEmpty,
                })];
            }
        }
    }
}
