namespace DlnaServer.Host.Indexing
{
    internal sealed partial class LibraryIndexer
    {
        [LoggerMessage(
            EventId = 1,
            Level = LogLevel.Information,
            Message = "Library scan started over {SourceFolderCount} source folder(s)")]
        private partial void LogScanStarted(int sourceFolderCount);

        [LoggerMessage(
            EventId = 2,
            Level = LogLevel.Information,
            Message = "Library scan finished: +{FilesAdded} added, ~{FilesUpdated} changed, "
                + "-{FilesRemoved} file(s) removed, +{DirectoriesAdded} and -{DirectoriesRemoved} directory(ies); "
                + "index now holds {TotalFiles} file(s) in {TotalDirectories} directory(ies)")]
        private partial void LogScanFinished(
            int filesAdded,
            int filesUpdated,
            int filesRemoved,
            int directoriesAdded,
            int directoriesRemoved,
            int totalFiles,
            int totalDirectories);

        [LoggerMessage(
            EventId = 3,
            Level = LogLevel.Debug,
            Message = "Skipped '{FilePath}': its directory '{DirectoryPath}' is not indexed")]
        private partial void LogParentDirectoryMissing(string filePath, string directoryPath);

        [LoggerMessage(
            EventId = 4,
            Level = LogLevel.Debug,
            Message = "'{FilePath}' changed on disk and will be reprocessed")]
        private partial void LogFileChanged(string filePath);

        [LoggerMessage(
            EventId = 5,
            Level = LogLevel.Information,
            Message = "'{DirectoryPath}' re-rooted to match configuration; source folder: {IsSourceRoot}")]
        private partial void LogDirectoryReRooted(string directoryPath, bool isSourceRoot);

        [LoggerMessage(
            EventId = 6,
            Level = LogLevel.Warning,
            Message = "Reconciliation was skipped and nothing was removed from the index, because these "
                + "source folder(s) cannot be read: {UnusableFolders}. Reconciling now would delete every "
                + "indexed row under them. Fix the folder(s); the next scan reconciles normally")]
        private partial void LogReconcileSkipped(string unusableFolders);

        [LoggerMessage(
            EventId = 15,
            Level = LogLevel.Warning,
            Message = "Reconciliation stopped part-way and removes nothing more this pass, because these "
                + "source folder(s) became unreadable while it ran: {UnusableFolders}. Rows already "
                + "reconciled stay as they are; the next scan reconciles normally once the folder(s) are back")]
        private partial void LogReconcileHalted(string unusableFolders);

        [LoggerMessage(
            EventId = 8,
            Level = LogLevel.Warning,
            Message = "'{FilePath}' could not be read, so its row was kept rather than removed. The file "
                + "may be gone or its folder may merely be unreadable, and the two are not the same "
                + "thing: only a definite absence is allowed to delete an indexed row")]
        private partial void LogFileAbsenceUnknown(string filePath);

        [LoggerMessage(
            EventId = 7,
            Level = LogLevel.Warning,
            Message = "Stopped pruning empty folders after {PassCount} passes with removals still "
                + "happening. One pass collapses one folder level, so either the library is nested past "
                + "that depth or a folder's parent chain forms a cycle. The next scan continues from here")]
        private partial void LogPruneIncomplete(int passCount);

        [LoggerMessage(
            EventId = 9,
            Level = LogLevel.Information,
            Message = "First fill of source folder(s) {Folders} - indexed dates come from the filesystem, "
                + "so Recently added stays meaningful across a rebuild.")]
        private partial void LogFirstFill(string folders);

        [LoggerMessage(
            EventId = 10,
            Level = LogLevel.Information,
            Message = "'{OldFullPath}' has been renamed to '{NewFullPath}' - the same library entry "
                + "follows it, keeping its identifier, its metadata and the date it was added")]
        private partial void LogFileRenamed(string oldFullPath, string newFullPath);

        [LoggerMessage(
            EventId = 11,
            Level = LogLevel.Debug,
            Message = "The preview '{FilePath}' left behind by a moved file could not be deleted "
                + "({Reason})")]
        private partial void LogThumbnailCleanupFailed(string filePath, string reason);

        [LoggerMessage(
            EventId = 12,
            Level = LogLevel.Information,
            Message = "'{OldFullPath}' has moved to '{NewFullPath}' - the same library entry follows it, "
                + "keeping its identifier, its metadata and the date it was added")]
        private partial void LogFileMoved(string oldFullPath, string newFullPath);

        [LoggerMessage(
            EventId = 13,
            Level = LogLevel.Warning,
            Message = "No source folders are configured, so {Folders} is being served as a fallback. "
                + "{KeptCount} indexed folder(s) outside it were kept rather than removed - a missing or "
                + "emptied config.json is not a decision to stop sharing them. Set "
                + "Dlna.Library.SourceFolders to reconcile normally")]
        private partial void LogFallbackKeptUncoveredFolders(string folders, int keptCount);

        [LoggerMessage(
            EventId = 14,
            Level = LogLevel.Information,
            Message = "Subtitles: {LinkedCount} file(s) newly linked to their media, {UnlinkedCount} link(s) dropped")]
        private partial void LogSubtitlesLinked(int linkedCount, int unlinkedCount);

        /// <summary>
        /// Error, not Warning: the index now disagrees with the disc until an operator decides, and this
        /// line is the only place that says so.
        /// </summary>
        [LoggerMessage(
            EventId = 16,
            Level = LogLevel.Error,
            Message = "Removals held back under '{SourceFolder}': this scan would remove {RowsToDelete} of its "
                + "{IndexedRows} indexed row(s) - {FilesToDelete} file(s) and {FoldersToDelete} folder(s) - which "
                + "is more than a quarter and at least 200. That is what a failed mount looks like, so nothing "
                + "under it was removed, pruned or unlinked. If those files really are gone, "
                + "POST /manage/allowNextDeletions, or press 'Allow the next scan to remove them' on the admin "
                + "Maintenance page, and the next scan removes them once")]
        private partial void LogRemovalHeldBack(
            string sourceFolder,
            int rowsToDelete,
            int indexedRows,
            int filesToDelete,
            int foldersToDelete);

        /// <summary>
        /// Warning: the removal limit was deliberately bypassed, and a later reader of the log needs to see
        /// that it was the override and not a defect that let these removals through. Logged before the
        /// deletes, so it says what is let through, not what was removed - a halt can still stop them.
        /// </summary>
        [LoggerMessage(
            EventId = 17,
            Level = LogLevel.Warning,
            Message = "Removals {Group} are let past the removal limit by the one-time override: up to "
                + "{RowsToDelete} of {IndexedRows} indexed row(s) are to be removed")]
        private partial void LogRemovalOverridden(
            string group,
            int rowsToDelete,
            int indexedRows);

        [LoggerMessage(
            EventId = 18,
            Level = LogLevel.Information,
            Message = "The one-time removal override was used up by this scan with nothing to let through")]
        private partial void LogOverrideUnused();

        [LoggerMessage(
            EventId = 19,
            Level = LogLevel.Debug,
            Message = "Removal check {Group}: {RowsToDelete} of {IndexedRows} indexed row(s) ({FilesToDelete} "
                + "file(s), {FoldersToDelete} folder(s)) - within the limit")]
        private partial void LogRemovalWithinLimit(
            string group,
            int rowsToDelete,
            int indexedRows,
            int filesToDelete,
            int foldersToDelete);

        /// <summary>
        /// Error, as <see cref="LogRemovalHeldBack"/>. Its own event because the usual cause is different:
        /// a source folder taken out of the configuration rather than a failed mount.
        /// </summary>
        [LoggerMessage(
            EventId = 20,
            Level = LogLevel.Error,
            Message = "Removals held back outside every configured source folder: this scan would remove "
                + "{RowsToDelete} of the {IndexedRows} indexed row(s) no configured source folder covers any "
                + "more - {FilesToDelete} file(s) and {FoldersToDelete} folder(s) - which is more than a "
                + "quarter and at least 200. Taking a source folder out of the configuration, or narrowing "
                + "it, removes everything indexed under it; nothing was removed, pruned or unlinked. If that "
                + "is what you meant, POST /manage/allowNextDeletions, or press 'Allow the next scan to remove them' "
                + "on the admin Maintenance page, and the next scan removes them once")]
        private partial void LogUncoveredRemovalHeldBack(
            int rowsToDelete,
            int indexedRows,
            int filesToDelete,
            int foldersToDelete);

        /// <summary>
        /// Information: the pass that starts after the override was armed has taken it, whatever it finds.
        /// </summary>
        [LoggerMessage(
            EventId = 21,
            Level = LogLevel.Information,
            Message = "This scan took the one-time removal override: groups over the removal limit will be "
                + "let through once it reaches the removal check")]
        private partial void LogOverrideTaken();

        /// <summary>
        /// Warning: the operator armed the override for a scan that never got to use it, and has to arm it
        /// again once the cause is gone - a silent loss would read as the override not working.
        /// </summary>
        [LoggerMessage(
            EventId = 22,
            Level = LogLevel.Warning,
            Message = "The one-time removal override was used up by a scan that {Reason} before its removal "
                + "check, so nothing went past the removal limit. Arm it again once the source folders are "
                + "back if the files really are gone")]
        private partial void LogOverrideSpentUnused(string reason);

        // EventId 23 is retired, not free: it logged a held-back source folder being hidden by clearing its
        // stored flag, which MediaDirectoryRepository.GetSourceRootsAsync now does on read (its EventId 1).

        /// <summary>
        /// Warning: the override was spent on a removal a halt then cut short, and it is not re-armed - the
        /// rest of the removal is held back again until the operator arms it once more.
        /// </summary>
        [LoggerMessage(
            EventId = 24,
            Level = LogLevel.Warning,
            Message = "The removal the one-time override let past the removal limit was cut short after "
                + "{FilesRemoved} file(s) and {FoldersRemoved} folder(s), because a source folder turned "
                + "unusable. The override is used up; arm it again once the source folders are back if the "
                + "rest really is gone")]
        private partial void LogOverrideCutShort(
            int filesRemoved,
            int foldersRemoved);

        /// <summary>
        /// Warning, as <see cref="LogOverrideCutShort"/>: the same spent override, stopped by a cancellation or a
        /// failure rather than a halt, so how much was removed is not known here.
        /// </summary>
        [LoggerMessage(
            EventId = 25,
            Level = LogLevel.Warning,
            Message = "The removal the one-time override let past the removal limit was stopped part-way by a "
                + "cancellation or a failure. The override is used up; arm it again if the rest really is gone")]
        private partial void LogOverrideStoppedByFailure(Exception exception);

        /// <summary>
        /// Debug: the end-of-pass totals came from the reconcile walks, so no <c>COUNT(*)</c> ran.
        /// </summary>
        [LoggerMessage(
            EventId = 26,
            Level = LogLevel.Debug,
            Message = "Index totals taken from the reconcile walks: {TotalFiles} file(s), {TotalDirectories} folder(s)")]
        private partial void LogTotalsDerived(int totalFiles, int totalDirectories);

        /// <summary>
        /// Debug: the end-of-pass totals were counted, and why the walks could not supply them.
        /// </summary>
        [LoggerMessage(
            EventId = 27,
            Level = LogLevel.Debug,
            Message = "Index totals counted from the database because {Reason}")]
        private partial void LogTotalsCounted(string reason);

        /// <summary>
        /// Debug: one batch of the scan, and how many of its paths had to be read from disc.
        /// </summary>
        [LoggerMessage(
            EventId = 28,
            Level = LogLevel.Debug,
            Message = "Scan batch of {PathCount} path(s): {KnownCount} already indexed, {DescribedCount} read from disc")]
        private partial void LogScanBatchDescribed(int pathCount, int knownCount, int describedCount);

        /// <summary>
        /// Trace: a folder was listed once to answer every absence question a reconcile page asks of it.
        /// </summary>
        [LoggerMessage(
            EventId = 29,
            Level = LogLevel.Trace,
            Message = "Listed '{Directory}' for absence checks: {EntryCount} entries")]
        private partial void LogFolderListedForAbsence(string directory, int entryCount);

        /// <summary>
        /// Debug: a folder asked about for absence checks is gone, so every indexed file in it is absent.
        /// </summary>
        [LoggerMessage(
            EventId = 30,
            Level = LogLevel.Debug,
            Message = "'{Directory}' is gone, so every file indexed in it counts as absent")]
        private partial void LogFolderGoneForAbsence(string directory);

        /// <summary>
        /// Debug: a folder could not be listed for absence checks, so nothing in it counts as absent.
        /// </summary>
        [LoggerMessage(
            EventId = 31,
            Level = LogLevel.Debug,
            Message = "'{Directory}' could not be listed ({Reason}), so no file indexed in it counts as absent")]
        private partial void LogFolderUnreadableForAbsence(string directory, string reason);

        /// <summary>
        /// Debug: a pass completed without changing a file, folder or subtitle link, so the library was not marked.
        /// </summary>
        [LoggerMessage(
            EventId = 32,
            Level = LogLevel.Debug,
            Message = "Index pass changed nothing, so the library change signal was left as it is")]
        private partial void LogUnchangedPassNotMarked();
    }
}
