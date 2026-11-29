using System.Net;
using System.Threading.Channels;
using DlnaServer.Core.Configuration;
using DlnaServer.Core.Contracts.Watching;
using DlnaServer.Core.Delivery;
using DlnaServer.Core.Diagnostics;
using DlnaServer.Core.Dlna;
using DlnaServer.Core.Hosting;
using DlnaServer.Host.Configuration;
using DlnaServer.Host.Delivery.Prefetch;
using DlnaServer.Host.Diagnostics;
using DlnaServer.Host.Indexing;
using DlnaServer.Host.Upnp.Control;
using DlnaServer.Media;
using DlnaServer.Media.Watching;
using DlnaServer.Persistence;
using DlnaServer.Persistence.Repositories;
using DlnaServer.Upnp.Soap.ContentDirectory;
using DlnaServer.Upnp.Ssdp;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace DlnaServer.IntegrationTests
{
    /// <summary>
    /// Covers a whole Browse over a real index, for what only shows across a page of items.
    /// </summary>
    [TestFixture]
    internal sealed class ContentDirectoryBrowseTest
    {
        private string _mediaRoot = null!;
        private string _databasePath = null!;
        private DlnaOptions _options = null!;
        private ServiceProvider _provider = null!;

        [SetUp]
        public async Task SetUp()
        {
            _mediaRoot = Directory.CreateTempSubdirectory("dlna-browse-").FullName;
            _databasePath = Path.Combine(Path.GetTempPath(), $"dlna-browse-{Guid.NewGuid():N}.sqlite");

            _options = new DlnaOptions();
            _options.Library.SourceFolders = [_mediaRoot];
            _options.Library.ExcludeFolders = [_options.Thumbnails.SubFolderName];
            _options.Library.MediaFileExtensions[".mkv"] = new MediaExtensionOptions { Mime = "VideoXMatroska" };
            _options.Library.SubtitleFileExtensions[".srt"] = DlnaMedia.Video;
            _options.Compatibility.SendSubtitles = true;

            var services = new ServiceCollection();
            _ = services.AddLogging();
            _ = services.AddSingleton(TimeProvider.System);
            _ = services.AddSingleton<ITemporaryFolderVisibility, TemporaryFolderVisibility>();
            _ = services.AddGuardedDlnaPersistence($"Data Source={_databasePath}");
            _ = services.AddDlnaMedia();
            _ = services.AddScoped<ILibraryIndexer, LibraryIndexer>();
            _ = services.AddSingleton<ILibraryChangeSignal, LibraryChangeSignal>();
            _ = services.AddSingleton<ISourceFolderChecker, SourceFolderChecker>();
            _ = services.AddSingleton<IServedFileCache, NoOpServedFileCache>();
            _ = services.AddSingleton<ILibraryIndexLock, LibraryIndexLock>();
            _ = services.AddSingleton<IDeletionBreakerOverride, DeletionBreakerOverride>();
            _ = services.AddSingleton<IOptionsMonitor<DlnaOptions>>(new StaticOptionsMonitor<DlnaOptions>(_options));

            _provider = services.BuildServiceProvider();

            using var scope = _provider.CreateScope();
            _ = await scope.ServiceProvider.GetRequiredService<IDatabaseInitializer>()
                .InitializeAsync(CancellationToken.None);
        }

        [TearDown]
        public async Task TearDown()
        {
            await _provider.DisposeAsync();
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

            Directory.Delete(_mediaRoot, recursive: true);

            foreach (var file in Directory.EnumerateFiles(
                Path.GetDirectoryName(_databasePath)!,
                Path.GetFileName(_databasePath) + "*"))
            {
                File.Delete(file);
            }
        }

        /// <summary>
        /// The subtitle types used to be read from the options once per mapped item.
        /// </summary>
        /// <remarks>
        /// While configuration is invalid every read of the options logs an error, so a page of films with
        /// subtitles logged one error per film.
        /// </remarks>
        [Test]
        public async Task Browse_APageOfFilmsWithSubtitles_ReadsTheOptionsAsOftenAsAPageOfOne()
        {
            // Arrange
            foreach (var name in new[] { "a", "b", "c" })
            {
                CreateFile($"{name}.mkv");
                CreateFile($"{name}.en.srt");
            }

            using var scope = _provider.CreateScope();
            _ = await scope.ServiceProvider.GetRequiredService<ILibraryIndexer>().IndexAsync(cancellationToken: CancellationToken.None);

            var directories = scope.ServiceProvider.GetRequiredService<IMediaDirectoryRepository>();
            var root = (await directories.GetSourceRootsAsync(cancellationToken: CancellationToken.None)).Single();
            var counting = new CountingOptionsMonitor(_options);
            var service = new ContentDirectoryService(
                directories,
                scope.ServiceProvider.GetRequiredService<IMediaFileRepository>(),
                scope.ServiceProvider.GetRequiredService<ISubtitleRepository>(),
                new HttpContextAccessor(),
                new UpnpDeviceRegistry(new NoAddressProvider(), "test", 26852),
                new MediaCacheBacklog(),
                counting,
                NullLogger<ContentDirectoryService>.Instance);

            // Act
            var single = await service.Browse(
                ObjectID: root.PublicId.ToString(),
                BrowseFlag: "BrowseDirectChildren",
                Filter: "*",
                StartingIndex: 0,
                RequestedCount: 1,
                SortCriteria: string.Empty);
            var readsForOne = counting.Reads;

            counting.Reads = 0;

            var page = await service.Browse(
                ObjectID: root.PublicId.ToString(),
                BrowseFlag: "BrowseDirectChildren",
                Filter: "*",
                StartingIndex: 0,
                RequestedCount: 3,
                SortCriteria: string.Empty);
            var readsForThree = counting.Reads;

            // Assert
            single.Didl.Items.Should().ContainSingle("because the first page holds one film")
                .Which.CaptionInfo.Should().NotBeNull(
                    "because the film's linked subtitle is offered with it, so the per-item path really ran");
            page.Didl.Items.Should().HaveCount(3, "because the second page holds all three films");
            readsForThree.Should().Be(readsForOne,
                "because one page is one decision about which subtitle types are offered, not one read per film");
        }

        /// <summary>
        /// A television's root lists configured source folders only: one taken out of the settings is gone
        /// from it before any scan has run, and back as soon as it is configured again.
        /// </summary>
        [Test]
        public async Task Browse_TheRootAfterASourceFolderLeavesTheSettings_ListsItOnlyWhileConfigured()
        {
            // Arrange
            CreateFile("a.mkv");

            using var scope = _provider.CreateScope();
            _ = await scope.ServiceProvider.GetRequiredService<ILibraryIndexer>().IndexAsync(cancellationToken: CancellationToken.None);

            var service = new ContentDirectoryService(
                scope.ServiceProvider.GetRequiredService<IMediaDirectoryRepository>(),
                scope.ServiceProvider.GetRequiredService<IMediaFileRepository>(),
                scope.ServiceProvider.GetRequiredService<ISubtitleRepository>(),
                new HttpContextAccessor(),
                new UpnpDeviceRegistry(new NoAddressProvider(), "test", 26852),
                new MediaCacheBacklog(),
                new StaticOptionsMonitor<DlnaOptions>(_options),
                NullLogger<ContentDirectoryService>.Instance);
            var sourceFolder = Path.GetFileName(_mediaRoot);

            // Act
            _options.Library.SourceFolders = [Path.Combine(_mediaRoot, "elsewhere")];
            var whileNotConfigured = await BrowseRootAsync(service);

            _options.Library.SourceFolders = [_mediaRoot];
            var configuredAgain = await BrowseRootAsync(service);

            // Assert
            whileNotConfigured.Didl.Containers.Should().BeEmpty(
                "because a folder the settings no longer name is not offered, scan or no scan");
            configuredAgain.Didl.Containers.Select(static container => container.Title).Should().Equal([sourceFolder],
                "because naming the folder again offers it again");
        }

        /// <summary>
        /// Narrowing a source folder in the settings lists the narrowed folder at the root with no scan asked for
        /// by anyone: the watch rebuilt for the new configuration schedules the pass that re-roots it.
        /// </summary>
        /// <remarks>
        /// Runs the watcher's real loop, which ticks every two seconds, over a fake watch that raises nothing. The
        /// pass runs once the change has been quiet for ten seconds; without it nothing re-roots the folder, so
        /// the root stays empty.
        /// </remarks>
        [Test]
        public async Task Browse_TheRootAfterASourceFolderIsNarrowed_ListsTheNarrowedFolderWithoutAManualScan()
        {
            // Arrange
            var films = Path.Combine(_mediaRoot, "Films");
            _ = Directory.CreateDirectory(films);
            CreateFile(Path.Combine("Films", "a.mkv"));

            using (var scope = _provider.CreateScope())
            {
                _ = await scope.ServiceProvider.GetRequiredService<ILibraryIndexer>()
                    .IndexAsync(cancellationToken: CancellationToken.None);
            }

            // Recorded so a failed pass - the untagged-command guard throwing inside it, say - ends the wait as an
            // Error the assertion names, instead of a timeout over an empty root.
            using var logs = new RecordingLoggerProvider();
            using var loggerFactory = LoggerFactory.Create(builder => builder.AddProvider(logs).SetMinimumLevel(LogLevel.Trace));

            var watch = new ResyncRecordingWatch();
            var readySignal = new DatabaseReadySignal();
            readySignal.MarkReady();

            using var watcher = new FileWatcherHostedService(
                watch,
                _provider.GetRequiredService<IServiceScopeFactory>(),
                new StaticOptionsMonitor<DlnaOptions>(_options),
                TimeProvider.System,
                readySignal,
                new ServerOwnedFiles(
                    configurationPath: Path.Combine(_mediaRoot, "config.json"),
                    databaseConnectionString: $"Data Source={_databasePath}"),
                _provider.GetRequiredService<ISourceFolderChecker>(),
                loggerFactory.CreateLogger<FileWatcherHostedService>());

            await watcher.StartAsync(cancellationToken: CancellationToken.None);
            await watch.Started.WaitAsync(TimeSpan.FromSeconds(10));

            // Act
            _options.Library.SourceFolders = [films];
            var titles = await WaitForRootTitlesAsync(expected: "Films", logs: logs, timeout: TimeSpan.FromSeconds(40));
            await watcher.StopAsync(cancellationToken: CancellationToken.None);

            // Assert
            logs.Entries
                .Where(static entry => entry.Level >= LogLevel.Error)
                .Select(static entry => $"{entry.Message} {entry.Exception}")
                .Should().BeEmpty("because the pass the settings change schedules has to complete");
            titles.Should().Equal(["Films"],
                "because the settings change alone has to re-root the narrowed folder, or a television lists nothing");
        }

        private async Task<List<string>> WaitForRootTitlesAsync(
            string expected,
            RecordingLoggerProvider logs,
            TimeSpan timeout)
        {
            var deadline = DateTime.UtcNow + timeout;
            List<string> titles;

            do
            {
                await Task.Delay(TimeSpan.FromMilliseconds(250));

                using var scope = _provider.CreateScope();
                var response = await BrowseRootAsync(CreateService(scope));
                titles = [.. response.Didl.Containers.Select(static container => container.Title)];
            }
            while (!titles.Contains(expected, StringComparer.Ordinal)
                && !logs.Entries.Any(static entry => entry.Level >= LogLevel.Error)
                && DateTime.UtcNow < deadline);

            return titles;
        }

        private ContentDirectoryService CreateService(IServiceScope scope)
        {
            return new ContentDirectoryService(
                scope.ServiceProvider.GetRequiredService<IMediaDirectoryRepository>(),
                scope.ServiceProvider.GetRequiredService<IMediaFileRepository>(),
                scope.ServiceProvider.GetRequiredService<ISubtitleRepository>(),
                new HttpContextAccessor(),
                new UpnpDeviceRegistry(new NoAddressProvider(), "test", 26852),
                new MediaCacheBacklog(),
                new StaticOptionsMonitor<DlnaOptions>(_options),
                NullLogger<ContentDirectoryService>.Instance);
        }

        private static Task<BrowseResponse> BrowseRootAsync(ContentDirectoryService service)
        {
            return service.Browse(
                ObjectID: "0",
                BrowseFlag: "BrowseDirectChildren",
                Filter: "*",
                StartingIndex: 0,
                RequestedCount: 0,
                SortCriteria: string.Empty);
        }

        private void CreateFile(string relativePath)
        {
            File.WriteAllBytes(Path.Combine(_mediaRoot, relativePath), new byte[16]);
        }

        private sealed class CountingOptionsMonitor : IOptionsMonitor<DlnaOptions>
        {
            private readonly DlnaOptions _value;

            public CountingOptionsMonitor(DlnaOptions value)
            {
                _value = value;
            }

            public int Reads { get; set; }

            public DlnaOptions CurrentValue
            {
                get
                {
                    Reads++;

                    return _value;
                }
            }

            public DlnaOptions Get(string? name)
            {
                return CurrentValue;
            }

            public IDisposable? OnChange(Action<DlnaOptions, string?> listener)
            {
                return null;
            }
        }

        /// <summary>
        /// A watch that attaches whatever it is given, raises nothing, and keeps a resync request until consumed.
        /// </summary>
        private sealed class ResyncRecordingWatch : IFileSystemChangeWatcher
        {
            private readonly Channel<FileChangeEvent> _events = Channel.CreateUnbounded<FileChangeEvent>();
            private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
            private int _isResyncRequested;

            public ChannelReader<FileChangeEvent> Events => _events.Reader;

            public Task Started => _started.Task;

            public IReadOnlyList<string> Start(
                IReadOnlyList<string> sourceFolders,
                IReadOnlyList<string> excludedFolderNames)
            {
                _ = _started.TrySetResult();

                return [.. sourceFolders];
            }

            public IReadOnlyList<string> Restart(
                IReadOnlyList<string> sourceFolders,
                IReadOnlyList<string> excludedFolderNames)
            {
                return [.. sourceFolders];
            }

            public bool ConsumeResyncRequest()
            {
                return Interlocked.Exchange(ref _isResyncRequested, 0) != 0;
            }

            public void RequestResync()
            {
                _ = Interlocked.Exchange(ref _isResyncRequested, 1);
            }

            public bool ConsumeRestartRequest()
            {
                return false;
            }
        }

        private sealed class NoAddressProvider : ILocalAddressProvider
        {
            public IReadOnlyList<IPAddress> GetBroadcastableAddresses()
            {
                return [];
            }
        }
    }
}
