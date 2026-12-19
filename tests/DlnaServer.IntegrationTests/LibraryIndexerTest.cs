using DlnaServer.Core.Delivery;
using DlnaServer.Core.Configuration;
using DlnaServer.Core.Diagnostics;
using DlnaServer.Host.Diagnostics;
using DlnaServer.Core.Contracts;
using DlnaServer.Core.Contracts.Processing;
using DlnaServer.Core.Dlna;
using DlnaServer.Core.Hosting;
using DlnaServer.Host.Configuration;
using DlnaServer.Host.Indexing;
using DlnaServer.Media;
using DlnaServer.Persistence;
using DlnaServer.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DlnaServer.IntegrationTests
{
    /// <summary>
    /// Exercises indexing against a real temporary folder and a real SQLite database.
    /// </summary>
    [TestFixture]
    internal sealed class LibraryIndexerTest
    {
        // LibraryIndexer's EventIds the removal-limit tests assert, named so a failing assert says which event.
        private const int AbsenceUnknownEventId = 8;
        private const int RemovalHeldBackEventId = 16;
        private const int RemovalOverriddenEventId = 17;
        private const int OverrideUnusedEventId = 18;
        private const int RemovalWithinLimitEventId = 19;
        private const int UncoveredRemovalHeldBackEventId = 20;
        private const int OverrideSpentUnusedEventId = 22;
        private const int OverrideCutShortEventId = 24;
        private const int TotalsDerivedEventId = 26;
        private const int TotalsCountedEventId = 27;
        private const int ScanBatchDescribedEventId = 28;
        private const int FolderListedForAbsenceEventId = 29;
        private const int OverrideStoppedByFailureEventId = 25;

        // MediaDirectoryRepository's: a source-folder listing left out a folder no longer configured.
        private const int UnconfiguredSourceRootsSkippedEventId = 1;

        private string _mediaRoot = null!;
        private string _databasePath = null!;
        private ServiceProvider _provider = null!;

        // One override and one log recorder per test, shared by the fixture's provider, CreateProvider and both
        // IndexAsync helpers. The inline providers of older tests keep their own override and never arm one.
        private DeletionBreakerOverride _deletionOverride = null!;
        private RecordingLoggerProvider _logs = null!;

        // Extra source folders a test creates outside _mediaRoot; TearDown deletes them, so a failed delete is
        // reported beside the test's own failure instead of replacing it.
        private List<string> _extraSourceFolders = null!;

        [SetUp]
        public async Task SetUp()
        {
            _mediaRoot = Directory.CreateTempSubdirectory("dlna-index-").FullName;
            _databasePath = Path.Combine(Path.GetTempPath(), $"dlna-index-{Guid.NewGuid():N}.sqlite");
            _deletionOverride = new DeletionBreakerOverride();
            _logs = new RecordingLoggerProvider();
            _extraSourceFolders = [];

            var services = new ServiceCollection();

            _ = services.AddLogging(builder => builder.AddProvider(_logs).SetMinimumLevel(LogLevel.Trace));
            _ = services.AddSingleton(TimeProvider.System);
            _ = services.AddSingleton<ITemporaryFolderVisibility, TemporaryFolderVisibility>();
            _ = services.AddGuardedDlnaPersistence($"Data Source={_databasePath}");
            _ = services.AddDlnaMedia();
            _ = services.AddScoped<ILibraryIndexer, LibraryIndexer>();
            _ = services.AddSingleton<ILibraryChangeSignal, LibraryChangeSignal>();
            _ = services.AddSingleton<ISourceFolderChecker, SourceFolderChecker>();
            _ = services.AddSingleton<IServedFileCache, NoOpServedFileCache>();
            _ = services.AddSingleton<ILibraryIndexLock, LibraryIndexLock>();
            _ = services.AddSingleton<IDeletionBreakerOverride>(_deletionOverride);

            _ = services.AddSingleton<IOptionsMonitor<DlnaOptions>>(
                new StaticOptionsMonitor<DlnaOptions>(CreateOptions()));

            _provider = services.BuildServiceProvider();

            using var scope = _provider.CreateScope();
            _ = await scope.ServiceProvider.GetRequiredService<IDatabaseInitializer>()
                .InitializeAsync(CancellationToken.None);
        }

        [TearDown]
        public async Task TearDown()
        {
            await _provider.DisposeAsync();
            _logs.Dispose();
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

            foreach (var folder in _extraSourceFolders)
            {
                Directory.Delete(folder, recursive: true);
            }

            Directory.Delete(_mediaRoot, recursive: true);

            foreach (var file in Directory.EnumerateFiles(
                Path.GetDirectoryName(_databasePath)!,
                Path.GetFileName(_databasePath) + "*"))
            {
                File.Delete(file);
            }
        }

        [Test]
        public async Task IndexAsync_AddsFilesAndBuildsTheDirectoryTree()
        {
            // Arrange
            CreateFile(Path.Combine("movies", "action", "film.mkv"), sizeInBytes: 100);
            CreateFile("photo.jpg", sizeInBytes: 50);

            // Act
            var result = await IndexAsync();

            // Assert
            result.FilesAdded.Should().Be(2, "because both files are new to the index");
            result.TotalDirectories.Should().Be(3,
                "because the source root plus 'movies' and 'movies/action' are all browsable containers");

            var directories = await Directories().GetSourceRootsAsync(cancellationToken: CancellationToken.None);
            directories.Should().ContainSingle("because exactly one source folder is configured");
        }

        /// <summary>
        /// The live server produced 1390 unique-constraint failures a day by re-inserting directories
        /// it had already indexed.
        /// </summary>
        /// <summary>
        /// The dashboard's Library panel adds the kinds up and shows the sum as the total, so the two have
        /// to come from one query rather than from two that can disagree.
        /// </summary>
        [Test]
        public async Task CountByKindAsync_SplitsTheLibraryAndSumsToTheTotal()
        {
            // Arrange
            CreateFile(Path.Combine("movies", "film.mkv"), sizeInBytes: 100);
            CreateFile(Path.Combine("movies", "second.mkv"), sizeInBytes: 100);
            CreateFile(Path.Combine("music", "song.mp3"), sizeInBytes: 60);
            CreateFile("photo.jpg", sizeInBytes: 50);
            _ = await IndexAsync();

            // Act
            var counts = await Files().CountByKindAsync(CancellationToken.None);

            // Assert
            counts.Video.Should().Be(2, "because both .mkv files map to the video kind through their MIME");
            counts.Audio.Should().Be(1, "because the .mp3 maps to the audio kind");
            counts.Image.Should().Be(1, "because the .jpg maps to the image kind");
            counts.Total.Should().Be(counts.Video + counts.Audio + counts.Image + counts.Other,
                "because the panel shows the total as the sum of the parts, so a file counted in no kind "
                + "would make the tiles contradict each other");
        }

        /// <summary>
        /// The Dashboard only recounts when the library is marked as changed, and a scan is what changes it.
        /// </summary>
        [Test]
        public async Task IndexAsync_MarksTheLibraryAsChanged()
        {
            // Arrange
            _ = CreateFile(Path.Combine("movies", "film.mkv"), sizeInBytes: 100);
            var changes = _provider.GetRequiredService<ILibraryChangeSignal>();
            var before = changes.Generation;

            // Act
            _ = await IndexAsync();

            // Assert
            changes.Generation.Should().BeGreaterThan(before,
                "because a finished scan may have added or removed files, and the Dashboard must recount");
        }

        [Test]
        public async Task IndexAsync_WhenItChangesNothing_LeavesTheLibraryUnmarked()
        {
            // Arrange
            _ = CreateFile(Path.Combine("movies", "film.mkv"), sizeInBytes: 100);
            _ = await IndexAsync();
            var changes = _provider.GetRequiredService<ILibraryChangeSignal>();
            var before = changes.Generation;

            // Act
            var result = await IndexAsync();

            // Assert
            result.FilesAdded.Should().Be(0, "because the second pass finds the file already indexed");
            changes.Generation.Should().Be(before,
                "because a pass that changed nothing used to cost every open Dashboard a recount of the library");
        }

        [Test]
        public async Task IndexAsync_WhenItOnlyLinksASubtitle_MarksTheLibrary()
        {
            // Arrange
            _ = CreateFile(Path.Combine("movies", "film.mkv"), sizeInBytes: 100);
            _ = await IndexAsync();
            CreateFile(Path.Combine("movies", "film.en.srt"), sizeInBytes: 10);
            var changes = _provider.GetRequiredService<ILibraryChangeSignal>();
            var before = changes.Generation;

            // Act
            var result = await IndexAsync();

            // Assert
            (result.FilesAdded + result.FilesUpdated + result.FilesRemoved + result.DirectoriesRemoved).Should().Be(0,
                "because a subtitle is not a library file, so the pass reports no changed file");
            result.SubtitlesLinked.Should().Be(1, "because the new file is named like the film beside it");
            changes.Generation.Should().BeGreaterThan(before,
                "because the Dashboard counts linked subtitles, so a new link has to move the generation");
        }

        [Test]
        public async Task IndexAsync_WhenItOnlyAddsAFolder_MarksTheLibrary()
        {
            // Arrange
            _ = CreateFile(Path.Combine("movies", "film.mkv"), sizeInBytes: 100);
            var childOnly = CreateOptions();
            childOnly.Library.SourceFolders = [Path.Combine(_mediaRoot, "movies")];
            _ = await IndexAsync(childOnly);
            var changes = _provider.GetRequiredService<ILibraryChangeSignal>();
            var before = changes.Generation;

            // Act
            var result = await IndexAsync();

            // Assert
            result.DirectoriesAdded.Should().Be(1,
                "because configuring the parent of an indexed source folder inserts the parent's row");
            (result.FilesAdded + result.FilesUpdated + result.FilesRemoved + result.DirectoriesRemoved).Should().Be(0,
                "because the parent holds nothing new, so no file or removal is reported");
            changes.Generation.Should().BeGreaterThan(before,
                "because the Dashboard counts folders, and a day-long counts cache would otherwise show one too few");
        }

        [Test]
        public async Task IndexAsync_WhenCancelled_StillMarksTheLibrary()
        {
            // Arrange
            _ = CreateFile(Path.Combine("movies", "film.mkv"), sizeInBytes: 100);
            var changes = _provider.GetRequiredService<ILibraryChangeSignal>();
            var before = changes.Generation;
            using var cancelled = new CancellationTokenSource();
            await cancelled.CancelAsync();
            using var scope = _provider.CreateScope();
            var indexer = scope.ServiceProvider.GetRequiredService<ILibraryIndexer>();

            // Act
            var act = async () => await indexer.IndexAsync(cancelled.Token);

            // Assert
            await act.Should().ThrowAsync<OperationCanceledException>("because the pass was cancelled before it began");
            changes.Generation.Should().BeGreaterThan(before,
                "because a pass that stopped part-way may have written rows before it did");
        }

        /// <summary>
        /// A profile left unset in config.json binds as "", and that must still mean the type's default.
        /// </summary>
        [Test]
        public async Task IndexAsync_ForABlankConfiguredProfile_StoresTheTypesDefaultProfile()
        {
            // Arrange
            var film = CreateFile(Path.Combine("movies", "film.mkv"), sizeInBytes: 100);
            var options = CreateOptions();
            options.Library.MediaFileExtensions[".mkv"] = new MediaExtensionOptions
            {
                Mime = nameof(DlnaMime.VideoXMatroska),
                ProfileName = string.Empty,
            };

            // Act
            _ = await IndexAsync(options);

            // Assert
            var indexed = await Files().GetByPathAsync(film, CancellationToken.None);

            indexed!.DlnaProfileName.Should().Be(DlnaMime.VideoXMatroska.ToMainProfileName(),
                "because the configuration system binds an unset profile as an empty string, not null");
        }

        [Test]
        public async Task IndexAsync_RunTwice_AddsNothingTheSecondTime()
        {
            // Arrange
            CreateFile(Path.Combine("movies", "film.mkv"), sizeInBytes: 100);
            _ = await IndexAsync();

            // Act
            var second = await IndexAsync();

            // Assert
            second.FilesAdded.Should().Be(0, "because nothing on disk changed between the two passes");
            second.TotalFiles.Should().Be(1, "because the existing row was kept, not duplicated");
            second.TotalDirectories.Should().Be(2, "because directories are resolved before being inserted");
        }

        /// <summary>
        /// The end-of-pass totals come from the reconcile walks instead of two <c>COUNT(*)</c>, and must agree
        /// with a real count after every kind of pass: a first fill, an arrival, a deletion, a rename and a
        /// folder deletion whose cascade the walks cannot count, so that last one is counted instead.
        /// </summary>
        [Test]
        public async Task IndexAsync_EveryKindOfPass_ReportsTheTotalsTheDatabaseHolds()
        {
            // Arrange
            CreateFile(Path.Combine("movies", "film.mkv"), sizeInBytes: 100);
            CreateFile(Path.Combine("movies", "second.mkv"), sizeInBytes: 101);
            var doomedFolderFile = CreateFile(Path.Combine("old", "clip.mkv"), sizeInBytes: 102);
            var passes = new List<(string Pass, LibraryIndexResult Result, int Files, int Directories, int[] EventIds)>();

            async Task RunAsync(string pass)
            {
                var before = _logs.Entries.Count;
                var result = await IndexAsync();
                var eventIds = _logs.Entries.Skip(before)
                    .Where(static entry => entry.Category == typeof(LibraryIndexer).FullName
                        && entry.EventId.Id is TotalsDerivedEventId or TotalsCountedEventId)
                    .Select(static entry => entry.EventId.Id)
                    .ToArray();

                passes.Add((
                    pass,
                    result,
                    await Files().CountAsync(CancellationToken.None),
                    await Directories().CountAsync(CancellationToken.None),
                    eventIds));
            }

            // Act
            await RunAsync("first fill");
            CreateFile(Path.Combine("movies", "third.mkv"), sizeInBytes: 103);
            await RunAsync("arrival");
            File.Delete(Path.Combine(_mediaRoot, "movies", "second.mkv"));
            await RunAsync("deletion");
            Move(Path.Combine(_mediaRoot, "movies", "third.mkv"), Path.Combine(_mediaRoot, "movies", "renamed.mkv"));
            await RunAsync("rename");
            File.Delete(doomedFolderFile);
            Directory.Delete(Path.Combine(_mediaRoot, "old"));
            await RunAsync("folder deletion");

            // Assert
            foreach (var (pass, result, files, directories, _) in passes)
            {
                result.TotalFiles.Should().Be(files,
                    $"because after the {pass} the reported file total is what the index holds");
                result.TotalDirectories.Should().Be(directories,
                    $"because after the {pass} the reported folder total is what the index holds");
            }

            passes.Select(static p => (p.Pass, p.EventIds.Single())).Should().Equal(
                [
                    ("first fill", TotalsDerivedEventId),
                    ("arrival", TotalsDerivedEventId),
                    ("deletion", TotalsDerivedEventId),
                    ("rename", TotalsCountedEventId),
                    ("folder deletion", TotalsCountedEventId),
                ],
                "because a pass whose walks saw everything takes its totals from them, and only a move or a "
                + "folder delete, which the walks cannot count, falls back to counting");
        }

        /// <summary>
        /// The scan is two-phase: paths first, and only those the index does not hold are read from disc.
        /// An indexed file is stat()ed by reconciliation anyway, so the scan reading it too was a second
        /// status read per file on every pass.
        /// </summary>
        [Test]
        public async Task IndexAsync_OnAPassOverAnIndexedLibrary_ReadsNoIndexedFileFromDisc()
        {
            // Arrange
            CreateFile(Path.Combine("movies", "film.mkv"), sizeInBytes: 100);
            CreateFile(Path.Combine("movies", "second.mkv"), sizeInBytes: 101);
            CreateFile(Path.Combine("music", "song.mp3"), sizeInBytes: 102);
            _ = await IndexAsync();
            CreateFile(Path.Combine("movies", "arrival.mkv"), sizeInBytes: 103);
            var before = _logs.Entries.Count;

            // Act
            _ = await IndexAsync();

            // Assert
            var batches = _logs.Entries.Skip(before)
                .Where(static entry => entry.Category == typeof(LibraryIndexer).FullName
                    && entry.EventId.Id == ScanBatchDescribedEventId)
                .Select(static entry => entry.Message)
                .ToArray();

            batches.Should().Equal(
                ["Scan batch of 4 path(s): 3 already indexed, 1 read from disc"],
                "because only the one arrival is unknown to the index, so only it needs its size and dates");
            (await Files().CountAsync(CancellationToken.None)).Should().Be(4,
                "because the arrival is still inserted, described from disc as before");
        }

        /// <summary>
        /// Several files gone from one folder cost one listing of it, not one per file.
        /// </summary>
        [Test]
        public async Task IndexAsync_WhenSeveralFilesOfOneFolderGo_ListsThatFolderOnce()
        {
            // Arrange
            var gone = new List<string>();

            for (var index = 0; index < 5; index++)
            {
                gone.Add(CreateFile(Path.Combine("photos", $"shot{index}.jpg"), sizeInBytes: 100 + index));
            }

            CreateFile(Path.Combine("photos", "kept.jpg"), sizeInBytes: 200);
            _ = await IndexAsync();

            foreach (var path in gone)
            {
                File.Delete(path);
            }

            var before = _logs.Entries.Count;

            // Act
            _ = await IndexAsync();

            // Assert
            var listings = _logs.Entries.Skip(before)
                .Count(static entry => entry.Category == typeof(LibraryIndexer).FullName
                    && entry.EventId.Id == FolderListedForAbsenceEventId);

            listings.Should().Be(1, "because the folder's names are read once and every missing file asks that list");
            (await Files().CountAsync(CancellationToken.None)).Should().Be(1,
                "because the five files are definitely gone from a folder that answered, and the survivor stays");
        }

        [Test]
        public async Task IndexAsync_LinksEverySubdirectoryToItsParent()
        {
            // Arrange
            CreateFile(Path.Combine("a", "b", "c", "film.mkv"), sizeInBytes: 100);

            // Act
            _ = await IndexAsync();

            // Assert
            var root = (await Directories().GetSourceRootsAsync(cancellationToken: CancellationToken.None)).Single();
            var children = await Directories().GetChildrenPageAsync(
                parentPublicId: root.PublicId,
                skip: 0,
                take: int.MaxValue,
                sortByDate: false,
                descending: false,
                cancellationToken: CancellationToken.None);

            children.Should().ContainSingle(d => d.Name == "a",
                "because directories are inserted shallowest first so a child can resolve its parent");
        }

        [Test]
        public async Task IndexAsync_WhenAFileIsDeleted_RemovesItFromTheIndex()
        {
            // Arrange
            var path = CreateFile("film.mkv", sizeInBytes: 100);
            CreateFile("keep.mkv", sizeInBytes: 100);
            _ = await IndexAsync();

            File.Delete(path);

            // Act
            var result = await IndexAsync();

            // Assert
            result.FilesRemoved.Should().Be(1, "because a file that no longer exists must leave the index");
            result.TotalFiles.Should().Be(1, "because the remaining file is untouched");
        }

        /// <summary>
        /// A deleted file takes its preview image with it.
        /// </summary>
        /// <remarks>
        /// <b>Reported by a customer.</b> Previews live beside the media in a folder scanning is
        /// configured to skip, so nothing ever looks at one again: the row cascaded away and the image
        /// stayed on the disc for good. The move path already cleaned up after itself; the delete path
        /// did not.
        /// </remarks>
        [Test]
        public async Task IndexAsync_WhenAFileIsDeleted_DeletesThePreviewImageBesideIt()
        {
            // Arrange
            var doomed = CreateFile("film.mkv", sizeInBytes: 100);
            CreateFile("keep.mkv", sizeInBytes: 100);
            _ = await IndexAsync();

            var doomedPreview = await CreatePreviewForAsync(doomed);
            var keptPreview = await CreatePreviewForAsync(Path.Combine(_mediaRoot, "keep.mkv"));

            File.Delete(doomed);

            // Act
            _ = await IndexAsync();

            // Assert
            File.Exists(doomedPreview).Should().BeFalse(
                "because the media it was made from is gone, and nothing else would ever find it again");
            File.Exists(keptPreview).Should().BeTrue(
                "because the file it belongs to is still indexed");
        }

        /// <remarks>
        /// The preview is housekeeping, and housekeeping must never cost the pass. A locked or
        /// read-only image would otherwise abort reconciliation with rows already deleted.
        /// </remarks>
        [Test]
        public async Task IndexAsync_WhenThePreviewImageCannotBeDeleted_StillRemovesTheRow()
        {
            // Arrange
            var doomed = CreateFile("film.mkv", sizeInBytes: 100);
            _ = await IndexAsync();

            var preview = await CreatePreviewForAsync(doomed);

            File.Delete(doomed);

            // Two mechanisms, because they are genuinely different operating systems. A held handle blocks
            // File.Delete on Windows; POSIX unlink ignores open handles entirely, so on Linux - the
            // production target, and where the container runs the suite - only a directory the process
            // cannot write to makes the delete fail. Without this the catch branch had no Linux coverage
            // and the test passed for the wrong reason.
            var previewFolder = Path.GetDirectoryName(preview)!;
            FileStream? held = null;

            if (OperatingSystem.IsWindows())
            {
                held = new FileStream(preview, FileMode.Open, FileAccess.Read, FileShare.Read);
            }
            else
            {
                File.SetUnixFileMode(
                    previewFolder,
                    UnixFileMode.UserRead | UnixFileMode.UserExecute);
            }

            try
            {
                // Act
                var result = await IndexAsync();

                // Assert
                result.FilesRemoved.Should().Be(1,
                    "because a preview that cannot be deleted is a tidiness problem, not a reason to keep the row");
                File.Exists(preview).Should().BeTrue(
                    "because the delete must have failed for the catch branch to be what this test covers");
            }
            finally
            {
                held?.Dispose();

                if (!OperatingSystem.IsWindows())
                {
                    File.SetUnixFileMode(
                        previewFolder,
                        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                }
            }
        }

        /// <remarks>
        /// <b>Reported by a customer.</b> Moving <c>Music\Suno_com\Burn It Up.mp3</c> into an
        /// <c>Eng</c> sub-folder produced a second row rather than following the file. Identity is the
        /// full path, so the arrival was an insert and the departure a delete, and everything hanging off
        /// the row - its identifier, and therefore its DLNA ObjectID and every renderer bookmark, plus its
        /// extracted metadata and the date it entered the library - went with the deleted half.
        /// </remarks>
        [Test]
        public async Task IndexAsync_WhenAFileMoves_KeepsTheSameRowRatherThanAddingAnother()
        {
            // Arrange
            var original = CreateFile(Path.Combine("music", "Burn It Up.mp3"), sizeInBytes: 100);
            _ = await IndexAsync();

            var before = await Files().GetByPathAsync(original, CancellationToken.None);

            var moved = Path.Combine(_mediaRoot, "music", "eng", "Burn It Up.mp3");
            _ = Directory.CreateDirectory(Path.GetDirectoryName(moved)!);
            File.Move(original, moved);

            // Act
            var result = await IndexAsync();

            // Assert
            result.TotalFiles.Should().Be(1,
                "because a move is one file at a new path, not a new file plus a departed one");

            var after = await Files().GetByPathAsync(moved, CancellationToken.None);

            after.Should().NotBeNull("because the row must follow the file to its new path");
            after!.PublicId.Should().Be(before!.PublicId,
                "because the identifier is the DLNA ObjectID and the admin URL - a move must not break either");
            after.CreatedUtc.Should().Be(before.CreatedUtc,
                "because the file entered the library when it was first indexed, not when it was moved");

            var atOldPath = await Files().GetByPathAsync(original, CancellationToken.None);
            atOldPath.Should().BeNull("because nothing is left behind at the path the file came from");
        }

        /// <summary>
        /// The new source folder has no row yet, so its files are a first fill - and the moved one must
        /// still be recognised as the row that vanished from the first folder.
        /// </summary>
        [Test]
        public async Task IndexAsync_WhenAFileMovesIntoANewlyAddedSourceFolder_KeepsTheSameRow()
        {
            // Arrange
            var original = CreateFile(Path.Combine("music", "Burn It Up.mp3"), sizeInBytes: 100);
            _ = CreateFile(Path.Combine("music", "Stays.mp3"), sizeInBytes: 200);
            _ = await IndexAsync();

            var before = await Files().GetByPathAsync(original, CancellationToken.None);
            var secondRoot = CreateExtraSourceFolder(prefix: "dlna-index-2nd-");
            var moved = Path.Combine(secondRoot, "Burn It Up.mp3");
            File.Move(original, moved);

            var options = CreateOptions();
            options.Library.SourceFolders = [_mediaRoot, secondRoot];

            // Act
            var result = await IndexAsync(options: options);

            // Assert
            result.TotalFiles.Should().Be(2,
                "because a move into a new source folder is one file at a new path, not a new file");

            var after = await Files().GetByPathAsync(moved, CancellationToken.None);

            after.Should().NotBeNull("because the row must follow the file into the new source folder");
            after!.PublicId.Should().Be(before!.PublicId,
                "because a source folder's first fill can still be where a vanished file went");
            (await Files().GetByPathAsync(original, CancellationToken.None)).Should().BeNull(
                "because nothing is left behind at the path the file came from");
        }

        /// <summary>
        /// The old source folder leaves the configuration and its file arrives under the one replacing it:
        /// the vanished row is outside every source folder, and its new path is a first fill.
        /// </summary>
        [Test]
        public async Task IndexAsync_WhenTheOnlySourceFolderIsReplacedAndTheFileMovesAcross_KeepsTheSameRow()
        {
            // Arrange
            var original = CreateFile(Path.Combine("music", "Burn It Up.mp3"), sizeInBytes: 100);
            _ = await IndexAsync();

            var before = await Files().GetByPathAsync(original, CancellationToken.None);
            var replacement = CreateExtraSourceFolder(prefix: "dlna-index-new-");
            var moved = Path.Combine(replacement, "Burn It Up.mp3");
            File.Move(original, moved);

            var options = CreateOptions();
            options.Library.SourceFolders = [replacement];

            // Act
            var result = await IndexAsync(options: options);

            // Assert
            result.TotalFiles.Should().Be(1,
                "because the file crossed to the new source folder, it did not arrive as a second one");

            var after = await Files().GetByPathAsync(moved, CancellationToken.None);

            after.Should().NotBeNull("because the row must follow the file into the replacing source folder");
            after!.PublicId.Should().Be(before!.PublicId,
                "because replacing the source folder must not hand every television a new ObjectID");
            (await Files().GetByPathAsync(original, CancellationToken.None)).Should().BeNull(
                "because nothing is left behind under the source folder that was taken out");
            (await Directories().GetByPathAsync(Path.Combine(_mediaRoot, "music"), CancellationToken.None))
                .Should().BeNull("because the folder the file left is no longer under any source folder");
        }

        [Test]
        public async Task IndexAsync_WhenAFileIsRenamedInPlace_KeepsTheSameRow()
        {
            // Arrange
            var original = CreateFile(Path.Combine("music", "track01.mp3"), sizeInBytes: 100);
            _ = await IndexAsync();

            var before = await Files().GetByPathAsync(original, CancellationToken.None);

            var renamed = Path.Combine(_mediaRoot, "music", "Burn It Up.mp3");
            File.Move(original, renamed);

            // Act
            var result = await IndexAsync();

            // Assert
            result.TotalFiles.Should().Be(1, "because renaming a file does not add one");

            var after = await Files().GetByPathAsync(renamed, CancellationToken.None);

            after.Should().NotBeNull("because the row follows the new name");
            after!.PublicId.Should().Be(before!.PublicId,
                "because a rename inside one folder is the same file and must keep its identifier");
            after.FileName.Should().Be("Burn It Up.mp3", "because the indexed name follows the file");
            after.Title.Should().Be("Burn It Up", "because the title is derived from the new name");
        }

        /// <summary>
        /// Pins the invariant the Dashboard count and Search files rely on (ADR 0055): every indexed file's path is its
        /// folder's path, a separator and its name - after a first fill, a move into a new folder and a rename.
        /// </summary>
        [Test]
        public async Task IndexAsync_AfterAMoveAndARename_StoresEveryFileAsItsFolderPathAndItsName()
        {
            // Arrange
            _ = CreateFile("root.mkv", sizeInBytes: 100);
            var moving = CreateFile(Path.Combine("music", "moving.mp3"), sizeInBytes: 200);
            var renaming = CreateFile(Path.Combine("films", "a", "track01.mkv"), sizeInBytes: 300);
            _ = await IndexAsync();

            var moved = Path.Combine(_mediaRoot, "music", "eng", "moving.mp3");
            _ = Directory.CreateDirectory(Path.GetDirectoryName(moved)!);
            File.Move(moving, moved);
            File.Move(renaming, Path.Combine(_mediaRoot, "films", "a", "Renamed.mkv"));

            // Act
            _ = await IndexAsync();

            // Assert
            using var scope = _provider.CreateScope();
            var rows = await scope.ServiceProvider.GetRequiredService<DlnaDbContext>().Files
                .Select(static f => new { f.FullPath, f.FileName, FolderPath = f.Directory != null ? f.Directory.FullPath : null })
                .TagWith("test")
                .ToListAsync(CancellationToken.None);

            rows.Select(static r => r.FileName).Should().BeEquivalentTo(["root.mkv", "moving.mp3", "Renamed.mkv"],
                "because the move and the rename each keep their one row");
            rows.Should().OnlyContain(static r => r.FullPath == r.FolderPath + Path.DirectorySeparatorChar + r.FileName,
                "because hiding per folder hides the same files as the path test only while this holds for every row");
        }

        /// <remarks>
        /// The guard on the pairing above. A content stamp is size and modification time, not a hash, so
        /// two byte-identical files share one - and without requiring the destination to be a path this
        /// pass actually inserted, deleting one copy renames the deleted row onto the surviving copy
        /// and takes that untouched file's own row away with it.
        /// </remarks>
        [Test]
        public async Task IndexAsync_WhenOneOfTwoIdenticalFilesIsDeleted_LeavesTheOtherRowAlone()
        {
            // Arrange
            var first = CreateFile(Path.Combine("music", "copy one.mp3"), sizeInBytes: 100);
            var second = CreateFile(Path.Combine("music", "copy two.mp3"), sizeInBytes: 100);
            SetDates(first, new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc));
            SetDates(second, new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc));
            _ = await IndexAsync();

            var survivorBefore = await Files().GetByPathAsync(second, CancellationToken.None);

            File.Delete(first);

            // Act
            var result = await IndexAsync();

            // Assert
            result.FilesRemoved.Should().Be(1,
                "because the deleted copy is a deletion, however exactly its stamp matches the survivor");

            var survivorAfter = await Files().GetByPathAsync(second, CancellationToken.None);

            survivorAfter.Should().NotBeNull("because the surviving file was never touched");
            survivorAfter!.PublicId.Should().Be(survivorBefore!.PublicId,
                "because a file nobody moved must keep its identifier");
        }

        [Test]
        public async Task IndexAsync_WhenAFileChanges_ReStampsItForReprocessing()
        {
            // Arrange
            var path = CreateFile("film.mkv", sizeInBytes: 100);
            _ = await IndexAsync();

            var before = await Files().GetByPathAsync(path, CancellationToken.None);

            File.WriteAllBytes(path, new byte[500]);
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(5));

            // Act
            var result = await IndexAsync();

            // Assert
            result.FilesUpdated.Should().Be(1, "because the file's size and timestamp both moved");

            var after = await Files().GetByPathAsync(path, CancellationToken.None);
            after!.ContentStamp.Should().NotBe(before!.ContentStamp,
                "because the stamp is derived from size and modification time");
            after.SizeInBytes.Should().Be(500, "because the indexed size follows the file");
            after.MetadataStamp.Should().BeNull(
                "because clearing the stamp is what re-queues the file for metadata and thumbnail work");
        }

        [Test]
        public async Task IndexAsync_WhenADirectoryIsDeleted_RemovesItAndItsFiles()
        {
            // Arrange
            CreateFile(Path.Combine("gone", "film.mkv"), sizeInBytes: 100);
            CreateFile("keep.mkv", sizeInBytes: 100);
            _ = await IndexAsync();

            Directory.Delete(Path.Combine(_mediaRoot, "gone"), recursive: true);

            // Act
            var result = await IndexAsync();

            // Assert
            result.DirectoriesRemoved.Should().Be(1, "because the folder no longer exists");
            result.TotalFiles.Should().Be(1,
                "because deleting a directory takes its files with it by cascade");
        }

        [Test]
        public async Task IndexAsync_IgnoresExcludedFolders()
        {
            // Arrange
            CreateFile(Path.Combine("@Recycle", "deleted.mkv"), sizeInBytes: 100);
            CreateFile("keep.mkv", sizeInBytes: 100);

            // Act
            var result = await IndexAsync();

            // Assert
            result.TotalFiles.Should().Be(1, "because files under an excluded folder are not media");
        }

        /// <summary>
        /// Configuring a folder and one of its subfolders is an easy mistake, and it makes every file
        /// under the subfolder appear twice in one pass - which fails the unique index on the path.
        /// </summary>
        [Test]
        public async Task IndexAsync_WithOverlappingSourceFolders_IndexesEachFileOnce()
        {
            // Arrange
            CreateFile(Path.Combine("movies", "film.mkv"), sizeInBytes: 100);

            var options = CreateOptions();
            options.Library.SourceFolders = [_mediaRoot, Path.Combine(_mediaRoot, "movies"), _mediaRoot];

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
            _ = services.AddSingleton<IOptionsMonitor<DlnaOptions>>(new StaticOptionsMonitor<DlnaOptions>(options));

            await using var provider = services.BuildServiceProvider();
            using var scope = provider.CreateScope();

            // Act
            var result = await scope.ServiceProvider.GetRequiredService<ILibraryIndexer>()
                .IndexAsync(CancellationToken.None);

            // Assert
            result.TotalFiles.Should().Be(1,
                "because a nested source folder must not cause the same file to be indexed twice");
        }

        /// <summary>
        /// Narrowing the source folders to two subfolders of the old one must move the library down to
        /// them, and must not take the files with the old root when it goes.
        /// </summary>
        /// <remarks>
        /// The regression this exists for: both new roots were already indexed as children, so nothing on
        /// the insert path reconsidered them, and the old parent still existed on disc so nothing removed
        /// it. The library kept showing the old folder and a restart made no difference.
        /// </remarks>
        [Test]
        public async Task IndexAsync_WhenSourceFoldersNarrowToSubfolders_MovesTheRootsDownAndKeepsTheirFiles()
        {
            // Arrange
            CreateFile(Path.Combine("Anime", "episode.mkv"), sizeInBytes: 100);
            CreateFile(Path.Combine("Screenshots", "shot.jpg"), sizeInBytes: 50);
            CreateFile(Path.Combine("Private", "secret.mkv"), sizeInBytes: 70);

            var options = CreateOptions();
            var monitor = new StaticOptionsMonitor<DlnaOptions>(options);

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
            _ = services.AddSingleton<IOptionsMonitor<DlnaOptions>>(monitor);

            await using var provider = services.BuildServiceProvider();

            using (var first = provider.CreateScope())
            {
                _ = await first.ServiceProvider.GetRequiredService<ILibraryIndexer>()
                    .IndexAsync(CancellationToken.None);
            }

            // Act - the operator narrows the library to two of its subfolders.
            options.Library.SourceFolders =
            [
                Path.Combine(_mediaRoot, "Anime"),
                Path.Combine(_mediaRoot, "Screenshots"),
            ];

            using var scope = provider.CreateScope();
            _ = await scope.ServiceProvider.GetRequiredService<ILibraryIndexer>()
                .IndexAsync(CancellationToken.None);

            // Assert
            var directories = scope.ServiceProvider.GetRequiredService<IMediaDirectoryRepository>();
            var roots = await directories.GetSourceRootsAsync(cancellationToken: CancellationToken.None);

            roots.Select(static d => d.Name).Should().BeEquivalentTo(["Anime", "Screenshots"],
                "because the configured folders are the library's top level, whether or not they were "
                + "already indexed as children of the folder they replaced");

            roots.Should().OnlyContain(d => d.ParentDirectoryPublicId == null,
                "because a source root has nothing above it, and leaving the old parent attached is what "
                + "would let a cascade delete take these folders with it");

            var files = scope.ServiceProvider.GetRequiredService<IMediaFileRepository>();
            var remaining = await files.SearchAsync(new MediaFileSearchRequest(), CancellationToken.None);

            remaining.Select(static f => f.FileName).Should().BeEquivalentTo(["episode.mkv", "shot.jpg"],
                "because the files under the new roots survive and the ones outside them stop being served");
        }

        /// <summary>
        /// The nesting rule has to hold at any depth, not just for an immediate child.
        /// </summary>
        [Test]
        public async Task IndexAsync_WithADeeplyNestedSourceFolder_KeepsOnlyTheOutermostAsTheRoot()
        {
            // Arrange
            CreateFile(Path.Combine("movies", "2024", "film.mkv"), sizeInBytes: 100);

            var options = CreateOptions();
            options.Library.SourceFolders = [_mediaRoot, Path.Combine(_mediaRoot, "movies", "2024")];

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
            _ = services.AddSingleton<IOptionsMonitor<DlnaOptions>>(new StaticOptionsMonitor<DlnaOptions>(options));

            await using var provider = services.BuildServiceProvider();
            using var scope = provider.CreateScope();

            // Act
            var result = await scope.ServiceProvider.GetRequiredService<ILibraryIndexer>()
                .IndexAsync(CancellationToken.None);

            // Assert
            result.TotalFiles.Should().Be(1,
                "because a source folder nested two levels down must not index its files a second time");

            var roots = await scope.ServiceProvider.GetRequiredService<IMediaDirectoryRepository>()
                .GetSourceRootsAsync(CancellationToken.None);

            roots.Should().ContainSingle("because the outer folder already covers the inner one")
                .Which.FullPath.Should().Be(_mediaRoot,
                    "because the library starts from the outermost configured folder");
        }

        /// <summary>
        /// A folder that has stopped holding media is removed, and the same set decides what is inserted,
        /// so it cannot come back on the next pass and be removed again.
        /// </summary>
        [Test]
        public async Task IndexAsync_WhenAFoldersLastFileIsDeleted_RemovesTheFolderAndStaysStable()
        {
            // Arrange
            var film = CreateFile(Path.Combine("movies", "action", "film.mkv"), sizeInBytes: 100);
            CreateFile("photo.jpg", sizeInBytes: 50);
            _ = await IndexAsync();

            File.Delete(film);

            // Act
            var afterDelete = await IndexAsync();
            var afterSecondPass = await IndexAsync();

            // Assert
            afterDelete.FilesRemoved.Should().Be(1, "because the film is no longer on disc");
            afterDelete.TotalDirectories.Should().Be(1,
                "because 'movies' and 'movies/action' now lead to nothing playable and only the source "
                + "root survives");
            afterSecondPass.DirectoriesRemoved.Should().Be(0,
                "because a folder pruned on one pass must not be re-inserted by the next - insertion and "
                + "removal read the same discovered set, which is what makes the pass idempotent");
        }

        /// <summary>
        /// Hiding a folder retires it without discarding its rows, so reconciliation must leave an
        /// excluded subtree alone even though the scanner never enumerates it.
        /// </summary>
        /// <remarks>
        /// Without the exemption, adding a name to <c>ExcludeFolders</c> would delete that subtree's
        /// metadata and thumbnails, and un-hiding it later would cost a full re-read of every file.
        /// </remarks>
        [Test]
        public async Task IndexAsync_LeavesAnExcludedFoldersRowsInPlace()
        {
            // Arrange - indexed while it is still included, then hidden.
            CreateFile(Path.Combine("Personal", "episode.mkv"), sizeInBytes: 100);
            CreateFile(Path.Combine("movies", "film.mkv"), sizeInBytes: 100);

            var options = CreateOptions();
            var monitor = new MutableOptionsMonitor<DlnaOptions>(options);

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
            _ = services.AddSingleton<IOptionsMonitor<DlnaOptions>>(monitor);

            await using var provider = services.BuildServiceProvider();

            using (var first = provider.CreateScope())
            {
                _ = await first.ServiceProvider.GetRequiredService<ILibraryIndexer>()
                    .IndexAsync(CancellationToken.None);
            }

            // Act
            options.Library.ExcludeFolders = ["@Recycle", "Personal"];

            using var scope = provider.CreateScope();
            _ = await scope.ServiceProvider.GetRequiredService<ILibraryIndexer>()
                .IndexAsync(CancellationToken.None);

            // Assert
            var directories = scope.ServiceProvider.GetRequiredService<IMediaDirectoryRepository>();
            var hidden = await directories.GetByPathAsync(
                Path.Combine(_mediaRoot, "Personal"),
                CancellationToken.None);

            hidden.Should().NotBeNull(
                "because exclusion hides a folder on read and is explicitly not a delete - the rows have "
                + "to survive for un-hiding to be free");
        }

        /// <summary>
        /// Hiding the only folder in a branch that holds media leaves its parent holding nothing
        /// discovered - and pruning that parent would cascade into the folder that was merely hidden.
        /// </summary>
        /// <remarks>
        /// Found by running the server rather than by reading: excluding <c>Private</c> left
        /// <c>Films/Private</c> exempt and correctly kept, then <c>Films</c> was pruned as leading to no
        /// media and took the exempt folder and its file with it - so the exemption held for one pass and
        /// then undid itself. Pruning leaves only is what closes that: the exempt folder is never removed,
        /// so its parent never becomes a leaf.
        /// </remarks>
        [Test]
        public async Task IndexAsync_WhenOnlyAnExcludedChildHoldsMedia_KeepsBothItAndItsParent()
        {
            // Arrange
            CreateFile(Path.Combine("Films", "Private", "hidden.mkv"), sizeInBytes: 100);
            CreateFile(Path.Combine("movies", "film.mkv"), sizeInBytes: 100);

            var options = CreateOptions();
            var monitor = new MutableOptionsMonitor<DlnaOptions>(options);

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
            _ = services.AddSingleton<IOptionsMonitor<DlnaOptions>>(monitor);

            await using var provider = services.BuildServiceProvider();

            using (var first = provider.CreateScope())
            {
                _ = await first.ServiceProvider.GetRequiredService<ILibraryIndexer>()
                    .IndexAsync(CancellationToken.None);
            }

            // Act - the operator retires the one folder that branch's media sits in.
            options.Library.ExcludeFolders = ["@Recycle", "Private"];

            using var scope = provider.CreateScope();
            _ = await scope.ServiceProvider.GetRequiredService<ILibraryIndexer>()
                .IndexAsync(CancellationToken.None);

            // Assert
            var directories = scope.ServiceProvider.GetRequiredService<IMediaDirectoryRepository>();

            var excluded = await directories.GetByPathAsync(
                Path.Combine(_mediaRoot, "Films", "Private"),
                CancellationToken.None);
            excluded.Should().NotBeNull(
                "because hiding a folder is explicitly not a delete");

            var parent = await directories.GetByPathAsync(
                Path.Combine(_mediaRoot, "Films"),
                CancellationToken.None);
            parent.Should().NotBeNull(
                "because deleting the parent cascades into the child, so the exemption only holds if the "
                + "parent survives too - it is hidden from listings instead, by having no visible media");

            var files = scope.ServiceProvider.GetRequiredService<IMediaFileRepository>();
            var hidden = await files.GetByPathAsync(
                Path.Combine(_mediaRoot, "Films", "Private", "hidden.mkv"),
                CancellationToken.None);
            hidden.Should().NotBeNull(
                "because its metadata and thumbnail are what un-hiding the folder is supposed to get back "
                + "for free");

            // And the point of keeping them: neither is listed.
            var visible = await directories.GetChildrenPageAsync(
                parentPublicId: (await directories.GetByPathAsync(_mediaRoot, CancellationToken.None))!.PublicId,
                skip: 0,
                take: int.MaxValue,
                sortByDate: false,
                descending: false,
                cancellationToken: CancellationToken.None);
            visible.Select(static d => d.Name).Should().Equal(["movies"],
                "because Films now leads to nothing a renderer would be shown");
        }

        /// <summary>
        /// Deletion must not inherit the read-time exclusion: a file removed from disc leaves the index
        /// even when the folder it sat in is hidden, or the row is stranded for good.
        /// </summary>
        [Test]
        public async Task IndexAsync_WhenAHiddenFolderesFileIsDeleted_StillRemovesItsRow()
        {
            // Arrange - @Recycle is excluded by CreateOptions, so the row can only get there by having
            // been indexed before the exclusion, which is what the direct insert stands in for.
            var files = Files();
            var stored = await files.AddRangeAsync(
                files:
                [
                    new MediaFileCreateDto
                    {
                        FullPath = Path.Combine(_mediaRoot, "@Recycle", "gone.mkv"),
                        FileName = "gone.mkv",
                        Title = "gone",
                        Extension = ".mkv",
                        Mime = DlnaMime.VideoXMatroska,
                        UpnpClass = DlnaItemClass.VideoItem,
                        SizeInBytes = 100,
                        FileCreatedUtc = DateTime.UtcNow,
                        FileModifiedUtc = DateTime.UtcNow,
                        ContentStamp = "100:1",
                    },
                ],
                cancellationToken: CancellationToken.None);
            CreateFile(Path.Combine("movies", "film.mkv"), sizeInBytes: 100);

            // Act
            var result = await IndexAsync();

            // Assert
            result.FilesRemoved.Should().Be(1,
                "because the file is not on disc, and hiding its folder must not stop the row going with "
                + "it - filtering the indexer's own reads would strand it permanently");

            var gone = await Files().GetByPublicIdAsync(stored[0].PublicId, CancellationToken.None);
            gone.Should().BeNull("because the row was deleted, not merely hidden");
        }

        private async Task<LibraryIndexResult> IndexAsync()
        {
            using var scope = _provider.CreateScope();

            return await scope.ServiceProvider.GetRequiredService<ILibraryIndexer>()
                .IndexAsync(CancellationToken.None);
        }

        /// <summary>
        /// One pass against a different configuration, over the same database and media root.
        /// </summary>
        /// <remarks>
        /// Its own provider rather than a mutable monitor on the fixture's, matching what the other
        /// configuration-varying tests in this file already do - the fixture's monitor is static and
        /// several tests depend on that.
        /// </remarks>
        private Task<LibraryIndexResult> IndexAsync(DlnaOptions options)
        {
            return IndexAsync(options, new SourceFolderChecker());
        }

        /// <summary>
        /// One pass against a substituted source-folder checker, over the fixture's own configuration.
        /// </summary>
        private Task<LibraryIndexResult> IndexWithCheckerAsync(ISourceFolderChecker checker)
        {
            return IndexAsync(CreateOptions(), checker);
        }

        /// <remarks>
        /// The provider both overloads above are built on. The checker is a parameter because the
        /// unusable-folder guard is only reachable through one that reports a folder unusable, and
        /// <see cref="SourceFolderChecker"/> is stateless, so an instance passed in and one the container
        /// creates are indistinguishable. The removal override and the log recorder are the fixture's, so a
        /// test arms and reads them the same way whichever helper runs its passes.
        /// </remarks>
        private async Task<LibraryIndexResult> IndexAsync(DlnaOptions options, ISourceFolderChecker checker)
        {
            var services = new ServiceCollection();

            _ = services.AddLogging(builder => builder.AddProvider(_logs).SetMinimumLevel(LogLevel.Trace));
            _ = services.AddSingleton(TimeProvider.System);
            _ = services.AddSingleton<ITemporaryFolderVisibility, TemporaryFolderVisibility>();
            _ = services.AddGuardedDlnaPersistence($"Data Source={_databasePath}");
            _ = services.AddDlnaMedia();
            _ = services.AddScoped<ILibraryIndexer, LibraryIndexer>();
            _ = services.AddSingleton<ILibraryChangeSignal, LibraryChangeSignal>();
            _ = services.AddSingleton(checker);
            _ = services.AddSingleton<IServedFileCache, NoOpServedFileCache>();
            _ = services.AddSingleton<ILibraryIndexLock, LibraryIndexLock>();
            _ = services.AddSingleton<IDeletionBreakerOverride>(_deletionOverride);
            _ = services.AddSingleton<IOptionsMonitor<DlnaOptions>>(
                new StaticOptionsMonitor<DlnaOptions>(options));

            await using var provider = services.BuildServiceProvider();
            using var scope = provider.CreateScope();

            return await scope.ServiceProvider.GetRequiredService<ILibraryIndexer>()
                .IndexAsync(CancellationToken.None);
        }

        [Test]
        public async Task IndexAsync_LinksSubtitlesBesideTheVideoAndOneFolderDown()
        {
            // Arrange
            var film = CreateFile(Path.Combine("movies", "film.mkv"), sizeInBytes: 100);
            CreateFile(Path.Combine("movies", "film.en.srt"), sizeInBytes: 10);
            CreateFile(Path.Combine("movies", "Subs", "film.cz.srt"), sizeInBytes: 10);
            CreateFile(Path.Combine("movies", "other.srt"), sizeInBytes: 10);

            // Act
            var result = await IndexAsync();
            var links = await SubtitlesOfAsync(film);

            // Assert
            result.TotalFiles.Should().Be(1, "because a subtitle file is never a library item of its own");
            links.Select(static l => (l.RelativePath, l.Language)).Should().BeEquivalentTo(
                [("Subs/film.cz.srt", "cz"), ("film.en.srt", "en")],
                "because a subtitle named like the film links to it from its folder or the one below, and "
                + "other.srt names no media at all");
        }

        [Test]
        public async Task IndexAsync_ForASubtitleAddedLater_LinksIt()
        {
            // Arrange
            var film = CreateFile(Path.Combine("movies", "film.mkv"), sizeInBytes: 100);
            _ = await IndexAsync();
            CreateFile(Path.Combine("movies", "film.srt"), sizeInBytes: 10);

            // Act
            _ = await IndexAsync();
            var links = await SubtitlesOfAsync(film);

            // Assert
            links.Should().ContainSingle("because a subtitle uploaded after its video is linked by the next scan")
                .Which.RelativePath.Should().Be("film.srt", "because it sits beside the film");
        }

        [Test]
        public async Task IndexAsync_AfterASubtitleTypeIsTakenOffTheList_UnlinksItsFilesAndLinksANewType()
        {
            // Arrange
            var film = CreateFile(Path.Combine("movies", "film.mkv"), sizeInBytes: 100);
            CreateFile(Path.Combine("movies", "film.srt"), sizeInBytes: 10);
            CreateFile(Path.Combine("movies", "film.en.txt"), sizeInBytes: 10);
            _ = await IndexAsync();
            var options = CreateOptions();
            _ = options.Library.SubtitleFileExtensions.Remove(".srt");
            options.Library.SubtitleFileExtensions[".txt"] = DlnaMedia.Video;

            // Act
            _ = await IndexAsync(options);
            var links = await SubtitlesOfAsync(film);

            // Assert
            links.Should().ContainSingle("because the next scan follows the edited list, and film.srt is still on disc")
                .Which.RelativePath.Should().Be("film.en.txt", "because .txt was added and .srt taken off the list");
        }

        [Test]
        public async Task IndexAsync_AfterTheOperatorRemovedAnAutomaticLink_DoesNotAddItBack()
        {
            // Arrange
            var film = CreateFile(Path.Combine("movies", "film.mkv"), sizeInBytes: 100);
            CreateFile(Path.Combine("movies", "film.srt"), sizeInBytes: 10);
            _ = await IndexAsync();
            await Subtitles().RemoveAsync((await SubtitlesOfAsync(film))[0].PublicId, CancellationToken.None);

            // Act
            _ = await IndexAsync();

            // Assert
            (await SubtitlesOfAsync(film)).Should().BeEmpty("because a link the operator removed must stay removed");
        }

        [Test]
        public async Task IndexAsync_ForAFileWithAManualLink_AddsNoAutomaticOnes()
        {
            // Arrange
            var film = CreateFile(Path.Combine("movies", "film.mkv"), sizeInBytes: 100);
            CreateFile(Path.Combine("movies", "film.srt"), sizeInBytes: 10);
            CreateFile(Path.Combine("movies", "chosen.srt"), sizeInBytes: 10);
            _ = await IndexAsync();
            var filmId = (await Files().GetByPathAsync(film, CancellationToken.None))!.PublicId;

            // Act
            _ = await Subtitles().AddManualAsync(filmId, "chosen.srt", language: "de", CancellationToken.None);
            _ = await IndexAsync();

            // Assert
            (await SubtitlesOfAsync(film)).Select(static l => l.RelativePath).Should().Equal(["chosen.srt"],
                "because a subtitle linked by hand replaces every automatic match for that file");
        }

        [Test]
        public async Task IndexAsync_WhenTheSubtitleIsDeleted_DropsTheLink()
        {
            // Arrange
            var film = CreateFile(Path.Combine("movies", "film.mkv"), sizeInBytes: 100);
            var subtitle = CreateFile(Path.Combine("movies", "film.srt"), sizeInBytes: 10);
            _ = await IndexAsync();
            File.Delete(subtitle);

            // Act
            var result = await IndexAsync();

            // Assert
            result.TotalFiles.Should().Be(1, "because the film itself is still there");
            (await SubtitlesOfAsync(film)).Should().BeEmpty("because the subtitle file is gone");
        }

        [Test]
        public async Task IndexAsync_WhenTheSourceFolderIsUnreachable_KeepsEveryLink()
        {
            // Arrange
            var film = CreateFile(Path.Combine("movies", "film.mkv"), sizeInBytes: 100);
            CreateFile(Path.Combine("movies", "film.srt"), sizeInBytes: 10);
            _ = await IndexAsync();

            var options = CreateOptions();
            options.Library.SourceFolders = [Path.Combine(_mediaRoot, "does-not-exist")];

            // Act
            _ = await IndexAsync(options, new SourceFolderChecker());

            // Assert
            (await SubtitlesOfAsync(film)).Should().ContainSingle(
                "because an unreadable volume must not look like every subtitle deleted");
        }

        private ISubtitleRepository Subtitles()
        {
            return _provider.CreateScope().ServiceProvider.GetRequiredService<ISubtitleRepository>();
        }

        private async Task<IReadOnlyList<SubtitleFileDto>> SubtitlesOfAsync(string mediaPath)
        {
            var file = await Files().GetByPathAsync(mediaPath, CancellationToken.None);
            var links = await Subtitles().GetForFilesAsync([file!.PublicId], CancellationToken.None);

            return links.TryGetValue(file.PublicId, out var found)
                ? found
                : [];
        }

        private IMediaDirectoryRepository Directories()
        {
            return _provider.CreateScope().ServiceProvider.GetRequiredService<IMediaDirectoryRepository>();
        }

        private IMediaFileRepository Files()
        {
            return _provider.CreateScope().ServiceProvider.GetRequiredService<IMediaFileRepository>();
        }

        /// <summary>
        /// An unreachable source folder must not empty the index.
        /// </summary>
        /// <remarks>
        /// Both reconcile passes delete every indexed row whose file is not on disc, cascading through
        /// streams and thumbnails. A NAS volume that is spinning up, an unmounted share or a mistyped
        /// path fails every one of those checks at once, so without the guard one transient condition
        /// destroys the whole library index and forces a full re-ffprobe.
        /// </remarks>
        [Test]
        public async Task IndexAsync_WhenASourceFolderIsUnreachable_RemovesNothing()
        {
            // Arrange
            CreateFile(Path.Combine("movies", "film.mkv"), sizeInBytes: 100);
            _ = await IndexAsync();

            var options = CreateOptions();
            options.Library.SourceFolders = [Path.Combine(_mediaRoot, "does-not-exist")];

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
            _ = services.AddSingleton<IOptionsMonitor<DlnaOptions>>(new StaticOptionsMonitor<DlnaOptions>(options));

            await using var provider = services.BuildServiceProvider();
            using var scope = provider.CreateScope();

            // Act
            var result = await scope.ServiceProvider.GetRequiredService<ILibraryIndexer>()
                .IndexAsync(CancellationToken.None);

            // Assert
            result.FilesRemoved.Should().Be(0,
                "because reconciliation must not run while a source folder cannot be read");
            result.DirectoriesRemoved.Should().Be(0,
                "because reconciliation must not run while a source folder cannot be read");
            result.TotalFiles.Should().Be(1,
                "because the already-indexed file must survive a pass over an unreachable folder");
        }

        /// <summary>
        /// The case the gate above missed for as long as it existed. A QNAP volume that fails to mount
        /// leaves its mountpoint behind as an existing, readable, EMPTY directory - so the checker found
        /// nothing wrong, both reconcile passes ran, and every indexed row was deleted. The sibling test
        /// covers a path that does not exist, which is the one shape the original check did catch.
        /// </summary>
        [Test]
        public async Task IndexAsync_WhenASourceFolderIsPresentButEmpty_RemovesNothing()
        {
            // Arrange
            CreateFile(Path.Combine("movies", "film.mkv"), sizeInBytes: 100);
            _ = await IndexAsync();

            // The mountpoint is still there and still readable; only its contents are gone.
            Directory.Delete(Path.Combine(_mediaRoot, "movies"), recursive: true);

            // Act
            var result = await IndexAsync();

            // Assert
            result.FilesRemoved.Should().Be(0,
                "because a source folder that is readable but empty is what an unmounted share looks "
                + "like, and reconciling against it deletes the whole index");
            result.DirectoriesRemoved.Should().Be(0,
                "because the same gate has to stop the directory pass, which cascades into files");
            result.TotalFiles.Should().Be(1,
                "because the indexed row must survive until the share is genuinely readable again");
        }

        /// <summary>
        /// The first fill of an empty index takes each row's indexed date from the filesystem.
        /// </summary>
        /// <remarks>
        /// <b>Reported by a customer</b> after recreating the database. Recently added orders by the
        /// row's own indexing time, so a bulk fill gave all 25,504 rows one timestamp and the list
        /// degenerated into insertion order. Asserted through <c>GetRecentlyAddedAsync</c> as well as the
        /// column, because the ordering is the thing that was actually broken.
        /// </remarks>
        [Test]
        public async Task IndexAsync_OnAFirstFill_TakesTheIndexedDateFromTheFilesystem()
        {
            // Arrange
            var older = new DateTime(2021, 3, 4, 5, 6, 7, DateTimeKind.Utc);
            var newer = new DateTime(2023, 8, 9, 10, 11, 12, DateTimeKind.Utc);

            CreateFileDated(Path.Combine("movies", "old.mkv"), older);
            CreateFileDated(Path.Combine("movies", "new.mkv"), newer);

            // Act
            _ = await IndexAsync();

            // Assert
            var byPath = await ReadIndexedDatesAsync();

            byPath[Path.Combine(_mediaRoot, "movies", "old.mkv")].Should().BeCloseTo(older, TimeSpan.FromSeconds(2),
                "because on a first fill the file's own date is the only ordering information there is");
            byPath[Path.Combine(_mediaRoot, "movies", "new.mkv")].Should().BeCloseTo(newer, TimeSpan.FromSeconds(2),
                "because every row in the fill takes its own date, not one shared timestamp");

            using var scope = _provider.CreateScope();
            var files = scope.ServiceProvider.GetRequiredService<IMediaFileRepository>();
            var recent = await files.GetRecentlyAddedAsync(10, CancellationToken.None);

            recent.Select(static f => f.FileName).Should().Equal(["new.mkv", "old.mkv"],
                "because Recently added is the list the customer lost - newest first, by the file's date");
        }

        /// <summary>
        /// With <c>UseFileCreationDateTime</c> on, an implausible creation time falls back to the write
        /// time rather than reaching the sortable column.
        /// </summary>
        /// <remarks>
        /// The plausibility check was written for the first-fill column and never applied to this one,
        /// though this is the field <c>Browse</c>'s date sort orders by and the one the
        /// <c>(DirectoryId, FileCreatedUtc)</c> index was added for. Many Linux filesystems record no
        /// birth time and .NET then reports the epoch, so turning the setting on pinned every file to
        /// 1970 in exactly the field the sort uses - a working-looking feature that sorted by nothing.
        /// <para>
        /// The epoch is simulated by setting the creation time to it directly, because a filesystem that
        /// genuinely lacks birth time cannot be arranged on demand and Windows records one for every file.
        /// </para>
        /// </remarks>
        [Test]
        public async Task IndexAsync_WithFileCreationDatesAndNoBirthTime_FallsBackToTheWriteTime()
        {
            // Arrange
            var writeTime = new DateTime(2022, 5, 6, 7, 8, 9, DateTimeKind.Utc);
            var path = CreateFile(Path.Combine("movies", "nobirth.mkv"), sizeInBytes: 400);

            // Creation time first: Linux has no API to set a birth time, so .NET sets the write time
            // instead, and doing it second would overwrite the write time this test falls back to.
            File.SetCreationTimeUtc(path, DateTime.UnixEpoch);
            File.SetLastWriteTimeUtc(path, writeTime);

            var options = CreateOptions();
            options.Library.UseFileCreationDateTime = true;

            // Act
            _ = await IndexAsync(options);

            // Assert
            using var scope = _provider.CreateScope();
            var files = scope.ServiceProvider.GetRequiredService<IMediaFileRepository>();
            var stored = await files.GetByPathAsync(path, CancellationToken.None);

            stored.Should().NotBeNull(
                "because the file is under the source folder and must have been indexed");
            stored!.FileCreatedUtc.Should().BeCloseTo(writeTime, TimeSpan.FromSeconds(2),
                "because an epoch creation time means the filesystem records none, and dating the "
                + "column Browse sorts by to 1970 sorts by nothing at all");
        }

        /// <summary>
        /// A pass over a source folder that is present, readable and empty does not consume its
        /// first-fill status.
        /// </summary>
        /// <remarks>
        /// <b>The customer's bug, reached through a third path.</b> The NAS starts the server before the
        /// volume mounts, so the first pass sees an existing, readable, empty mountpoint - the exact
        /// scenario the empty-source-folder guard was written for.
        /// <c>LibraryScanner.EnumerateDirectories</c> yields a readable root unconditionally and the
        /// directory pass runs before the unusable-folder gate, so that pass created the root's row.
        /// First-fill detection then asked whether that row existed, decided the folder had already been
        /// filled, and stamped every file with one identical date once the volume appeared - which is the
        /// destruction of <i>Recently added</i> the whole feature exists to prevent.
        /// <para>
        /// The fix is to ask the FILES, so this test is what pins it: no file rows means no fill has
        /// happened, whatever the folder's own row says.
        /// </para>
        /// </remarks>
        [Test]
        public async Task IndexAsync_AfterAPassOverAnEmptySourceFolder_StillTreatsItAsAFirstFill()
        {
            // Arrange - a pass over the mountpoint before anything is on it.
            _ = await IndexAsync();

            var fileDate = new DateTime(2022, 2, 3, 4, 5, 6, DateTimeKind.Utc);

            // The volume mounts and the media appears.
            CreateFileDated(Path.Combine("movies", "mounted.mkv"), fileDate);

            // Act
            _ = await IndexAsync();

            // Assert
            var byPath = await ReadIndexedDatesAsync();

            byPath[Path.Combine(_mediaRoot, "movies", "mounted.mkv")].Should().BeCloseTo(
                fileDate,
                TimeSpan.FromSeconds(2),
                "because the earlier pass indexed no files, so this IS the folder's first fill - asking "
                + "whether the folder's own row existed is what let an unmounted volume consume it");
        }

        /// <summary>
        /// A file arriving after the fill is genuinely new, and takes the current time.
        /// </summary>
        [Test]
        public async Task IndexAsync_ForAFileArrivingAfterTheFill_TakesTheCurrentDate()
        {
            // Arrange
            CreateFileDated(Path.Combine("movies", "first.mkv"), new DateTime(2021, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            _ = await IndexAsync();

            // A file whose own date is old, but which arrives into a folder already indexed.
            CreateFileDated(Path.Combine("movies", "later.mkv"), new DateTime(2019, 1, 1, 0, 0, 0, DateTimeKind.Utc));

            // Act
            _ = await IndexAsync();

            // Assert
            var byPath = await ReadIndexedDatesAsync();

            byPath[Path.Combine(_mediaRoot, "movies", "later.mkv")].Should().BeCloseTo(
                DateTime.UtcNow,
                TimeSpan.FromMinutes(5),
                "because a file appearing in a folder that is already indexed was added now, whatever "
                + "date it carries - which is what makes Recently added mean anything after the fill");
        }

        /// <summary>
        /// A source folder added later is its own first fill.
        /// </summary>
        /// <remarks>
        /// The second half of the customer's report. Without this, adding a folder dumped its entire
        /// contents into Recently added at one timestamp and pushed everything real off the list.
        /// </remarks>
        [Test]
        public async Task IndexAsync_WhenASourceFolderIsAddedLater_TreatsOnlyThatFolderAsAFirstFill()
        {
            // Arrange
            CreateFileDated(Path.Combine("movies", "existing.mkv"), new DateTime(2021, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            _ = await IndexAsync();

            var secondRoot = CreateExtraSourceFolder(prefix: "dlna-index-2nd-");
            var addedDate = new DateTime(2022, 6, 7, 8, 9, 10, DateTimeKind.Utc);
            var addedPath = Path.Combine(secondRoot, "arrived.mkv");
            File.WriteAllBytes(addedPath, new byte[300]);
            SetDates(addedPath, addedDate);

            var options = CreateOptions();
            options.Library.SourceFolders = [_mediaRoot, secondRoot];

            // Act
            _ = await IndexAsync(options);

            // Assert
            var byPath = await ReadIndexedDatesAsync();

            byPath[addedPath].Should().BeCloseTo(addedDate, TimeSpan.FromSeconds(2),
                "because a source folder indexed for the first time is a bulk import, not a stream "
                + "of arrivals, whatever the rest of the library has already done");
        }

        /// <summary>
        /// A folder already indexed as a child is not a first fill when it becomes a source folder.
        /// </summary>
        /// <remarks>
        /// The reason the test is on "does a row exist" rather than on <c>IsSourceRoot</c>: its files are
        /// already indexed, so re-dating them would rewrite history that was recorded correctly.
        /// </remarks>
        [Test]
        public async Task IndexAsync_WhenAnIndexedChildIsPromotedToASourceFolder_IsNotAFirstFill()
        {
            // Arrange
            var childPath = CreateFileDated(
                Path.Combine("movies", "child.mkv"),
                new DateTime(2018, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            _ = await IndexAsync();

            var before = (await ReadIndexedDatesAsync())[childPath];

            var options = CreateOptions();
            options.Library.SourceFolders = [Path.Combine(_mediaRoot, "movies")];

            // Act
            _ = await IndexAsync(options);

            // Assert
            (await ReadIndexedDatesAsync())[childPath].Should().BeCloseTo(before, TimeSpan.FromSeconds(2),
                "because the row already existed - promotion changes where it sits, not when it arrived");
        }

        /// <summary>
        /// The first fill dates each FOLDER from the filesystem too, not only its files.
        /// </summary>
        /// <remarks>
        /// The folder half of the first-fill rule, and it was missing entirely:
        /// <c>MediaDirectoryCreateDto</c> carried no date, so every row took the one <c>nowUtc</c> that
        /// <c>DlnaDbContext.StampTimestamps</c> computes per save and a whole batch shared a single
        /// timestamp. Browse's date sort over containers reads that column, so a bulk import left folder
        /// ordering as insertion order.
        /// </remarks>
        [Test]
        public async Task IndexAsync_OnAFirstFill_TakesEachFolderDateFromTheFilesystem()
        {
            // Arrange
            var older = new DateTime(2019, 4, 5, 6, 7, 8, DateTimeKind.Utc);
            var newer = new DateTime(2022, 9, 10, 11, 12, 13, DateTimeKind.Utc);

            _ = CreateFile(Path.Combine("movies", "old", "film.mkv"), sizeInBytes: 100);
            _ = CreateFile(Path.Combine("movies", "new", "clip.mkv"), sizeInBytes: 100);
            SetDirectoryDates(Path.Combine(_mediaRoot, "movies", "old"), older);
            SetDirectoryDates(Path.Combine(_mediaRoot, "movies", "new"), newer);

            // Act
            _ = await IndexAsync();

            // Assert
            var byPath = await ReadIndexedDirectoryDatesAsync();

            byPath[Path.Combine(_mediaRoot, "movies", "old")].Should().BeCloseTo(older, TimeSpan.FromSeconds(2),
                "because on a first fill a folder's own date is the only ordering information there is");
            byPath[Path.Combine(_mediaRoot, "movies", "new")].Should().BeCloseTo(newer, TimeSpan.FromSeconds(2),
                "because every folder in the fill takes its own date, not one shared timestamp");
        }

        /// <summary>
        /// A folder appearing after the fill is genuinely new and takes the current time.
        /// </summary>
        [Test]
        public async Task IndexAsync_ForAFolderArrivingAfterTheFill_TakesTheCurrentDate()
        {
            // Arrange
            _ = CreateFile(Path.Combine("movies", "film.mkv"), sizeInBytes: 100);
            _ = await IndexAsync();

            _ = CreateFile(Path.Combine("arrived", "clip.mkv"), sizeInBytes: 100);
            SetDirectoryDates(
                Path.Combine(_mediaRoot, "arrived"),
                new DateTime(2001, 1, 2, 3, 4, 5, DateTimeKind.Utc));

            // Act
            _ = await IndexAsync();

            // Assert
            var byPath = await ReadIndexedDirectoryDatesAsync();

            byPath[Path.Combine(_mediaRoot, "arrived")].Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(5),
                "because the source folder already held indexed files, so this folder is an arrival "
                + "rather than part of a bulk import - which is what makes Recently added mean anything");
        }

        /// <summary>
        /// A folder is dated when its row is created, and never re-dated afterwards.
        /// </summary>
        /// <remarks>
        /// Back-dating the folder on disc between two passes must not move the stored date. Reading the
        /// filesystem on every pass would let a folder touched by an unrelated write jump to the top of
        /// the date sort, and would undo the fill dates on the pass after the fill.
        /// </remarks>
        [Test]
        public async Task IndexAsync_OnASecondPass_LeavesAnAlreadyIndexedFolderDateAlone()
        {
            // Arrange
            var atFill = new DateTime(2020, 6, 7, 8, 9, 10, DateTimeKind.Utc);

            _ = CreateFile(Path.Combine("movies", "film.mkv"), sizeInBytes: 100);
            SetDirectoryDates(Path.Combine(_mediaRoot, "movies"), atFill);
            _ = await IndexAsync();

            SetDirectoryDates(
                Path.Combine(_mediaRoot, "movies"),
                new DateTime(2024, 12, 31, 23, 0, 0, DateTimeKind.Utc));

            // Act
            _ = await IndexAsync();

            // Assert
            var byPath = await ReadIndexedDirectoryDatesAsync();

            byPath[Path.Combine(_mediaRoot, "movies")].Should().BeCloseTo(atFill, TimeSpan.FromSeconds(2),
                "because the date belongs to the row and is set once, when the folder was first indexed");
        }

        /// <summary>
        /// An unusable source folder stops reconciliation, so nothing indexed is deleted.
        /// </summary>
        /// <remarks>
        /// The M2 guard, verified live but never covered: an unmounted share is present, readable and
        /// empty, and "every file is gone" is exactly what that looks like to reconciliation. Reaching it
        /// needs no unreadable folder - <c>LibraryIndexer.FindUnusableSourceFolders</c> asks
        /// <see cref="ISourceFolderChecker"/>, so a checker reporting the folder unusable exercises the
        /// guard on Windows and on the NAS alike. <c>docs/decisions.md</c> recorded this as not portable; the seam
        /// is what makes it portable.
        /// </remarks>
        [Test]
        public async Task IndexAsync_WhenASourceFolderIsUnusable_DeletesNothingItHadIndexed()
        {
            // Arrange
            _ = CreateFile(Path.Combine("movies", "film.mkv"), sizeInBytes: 100);
            _ = CreateFile("photo.jpg", sizeInBytes: 50);
            _ = await IndexAsync();

            File.Delete(Path.Combine(_mediaRoot, "movies", "film.mkv"));
            File.Delete(Path.Combine(_mediaRoot, "photo.jpg"));

            // Act
            var result = await IndexWithCheckerAsync(new UnusableSourceFolderChecker());

            // Assert
            result.FilesRemoved.Should().Be(0,
                "because an unusable source folder must not be read as every file having been deleted");

            using var scope = _provider.CreateScope();
            var files = scope.ServiceProvider.GetRequiredService<IMediaFileRepository>();

            (await files.CountAsync(CancellationToken.None)).Should().Be(2,
                "because the rows are the only record of the library while the folder is unavailable - "
                + "deleting them is what an unmounted share used to cost");
        }

        /// <summary>
        /// A source folder that becomes unusable part-way through a pass stops the deletions there.
        /// </summary>
        /// <remarks>
        /// The gate runs once, before a reconcile that pages through the whole index. A share that
        /// unmounts after it leaves an empty mountpoint, where every file and folder beneath reads as
        /// definitely absent - so without a re-check the rest of the pass deleted them, cascading.
        /// </remarks>
        [Test]
        public async Task IndexAsync_WhenASourceFolderBecomesUnusableMidPass_DeletesNothingMore()
        {
            // Arrange
            _ = CreateFile(Path.Combine("movies", "film.mkv"), sizeInBytes: 100);
            _ = CreateFile("photo.jpg", sizeInBytes: 50);
            _ = await IndexAsync();

            Directory.Delete(Path.Combine(_mediaRoot, "movies"), recursive: true);
            File.Delete(Path.Combine(_mediaRoot, "photo.jpg"));

            // Act - usable for the gate at the start of the pass, unusable for every check after it.
            var result = await IndexWithCheckerAsync(new LaterUnusableSourceFolderChecker(usableChecks: 1));

            // Assert
            result.FilesRemoved.Should().Be(0,
                "because the folder was unusable by the time the missing rows would have been deleted");
            result.DirectoriesRemoved.Should().Be(0,
                "because a directory delete cascades, so the folder pass must stop as well");

            using var scope = _provider.CreateScope();
            var files = scope.ServiceProvider.GetRequiredService<IMediaFileRepository>();

            (await files.CountAsync(CancellationToken.None)).Should().Be(2,
                "because rows are the only record of the library while its share is away");
        }

        /// <summary>
        /// A folder below the source root that cannot be read is "unknown", never "absent".
        /// </summary>
        /// <remarks>
        /// Pins what the removal limit rests on. Linux only: on NTFS denying <c>ListDirectory</c> does not
        /// make <see cref="FileInfo.Exists"/> false, so the test would pass without reaching the
        /// unreadable-folder arm. EventId 8 is asserted so a trivial pass fails, and a run as root - which
        /// ignores the mode - is ignored rather than passed.
        /// </remarks>
        [Test]
        public async Task IndexAsync_WhenAFolderBelowTheSourceRootIsUnreadable_KeepsItsRows()
        {
            if (!OperatingSystem.IsLinux())
            {
                Assert.Ignore("NTFS bypasses traverse checking, so an unreadable folder cannot be made here.");
                return;
            }

            // Arrange
            _ = CreateFile(relativePath: Path.Combine("locked", "film.mkv"), sizeInBytes: 100);
            _ = CreateFile(relativePath: Path.Combine("open", "photo.jpg"), sizeInBytes: 50);
            _ = await IndexAsync();

            var locked = Path.Combine(_mediaRoot, "locked");
            LibraryIndexResult? result = null;

            File.SetUnixFileMode(locked, UnixFileMode.None);
            var isModeEnforced = !CanList(locked);

            try
            {
                if (isModeEnforced)
                {
                    // Act
                    result = await IndexAsync(options: CreateOptions(), checker: new SourceFolderChecker());
                }
            }
            finally
            {
                File.SetUnixFileMode(
                    locked,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }

            if (!isModeEnforced)
            {
                Assert.Ignore("Running as a user the folder mode does not stop, such as root.");
                return;
            }

            // Assert
            result!.FilesRemoved.Should().Be(0,
                "because a file whose folder will not answer may still be there");
            result.DirectoriesRemoved.Should().Be(0,
                "because the folder itself is plainly there, only unreadable");
            _logs.Entries.Should().Contain(static entry => entry.EventId.Id == AbsenceUnknownEventId,
                "because the kept row must be the unreadable-folder decision, not some other path");
        }

        /// <summary>
        /// A nested mount that fails leaves an empty folder behind, and every row under it reads as gone.
        /// </summary>
        /// <remarks>
        /// The source root itself is fine and not empty, so the unusable-folder gate lets the pass run.
        /// 310 files in 5 folders; 250 files and 2 folders would go - 252 of 315 rows.
        /// </remarks>
        [Test]
        public async Task IndexAsync_WhenANestedFolderVanishes_HoldsBackEveryDeletionUnderTheRoot()
        {
            // Arrange
            CreateFiles(relativeFolder: "keep", count: 60);
            CreateFiles(relativeFolder: Path.Combine("mount", "a"), count: 125);
            CreateFiles(relativeFolder: Path.Combine("mount", "b"), count: 125);
            var film = Path.Combine(_mediaRoot, "mount", "a", "0000.mkv");
            _ = CreateFile(relativePath: Path.Combine("mount", "a", "0000.srt"), sizeInBytes: 10);
            _ = await IndexAsync();

            Directory.Delete(Path.Combine(_mediaRoot, "mount"), recursive: true);
            _ = Directory.CreateDirectory(Path.Combine(_mediaRoot, "mount"));

            // Act
            var result = await IndexAsync(options: CreateOptions(), checker: new SourceFolderChecker());

            // Assert
            result.FilesRemoved.Should().Be(0,
                "because 250 of 315 rows going at once is what a failed mount looks like");
            result.DirectoriesRemoved.Should().Be(0,
                "because the folders are held back with their files, pruning included");
            result.TotalFiles.Should().Be(310,
                "because every file row under the root must survive until an operator decides");
            result.TotalDirectories.Should().Be(5,
                "because every folder row under the root must survive until an operator decides");
            (await SubtitlesOfAsync(mediaPath: film)).Should().ContainSingle(
                "because a held-back subtree must not lose its subtitle links either");
            _logs.Entries.Where(static entry => entry.EventId.Id == RemovalHeldBackEventId && entry.Level == LogLevel.Error)
                .Should().ContainSingle(
                    "because the operator has to be told, once, what was held back and why");
        }

        [TestCase(199, 200, false, TestName = "IsOverRemovalLimit_199Of200_IsNot")]
        [TestCase(200, 800, false, TestName = "IsOverRemovalLimit_200Of800_ExactlyAQuarter_IsNot")]
        [TestCase(200, 799, true, TestName = "IsOverRemovalLimit_200Of799_Is")]
        [TestCase(200, 200, true, TestName = "IsOverRemovalLimit_200Of200_Is")]
        [TestCase(0, 0, false, TestName = "IsOverRemovalLimit_NothingOfNothing_IsNot")]
        public void IsOverRemovalLimit_AtTheBoundaries(
            int rowsToDelete,
            int indexedRows,
            bool expected)
        {
            // Arrange
            // Act
            var isOver = LibraryIndexer.IsOverRemovalLimit(rowsToDelete: rowsToDelete, indexedRows: indexedRows);

            // Assert
            isOver.Should().Be(expected,
                "because the limit is more than a quarter AND at least 200 rows, both");
        }

        /// <summary>
        /// 150 files and their folder of a 210-row root: 72 % of it, but under 200 rows.
        /// </summary>
        [Test]
        public async Task IndexAsync_WhenUnder200RowsGo_StillRemovesThem()
        {
            // Arrange
            CreateFiles(relativeFolder: "gone", count: 150);
            CreateFiles(relativeFolder: "keep", count: 57);
            _ = await IndexAsync();

            Directory.Delete(Path.Combine(_mediaRoot, "gone"), recursive: true);

            // Act
            var result = await IndexAsync();

            // Assert
            result.FilesRemoved.Should().Be(150,
                "because fewer than 200 rows is never over the removal limit, whatever share of the root it is");
            result.DirectoriesRemoved.Should().Be(1,
                "because the folder went with its files");
        }

        /// <summary>
        /// 219 files and their folder - 220 rows - of a 1,022-row root: at least 200, but under a quarter.
        /// </summary>
        [Test]
        public async Task IndexAsync_WhenUnderAQuarterGoes_StillRemovesThem()
        {
            // Arrange
            CreateFiles(relativeFolder: "gone", count: 219);
            CreateFiles(relativeFolder: "keep", count: 800);
            _ = await IndexAsync();

            Directory.Delete(Path.Combine(_mediaRoot, "gone"), recursive: true);

            // Act
            var result = await IndexAsync();

            // Assert
            result.FilesRemoved.Should().Be(219,
                "because a quarter or less of a root is an ordinary clear-out, however many rows it is");
            result.DirectoriesRemoved.Should().Be(1,
                "because the folder went with its files");
        }

        /// <summary>
        /// 140 files over 70 folders - 211 rows with their parent - of a 260-row root. The files alone are
        /// under 200, so only counting the folders as well holds this back.
        /// </summary>
        [Test]
        public async Task IndexAsync_CountsFoldersTowardTheLimit()
        {
            // Arrange
            for (var index = 0; index < 70; index++)
            {
                CreateFiles(relativeFolder: Path.Combine("gone", $"f{index:D2}"), count: 2);
            }

            CreateFiles(relativeFolder: "keep", count: 47);
            _ = await IndexAsync();

            Directory.Delete(Path.Combine(_mediaRoot, "gone"), recursive: true);

            // Act
            var result = await IndexAsync();

            // Assert
            result.FilesRemoved.Should().Be(0,
                "because files and folders together are 211 of 260 rows, past both halves of the limit");
            result.DirectoriesRemoved.Should().Be(0,
                "because the folders are part of what was held back");
        }

        [Test]
        public async Task IndexAsync_WithTheOverrideArmed_RemovesPastTheLimitOnce()
        {
            // Arrange
            CreateFiles(relativeFolder: "keep", count: 60);
            CreateFiles(relativeFolder: "gone1", count: 250);
            CreateFiles(relativeFolder: "gone2", count: 250);
            _ = await IndexAsync();

            Directory.Delete(Path.Combine(_mediaRoot, "gone1"), recursive: true);
            _deletionOverride.Arm();

            // Act
            var overridden = await IndexAsync();

            Directory.Delete(Path.Combine(_mediaRoot, "gone2"), recursive: true);
            var afterwards = await IndexAsync();

            // Assert
            overridden.FilesRemoved.Should().Be(250,
                "because the operator said those files really are gone");
            afterwards.FilesRemoved.Should().Be(0,
                "because the override lets one scan through, not every scan after it");
            _deletionOverride.TryConsume().Should().BeFalse(
                "because the scan that used the override must also have disarmed it");
        }

        /// <summary>
        /// 1,201 files are three delete batches - 500, 500 and 201. One file stays, because an emptied root
        /// removes nothing.
        /// </summary>
        [Test]
        public async Task IndexAsync_WhenTheOverrideLetsMoreThanOneBatchGo_RemovesEveryFile()
        {
            // Arrange
            CreateFiles(relativeFolder: "gone", count: 1_201);
            CreateFiles(relativeFolder: "keep", count: 1);
            _ = await IndexAsync();

            Directory.Delete(Path.Combine(_mediaRoot, "gone"), recursive: true);
            _deletionOverride.Arm();

            // Act
            var result = await IndexAsync();

            // Assert
            result.FilesRemoved.Should().Be(1_201,
                "because every chunk of the tally is deleted, the last partial one included");
            result.DirectoriesRemoved.Should().Be(1,
                "because the folder went with its files");
            result.TotalFiles.Should().Be(1,
                "because only the kept file may survive a removal the operator let through");
        }

        /// <summary>
        /// 900 of 3,000 files and their folder - 901 of 3,003 rows - gone in one pass. Files are read in pages
        /// of 500 in ordinal path order and <c>gone</c> sorts before <c>keep</c>, so the 900 fill the first page
        /// and most of the second, and the tally holds them in two chunks, 500 and 400. A count from either
        /// chunk alone is under a quarter, so the scan held back and the one let through after it must both
        /// name the whole tally.
        /// </summary>
        [Test]
        public async Task IndexAsync_WhenAThirdOfALargeRootVanishes_HoldsItBackThenTheOverrideRemovesEveryChunk()
        {
            // Arrange
            CreateFiles(relativeFolder: "gone", count: 900);
            CreateFiles(relativeFolder: "keep", count: 2_100);
            _ = await IndexAsync();

            Directory.Delete(Path.Combine(_mediaRoot, "gone"), recursive: true);

            // Act
            var heldBack = await IndexAsync();

            _deletionOverride.Arm();
            var overridden = await IndexAsync();

            // Assert
            heldBack.FilesRemoved.Should().Be(0,
                "because 901 of 3,003 rows is more than a quarter and at least 200");
            heldBack.DirectoriesRemoved.Should().Be(0,
                "because the folder is part of what was held back");
            heldBack.TotalFiles.Should().Be(3_000,
                "because every file row under the root must survive until an operator decides");
            _logs.Entries.Where(static entry => entry.EventId.Id == RemovalHeldBackEventId && entry.Level == LogLevel.Error)
                .Should().ContainSingle(
                    "because the operator has to be told, once, what was held back")
                .Which.Message.Should().Contain(
                    "remove 901 of its 3003 indexed row(s) - 900 file(s) and 1 folder(s)",
                    "because the tally must count every chunk and every page, not only the first or the last");
            _logs.Entries.Should().NotContain(static entry => entry.EventId.Id == RemovalWithinLimitEventId,
                "because the only group is over the limit");

            overridden.FilesRemoved.Should().Be(900,
                "because both delete chunks are removed, the partial second one included");
            overridden.DirectoriesRemoved.Should().Be(1,
                "because the folder went with its files");
            overridden.TotalFiles.Should().Be(2_100,
                "because only the kept files may survive a removal the operator let through");
            _logs.Entries.Where(static entry => entry.EventId.Id == RemovalOverriddenEventId)
                .Should().ContainSingle(
                    "because the override let exactly one group past the limit")
                .Which.Message.Should().Contain(
                    "up to 901 of 3003 indexed row(s)",
                    "because the tally must count every chunk and every page, not only the first or the last");
            _logs.Entries.Should().NotContain(
                static entry => entry.EventId.Id == OverrideUnusedEventId
                    || entry.EventId.Id == OverrideCutShortEventId
                    || entry.EventId.Id == OverrideStoppedByFailureEventId,
                "because the override had a group to let through and its removal ran to the end");
        }

        /// <summary>
        /// A whole 25,500-file root's worth of ids: the most one held-back group collects, again on every pass,
        /// until the operator arms the override.
        /// </summary>
        [Test]
        public void RemovalTally_WhenItHoldsALibrarysWorthOfIds_KeepsEveryChunkOffTheLargeObjectHeap()
        {
            // Arrange
            const int idCount = 25_500;
            const int guidSize = 16;
            const int largeObjectHeapThreshold = 85_000;
            var tally = new LibraryIndexer.RemovalTally(sourceFolder: null);
            var fileIds = new List<Guid>(idCount);
            var directoryIds = new List<Guid>(idCount);

            for (var index = 0; index < idCount; index++)
            {
                fileIds.Add(Guid.NewGuid());
                directoryIds.Add(Guid.NewGuid());
            }

            // Act
            for (var index = 0; index < idCount; index++)
            {
                tally.AddFile(fileIds[index]);
                tally.AddDirectory(directoryIds[index]);
            }

            // Assert
            tally.FileChunks.Concat(tally.DirectoryChunks)
                .Should().OnlyContain(static chunk => chunk.Capacity * guidSize < largeObjectHeapThreshold,
                    "because a backing array of 85,000 bytes or more is allocated on the Large Object Heap");
            tally.FileChunks.Concat(tally.DirectoryChunks)
                .Should().OnlyContain(static chunk => chunk.Count == 500,
                    "because each chunk is one delete batch of 500, and 25,500 ids fill 51 of them exactly");
            tally.FilesToDeleteCount.Should().Be(idCount,
                "because the count is what the removal limit judges, so it must match the ids collected");
            tally.DirectoriesToDeleteCount.Should().Be(idCount,
                "because the count is what the removal limit judges, so it must match the ids collected");
            tally.FileChunks.SelectMany(static chunk => chunk).Should().Equal(fileIds,
                "because the deletes must be the same ids, in the order the walk collected them");
            tally.DirectoryChunks.SelectMany(static chunk => chunk).Should().Equal(directoryIds,
                "because the deletes must be the same ids, in the order the walk collected them");
        }

        [Test]
        public async Task IndexAsync_WhenNothingWouldTrip_StillConsumesTheOverride()
        {
            // Arrange
            _ = CreateFile(relativePath: Path.Combine("movies", "film.mkv"), sizeInBytes: 100);
            var photo = CreateFile(relativePath: "photo.jpg", sizeInBytes: 50);
            _ = await IndexAsync();

            File.Delete(photo);
            _deletionOverride.Arm();

            // Act
            var result = await IndexAsync(options: CreateOptions(), checker: new SourceFolderChecker());

            // Assert
            result.FilesRemoved.Should().Be(1,
                "because one removal is always within the limit");
            _deletionOverride.TryConsume().Should().BeFalse(
                "because an override left armed would wave through some later, real incident");
            _logs.Entries.Should().Contain(static entry => entry.EventId.Id == OverrideUnusedEventId,
                "because the log has to say the override was used up with nothing to let through");
        }

        [Test]
        public async Task IndexAsync_WhenOneRootTrips_TheOtherStillReconciles()
        {
            // Arrange
            CreateFiles(relativeFolder: Path.Combine("A", "keep"), count: 10);
            CreateFiles(relativeFolder: Path.Combine("A", "gone"), count: 250);
            CreateFiles(relativeFolder: "B", count: 20);

            var options = CreateOptions();
            options.Library.SourceFolders = [Path.Combine(_mediaRoot, "A"), Path.Combine(_mediaRoot, "B")];
            _ = await IndexAsync(options: options, checker: new SourceFolderChecker());

            Directory.Delete(Path.Combine(_mediaRoot, "A", "gone"), recursive: true);

            for (var index = 0; index < 3; index++)
            {
                File.Delete(Path.Combine(_mediaRoot, "B", $"{index:D4}.mkv"));
            }

            // Act
            var result = await IndexAsync(options: options, checker: new SourceFolderChecker());

            // Assert
            result.FilesRemoved.Should().Be(3,
                "because the limit is judged per source folder, and B lost only 3 of its rows");
            result.TotalFiles.Should().Be(277,
                "because A's 250 rows are held back while B's 3 removals go ahead");
        }

        /// <summary>
        /// A new and a rewritten file inside a held-back root are still indexed.
        /// </summary>
        [Test]
        public async Task IndexAsync_WhenTheBreakerTrips_StillAddsAndUpdates()
        {
            // Arrange
            CreateFiles(relativeFolder: "keep", count: 60);
            CreateFiles(relativeFolder: "gone", count: 250);
            _ = await IndexAsync();

            Directory.Delete(Path.Combine(_mediaRoot, "gone"), recursive: true);
            _ = CreateFile(relativePath: Path.Combine("keep", "new.mkv"), sizeInBytes: 777);
            File.WriteAllBytes(Path.Combine(_mediaRoot, "keep", "0000.mkv"), new byte[555]);

            // Act
            var result = await IndexAsync();

            // Assert
            result.FilesRemoved.Should().Be(0,
                "because the vanished folder trips the limit");
            result.FilesAdded.Should().Be(1,
                "because an insert never cascades, so it is never held back");
            result.FilesUpdated.Should().Be(1,
                "because a content update keeps the row, so it is never held back");
        }

        /// <summary>
        /// Taking a 250-file source folder out of the configuration takes every row under it - which is
        /// held back like any root's, as one group of rows outside every source folder.
        /// </summary>
        [Test]
        public async Task IndexAsync_WhenASourceFolderLeavesTheConfiguration_HoldsBackItsRows()
        {
            // Arrange
            CreateFiles(relativeFolder: "A", count: 250);
            CreateFiles(relativeFolder: "B", count: 20);

            var options = CreateOptions();
            options.Library.SourceFolders = [Path.Combine(_mediaRoot, "A"), Path.Combine(_mediaRoot, "B")];
            _ = await IndexAsync(options: options, checker: new SourceFolderChecker());

            options.Library.SourceFolders = [Path.Combine(_mediaRoot, "B")];

            // Act
            var result = await IndexAsync(options: options, checker: new SourceFolderChecker());

            // Assert
            result.DirectoriesRemoved.Should().Be(0,
                "because removing A's folder would cascade all 251 of its rows, and that trips the limit");
            result.TotalFiles.Should().Be(270,
                "because A's files stay until the operator confirms");
            _logs.Entries.Where(static entry => entry.EventId.Id == UncoveredRemovalHeldBackEventId && entry.Level == LogLevel.Error)
                .Should().ContainSingle(
                    "because rows outside every source folder have an event of their own");
        }

        [Test]
        public async Task IndexAsync_WhenASourceFolderLeavesTheConfigurationWithTheOverrideArmed_RemovesItsRows()
        {
            // Arrange
            CreateFiles(relativeFolder: "A", count: 250);
            CreateFiles(relativeFolder: "B", count: 20);

            var options = CreateOptions();
            options.Library.SourceFolders = [Path.Combine(_mediaRoot, "A"), Path.Combine(_mediaRoot, "B")];
            _ = await IndexAsync(options: options, checker: new SourceFolderChecker());

            options.Library.SourceFolders = [Path.Combine(_mediaRoot, "B")];
            _deletionOverride.Arm();

            // Act
            var result = await IndexAsync(options: options, checker: new SourceFolderChecker());

            // Assert
            result.DirectoriesRemoved.Should().Be(1,
                "because the override lets this group through like any root");
            result.TotalFiles.Should().Be(20,
                "because A's files went with its folder");
        }

        [Test]
        public async Task IndexAsync_WhenASmallSourceFolderLeavesTheConfiguration_StillRemovesItsRows()
        {
            // Arrange
            CreateFiles(relativeFolder: "A", count: 10);
            CreateFiles(relativeFolder: "B", count: 20);

            var options = CreateOptions();
            options.Library.SourceFolders = [Path.Combine(_mediaRoot, "A"), Path.Combine(_mediaRoot, "B")];
            _ = await IndexAsync(options: options, checker: new SourceFolderChecker());

            options.Library.SourceFolders = [Path.Combine(_mediaRoot, "B")];

            // Act
            var result = await IndexAsync(options: options, checker: new SourceFolderChecker());

            // Assert
            result.DirectoriesRemoved.Should().Be(1,
                "because 11 rows is under the 200-row floor");
            result.TotalFiles.Should().Be(20,
                "because A's files went with its folder");
        }

        [Test]
        public async Task IndexAsync_WhenRowsOutsideEverySourceFolderTrip_ARealRootStillReconciles()
        {
            // Arrange
            CreateFiles(relativeFolder: "A", count: 250);
            CreateFiles(relativeFolder: "B", count: 20);

            var options = CreateOptions();
            options.Library.SourceFolders = [Path.Combine(_mediaRoot, "A"), Path.Combine(_mediaRoot, "B")];
            _ = await IndexAsync(options: options, checker: new SourceFolderChecker());

            options.Library.SourceFolders = [Path.Combine(_mediaRoot, "B")];

            for (var index = 0; index < 3; index++)
            {
                File.Delete(Path.Combine(_mediaRoot, "B", $"{index:D4}.mkv"));
            }

            // Act
            var result = await IndexAsync(options: options, checker: new SourceFolderChecker());

            // Assert
            result.FilesRemoved.Should().Be(3,
                "because rows outside every source folder are a group of their own, judged on their own");
            result.TotalFiles.Should().Be(267,
                "because A's 250 rows are held back and B lost 3");
        }

        /// <summary>
        /// On the fallback a folder outside it is kept; a file deleted inside that folder still goes.
        /// </summary>
        [Test]
        public async Task IndexAsync_OnTheFallback_StillRemovesADeletedFileUnderAKeptFolder()
        {
            // Arrange
            _ = CreateFile(relativePath: Path.Combine("movies", "film.mkv"), sizeInBytes: 100);
            var episode = CreateFile(relativePath: Path.Combine("movies", "episode.mkv"), sizeInBytes: 200);

            var options = CreateOptions();
            var monitor = new MutableOptionsMonitor<DlnaOptions>(options);

            await using var provider = CreateProvider(monitor: monitor);

            using (var first = provider.CreateScope())
            {
                _ = await first.ServiceProvider.GetRequiredService<ILibraryIndexer>()
                    .IndexAsync(cancellationToken: CancellationToken.None);
            }

            File.Delete(episode);
            options.Library.SourceFolders = [AppContext.BaseDirectory];

            // Act
            using var scope = provider.CreateScope();
            var result = await scope.ServiceProvider.GetRequiredService<ILibraryIndexer>()
                .IndexAsync(cancellationToken: CancellationToken.None);

            // Assert
            result.FilesRemoved.Should().Be(1,
                "because one deleted file outside every source folder is well within the limit");
            (await scope.ServiceProvider.GetRequiredService<IMediaFileRepository>()
                .GetByPathAsync(fullPath: episode, cancellationToken: CancellationToken.None))
                .Should().BeNull(
                    "because the file is gone from disc, fallback or not");
        }

        /// <summary>
        /// Usable for the gate, the file page and the folder page - then unusable for the delete phase.
        /// </summary>
        [Test]
        public async Task IndexAsync_WhenTheRootTurnsUnusableBeforeTheDeletes_RemovesNothing()
        {
            // Arrange
            _ = CreateFile(relativePath: Path.Combine("movies", "film.mkv"), sizeInBytes: 100);
            _ = CreateFile(relativePath: "photo.jpg", sizeInBytes: 50);
            _ = CreateFile(relativePath: Path.Combine("series", "episode.mkv"), sizeInBytes: 200);
            _ = await IndexAsync();

            Directory.Delete(Path.Combine(_mediaRoot, "movies"), recursive: true);
            File.Delete(Path.Combine(_mediaRoot, "photo.jpg"));

            // Act
            var result = await IndexWithCheckerAsync(checker: new LaterUnusableSourceFolderChecker(usableChecks: 3));

            // Assert
            result.FilesRemoved.Should().Be(0,
                "because the delete phase checks the source folders again before each chunk");
            result.DirectoriesRemoved.Should().Be(0,
                "because a directory delete cascades, so it must stop as well");
        }

        /// <summary>
        /// The re-check runs before every delete chunk, not only the first: a root that drops after one
        /// batch has gone stops the rest.
        /// </summary>
        /// <remarks>
        /// 1,201 gone files are three chunks. The checker answers usable for the gate, the three file pages,
        /// the folder page and the first chunk - six checks - then unusable before the second chunk.
        /// </remarks>
        [Test]
        public async Task IndexAsync_WhenTheRootTurnsUnusableAfterTheFirstDeleteChunk_RemovesOnlyThatChunk()
        {
            // Arrange
            CreateFiles(relativeFolder: "gone", count: 1_201);
            CreateFiles(relativeFolder: "keep", count: 1);
            _ = await IndexAsync();

            Directory.Delete(Path.Combine(_mediaRoot, "gone"), recursive: true);
            _deletionOverride.Arm();

            // Act
            var result = await IndexWithCheckerAsync(checker: new LaterUnusableSourceFolderChecker(usableChecks: 6));

            // Assert
            result.FilesRemoved.Should().Be(500,
                "because the re-check before the second chunk finds the root unusable and halts the removal");
            result.DirectoriesRemoved.Should().Be(0,
                "because the folder deletes come after the file deletes and the halt stops those too");
        }

        /// <summary>
        /// A renamed folder's rows are walked twice - under the old path, then moved, under the new one -
        /// and must count once toward the root's size.
        /// </summary>
        /// <remarks>
        /// 500 files renamed from <c>a</c> to <c>z</c>, which sorts after it, and 250 files of <c>m</c>
        /// vanishing: 252 of 754 rows (33 %) counted once, but 252 of 1,254 (20 %) if the moved rows counted
        /// twice. Every file has its own size, so each move has exactly one candidate.
        /// </remarks>
        [Test]
        public async Task IndexAsync_WhenAFolderIsRenamedDuringAMassRemoval_CountsItsRowsOnce()
        {
            // Arrange
            for (var index = 0; index < 500; index++)
            {
                _ = CreateFile(relativePath: Path.Combine("a", $"{index:D4}.mkv"), sizeInBytes: index + 1);
            }

            for (var index = 0; index < 250; index++)
            {
                _ = CreateFile(relativePath: Path.Combine("m", $"{index:D4}.mkv"), sizeInBytes: 1_000 + index);
            }

            _ = await IndexAsync();

            Directory.Move(Path.Combine(_mediaRoot, "a"), Path.Combine(_mediaRoot, "z"));
            Directory.Delete(Path.Combine(_mediaRoot, "m"), recursive: true);

            // Act
            var result = await IndexAsync();

            // Assert
            result.FilesUpdated.Should().Be(500,
                "because every renamed file keeps its row and is reported as moved");
            result.FilesRemoved.Should().Be(0,
                "because 250 vanished files are a third of the root once the moved rows are counted once");
        }

        /// <summary>
        /// Two passes at once with one override: they serialise on the index lock, so one removes and the
        /// other finds nothing left.
        /// </summary>
        [Test]
        public async Task IndexAsync_TwoPassesAtOnceWithOneOverride_OnlyOneRemovesPastTheLimit()
        {
            // Arrange
            CreateFiles(relativeFolder: "keep", count: 60);
            CreateFiles(relativeFolder: "gone", count: 250);
            _ = await IndexAsync();

            Directory.Delete(Path.Combine(_mediaRoot, "gone"), recursive: true);
            _deletionOverride.Arm();

            // Act
            var results = await Task.WhenAll(
                Task.Run(IndexAsync),
                Task.Run(IndexAsync));

            // Assert
            results.Sum(static result => result.FilesRemoved).Should().Be(250,
                "because the rows are removed exactly once, by whichever pass held the lock first");
            _deletionOverride.TryConsume().Should().BeFalse(
                "because the override was used up by that pass");
        }

        /// <summary>
        /// The override is taken by the next pass to start, and a pass the unusable-folder gate stops spends
        /// it unused - it must not survive to wave through whatever a later, ungated pass finds.
        /// </summary>
        [Test]
        public async Task IndexAsync_WhenTheOverrideIsArmedAndASourceFolderIsUnusable_SpendsItUnused()
        {
            // Arrange
            CreateFiles(relativeFolder: "keep", count: 60);
            CreateFiles(relativeFolder: "gone", count: 250);
            _ = await IndexAsync();

            Directory.Delete(Path.Combine(_mediaRoot, "gone"), recursive: true);
            _deletionOverride.Arm();

            // Act
            var gated = await IndexWithCheckerAsync(checker: new LaterUnusableSourceFolderChecker(usableChecks: 0));
            var afterwards = await IndexAsync();

            // Assert
            gated.FilesRemoved.Should().Be(0,
                "because a pass the gate stops removes nothing");
            afterwards.FilesRemoved.Should().Be(0,
                "because the gated pass spent the override, so the next pass is held to the limit again");
            _deletionOverride.TryConsume().Should().BeFalse(
                "because the override is taken at the start of a pass, whether or not it reaches the check");
            _logs.Entries.Where(static entry => entry.EventId.Id == OverrideSpentUnusedEventId && entry.Level == LogLevel.Warning)
                .Should().ContainSingle(
                    "because the operator has to be told the override was used up by a pass that never decided");
        }

        /// <summary>
        /// An override that let a removal through is spent even when a halt then cuts the removal short -
        /// not re-armed - and the log says so, so the operator knows to arm it again.
        /// </summary>
        /// <remarks>
        /// The checker answers usable for the gate, the file page and the folder page, then unusable before
        /// the first delete chunk.
        /// </remarks>
        [Test]
        public async Task IndexAsync_WhenAHaltCutsShortARemovalTheOverrideLetThrough_SaysItIsSpent()
        {
            // Arrange
            CreateFiles(relativeFolder: "keep", count: 60);
            CreateFiles(relativeFolder: "gone", count: 250);
            _ = await IndexAsync();

            Directory.Delete(Path.Combine(_mediaRoot, "gone"), recursive: true);
            _deletionOverride.Arm();

            // Act
            var result = await IndexWithCheckerAsync(checker: new LaterUnusableSourceFolderChecker(usableChecks: 3));

            // Assert
            result.FilesRemoved.Should().Be(0,
                "because the delete phase halts before its first chunk");
            _deletionOverride.TryConsume().Should().BeFalse(
                "because a halt does not re-arm the override - that is the fail-closed choice");
            _logs.Entries.Where(static entry => entry.EventId.Id == OverrideCutShortEventId && entry.Level == LogLevel.Warning)
                .Should().ContainSingle(
                    "because the operator has to be told the override is gone and the removal unfinished");
        }

        /// <summary>
        /// The same spent override when a failure, not a halt, stops the removal part-way: the log still says
        /// the override is gone, and the failure still ends the pass.
        /// </summary>
        /// <remarks>
        /// The checker answers for the gate, the file page and the folder page, then throws on the re-check
        /// before the first delete chunk.
        /// </remarks>
        [Test]
        public async Task IndexAsync_WhenAFailureStopsARemovalTheOverrideLetThrough_SaysItIsSpent()
        {
            // Arrange
            CreateFiles(relativeFolder: "keep", count: 60);
            CreateFiles(relativeFolder: "gone", count: 250);
            _ = await IndexAsync();

            Directory.Delete(Path.Combine(_mediaRoot, "gone"), recursive: true);
            _deletionOverride.Arm();

            // Act
            var act = () => IndexWithCheckerAsync(checker: new LaterFailingSourceFolderChecker(answeredChecks: 3));

            // Assert
            await act.Should().ThrowAsync<IOException>(
                "because the failure still ends the pass - it is only logged on its way out");
            _deletionOverride.TryConsume().Should().BeFalse(
                "because a failure does not re-arm the override either - the same fail-closed choice as a halt");
            _logs.Entries.Where(static entry => entry.EventId.Id == OverrideStoppedByFailureEventId && entry.Level == LogLevel.Warning)
                .Should().ContainSingle(
                    "because the operator has to be told the override is gone and the removal unfinished");
        }

        /// <summary>
        /// A source folder taken out of the settings stays indexed while its removal is held back, but it
        /// leaves the source-folder listing as soon as the settings change - before any scan, and while
        /// every scan is stopped early - and comes back as soon as it is configured again.
        /// </summary>
        [Test]
        public async Task IndexAsync_WhenASourceFolderLeavesTheConfigurationAndIsHeldBack_IsNotListedAsASourceFolder()
        {
            // Arrange
            CreateFiles(relativeFolder: "A", count: 250);
            CreateFiles(relativeFolder: "B", count: 20);

            var folderA = Path.Combine(_mediaRoot, "A");
            var folderB = Path.Combine(_mediaRoot, "B");
            var options = CreateOptions();
            options.Library.SourceFolders = [folderA, folderB];

            await using var provider = CreateProvider(new MutableOptionsMonitor<DlnaOptions>(options));
            _ = await IndexInScopeAsync(provider);

            var rootA = await DirectoriesIn(provider).GetByPathAsync(fullPath: folderA, cancellationToken: CancellationToken.None);

            // Act
            options.Library.SourceFolders = [folderB];
            var listedBeforeAnyScan = await DirectoriesIn(provider).GetSourceRootsAsync(cancellationToken: CancellationToken.None);

            var heldBack = await IndexInScopeAsync(provider);
            var listedWhileHeldBack = await DirectoriesIn(provider).GetSourceRootsAsync(cancellationToken: CancellationToken.None);
            var lookedUpWhileHeldBack = await DirectoriesIn(provider).GetByPublicIdAsync(
                publicId: rootA!.PublicId,
                cancellationToken: CancellationToken.None);

            options.Library.SourceFolders = [folderA, folderB];
            var listedAgain = await DirectoriesIn(provider).GetSourceRootsAsync(cancellationToken: CancellationToken.None);

            // Assert
            listedBeforeAnyScan.Select(static root => root.Name).Should().Equal(["B"],
                "because the listing reads the settings, not a flag only a scan reaching the removal check could clear");
            heldBack.TotalFiles.Should().Be(270,
                "because A's rows are held back, not removed");
            listedWhileHeldBack.Select(static root => root.Name).Should().Equal(["B"],
                "because a folder taken out of the settings must not stay listed to every television");
            lookedUpWhileHeldBack.Should().NotBeNull(
                "because lookup by identifier is not a listing, so a renderer mid-stream is not cut off");
            listedAgain.Select(static root => root.Name).Should().Equal(["A", "B"],
                "because configuring the folder again lists it again, with no scan needed");
            _logs.Entries.Should().Contain(
                static entry => entry.EventId.Id == UnconfiguredSourceRootsSkippedEventId
                    && entry.Category.EndsWith(".MediaDirectoryRepository", StringComparison.Ordinal),
                "because the log has to say why the folder disappeared from the listings");
        }

        /// <summary>
        /// The listing resolves a configured folder on its own, apart from the indexer, so the two have to
        /// agree on every spelling an operator may write - a trailing separator, and on Windows forward slashes.
        /// </summary>
        [Test]
        public async Task IndexAsync_WithASourceFolderWrittenUnusually_ListsTheRootItStored()
        {
            // Arrange
            _ = CreateFile(Path.Combine("movies", "film.mkv"), sizeInBytes: 100);

            var spelled = _mediaRoot + Path.DirectorySeparatorChar;

            if (OperatingSystem.IsWindows())
            {
                spelled = spelled.Replace('\\', '/');
            }

            var options = CreateOptions();
            options.Library.SourceFolders = [spelled];

            await using var provider = CreateProvider(new MutableOptionsMonitor<DlnaOptions>(options));

            // Act
            _ = await IndexInScopeAsync(provider);
            var listed = await DirectoriesIn(provider).GetSourceRootsAsync(cancellationToken: CancellationToken.None);

            // Assert
            listed.Select(static root => root.FullPath).Should().Equal([_mediaRoot],
                "because the listing must resolve the configured spelling to the very path the indexer stored");
        }

        /// <summary>
        /// The same listing on the application-folder fallback: the folders kept from before it are no
        /// longer configured, so they are not offered either - their rows stay, as the fallback rule says.
        /// </summary>
        [Test]
        public async Task IndexAsync_OnTheFallback_DoesNotListTheSourceFolderItKept()
        {
            // Arrange
            _ = CreateFile(Path.Combine("movies", "film.mkv"), sizeInBytes: 100);

            var options = CreateOptions();

            await using var provider = CreateProvider(new MutableOptionsMonitor<DlnaOptions>(options));
            _ = await IndexInScopeAsync(provider);

            // Act - what DlnaOptionsDefaults makes of a configuration naming no source folder.
            options.Library.SourceFolders = [AppContext.BaseDirectory];
            _ = await IndexInScopeAsync(provider);

            var listed = await DirectoriesIn(provider).GetSourceRootsAsync(cancellationToken: CancellationToken.None);
            var kept = await DirectoriesIn(provider).GetByPathAsync(fullPath: _mediaRoot, cancellationToken: CancellationToken.None);

            // Assert
            kept.Should().NotBeNull(
                "because a fallback nobody chose is not a decision to stop sharing the library it replaced");
            listed.Select(static root => root.FullPath).Should().NotContain(_mediaRoot,
                "because the listing offers configured source folders only, and the fallback names another");
        }

        /// <summary>
        /// A source folder taken out of the settings while part of it cannot be read: the rows whose
        /// absence cannot be told still go with the folder by cascade, so they count toward the limit.
        /// </summary>
        /// <remarks>
        /// The unreadable part is a folder replaced by a file of the same name, which Windows refuses to
        /// list - an IO error, so "could not tell". Linux reports it as not there at all, so there the rows
        /// count as gone instead; either way they count, and the group is 263 of its 263 rows.
        /// </remarks>
        [Test]
        public async Task IndexAsync_WhenASourceFolderLeavesTheConfigurationWhilePartlyUnreadable_CountsEveryRowItWouldTake()
        {
            // Arrange
            CreateFiles(relativeFolder: Path.Combine("A", "keep"), count: 10);
            CreateFiles(relativeFolder: Path.Combine("A", "sub"), count: 250);
            CreateFiles(relativeFolder: "B", count: 20);

            var options = CreateOptions();
            options.Library.SourceFolders = [Path.Combine(_mediaRoot, "A"), Path.Combine(_mediaRoot, "B")];
            _ = await IndexAsync(options: options, checker: new SourceFolderChecker());

            Directory.Delete(Path.Combine(_mediaRoot, "A", "sub"), recursive: true);
            File.WriteAllBytes(Path.Combine(_mediaRoot, "A", "sub"), [1]);
            options.Library.SourceFolders = [Path.Combine(_mediaRoot, "B")];

            // Act
            var result = await IndexAsync(options: options, checker: new SourceFolderChecker());

            // Assert
            result.DirectoriesRemoved.Should().Be(0,
                "because removing A's folder would cascade all 263 of its rows, readable or not");
            result.TotalFiles.Should().Be(280,
                "because every row under A is held back until the operator confirms");
        }

        /// <summary>
        /// The limit is judged against the whole source folder, so a nested mount holding about a tenth of
        /// it that fails to come up IS removed - logged only at Debug.
        /// </summary>
        /// <remarks>
        /// Pins the known limit of the per-source-folder basis (ADR 0040; detecting a failed sub-folder on
        /// its own is open work in decisions.md section 7b). 2,550 files in 5 folders; 250 files and 2
        /// folders go, and the emptied mountpoint is pruned - 252 of 2,555 rows, 9.9 %.
        /// </remarks>
        [Test]
        public async Task IndexAsync_WhenANestedFolderOfATenthOfTheRootVanishes_StillRemovesIt()
        {
            // Arrange
            CreateFiles(relativeFolder: "keep", count: 2_300);
            CreateFiles(relativeFolder: Path.Combine("mount", "a"), count: 125);
            CreateFiles(relativeFolder: Path.Combine("mount", "b"), count: 125);
            _ = await IndexAsync();

            Directory.Delete(Path.Combine(_mediaRoot, "mount"), recursive: true);
            _ = Directory.CreateDirectory(Path.Combine(_mediaRoot, "mount"));

            // Act
            var result = await IndexAsync();

            // Assert
            result.FilesRemoved.Should().Be(250,
                "because 252 of 2,555 rows is under a quarter of the source folder, however much of its mount it is");
            result.DirectoriesRemoved.Should().Be(3,
                "because both vanished folders go, and the emptied mountpoint is pruned after them");
            _logs.Entries.Where(static entry => entry.EventId.Id == RemovalWithinLimitEventId)
                .Should().ContainSingle(
                    "because a removal within the limit is logged once, at Debug")
                .Which.Level.Should().Be(LogLevel.Debug,
                    "because nothing about it is held back, so it is no Warning");
        }

        /// <summary>
        /// An empty leaf inside a held-back group is not pruned: pruning waits for the operator too.
        /// </summary>
        /// <remarks>
        /// The leaf is made by a move - the only way one arises inside a held-back group, since a vanished
        /// folder is collected rather than pruned. <c>src</c> stays on disc, empty, so nothing but the
        /// exemption keeps its row: the scanner no longer offers it and it is not definitely absent.
        /// </remarks>
        [Test]
        public async Task IndexAsync_WhenRemovalsAreHeldBack_DoesNotPruneAnEmptiedFolderInThatRoot()
        {
            // Arrange
            CreateFiles(relativeFolder: "keep", count: 60);
            CreateFiles(relativeFolder: "gone", count: 250);
            var source = CreateFile(relativePath: Path.Combine("src", "film.mkv"), sizeInBytes: 4_242);
            _ = await IndexAsync();

            Directory.Delete(Path.Combine(_mediaRoot, "gone"), recursive: true);
            File.Move(source, Path.Combine(_mediaRoot, "keep", "film.mkv"));

            // Act
            var result = await IndexAsync();

            // Assert
            result.FilesUpdated.Should().Be(1,
                "because the moved file keeps its row, which leaves src empty");
            result.DirectoriesRemoved.Should().Be(0,
                "because the root is held back, pruning included");
            (await Directories().GetByPathAsync(
                    fullPath: Path.Combine(_mediaRoot, "src"),
                    cancellationToken: CancellationToken.None))
                .Should().NotBeNull(
                    "because the emptied folder's row waits for the operator with the rest of the root");
        }

        private static bool CanList(string folder)
        {
            try
            {
                _ = Directory.EnumerateFileSystemEntries(folder).Any();

                return true;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
        }

        /// <summary>
        /// Every indexed directory's path and the date the row records as its own indexing time.
        /// </summary>
        private async Task<Dictionary<string, DateTime>> ReadIndexedDirectoryDatesAsync()
        {
            using var scope = _provider.CreateScope();
            var directories = scope.ServiceProvider.GetRequiredService<IMediaDirectoryRepository>();

            var indexed = await directories.GetIndexedPageAsync(
                afterFullPath: null,
                take: 500,
                CancellationToken.None);
            var byPath = new Dictionary<string, DateTime>(indexed.Count, StringComparer.Ordinal);

            for (var index = 0; index < indexed.Count; index++)
            {
                var row = await directories.GetByPathAsync(indexed[index].FullPath, CancellationToken.None);

                if (row is not null)
                {
                    byPath[row.FullPath] = row.CreatedUtc;
                }
            }

            return byPath;
        }

        /// <remarks>
        /// Both timestamps, and only after the folder's contents exist: creating a file inside a folder
        /// moves that folder's write time, and creation time is not settable - or even recorded - on every
        /// filesystem, which is why <see cref="DlnaServer.Core.Files.FileSystemDate.Resolve"/> falls back
        /// to the write time.
        /// </remarks>
        private static void SetDirectoryDates(string fullPath, DateTime dateUtc)
        {
            Directory.SetCreationTimeUtc(fullPath, dateUtc);
            Directory.SetLastWriteTimeUtc(fullPath, dateUtc);
        }

        /// <summary>
        /// Every indexed file's path and the date the row records as its own indexing time.
        /// </summary>
        private async Task<Dictionary<string, DateTime>> ReadIndexedDatesAsync()
        {
            using var scope = _provider.CreateScope();
            var files = scope.ServiceProvider.GetRequiredService<IMediaFileRepository>();

            var indexed = await files.GetIndexedPageAsync(afterFullPath: null, take: 500, CancellationToken.None);
            var byPath = new Dictionary<string, DateTime>(indexed.Count, StringComparer.Ordinal);

            for (var index = 0; index < indexed.Count; index++)
            {
                var row = await files.GetByPathAsync(indexed[index].FullPath, CancellationToken.None);

                if (row is not null)
                {
                    byPath[row.FullPath] = row.CreatedUtc;
                }
            }

            return byPath;
        }

        /// <summary>
        /// Creates a media file and back-dates it, so "the file's date" and "now" cannot be confused.
        /// </summary>
        private string CreateFileDated(string relativePath, DateTime dateUtc)
        {
            var fullPath = CreateFile(relativePath, sizeInBytes: 400);

            SetDates(fullPath, dateUtc);

            return fullPath;
        }

        /// <remarks>
        /// Both timestamps, because creation time is not settable - or even recorded - on every
        /// filesystem. <c>LibraryScanner.ResolveFileSystemDate</c> falls back to the write time for
        /// exactly that reason, so setting both makes the assertion hold on Windows and on Linux.
        /// </remarks>
        private static void SetDates(string fullPath, DateTime dateUtc)
        {
            File.SetCreationTimeUtc(fullPath, dateUtc);
            File.SetLastWriteTimeUtc(fullPath, dateUtc);
        }

        /// <summary>
        /// A file moved into an excluded folder stops being browsable, and its row goes with it.
        /// </summary>
        /// <remarks>
        /// This is what deleting a file on a QNAP actually does: it moves it into <c>@Recycle</c>, a
        /// default exclusion living inside the source folder.
        /// <para>
        /// The row is <b>removed</b>, which is a different outcome from
        /// <see cref="IndexAsync_LeavesAnExcludedFoldersRowsInPlace"/> and worth being explicit about.
        /// There, a folder already indexed became excluded by a configuration change, and its rows stay
        /// so that un-hiding costs nothing. Here the file leaves the part of the tree that is scanned at
        /// all: the destination is never enumerated, so nothing can re-point the row at it, and
        /// reconciliation finds the old path definitely absent. Removing it is the right answer -
        /// the operator deleted the file.
        /// </para>
        /// </remarks>
        [Test]
        public async Task IndexAsync_WhenAFileIsMovedIntoAnExcludedFolder_RemovesTheRowAndHidesItFromBrowse()
        {
            // Arrange - indexed and browsable where it started.
            var visiblePath = CreateFile(Path.Combine("Films", "film.mkv"), sizeInBytes: 100);
            _ = CreateFile(Path.Combine("movies", "other.mkv"), sizeInBytes: 100);

            var monitor = new MutableOptionsMonitor<DlnaOptions>(CreateOptions());
            await using var provider = CreateProvider(monitor);

            using (var first = provider.CreateScope())
            {
                _ = await first.ServiceProvider.GetRequiredService<ILibraryIndexer>()
                    .IndexAsync(CancellationToken.None);

                (await IsVisibleInBrowseAsync(first.ServiceProvider, visiblePath)).Should().BeTrue(
                    "because the file has to start out browsable for the move to prove anything");
            }

            // Act - the shape a QNAP delete takes.
            var recycledPath = Path.Combine(_mediaRoot, "@Recycle", "film.mkv");
            Move(visiblePath, recycledPath);

            using var scope = provider.CreateScope();
            _ = await scope.ServiceProvider.GetRequiredService<ILibraryIndexer>()
                .IndexAsync(CancellationToken.None);

            // Assert
            (await IsVisibleInBrowseAsync(scope.ServiceProvider, visiblePath)).Should().BeFalse(
                "because the operator deleted it, and it must stop appearing on the television");
            (await IsVisibleInBrowseAsync(scope.ServiceProvider, recycledPath)).Should().BeFalse(
                "because the recycle bin is not part of the library either - hiding the old path and "
                + "then showing the new one would be the same file back under a worse name");

            var files = scope.ServiceProvider.GetRequiredService<IMediaFileRepository>();

            (await files.GetByPathAsync(visiblePath, CancellationToken.None)).Should().BeNull(
                "because the destination is never scanned, so nothing can re-point the row at it and "
                + "reconciliation finds the old path definitely absent");
            (await files.GetByPathAsync(recycledPath, CancellationToken.None)).Should().BeNull(
                "because an excluded folder is not indexed, so the file has no row at its new path either");
            (await files.CountAsync(CancellationToken.None)).Should().Be(1,
                "because only the untouched file in movies/ is left");
        }

        /// <summary>
        /// A file moved out of an excluded folder becomes browsable, and is added when it was never
        /// indexed.
        /// </summary>
        [Test]
        public async Task IndexAsync_WhenAnUnknownFileIsMovedOutOfAnExcludedFolder_AddsItAndShowsIt()
        {
            // Arrange - it only ever existed inside the exclusion, so nothing indexed it.
            var recycledPath = CreateFile(Path.Combine("@Recycle", "restored.mkv"), sizeInBytes: 100);
            _ = CreateFile(Path.Combine("movies", "other.mkv"), sizeInBytes: 100);

            var monitor = new MutableOptionsMonitor<DlnaOptions>(CreateOptions());
            await using var provider = CreateProvider(monitor);

            using (var first = provider.CreateScope())
            {
                _ = await first.ServiceProvider.GetRequiredService<ILibraryIndexer>()
                    .IndexAsync(CancellationToken.None);

                var files = first.ServiceProvider.GetRequiredService<IMediaFileRepository>();

                (await files.GetByPathAsync(recycledPath, CancellationToken.None)).Should().BeNull(
                    "because scanning skips an excluded folder outright, so there is no row to update "
                    + "later - this is the case that has to INSERT rather than move a row");
            }

            // Act
            var visiblePath = Path.Combine(_mediaRoot, "Films", "restored.mkv");
            Move(recycledPath, visiblePath);

            using var scope = provider.CreateScope();
            _ = await scope.ServiceProvider.GetRequiredService<ILibraryIndexer>()
                .IndexAsync(CancellationToken.None);

            // Assert
            var indexed = await scope.ServiceProvider.GetRequiredService<IMediaFileRepository>()
                .GetByPathAsync(visiblePath, CancellationToken.None);

            indexed.Should().NotBeNull("because a file that was never indexed has to be added");
            (await IsVisibleInBrowseAsync(scope.ServiceProvider, visiblePath)).Should().BeTrue(
                "because it is in the library now, and un-hiding has to be as complete as hiding was");
        }

        /// <summary>
        /// The same move, for a file the library already knew - it is updated rather than duplicated,
        /// and comes back browsable.
        /// </summary>
        [Test]
        public async Task IndexAsync_WhenAKnownFileReturnsFromAnExcludedFolder_UpdatesTheRowAndShowsIt()
        {
            // Arrange - indexed while visible, so a row already exists.
            var visiblePath = CreateFile(Path.Combine("Films", "film.mkv"), sizeInBytes: 100);
            _ = CreateFile(Path.Combine("movies", "other.mkv"), sizeInBytes: 100);

            var monitor = new MutableOptionsMonitor<DlnaOptions>(CreateOptions());
            await using var provider = CreateProvider(monitor);

            Guid originalId;

            using (var first = provider.CreateScope())
            {
                _ = await first.ServiceProvider.GetRequiredService<ILibraryIndexer>()
                    .IndexAsync(CancellationToken.None);

                var seeded = await first.ServiceProvider.GetRequiredService<IMediaFileRepository>()
                    .GetByPathAsync(visiblePath, CancellationToken.None);

                originalId = seeded!.PublicId;
            }

            // Act - out to the recycle bin, then back again.
            var recycledPath = Path.Combine(_mediaRoot, "@Recycle", "film.mkv");
            Move(visiblePath, recycledPath);

            using (var second = provider.CreateScope())
            {
                _ = await second.ServiceProvider.GetRequiredService<ILibraryIndexer>()
                    .IndexAsync(CancellationToken.None);
            }

            Move(recycledPath, visiblePath);

            using var scope = provider.CreateScope();
            _ = await scope.ServiceProvider.GetRequiredService<ILibraryIndexer>()
                .IndexAsync(CancellationToken.None);

            // Assert
            var files = scope.ServiceProvider.GetRequiredService<IMediaFileRepository>();
            var restored = await files.GetByPathAsync(visiblePath, CancellationToken.None);

            restored.Should().NotBeNull("because the file is back in the library");
            (await IsVisibleInBrowseAsync(scope.ServiceProvider, visiblePath)).Should().BeTrue(
                "because a round trip through the recycle bin must leave it exactly as browsable as it "
                + "was before");

            // Two files were created and neither was deleted, so a third row would mean the return trip
            // inserted beside the existing one rather than updating it.
            (await files.CountAsync(CancellationToken.None)).Should().Be(2,
                "because the row is updated rather than a second one inserted beside it - a duplicate "
                + "would violate the unique index and show the file twice on a television");

            // A NEW identifier, and the contrast is the point. A move WITHIN the library keeps its
            // PublicId - that is the move/rename feature, and LibraryIndexerTest pins it elsewhere. A
            // trip through an excluded folder cannot: the destination is never scanned, so the row is
            // removed on the way out and there is nothing left to carry the identity back. A renderer
            // holding the old ObjectID gets a 404 until it browses again, which is the same recovery as
            // any deleted-and-restored file.
            restored!.PublicId.Should().NotBe(originalId,
                "because the row did not survive the excluded folder, so what came back is a new entry "
                + "for the same bytes rather than the original following the file");
        }

        /// <summary>
        /// Builds a provider whose exclusion list a test can change between passes.
        /// </summary>
        /// <summary>
        /// A restart that finds no <c>config.json</c> falls back to serving the application folder, and
        /// that must not be read as the operator narrowing the library to it.
        /// </summary>
        /// <remarks>
        /// Happened on the NAS: the fallback's first scan removed both indexed source folders as "no longer
        /// covered by configuration", the cascade took all 25,669 file rows, and the next start with the
        /// file restored rebuilt the library with every identifier regenerated.
        /// </remarks>
        [Test]
        public async Task IndexAsync_WhenTheSourceFoldersFallBackToTheApplicationFolder_KeepsTheIndexedLibrary()
        {
            // Arrange
            var film = CreateFile(Path.Combine("movies", "film.mkv"), sizeInBytes: 100);

            var options = CreateOptions();
            var monitor = new MutableOptionsMonitor<DlnaOptions>(options);

            await using var provider = CreateProvider(monitor);

            using (var first = provider.CreateScope())
            {
                _ = await first.ServiceProvider.GetRequiredService<ILibraryIndexer>()
                    .IndexAsync(CancellationToken.None);
            }

            // Act - what DlnaOptionsDefaults makes of a configuration naming no source folder.
            options.Library.SourceFolders = [AppContext.BaseDirectory];

            using var scope = provider.CreateScope();
            _ = await scope.ServiceProvider.GetRequiredService<ILibraryIndexer>()
                .IndexAsync(CancellationToken.None);

            // Assert
            var files = scope.ServiceProvider.GetRequiredService<IMediaFileRepository>();
            var directories = scope.ServiceProvider.GetRequiredService<IMediaDirectoryRepository>();

            (await files.GetByPathAsync(film, CancellationToken.None)).Should().NotBeNull(
                "because a fallback nobody chose is not a decision to stop sharing the library it replaced");

            (await directories.GetByPathAsync(_mediaRoot, CancellationToken.None)).Should().NotBeNull(
                "because removing the old source folder is what cascaded every file row away");
        }

        /// <summary>
        /// The fallback exemption is only for folders outside it; a folder that is gone from disc still goes.
        /// </summary>
        [Test]
        public async Task IndexAsync_OnTheFallback_StillRemovesAFolderThatIsGoneFromDisc()
        {
            // Arrange
            _ = CreateFile(Path.Combine("movies", "film.mkv"), sizeInBytes: 100);
            _ = CreateFile(Path.Combine("series", "episode.mkv"), sizeInBytes: 100);

            var options = CreateOptions();
            var monitor = new MutableOptionsMonitor<DlnaOptions>(options);

            await using var provider = CreateProvider(monitor);

            using (var first = provider.CreateScope())
            {
                _ = await first.ServiceProvider.GetRequiredService<ILibraryIndexer>()
                    .IndexAsync(CancellationToken.None);
            }

            Directory.Delete(Path.Combine(_mediaRoot, "series"), recursive: true);

            // Act
            options.Library.SourceFolders = [AppContext.BaseDirectory];

            using var scope = provider.CreateScope();
            _ = await scope.ServiceProvider.GetRequiredService<ILibraryIndexer>()
                .IndexAsync(CancellationToken.None);

            // Assert
            var directories = scope.ServiceProvider.GetRequiredService<IMediaDirectoryRepository>();

            (await directories.GetByPathAsync(Path.Combine(_mediaRoot, "series"), CancellationToken.None))
                .Should().BeNull("because only the coverage rule is suspended, not the check for a deleted folder");

            (await directories.GetByPathAsync(Path.Combine(_mediaRoot, "movies"), CancellationToken.None))
                .Should().NotBeNull("because that folder is still on disc");
        }

        private ServiceProvider CreateProvider(IOptionsMonitor<DlnaOptions> monitor)
        {
            var services = new ServiceCollection();

            _ = services.AddLogging(builder => builder.AddProvider(_logs).SetMinimumLevel(LogLevel.Trace));
            _ = services.AddSingleton(TimeProvider.System);
            _ = services.AddSingleton<ITemporaryFolderVisibility, TemporaryFolderVisibility>();
            _ = services.AddGuardedDlnaPersistence($"Data Source={_databasePath}");
            _ = services.AddDlnaMedia();
            _ = services.AddScoped<ILibraryIndexer, LibraryIndexer>();
            _ = services.AddSingleton<ILibraryChangeSignal, LibraryChangeSignal>();
            _ = services.AddSingleton<ISourceFolderChecker, SourceFolderChecker>();
            _ = services.AddSingleton<IServedFileCache, NoOpServedFileCache>();
            _ = services.AddSingleton<ILibraryIndexLock, LibraryIndexLock>();
            _ = services.AddSingleton<IDeletionBreakerOverride>(_deletionOverride);
            _ = services.AddSingleton(monitor);

            return services.BuildServiceProvider();
        }

        private static async Task<LibraryIndexResult> IndexInScopeAsync(ServiceProvider provider)
        {
            using var scope = provider.CreateScope();

            return await scope.ServiceProvider.GetRequiredService<ILibraryIndexer>()
                .IndexAsync(CancellationToken.None);
        }

        private static IMediaDirectoryRepository DirectoriesIn(ServiceProvider provider)
        {
            return provider.CreateScope().ServiceProvider.GetRequiredService<IMediaDirectoryRepository>();
        }

        /// <summary>
        /// Walks the library the way a renderer does - source roots, then children, then files - and
        /// reports whether the path turns up.
        /// </summary>
        /// <remarks>
        /// Deliberately not a repository lookup by path. Those are documented as unfiltered, so asking
        /// one whether something is hidden would answer a different question from the one a television
        /// asks; only the listing methods apply <c>ExcludeFolders</c>.
        /// </remarks>
        private static async Task<bool> IsVisibleInBrowseAsync(IServiceProvider scope, string fullPath)
        {
            var directories = scope.GetRequiredService<IMediaDirectoryRepository>();
            var files = scope.GetRequiredService<IMediaFileRepository>();

            var pending = new Queue<MediaDirectoryDto>(
                await directories.GetSourceRootsAsync(CancellationToken.None));

            while (pending.Count > 0)
            {
                var directory = pending.Dequeue();

                var listed = await files.GetByDirectoryPageAsync(
                    directory.PublicId,
                    skip: 0,
                    take: 1_000,
                    sortByDate: false,
                    descending: false,
                    cancellationToken: CancellationToken.None);

                if (listed.Any(file => string.Equals(file.FullPath, fullPath, StringComparison.Ordinal)))
                {
                    return true;
                }

                var children = await directories.GetChildrenPageAsync(
                    directory.PublicId,
                    skip: 0,
                    take: 1_000,
                    sortByDate: false,
                    descending: false,
                    cancellationToken: CancellationToken.None);

                foreach (var child in children)
                {
                    pending.Enqueue(child);
                }
            }

            return false;
        }

        private static void Move(string fromPath, string toPath)
        {
            _ = Directory.CreateDirectory(Path.GetDirectoryName(toPath)!);
            File.Move(fromPath, toPath);
        }

        /// <summary>
        /// The whole difference between the two kinds of hiding: a temporarily hidden folder is scanned,
        /// indexed and reconciled exactly as any other, and only the answers change.
        /// </summary>
        /// <remarks>
        /// An excluded folder is never enumerated, so nothing under it is imported and a change to it is
        /// never noticed. If that were true here as well the setting would be pointless - revealing it
        /// would show whatever the library looked like when the folder was first hidden.
        /// </remarks>
        [Test]
        public async Task IndexAsync_ForATemporarilyHiddenFolder_IndexesItAndKeepsItCurrent()
        {
            // Arrange
            _ = CreateFile(Path.Combine("Private", "first.mkv"), sizeInBytes: 100);
            var removed = CreateFile(Path.Combine("Private", "second.mkv"), sizeInBytes: 100);

            var options = CreateOptions();
            options.Library.TemporarilyHiddenFolders = ["Private"];

            var monitor = new MutableOptionsMonitor<DlnaOptions>(options);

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
            _ = services.AddSingleton<IOptionsMonitor<DlnaOptions>>(monitor);

            await using var provider = services.BuildServiceProvider();

            using (var first = provider.CreateScope())
            {
                _ = await first.ServiceProvider.GetRequiredService<ILibraryIndexer>()
                    .IndexAsync(CancellationToken.None);
            }

            // Act - the library carries on changing while the folder is hidden.
            _ = CreateFile(Path.Combine("Private", "third.mkv"), sizeInBytes: 100);
            File.Delete(removed);

            using var scope = provider.CreateScope();
            _ = await scope.ServiceProvider.GetRequiredService<ILibraryIndexer>()
                .IndexAsync(CancellationToken.None);

            // Assert
            var files = scope.ServiceProvider.GetRequiredService<IMediaFileRepository>();

            var arrived = await files.GetByPathAsync(
                Path.Combine(_mediaRoot, "Private", "third.mkv"),
                CancellationToken.None);
            arrived.Should().NotBeNull(
                "because a file added to a temporarily hidden folder is still scanned and indexed - this "
                + "is exactly what an excluded folder does not do");

            var gone = await files.GetByPathAsync(
                Path.Combine(_mediaRoot, "Private", "second.mkv"),
                CancellationToken.None);
            gone.Should().BeNull(
                "because reconciliation still removes a row whose file has been deleted, so the index "
                + "does not rot behind the hiding");

            var directories = scope.ServiceProvider.GetRequiredService<IMediaDirectoryRepository>();

            var listed = await directories.GetChildrenPageAsync(
                parentPublicId: (await directories.GetByPathAsync(_mediaRoot, CancellationToken.None))!.PublicId,
                skip: 0,
                take: int.MaxValue,
                sortByDate: false,
                descending: false,
                cancellationToken: CancellationToken.None);
            listed.Select(static d => d.Name).Should().NotContain("Private",
                "because everything above happens while the folder is still absent from every listing");
        }

        private DlnaOptions CreateOptions()
        {
            var options = new DlnaOptions();
            options.Library.SourceFolders = [_mediaRoot];
            // DlnaOptionsDefaults ALWAYS adds Thumbnails.SubFolderName in production, whether or not it is
            // listed, and the fixture hands options straight to StaticOptionsMonitor without it. Without
            // this line a pass indexes every preview as media, which is not the shipped arrangement.
            options.Library.ExcludeFolders = ["@Recycle", options.Thumbnails.SubFolderName];
            options.Library.MediaFileExtensions[".mkv"] = new MediaExtensionOptions { Mime = "VideoXMatroska" };
            options.Library.MediaFileExtensions[".jpg"] = new MediaExtensionOptions { Mime = "ImageJpeg" };
            options.Library.MediaFileExtensions[".mp3"] = new MediaExtensionOptions { Mime = "AudioMpeg" };

            // Seeded by DlnaOptionsDefaults in production, which this fixture does not run.
            options.Library.SubtitleFileExtensions = SubtitleFileExtensionDefaults.Create();

            return options;
        }

        /// <summary>
        /// Registers a preview image for an indexed file, and writes it where the repository says it is.
        /// </summary>
        private async Task<string> CreatePreviewForAsync(string mediaPath)
        {
            var previewPath = Path.Combine(
                Path.GetDirectoryName(mediaPath)!,
                ".@__thumb",
                Path.GetFileName(mediaPath) + ".jpg");

            _ = Directory.CreateDirectory(Path.GetDirectoryName(previewPath)!);
            await File.WriteAllBytesAsync(previewPath, [1, 2, 3], CancellationToken.None);

            var files = Files();
            var indexed = await files.GetByPathAsync(mediaPath, CancellationToken.None);

            await files.SaveThumbnailAsync(
                indexed!.PublicId,
                new GeneratedThumbnail(
                    previewPath,
                    DlnaMime.ImageJpeg,
                    Width: 480,
                    Height: 270,
                    SizeInBytes: 3,
                    Content: null,
                    WasAdopted: false),
                indexed.ContentStamp,
                CancellationToken.None);

            return previewPath;
        }

        /// <summary>
        /// A drive or filesystem root keeps its separator, so appending one to test for nesting found nothing.
        /// </summary>
        [Test]
        public void NormaliseSourceFolders_WithARootAndAFolderOnIt_KeepsOnlyTheRoot()
        {
            // Arrange
            var root = Path.GetPathRoot(Path.GetFullPath(Path.GetTempPath()))!;

            // Act
            var normalised = LibraryIndexer.NormaliseSourceFolders([root, Path.Combine(root, "Films")]);

            // Assert
            normalised.Should().Equal([root],
                "because a folder on the root is already covered by it, and indexing it twice as two roots "
                + "would reconcile each against the other");
        }

        /// <summary>
        /// Creates <paramref name="count"/> one-byte <c>.mkv</c> files named <c>0000.mkv</c> upwards.
        /// </summary>
        private void CreateFiles(
            string relativeFolder,
            int count)
        {
            for (var index = 0; index < count; index++)
            {
                _ = CreateFile(Path.Combine(relativeFolder, $"{index:D4}.mkv"), sizeInBytes: 1);
            }
        }

        private string CreateExtraSourceFolder(string prefix)
        {
            var folder = Directory.CreateTempSubdirectory(prefix).FullName;
            _extraSourceFolders.Add(folder);

            return folder;
        }

        private string CreateFile(string relativePath, int sizeInBytes)
        {
            var fullPath = Path.Combine(_mediaRoot, relativePath);
            _ = Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
            File.WriteAllBytes(fullPath, new byte[sizeInBytes]);

            return fullPath;
        }
    }
}
