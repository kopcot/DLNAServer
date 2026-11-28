namespace DlnaServer.Core.Contracts
{
    /// <summary>
    /// The minimum needed to reconcile one indexed directory against the filesystem.
    /// </summary>
    public sealed record IndexedDirectoryDto
    {
        public required Guid PublicId { get; init; }

        public required string FullPath { get; init; }

        /// <summary>
        /// Whether the row is listed as a source folder - so a reconcile can tell a source folder that
        /// configuration no longer names from an ordinary folder beneath one.
        /// </summary>
        public required bool IsSourceRoot { get; init; }
    }
}
