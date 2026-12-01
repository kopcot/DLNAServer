using DlnaServer.Core.Dlna;

namespace DlnaServer.Core.Contracts
{
    /// <summary>
    /// A media file as a request for its bytes needs it: where it is, what to call it on the wire, and
    /// whether the byte cache may hold it.
    /// </summary>
    /// <remarks>
    /// A slimmer twin of <see cref="MediaFileDto"/> for <c>/fileserver/file</c> and <c>/admin/media/file</c>,
    /// which a renderer asks for once per byte range - tens of times per film. The full record joins the
    /// folder, the video and the preview and runs the four default-audio-track subqueries to fill columns
    /// no response carries; this one reads eight. The decision and its measurement are ADR 0052, and every
    /// member is pinned to the full record's member of the same name and type by the repository tests.
    /// </remarks>
    public sealed record MediaFileDeliveryDto
    {
        /// <summary>
        /// Stable external identifier, the one in the request URL. Also what the linked subtitles are
        /// looked up by.
        /// </summary>
        public required Guid PublicId { get; init; }

        /// <summary>
        /// Absolute path of the media file: what is streamed, and the byte cache's key.
        /// </summary>
        public required string FullPath { get; init; }

        /// <summary>
        /// <b>Content-Type</b>, and the <b>contentFeatures.dlna.org</b> header's MIME.
        /// </summary>
        public required DlnaMime Mime { get; init; }

        /// <summary>
        /// <b>contentFeatures.dlna.org</b> <c>DLNA.ORG_PN</c><br />
        /// DLNA profile advertised for the file. Null falls back to the MIME default.
        /// </summary>
        public string? DlnaProfileName { get; init; }

        /// <summary>
        /// The file's extension, which the advertised profile is resolved from alongside the MIME.
        /// </summary>
        public required string Extension { get; init; }

        /// <summary>
        /// Size of the file in bytes, compared with the byte cache's per-file limit.
        /// </summary>
        public required long SizeInBytes { get; init; }

        /// <summary>
        /// True once the file failed to be read into the byte cache, so it is served from disc without
        /// another attempt until its content changes.
        /// </summary>
        public required bool IsExcludedFromCache { get; init; }

        /// <summary>
        /// <b>CaptionInfo.sec</b><br />
        /// True when a subtitle file is linked, so a Samsung television's caption request is worth a lookup.
        /// </summary>
        public required bool HasSubtitleFiles { get; init; }
    }
}
