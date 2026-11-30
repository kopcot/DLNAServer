using DlnaServer.Core.Configuration;
using DlnaServer.Core.Contracts;

namespace DlnaServer.Host.Indexing
{
    /// <summary>
    /// Where a file's preview image lives.
    /// </summary>
    /// <remarks>
    /// Extracted from <c>MediaProcessingHostedService</c> when Browse gained a second reason to know the
    /// answer: it warms a folder's previews into the byte cache as it replies. Two copies of this rule
    /// would drift, and the failure would be silent - a wrong path simply prefetches nothing.
    /// </remarks>
    internal static class ThumbnailPath
    {
        /// <summary>
        /// Extension used when the configured thumbnail format names none.
        /// </summary>
        public const string DefaultExtension = ".jpg";

        /// <summary>
        /// The path of the preview image for a media file: in the thumbnail folder beside it, or in the
        /// central cache when there is no such folder.
        /// </summary>
        /// <remarks>
        /// Takes the three values the rule reads rather than a record, so the processing worker's full
        /// <see cref="MediaFileDto"/> and Browse's <see cref="MediaFileBrowseDto"/> resolve through the
        /// same code.
        /// </remarks>
        public static string Resolve(
            Guid publicId,
            string fullPath,
            string fileName,
            DlnaOptions options,
            string extension)
        {
            ArgumentNullException.ThrowIfNull(fullPath);
            ArgumentNullException.ThrowIfNull(fileName);
            ArgumentNullException.ThrowIfNull(options);

            var subFolder = options.Thumbnails.SubFolderName;

            if (!string.IsNullOrWhiteSpace(subFolder)
                && Path.GetDirectoryName(fullPath) is { Length: > 0 } mediaFolder)
            {
                // Beside the media, as the reference does: Films/.@__thumb/Film.mkv.jpg. The name keeps
                // the media file's own extension, so Film.mkv and Film.mp4 in one folder do not collide.
                // Scanning skips the folder by name, which is what stops these being re-ingested as media.
                return Path.Combine(mediaFolder, subFolder, fileName + extension);
            }

            // Central cache: no per-folder home to write into, so two levels of fan-out keep any single
            // directory from holding 20,000 entries, which some filesystems handle badly.
            var key = publicId.ToString("N");

            return Path.Combine(
                options.Thumbnails.CacheDirectory,
                key[..2],
                key[2..4],
                key + extension);
        }
    }
}
