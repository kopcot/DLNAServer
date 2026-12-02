using DlnaServer.Core.Contracts.Watching;
using DlnaServer.Media.Watching;
using Microsoft.Extensions.Logging.Abstractions;

namespace DlnaServer.UnitTests.Media
{
    /// <summary>
    /// Covers the queue-full escalation, which was unreachable.
    /// </summary>
    /// <remarks>
    /// The channel was created with <c>BoundedChannelFullMode.DropWrite</c>, which makes
    /// <c>TryWrite</c> return <b>true</b> while discarding the item - so the <c>RequestResync()</c> call
    /// behind the failed-write branch could never run, and a bulk copy past the queue capacity dropped
    /// events with nothing asking for a rescan. The sibling <c>MediaCacheBacklog</c> documents this exact
    /// trap and gets it right, which is what made the omission worth a test rather than just a fix.
    /// </remarks>
    [TestFixture]
    internal sealed class FileSystemChangeWatcherTest
    {
        // FileSystemChangeWatcher.QueueCapacity, which is private.
        private const int QueueCapacity = 10_000;

        private const int ResyncRequestedEventId = 3;
        private const int ContentChangeCoalescedEventId = 7;
        private const int ExcludedChangeIgnoredEventId = 8;

        [Test]
        public void Publish_WhenTheQueueIsFull_AsksForAFullRescan()
        {
            // Arrange
            using var watcher = new FileSystemChangeWatcher(
                TimeProvider.System,
                NullLogger<FileSystemChangeWatcher>.Instance);

            // Act
            // Nothing drains the reader, so this fills the bounded channel and then overflows it. The
            // count is above QueueCapacity by design - the escalation is what happens after capacity.
            for (var index = 0; index < 10_050; index++)
            {
                watcher.Publish(
                    $"/media/movies/file-{index}.mkv",
                    oldFullPath: null,
                    kind: FileChangeKind.CreatedOrChanged,
                    excludedFolderNames: []);
            }

            // Assert
            watcher.ConsumeResyncRequest().Should().BeTrue(
                "because once individual events start being dropped the only correct recovery is a full "
                + "rescan, and DropWrite hides the drop from TryWrite");
        }

        /// <summary>
        /// Deleting a file on a QNAP moves it into <c>@Recycle</c>, which is an excluded folder living
        /// inside the watched tree - so inotify reports the whole thing as one rename.
        /// </summary>
        /// <remarks>
        /// The exclusion was tested against the destination only, so the event was dropped whole and the
        /// departure from the library was never announced. The row survived, and the item stayed listed
        /// on the television and refused to play until some unrelated change triggered a full pass.
        /// </remarks>
        [Test]
        public void Publish_WhenARenameLandsInAnExcludedFolder_StillAnnouncesTheDeparture()
        {
            // Arrange
            using var watcher = new FileSystemChangeWatcher(
                TimeProvider.System,
                NullLogger<FileSystemChangeWatcher>.Instance);

            // Act
            watcher.Publish(
                fullPath: "/share/Media/@Recycle/film.mkv",
                oldFullPath: "/share/Media/Films/film.mkv",
                kind: FileChangeKind.Renamed,
                excludedFolderNames: ["@Recycle"]);

            // Assert
            watcher.Events.TryRead(out var raised).Should().BeTrue(
                "because the file left the library, and testing only where it went threw that away");

            raised!.FullPath.Should().Be("/share/Media/Films/film.mkv",
                "because the event that matters is the departure from the visible path, not the arrival "
                + "at the hidden one");
            raised.Kind.Should().Be(FileChangeKind.Deleted,
                "because from the library's point of view the file is gone");
            raised.OldFullPath.Should().BeNull(
                "because there is no rename to report - the destination is not part of the library");
        }

        [Test]
        public void Publish_WhenBothEndsOfARenameAreExcluded_AnnouncesNothing()
        {
            // Arrange
            using var watcher = new FileSystemChangeWatcher(
                TimeProvider.System,
                NullLogger<FileSystemChangeWatcher>.Instance);

            // Act
            watcher.Publish(
                fullPath: "/share/Media/@Recycle/b.mkv",
                oldFullPath: "/share/Media/@Recycle/a.mkv",
                kind: FileChangeKind.Renamed,
                excludedFolderNames: ["@Recycle"]);

            // Assert
            watcher.Events.TryRead(out _).Should().BeFalse(
                "because nothing the library can see has changed, and waking a scan for it would undo "
                + "the point of excluding the folder");
        }

        /// <summary>
        /// Windows raises a content change on a folder for every entry created inside it, beside the entry's
        /// own event - so every junk file dropped into a media folder was a second reason to scan.
        /// </summary>
        [Test]
        public void PublishChanged_ForAFolder_AnnouncesNothing()
        {
            // Arrange
            using var watcher = new FileSystemChangeWatcher(
                timeProvider: TimeProvider.System,
                logger: NullLogger<FileSystemChangeWatcher>.Instance);

            var folder = Directory.CreateTempSubdirectory("dlna-watch-").FullName;

            try
            {
                // Act
                watcher.PublishChanged(
                    fullPath: folder,
                    excludedFolderNames: []);

                // Assert
                watcher.Events.TryRead(out _).Should().BeFalse(
                    "because the entry that changed inside the folder reports itself, so the folder's event adds nothing");
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        }

        [Test]
        public void PublishChanged_ForAFile_AnnouncesTheChange()
        {
            // Arrange
            using var watcher = new FileSystemChangeWatcher(
                timeProvider: TimeProvider.System,
                logger: NullLogger<FileSystemChangeWatcher>.Instance);

            // Act - a path that is not a folder on disc, which is what a file being written looks like here.
            watcher.PublishChanged(
                fullPath: "/media/movies/film.mkv",
                excludedFolderNames: []);

            // Assert
            watcher.Events.TryRead(out var raised).Should().BeTrue(
                "because a file's own content change is what lets the settle window see a copy still growing");
            raised!.Kind.Should().Be(FileChangeKind.CreatedOrChanged,
                "because a content change is reported the same way as an arrival");
        }

        /// <summary>
        /// A fast copy raises one content change per write. Each one used to take a queue slot, so a copy
        /// past the queue capacity forced a full pass while the file was still being written.
        /// </summary>
        [Test]
        public void Publish_ForManyWritesToOneFile_QueuesOneEventCarryingTheNewestWrite()
        {
            // Arrange
            var time = new CountingTimeProvider();
            using var watcher = new FileSystemChangeWatcher(
                timeProvider: time,
                logger: NullLogger<FileSystemChangeWatcher>.Instance);

            // Act
            for (var index = 0; index < QueueCapacity + 50; index++)
            {
                watcher.Publish(
                    fullPath: "/media/movies/copying.mkv",
                    oldFullPath: null,
                    kind: FileChangeKind.CreatedOrChanged,
                    excludedFolderNames: []);
            }

            // Assert
            watcher.Events.TryRead(out var raised).Should().BeTrue(
                "because the file did change");
            raised!.OccurredTimestamp.Should().Be(time.Last,
                "because the settle window has to restart on every write, so the event carries the newest one");
            watcher.Events.TryRead(out _).Should().BeFalse(
                "because the later writes fold into the event already queued rather than taking slots of their own");
            watcher.ConsumeResyncRequest().Should().BeFalse(
                "because one file being copied is not a lost event, and must not force a full pass mid-copy");
        }

        /// <summary>
        /// A change refused by a full queue was never queued, so nothing will ever read it - and a later write
        /// folding into it would leave that file deaf for the life of the process.
        /// </summary>
        [Test]
        public void Publish_AfterAChangeTheFullQueueRefused_QueuesTheNextWriteToThatFile()
        {
            // Arrange
            using var watcher = new FileSystemChangeWatcher(
                timeProvider: new CountingTimeProvider(),
                logger: NullLogger<FileSystemChangeWatcher>.Instance);

            for (var index = 0; index < QueueCapacity; index++)
            {
                watcher.Publish(
                    $"/media/fill-{index}.mkv",
                    oldFullPath: null,
                    kind: FileChangeKind.CreatedOrChanged,
                    excludedFolderNames: []);
            }

            watcher.Publish("/media/refused.mkv", oldFullPath: null, kind: FileChangeKind.CreatedOrChanged, excludedFolderNames: []);

            while (watcher.Events.TryRead(out _))
            {
            }

            _ = watcher.ConsumeResyncRequest();

            // Act
            watcher.Publish("/media/refused.mkv", oldFullPath: null, kind: FileChangeKind.CreatedOrChanged, excludedFolderNames: []);

            // Assert
            watcher.Events.TryRead(out var raised).Should().BeTrue(
                "because the refused change left nothing queued for this file to fold into");
            raised!.FullPath.Should().Be("/media/refused.mkv",
                "because the write after the overflow is this file's own");
        }

        /// <summary>
        /// A write folded into a change while the full queue refuses it moves the entry on, so a cleanup that
        /// matched the entry by value missed it and left the file folding every later write into nothing.
        /// </summary>
        [Test]
        public void Publish_WhenAWriteFoldsInWhileTheFullQueueRefusesTheChange_QueuesTheNextWriteToThatFile()
        {
            // Arrange
            const string RefusedPath = "/media/refused.mkv";
            FileSystemChangeWatcher? watcher = null;
            var hasFolded = false;
            var logger = new EventIdLogger<FileSystemChangeWatcher>
            {
                // The resync request is logged inside the refused write, before its cleanup runs.
                OnLogged = eventId =>
                {
                    if (eventId == ResyncRequestedEventId && !hasFolded)
                    {
                        hasFolded = true;
                        watcher!.Publish(RefusedPath, oldFullPath: null, kind: FileChangeKind.CreatedOrChanged, excludedFolderNames: []);
                    }
                },
            };

            using var created = new FileSystemChangeWatcher(timeProvider: new CountingTimeProvider(), logger: logger);
            watcher = created;

            for (var index = 0; index < QueueCapacity; index++)
            {
                watcher.Publish(
                    $"/media/fill-{index}.mkv",
                    oldFullPath: null,
                    kind: FileChangeKind.CreatedOrChanged,
                    excludedFolderNames: []);
            }

            watcher.Publish(RefusedPath, oldFullPath: null, kind: FileChangeKind.CreatedOrChanged, excludedFolderNames: []);

            while (watcher.Events.TryRead(out _))
            {
            }

            _ = watcher.ConsumeResyncRequest();

            // Act
            watcher.Publish(RefusedPath, oldFullPath: null, kind: FileChangeKind.CreatedOrChanged, excludedFolderNames: []);

            // Assert
            hasFolded.Should().BeTrue("because the scenario needs a write folded in while the change was refused");
            watcher.Events.TryRead(out var raised).Should().BeTrue(
                "because the refused change's entry is removed by its owner, whatever write was folded into it");
            raised!.FullPath.Should().Be(RefusedPath,
                "because the write after the overflow is this file's own");
        }

        [Test]
        public void Publish_AfterTheQueuedEventWasRead_QueuesTheNextWriteAgain()
        {
            // Arrange
            using var watcher = new FileSystemChangeWatcher(
                timeProvider: new CountingTimeProvider(),
                logger: NullLogger<FileSystemChangeWatcher>.Instance);

            watcher.Publish(
                fullPath: "/media/movies/film.mkv",
                oldFullPath: null,
                kind: FileChangeKind.CreatedOrChanged,
                excludedFolderNames: []);
            _ = watcher.Events.TryRead(out _);

            // Act
            watcher.Publish(
                fullPath: "/media/movies/film.mkv",
                oldFullPath: null,
                kind: FileChangeKind.CreatedOrChanged,
                excludedFolderNames: []);

            // Assert
            watcher.Events.TryRead(out _).Should().BeTrue(
                "because a write after the consumer took the event is a change it has not seen yet");
        }

        /// <summary>
        /// A delete ends the run of writes before it. Folding the writes after it into the event queued before
        /// it would leave the newest write with no event after the delete, and the path dated by the delete.
        /// </summary>
        [Test]
        public void Publish_ForWritesAroundADelete_KeepsTheWritesAfterItBehindIt()
        {
            // Arrange
            var time = new CountingTimeProvider();
            using var watcher = new FileSystemChangeWatcher(
                timeProvider: time,
                logger: NullLogger<FileSystemChangeWatcher>.Instance);

            // Act
            watcher.Publish("/media/a.mkv", oldFullPath: null, kind: FileChangeKind.CreatedOrChanged, excludedFolderNames: []);
            watcher.Publish("/media/a.mkv", oldFullPath: null, kind: FileChangeKind.Deleted, excludedFolderNames: []);
            watcher.Publish("/media/a.mkv", oldFullPath: null, kind: FileChangeKind.CreatedOrChanged, excludedFolderNames: []);
            watcher.Publish("/media/a.mkv", oldFullPath: null, kind: FileChangeKind.CreatedOrChanged, excludedFolderNames: []);

            // Assert
            var read = new List<FileChangeEvent>();

            while (watcher.Events.TryRead(out var raised))
            {
                read.Add(raised);
            }

            read.Select(static e => e.Kind).Should().Equal(
                [FileChangeKind.CreatedOrChanged, FileChangeKind.Deleted, FileChangeKind.CreatedOrChanged],
                "because the order of a change, a delete and a new change is what the consumer settles on");
            read[0].OccurredTimestamp.Should().Be(1,
                "because the event queued before the delete keeps its own write");
            read[2].OccurredTimestamp.Should().Be(time.Last,
                "because the last write after the delete is what the path's settle window starts from");
        }

        /// <summary>
        /// Writers race each other and the reader on the same path; the newest write must never be lost.
        /// </summary>
        [Test]
        public async Task Publish_WhileWritersRaceTheReader_NeverLosesTheNewestWrite()
        {
            // Arrange
            var time = new CountingTimeProvider();
            using var watcher = new FileSystemChangeWatcher(
                timeProvider: time,
                logger: NullLogger<FileSystemChangeWatcher>.Instance);
            var roundsLosingTheNewestWrite = 0;

            // Act - many short rounds, each ending in a check, because only the last write of a burst is
            // externally lost when it vanishes; a lost write in the middle is covered by the next one.
            for (var round = 0; round < 2_000; round++)
            {
                var newestRead = 0L;
                var isWriting = 1;

                var reader = Task.Run(() =>
                {
                    while (Volatile.Read(ref isWriting) == 1)
                    {
                        while (watcher.Events.TryRead(out var raised))
                        {
                            newestRead = Math.Max(newestRead, raised.OccurredTimestamp);
                        }
                    }
                });

                var writers = Enumerable.Range(0, 3).Select(_ => Task.Run(() =>
                {
                    for (var index = 0; index < 20; index++)
                    {
                        watcher.Publish(
                            fullPath: "/media/movies/copying.mkv",
                            oldFullPath: null,
                            kind: FileChangeKind.CreatedOrChanged,
                            excludedFolderNames: []);
                    }
                })).ToArray();

                await Task.WhenAll(writers);
                Volatile.Write(ref isWriting, 0);
                await reader;

                while (watcher.Events.TryRead(out var raised))
                {
                    newestRead = Math.Max(newestRead, raised.OccurredTimestamp);
                }

                if (newestRead != time.Last)
                {
                    roundsLosingTheNewestWrite++;
                }
            }

            // Assert
            roundsLosingTheNewestWrite.Should().Be(0,
                "because a write folded into an event the reader was taking must queue again rather than vanish");
            watcher.ConsumeResyncRequest().Should().BeFalse(
                "because writes to one file are one change, not a queue overflow");
        }

        [Test]
        public void PublishChanged_ForAPathInAnExcludedFolder_AnnouncesNothingWithoutAskingTheDisc()
        {
            // Arrange
            var logger = new EventIdLogger<FileSystemChangeWatcher>();
            using var watcher = new FileSystemChangeWatcher(
                timeProvider: TimeProvider.System,
                logger: logger);

            // Act - a preview the server writes into its own thumbnail folder.
            watcher.PublishChanged(
                fullPath: "/media/movies/.@__thumb/film.mkv.jpg",
                excludedFolderNames: [".@__thumb"]);

            // Assert
            watcher.Events.TryRead(out _).Should().BeFalse(
                "because nothing under an excluded folder is part of the library");
            logger.EventIds.Should().Equal([ExcludedChangeIgnoredEventId],
                "because the exclusion is decided before the folder test, which costs a stat per preview written");
        }

        [Test]
        public void PublishChanged_ForAPathAlreadyQueued_FoldsWithoutAskingTheDisc()
        {
            // Arrange
            var logger = new EventIdLogger<FileSystemChangeWatcher>();
            using var watcher = new FileSystemChangeWatcher(timeProvider: new CountingTimeProvider(), logger: logger);

            // A real folder, so the folder test would answer and log if it ran.
            var folder = Path.GetTempPath();
            watcher.Publish(folder, oldFullPath: null, kind: FileChangeKind.CreatedOrChanged, excludedFolderNames: []);

            // Act
            watcher.PublishChanged(fullPath: folder, excludedFolderNames: []);

            // Assert
            logger.EventIds.Should().Equal([ContentChangeCoalescedEventId],
                "because a write to a path already queued only folds, without the exclusion or folder test");
        }

        [Test]
        public void Start_ReturnsOnlyTheFoldersItAttachedTo()
        {
            // Arrange
            using var watcher = new FileSystemChangeWatcher(
                TimeProvider.System,
                NullLogger<FileSystemChangeWatcher>.Instance);

            var present = Directory.CreateTempSubdirectory("dlna-watch-").FullName;
            var absent = Path.Combine(present, "not-mounted-yet");

            try
            {
                // Act
                var attached = watcher.Start([present, absent], excludedFolderNames: []);

                // Assert
                attached.Should().BeEquivalentTo([present],
                    "because a folder that is not there cannot be watched, and the caller has to be able "
                    + "to tell that from having watched everything it asked for - comparing its own "
                    + "request against its own previous request always matched, so the folder stayed "
                    + "deaf for the life of the process");
            }
            finally
            {
                Directory.Delete(present, recursive: true);
            }
        }

        /// <summary>
        /// A restart has to leave the event stream open. Disposing completes the channel writer, so
        /// rebuilding a faulted watch by disposing and re-creating would have ended the consumer for
        /// good - the watch would come back and nothing would ever read from it again.
        /// </summary>
        [Test]
        public void Restart_KeepsTheEventStreamOpen()
        {
            // Arrange
            using var watcher = new FileSystemChangeWatcher(
                TimeProvider.System,
                NullLogger<FileSystemChangeWatcher>.Instance);

            // Act - no folders, so nothing is actually watched; the channel is what is under test.
            watcher.Restart(sourceFolders: [], excludedFolderNames: []);

            watcher.Publish(
                "/media/movies/after-restart.mkv",
                oldFullPath: null,
                kind: FileChangeKind.CreatedOrChanged,
                excludedFolderNames: []);

            // Assert
            watcher.Events.TryRead(out var raised).Should().BeTrue(
                "because a rebuilt watch writes to the same reader the consumer is already draining");
            raised!.FullPath.Should().Be("/media/movies/after-restart.mkv",
                "because the event published after the restart is the one that must arrive");
        }

        [Test]
        public void ConsumeRestartRequest_WithNoFault_IsFalse()
        {
            // Arrange
            using var watcher = new FileSystemChangeWatcher(
                TimeProvider.System,
                NullLogger<FileSystemChangeWatcher>.Instance);

            // Act
            var requested = watcher.ConsumeRestartRequest();

            // Assert
            requested.Should().BeFalse(
                "because a healthy watch must not be torn down and rebuilt on every tick");
        }

        [Test]
        public void RequestResync_AfterConsuming_AsksAgain()
        {
            // Arrange
            using var watcher = new FileSystemChangeWatcher(
                TimeProvider.System,
                NullLogger<FileSystemChangeWatcher>.Instance);

            watcher.RequestResync();
            _ = watcher.ConsumeResyncRequest();

            // Act - what the consumer does when the scan it triggered failed.
            watcher.RequestResync();

            // Assert
            watcher.ConsumeResyncRequest().Should().BeTrue(
                "because consuming clears the request before the scan has run, so a failed pass would "
                + "otherwise drop it for good and leave the index wrong with no further signal");
        }

        [Test]
        public void ConsumeResyncRequest_WithNothingDropped_ReturnsFalse()
        {
            // Arrange
            using var watcher = new FileSystemChangeWatcher(
                TimeProvider.System,
                NullLogger<FileSystemChangeWatcher>.Instance);

            // Act
            watcher.Publish(
                "/media/movies/one.mkv",
                oldFullPath: null,
                kind: FileChangeKind.CreatedOrChanged,
                excludedFolderNames: []);

            // Assert
            watcher.ConsumeResyncRequest().Should().BeFalse(
                "because a single event fits in the queue and needs no rescan");
        }

        [Test]
        public void ConsumeResyncRequest_ClearsTheFlag()
        {
            // Arrange
            using var watcher = new FileSystemChangeWatcher(
                TimeProvider.System,
                NullLogger<FileSystemChangeWatcher>.Instance);

            for (var index = 0; index < 10_050; index++)
            {
                watcher.Publish(
                    $"/media/movies/file-{index}.mkv",
                    oldFullPath: null,
                    kind: FileChangeKind.CreatedOrChanged,
                    excludedFolderNames: []);
            }

            // Act
            var first = watcher.ConsumeResyncRequest();
            var second = watcher.ConsumeResyncRequest();

            // Assert
            first.Should().BeTrue("because a rescan was requested");
            second.Should().BeFalse(
                "because consuming the request must clear it, or every later tick would rescan the "
                + "whole library for one historical overflow");
        }

        // Every reading is one more than the last, so a test can tell which write an event carries.
        private sealed class CountingTimeProvider : TimeProvider
        {
            private long _last;

            public long Last => Interlocked.Read(ref _last);

            public override long GetTimestamp()
            {
                return Interlocked.Increment(ref _last);
            }
        }
    }
}
