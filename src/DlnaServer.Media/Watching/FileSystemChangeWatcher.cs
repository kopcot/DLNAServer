using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Channels;
using DlnaServer.Core.Contracts;
using DlnaServer.Core.Contracts.Watching;
using DlnaServer.Core.Files;

namespace DlnaServer.Media.Watching
{
    /// <inheritdoc cref="IFileSystemChangeWatcher"/>
    internal sealed partial class FileSystemChangeWatcher : IFileSystemChangeWatcher, IDisposable
    {
        /// <summary>
        /// Upper bound on queued events.
        /// </summary>
        /// <remarks>
        /// Bounded on purpose. The reference used an unbounded channel, so copying a few thousand files
        /// into a watched folder queued an unbounded number of events and the memory to hold them.
        /// When this fills, further events are dropped and a full rescan is requested instead - losing
        /// individual events is recoverable, unbounded growth on a memory-constrained NAS is not.
        /// </remarks>
        private const int QueueCapacity = 10_000;

        /// <summary>
        /// Raised events land in the OS buffer first; a larger buffer loses fewer of them during a burst.
        /// </summary>
        private const int WatcherBufferSize = 64 * 1024;

        // ConcurrentBag, not List: Start appends from the caller's thread while Dispose enumerates from
        // whichever thread the container disposes on, and a fast stop threw "Collection was modified" out
        // of ServiceProvider.DisposeAsync while leaking the inotify handle of any watcher added after the
        // snapshot - which matters on the restart path.
        private readonly ConcurrentBag<FileSystemWatcher> _watchers = [];

        private readonly Channel<FileChangeEvent> _channel;
        private readonly CoalescingReader _reader;

        /// <summary>
        /// Content changes still in the channel, per path: the event that carries it and the newest write.
        /// </summary>
        /// <remarks>
        /// A fast copy raises one <c>Changed</c> per write. Each one used to take a slot, so a copy past
        /// <see cref="QueueCapacity"/> writes within a tick forced a full pass while the file was still being
        /// written. A repeat now only moves the newest write forward, which the reader hands out with the event.
        /// </remarks>
        private readonly ConcurrentDictionary<string, QueuedChange> _queuedChanges = new(StringComparer.Ordinal);

        private readonly TimeProvider _timeProvider;
        private readonly ILogger<FileSystemChangeWatcher> _logger;
        private int _resyncRequested;
        private int _restartRequested;

        public FileSystemChangeWatcher(TimeProvider timeProvider, ILogger<FileSystemChangeWatcher> logger)
        {
            _timeProvider = timeProvider;
            _logger = logger;

            _channel = Channel.CreateBounded<FileChangeEvent>(
                new BoundedChannelOptions(QueueCapacity)
                {
                    SingleReader = true,
                    SingleWriter = false,
                    // Wait, not DropWrite. The dropping modes make TryWrite return TRUE while discarding
                    // the item, so the queue-full branch below - the one that asks for a full rescan -
                    // could never run: a bulk copy past QueueCapacity silently lost events and the index
                    // drifted with nothing logged. TryWrite never blocks on any FullMode, so this is safe
                    // to call from a FileSystemWatcher callback thread. MediaCacheBacklog documents the
                    // same trap and has always used Wait.
                    FullMode = BoundedChannelFullMode.Wait,
                });
            _reader = new CoalescingReader(this);
        }

        public ChannelReader<FileChangeEvent> Events => _reader;

        public bool ConsumeResyncRequest()
        {
            return Interlocked.Exchange(ref _resyncRequested, 0) != 0;
        }

        public bool ConsumeRestartRequest()
        {
            return Interlocked.Exchange(ref _restartRequested, 0) != 0;
        }

        public IReadOnlyList<string> Restart(
            IReadOnlyList<string> sourceFolders,
            IReadOnlyList<string> excludedFolderNames)
        {
            StopWatchers();

            return Start(sourceFolders, excludedFolderNames);
        }

        public IReadOnlyList<string> Start(
            IReadOnlyList<string> sourceFolders,
            IReadOnlyList<string> excludedFolderNames)
        {
            ArgumentNullException.ThrowIfNull(sourceFolders);
            ArgumentNullException.ThrowIfNull(excludedFolderNames);

            // Returned rather than discarded, because a folder that is absent right now is skipped and
            // the caller had no way to find out. Its own record of what it asked for then matched what it
            // asked for last time, forever, so the watch was never rebuilt and that folder stayed deaf
            // for the life of the process - with nothing scheduled to notice, since UsePeriodicRescan
            // ships off.
            var attached = new List<string>(sourceFolders.Count);

            foreach (var folder in sourceFolders)
            {
                if (!Directory.Exists(folder))
                {
                    LogFolderNotAttached(folder);
                    continue;
                }

                var watcher = new FileSystemWatcher(folder)
                {
                    IncludeSubdirectories = true,
                    // Honoured only by the Windows ReadDirectoryChangesW backend; the Linux inotify
                    // implementation ignores it entirely, so in production the burst-loss mitigation is the
                    // resync escalation below, not this.
                    InternalBufferSize = WatcherBufferSize,
                    NotifyFilter = NotifyFilters.FileName
                        | NotifyFilters.DirectoryName
                        | NotifyFilters.LastWrite
                        | NotifyFilters.Size,
                };

                watcher.Created += (_, args) => Publish(args.FullPath, null, FileChangeKind.CreatedOrChanged, excludedFolderNames);
                watcher.Changed += (_, args) => PublishChanged(args.FullPath, excludedFolderNames);
                watcher.Deleted += (_, args) => Publish(args.FullPath, null, FileChangeKind.Deleted, excludedFolderNames);
                watcher.Renamed += (_, args) => Publish(args.FullPath, args.OldFullPath, FileChangeKind.Renamed, excludedFolderNames);
                watcher.Error += (_, args) => OnWatcherError(folder, args.GetException());

                try
                {
                    watcher.EnableRaisingEvents = true;
                }
                catch
                {
                    // An exhausted inotify limit throws here, and the watcher was not yet in the bag, so
                    // nothing would ever have disposed it - one leaked handle per failed restart.
                    watcher.Dispose();
                    throw;
                }

                _watchers.Add(watcher);
                attached.Add(folder);

                LogWatching(folder);
            }

            return attached;
        }

        public void Dispose()
        {
            StopWatchers();

            // Only on disposal, never on a restart: completing the writer ends the consumer's stream for
            // good, and a rebuilt watch has to keep feeding the same reader.
            _ = _channel.Writer.TryComplete();
        }

        private void StopWatchers()
        {
            // Drains the bag rather than iterating then clearing. Start appends from the caller's thread,
            // so a snapshot taken here could miss a watcher added meanwhile and leak its inotify handle -
            // the same race the ConcurrentBag comment above records for Dispose.
            while (_watchers.TryTake(out var watcher))
            {
                watcher.EnableRaisingEvents = false;
                watcher.Dispose();
            }
        }

        // internal rather than private so the queue-full escalation can be tested. That escalation was
        // unreachable dead code, and this project's own rule is that a guard must be observed working -
        // driving it through a real FileSystemWatcher would mean a flaky, timing-dependent test.
        internal void Publish(
            string fullPath,
            string? oldFullPath,
            FileChangeKind kind,
            IReadOnlyList<string> excludedFolderNames)
        {
            if (PathExclusion.IsExcluded(fullPath, excludedFolderNames))
            {
                // The destination is hidden, so there is nothing to announce arriving - but a rename OUT
                // of the library still has to be announced leaving, and testing only the new path threw
                // the whole event away. That is how a QNAP delete looks: the file is moved into
                // @Recycle, a default exclusion that lives INSIDE the source folder and therefore inside
                // the watched tree, so inotify reports MOVED_FROM/MOVED_TO as one Renamed event. The row
                // survived, and the item stayed listed and unplayable on the television until some
                // unrelated change happened to trigger a full pass.
                if (oldFullPath is not null && !PathExclusion.IsExcluded(oldFullPath, excludedFolderNames))
                {
                    ForgetQueuedChange(oldFullPath);
                    Write(new FileChangeEvent(oldFullPath, null, FileChangeKind.Deleted, _timeProvider.GetTimestamp()));
                }

                return;
            }

            // _timeProvider, not DateTime.UtcNow: the settle window is measured against this stamp, so
            // mixing the two left it as the one part of this service a test clock could not drive. A
            // monotonic reading rather than the wall clock, because an NTP step must not decide whether
            // a file has finished copying - see FileChangeEvent.
            var timestamp = _timeProvider.GetTimestamp();

            if (IsContentChange(kind, oldFullPath))
            {
                PublishContentChange(fullPath, timestamp);
                return;
            }

            // A delete or rename ends the run of writes before it: a write after it is a new change, and folding
            // it into the event queued before the delete would date the path by a write the delete already ended.
            ForgetQueuedChange(fullPath);

            if (oldFullPath is not null)
            {
                ForgetQueuedChange(oldFullPath);
            }

            Write(new FileChangeEvent(fullPath, oldFullPath, kind, timestamp));
        }

        // Queues a content change, or folds it into the one already queued for the same path.
        private void PublishContentChange(string fullPath, long timestamp)
        {
            FileChangeEvent? raised = null;

            // Lock-free: a reader taking the queued entry between the read and the update fails TryUpdate, and
            // the next round queues a fresh event instead of updating one nobody will read.
            while (true)
            {
                if (_queuedChanges.TryGetValue(fullPath, out var queued))
                {
                    // A writer racing this one may already have folded in a later write; never move it back.
                    if (queued.NewestTimestamp >= timestamp
                        || _queuedChanges.TryUpdate(fullPath, new QueuedChange(queued.Owner, timestamp), queued))
                    {
                        LogContentChangeCoalesced(fullPath);
                        return;
                    }

                    continue;
                }

                raised ??= new FileChangeEvent(fullPath, null, FileChangeKind.CreatedOrChanged, timestamp);

                if (_queuedChanges.TryAdd(fullPath, new QueuedChange(raised, timestamp)))
                {
                    break;
                }
            }

            if (!Write(raised))
            {
                // Not queued, so nothing will ever read the entry; the rescan Write asked for covers the change.
                // By owner, not by value: a racing writer may have folded a later write in meanwhile.
                _ = TakeOwnedEntry(fullPath, raised);
            }
        }

        private void ForgetQueuedChange(string fullPath)
        {
            // The queued event keeps its own timestamp; only later writes stop folding into it.
            _ = _queuedChanges.TryRemove(fullPath, out _);
        }

        /// <summary>
        /// Publishes a content change, unless the path is a folder.
        /// </summary>
        /// <remarks>
        /// Windows raises <c>Changed</c> on a folder whenever an entry inside it is created, renamed or deleted,
        /// and that entry raises its own event - so the folder's own event carries nothing new, and a junk file
        /// dropped into a media folder still cost a full pass through it. A folder's <c>Created</c>,
        /// <c>Renamed</c> and <c>Deleted</c> still go through: a folder moved in brings files that raise nothing
        /// of their own. <c>internal</c> for the same reason as <see cref="Publish"/>.
        /// </remarks>
        internal void PublishChanged(
            string fullPath,
            IReadOnlyList<string> excludedFolderNames)
        {
            // A write to a path already queued only folds, so it skips both tests: a copy raises one per write.
            if (_queuedChanges.ContainsKey(fullPath))
            {
                PublishContentChange(fullPath, _timeProvider.GetTimestamp());
                return;
            }

            // Before the folder test: a change has no old path, so Publish would drop an excluded one anyway,
            // and the server's own preview writes into .@__thumb each cost a stat here first.
            if (PathExclusion.IsExcluded(fullPath, excludedFolderNames))
            {
                LogExcludedChangeIgnored(fullPath);
                return;
            }

            if (Directory.Exists(fullPath))
            {
                LogFolderChangeIgnored(fullPath);
                return;
            }

            Publish(fullPath, oldFullPath: null, FileChangeKind.CreatedOrChanged, excludedFolderNames);
        }

        private bool Write(FileChangeEvent raised)
        {
            if (_channel.Writer.TryWrite(raised))
            {
                return true;
            }

            // The queue is full. Individual events are now unreliable, so ask for a full rescan rather
            // than let the index drift silently.
            RequestResync();

            return false;
        }

        /// <summary>
        /// The OS buffer overflowed, so an unknown number of events were lost.
        /// </summary>
        private void OnWatcherError(string folder, Exception exception)
        {
            LogWatcherError(folder, exception.Message);
            RequestResync();

            // The watch itself may be dead, not merely behind. On Linux an inotify queue overflow tears
            // the running instance down, and the folder was then deaf for the rest of the process
            // lifetime - one log line, then new media silently stopped appearing. Requested rather than
            // done here: this runs on the callback thread of the watcher that would be disposed.
            if (Interlocked.Exchange(ref _restartRequested, 1) == 0)
            {
                LogRestartRequested(folder);
            }
        }

        public void RequestResync()
        {
            if (Interlocked.Exchange(ref _resyncRequested, 1) == 0)
            {
                LogResyncRequested();
            }
        }

        private static bool IsContentChange(FileChangeKind kind, string? oldFullPath)
        {
            return kind == FileChangeKind.CreatedOrChanged && oldFullPath is null;
        }

        // The event as the consumer sees it: a content change carries the newest write folded into it.
        private FileChangeEvent TakeNewestWrite(FileChangeEvent raised)
        {
            if (!IsContentChange(raised.Kind, raised.OldFullPath))
            {
                return raised;
            }

            // Only the event that owns the entry takes it. An older event for the same path, queued before a
            // delete, keeps its own timestamp, and the entry stays for the event queued after the delete.
            var queued = TakeOwnedEntry(raised.FullPath, raised);

            return queued is null || queued.NewestTimestamp == raised.OccurredTimestamp
                ? raised
                : raised with { OccurredTimestamp = queued.NewestTimestamp };
        }

        // Removes the path's entry if, and only if, owner owns it - whatever write was folded in last.
        private QueuedChange? TakeOwnedEntry(string fullPath, FileChangeEvent owner)
        {
            while (_queuedChanges.TryGetValue(fullPath, out var queued) && ReferenceEquals(queued.Owner, owner))
            {
                if (_queuedChanges.TryRemove(KeyValuePair.Create(fullPath, queued)))
                {
                    return queued;
                }
            }

            return null;
        }

        /// <summary>
        /// The channel's reader, handing each content change out with the newest write folded into it.
        /// </summary>
        private sealed class CoalescingReader : ChannelReader<FileChangeEvent>
        {
            private readonly FileSystemChangeWatcher _owner;

            public CoalescingReader(FileSystemChangeWatcher owner)
            {
                _owner = owner;
            }

            public override Task Completion => _owner._channel.Reader.Completion;

            public override bool TryRead([MaybeNullWhen(false)] out FileChangeEvent item)
            {
                if (!_owner._channel.Reader.TryRead(out var raised))
                {
                    item = null;
                    return false;
                }

                item = _owner.TakeNewestWrite(raised);
                return true;
            }

            public override ValueTask<bool> WaitToReadAsync(CancellationToken cancellationToken = default)
            {
                return _owner._channel.Reader.WaitToReadAsync(cancellationToken);
            }
        }

        // A class, so the dictionary compares entries by reference: FileChangeEvent is a record, and two
        // equal-valued events would let a stale TryUpdate or TryRemove act on an entry it does not own.
        private sealed class QueuedChange
        {
            public QueuedChange(FileChangeEvent owner, long newestTimestamp)
            {
                Owner = owner;
                NewestTimestamp = newestTimestamp;
            }

            public FileChangeEvent Owner { get; }

            public long NewestTimestamp { get; }
        }
    }
}
