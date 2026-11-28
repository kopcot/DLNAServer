namespace DlnaServer.Persistence.Repositories
{
    internal sealed partial class MediaDirectoryRepository
    {
        /// <summary>
        /// Debug: why a folder still indexed as a source folder is missing from Browse's root and the
        /// Library page, beside the configured folders in the form they were compared in - a mismatch
        /// between the two spellings is the likely cause. One line per listing that left something out.
        /// </summary>
        [LoggerMessage(
            EventId = 1,
            Level = LogLevel.Debug,
            Message = "{Count} indexed source folder(s) left out of the source-folder listing because no "
                + "configured source folder covers them: {DirectoryPaths}; configured, as compared: {ConfiguredFolders}")]
        private partial void LogUnconfiguredSourceRootsSkipped(
            int count,
            IReadOnlyList<string> directoryPaths,
            IReadOnlyList<string> configuredFolders);
    }
}
