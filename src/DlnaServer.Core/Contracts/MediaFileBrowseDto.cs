using DlnaServer.Core.Dlna;

namespace DlnaServer.Core.Contracts
{
    /// <summary>
    /// A media file as a ContentDirectory Browse describes it: the columns a DIDL-Lite item is built from,
    /// plus the path and file name that locate its preview image.
    /// </summary>
    /// <remarks>
    /// A slimmer twin of <see cref="MediaFileDto"/>, which also carries the columns a television never
    /// sees - the processing stamps, suppression flags, failure counts, the file's modification date, the
    /// row's own indexing date, the cache flag and whether the container holds subtitle streams. Browse
    /// projects this instead so it does not read them on every page; what that saves is measured in
    /// <c>docs/history.md</c> section 6zv, and the decision is ADR 0043. Every other reader, including the
    /// JSON of <c>manage/directory</c>, keeps the full record - except a media request, which reads
    /// <see cref="MediaFileDeliveryDto"/> (ADR 0052).
    /// <para>
    /// The audio fields come from the same default track the full projection picks - flagged default
    /// first, then container order - which the repository tests pin across every copy of the projection.
    /// </para>
    /// </remarks>
    public sealed record MediaFileBrowseDto
    {
        /// <summary>
        /// <b>item@id</b><br />
        /// Stable external identifier: the DIDL-Lite ObjectID, and the key of the <c>res</c> URL a renderer
        /// streams from.
        /// </summary>
        public required Guid PublicId { get; init; }

        /// <summary>
        /// Absolute path of the media file. Not written to the wire; it locates the preview image beside it.
        /// </summary>
        public required string FullPath { get; init; }

        /// <summary>
        /// File name with its extension. Not written to the wire; it names the preview image.
        /// </summary>
        public required string FileName { get; init; }

        /// <summary>
        /// <b>dc:title</b><br />
        /// Title shown to renderers, normally the file name without its extension.
        /// </summary>
        public required string Title { get; init; }

        /// <summary>
        /// The file's extension, which the <c>res@protocolInfo</c> profile is resolved from alongside the MIME.
        /// </summary>
        public required string Extension { get; init; }

        /// <summary>
        /// <b>item@parentID</b> in a <c>BrowseMetadata</c> reply<br />
        /// The folder the file lives in, or <see langword="null"/> for a file directly under the root.
        /// </summary>
        public Guid? DirectoryPublicId { get; init; }

        /// <summary>
        /// <b>res@protocolInfo</b><br />
        /// The MIME type advertised in the protocol info, and what decides the fallback preview.
        /// </summary>
        public required DlnaMime Mime { get; init; }

        /// <summary>
        /// <b>res@protocolInfo</b> <c>DLNA.ORG_PN</c><br />
        /// DLNA profile advertised for the file. Null falls back to the MIME default.
        /// </summary>
        public string? DlnaProfileName { get; init; }

        /// <summary>
        /// <b>upnp:class</b><br />
        /// What kind of item a renderer lists the file as.
        /// </summary>
        public required DlnaItemClass UpnpClass { get; init; }

        /// <summary>
        /// <b>res@size</b><br />
        /// Size of the file in bytes.
        /// </summary>
        public required long SizeInBytes { get; init; }

        /// <summary>
        /// <b>res@duration</b><br />
        /// How long the file plays for: the video track's duration, else the default audio track's, or
        /// null when its metadata has not been read.
        /// </summary>
        public TimeSpan? Duration { get; init; }

        /// <summary>
        /// <b>res@resolution</b>, width half<br />
        /// Pixel width of the video stream, or <see langword="null"/> when there is not one.
        /// </summary>
        public int? Width { get; init; }

        /// <summary>
        /// <b>res@resolution</b>, height half<br />
        /// Pixel height of the video stream, or <see langword="null"/> when there is not one.
        /// </summary>
        public int? Height { get; init; }

        /// <summary>
        /// <b>res@bitrate</b><br />
        /// Bits per second reported by the container for the video stream. The attribute is in bytes per
        /// second, so it is converted where it is written.
        /// </summary>
        public long? Bitrate { get; init; }

        /// <summary>
        /// <b>res@nrAudioChannels</b><br />
        /// Channel count of the default audio track, or <see langword="null"/> when there is not one.
        /// </summary>
        public int? AudioChannels { get; init; }

        /// <summary>
        /// <b>res@sampleFrequency</b><br />
        /// Samples per second of the default audio track, or <see langword="null"/> when there is not one.
        /// </summary>
        public int? AudioSampleRate { get; init; }

        /// <summary>
        /// <b>upnp:audioCodec</b><br />
        /// Codec name of the default audio track, as the container reports it.
        /// </summary>
        public string? AudioCodec { get; init; }

        /// <summary>
        /// <b>upnp:videoCodec</b><br />
        /// Codec name of the video stream, as the container reports it.
        /// </summary>
        public string? VideoCodec { get; init; }

        /// <summary>
        /// <b>dc:date</b><br />
        /// The file's date, which a Browse sorted by date orders on.
        /// </summary>
        public required DateTime FileCreatedUtc { get; init; }

        /// <summary>
        /// Whether a subtitle or lyrics file is linked to the file. Not written itself: it decides whether a
        /// page queries the links that become the subtitle <b>res</b> elements and <b>sec:CaptionInfoEx</b>.
        /// </summary>
        public required bool HasSubtitleFiles { get; init; }

        /// <summary>
        /// <b>upnp:albumArtURI</b> and <b>upnp:icon</b><br />
        /// External identifier of the generated thumbnail, when one exists; without one the item points at a
        /// generic icon, or at an image itself.
        /// </summary>
        public Guid? ThumbnailPublicId { get; init; }
    }
}
