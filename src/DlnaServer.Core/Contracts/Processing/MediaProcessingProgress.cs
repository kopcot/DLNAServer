namespace DlnaServer.Core.Contracts.Processing
{
    /// <summary>
    /// Whether a file still has details or a preview coming - the one rule the processing service claims work
    /// by and the admin pages wait on.
    /// </summary>
    /// <remarks>
    /// A half is awaited while it is not suppressed, its stamp is not the file's content stamp, and it has
    /// failed fewer than <see cref="MaxFailureCount"/> times. A half that reached the cap is given up and is
    /// never attempted again until its counter is reset, so nothing should wait for it.
    /// </remarks>
    public static class MediaProcessingProgress
    {
        /// <summary>
        /// Attempts before a half of a file's processing is given up.
        /// </summary>
        /// <remarks>
        /// The pending-work index filter repeats this number (ADR 0051); a test ties the two together.
        /// </remarks>
        public const int MaxFailureCount = 3;

        public static bool IsMetadataAwaited(MediaFileDto file)
        {
            ArgumentNullException.ThrowIfNull(file);

            return !file.IsMetadataSuppressed
                && file.MetadataStamp != file.ContentStamp
                && file.MetadataFailureCount < MaxFailureCount;
        }

        /// <remarks>
        /// Says nothing about whether a preview is wanted for this kind of file: the processing service
        /// answers that from configuration, and stamps a file that wants none so it stops being awaited.
        /// </remarks>
        public static bool IsThumbnailAwaited(MediaFileDto file)
        {
            ArgumentNullException.ThrowIfNull(file);

            return !file.IsThumbnailSuppressed
                && file.ThumbnailStamp != file.ContentStamp
                && file.ThumbnailFailureCount < MaxFailureCount;
        }

        public static bool IsAwaitingProcessing(MediaFileDto file)
        {
            return IsMetadataAwaited(file) || IsThumbnailAwaited(file);
        }
    }
}
