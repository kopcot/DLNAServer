using System.Globalization;
using System.Text;
using System.Xml;
using DlnaServer.Core.Contracts;
using DlnaServer.Core.Dlna;
using DlnaServer.Core.Subtitles;
using DlnaServer.Upnp.Constants;
using DlnaServer.Upnp.Didl;
using DlnaServer.Upnp.Ssdp;

namespace DlnaServer.Host.Upnp.Control
{
    /// <summary>
    /// Turns indexed files and directories into DIDL-Lite objects.
    /// </summary>
    /// <remarks>
    /// Resource URLs are built against the local endpoint the request arrived on, so a multi-homed
    /// server hands each renderer a URL reachable from the interface it is actually using.
    /// </remarks>
    internal static partial class DidlMapper
    {
        /// <summary>
        /// Identifier the UPnP root container is addressed by.
        /// </summary>
        public const string RootObjectId = "0";

        // A folder of forty language variants must not make every Browse of it forty resources longer.
        private const int MaxSubtitleResources = 8;

        private const int ExtensionBufferLength = 32;

        /// <summary>
        /// Maps a directory, declaring <paramref name="parentId"/> as its parent.
        /// </summary>
        /// <remarks>
        /// The parent is supplied rather than derived because it depends on why the object is being
        /// returned. In a <c>BrowseDirectChildren</c> listing of container C every object must declare
        /// <c>parentID</c> = C, whatever its position in the tree; in a <c>BrowseMetadata</c> reply the
        /// object describes itself and declares its real parent. See <see cref="ParentIdOf(MediaFileBrowseDto)"/>.
        /// </remarks>
        public static DidlContainer MapContainer(
            MediaDirectoryDto directory,
            string endpoint,
            string parentId,
            DidlOptionalProperties properties)
        {
            ArgumentNullException.ThrowIfNull(directory);

            var folderIcon = properties.AlbumArt || properties.Icon
                ? $"http://{endpoint}/icon/folder.jpg"
                : null;

            return new DidlContainer
            {
                ObjectId = directory.PublicId.ToString(),
                ParentId = parentId,
                Class = DlnaItemClass.Container.ToUpnpClass(),
                Title = ToXmlText(directory.Name),
                Searchable = "1",
                AlbumArtUri = properties.AlbumArt
                    ? folderIcon
                    : null,
                Icon = properties.Icon
                    ? folderIcon
                    : null,
            };
        }

        /// <summary>
        /// Maps a file, declaring <paramref name="parentId"/> as its parent.
        /// </summary>
        /// <remarks>
        /// Getting this wrong is what hid the library from a television. The root listing surfaces the
        /// most recently indexed files alongside the source folders, and those files were declaring the
        /// directory they physically live in - so a renderer browsing container <c>0</c> received objects
        /// claiming to belong somewhere else. VLC ignores that; an LG television showed the server and no
        /// content at all. The reference gets it right by construction: it stamps the root's own
        /// identifier on every object it returns from a root listing.
        /// </remarks>
        /// <param name="file">The file.</param>
        /// <param name="endpoint">The endpoint resource URLs are built against.</param>
        /// <param name="parentId">The <c>parentID</c> the item declares.</param>
        /// <param name="subtitles">The file's offerable subtitles, in the order they are offered.</param>
        /// <param name="properties">The optional properties the filter asked for; the others are never built.</param>
        /// <param name="logger">Where a protocolInfo built outside the cache is reported, at Debug.</param>
        public static DidlItem MapItem(
            MediaFileBrowseDto file,
            string endpoint,
            string parentId,
            IReadOnlyList<SubtitleFileDto> subtitles,
            DidlOptionalProperties properties,
            ILogger logger)
        {
            ArgumentNullException.ThrowIfNull(file);
            ArgumentNullException.ThrowIfNull(subtitles);
            ArgumentNullException.ThrowIfNull(logger);

            var protocolInfo = DlnaProtocolInfo.GetResource(file.Mime, file.DlnaProfileName, file.Extension, out var wasCached);

            if (!wasCached)
            {
                LogProtocolInfoNotCached(
                    logger,
                    file.Mime,
                    file.DlnaProfileName,
                    file.Extension,
                    DlnaProtocolInfo.MaxUncataloguedResources);
            }

            var thumbnail = ResolveThumbnail(file, endpoint);
            var caption = properties.CaptionInfo
                ? PreferredCaption(subtitles)
                : null;

            // Sized for the media and every subtitle it can carry, so the list never grows.
            var resources = new List<DidlResource>(1 + Math.Min(subtitles.Count, MaxSubtitleResources))
            {
                new DidlResource
                {
                    ProtocolInfo = protocolInfo.ProtocolInfo,
                    Size = file.SizeInBytes.ToString(CultureInfo.InvariantCulture),

                    // A renderer reads these three to show a running time and to drive its seek bar.
                    // Without duration most televisions show no length and either disable scrubbing
                    // or guess at it, and the reference emits all three - so their absence was a
                    // wire divergence, not a simplification.
                    Duration = file.Duration is { } duration
                        ? BrowseRequest.FormatDuration(duration)
                        : null,
                    Resolution = FormatResolution(file.Width, file.Height),
                    Bitrate = FormatBitrate(file.Bitrate),

                    // Both are named in the Browse filter an LG sends, alongside res@resolution and
                    // res@bitrate, and the reference emits both - so their absence was a wire
                    // divergence rather than a simplification. They were declared on DidlResource
                    // from the start and never assigned by anything.
                    AudioChannels = FormatCount(file.AudioChannels),
                    SampleFrequency = FormatCount(file.AudioSampleRate),
                    Url = $"http://{endpoint}/fileserver/file/{file.PublicId}",
                },
            };

            var captionUrl = AddSubtitleResources(resources, subtitles, endpoint, caption);

            return new DidlItem
            {
                ObjectId = file.PublicId.ToString(),
                ParentId = parentId,
                Class = file.UpnpClass.ToUpnpClass(),
                Title = ToXmlText(file.Title),
                Date = properties.Date
                    ? file.FileCreatedUtc.ToString("O", CultureInfo.InvariantCulture)
                    : null,
                Resources = resources,
                VideoCodec = ToXmlTextOrNull(file.VideoCodec),
                AudioCodec = ToXmlTextOrNull(file.AudioCodec),
                ThumbnailResource = thumbnail is { } preview
                    ? new DidlResource
                    {
                        ProtocolInfo = preview.ProtocolInfo,
                        Url = preview.Url,
                    }
                    : null,
                AlbumArtUri = properties.AlbumArt
                    ? thumbnail?.Url
                    : null,
                Icon = properties.Icon
                    ? thumbnail?.Url
                    : null,
                CaptionInfo = caption is null
                    ? null
                    : new DidlCaptionInfo
                    {
                        Type = BareLowerExtension(Path.GetExtension(caption.RelativePath.AsSpan())),
                        Url = captionUrl ?? SubtitleUrl(endpoint, caption),
                    },
            };
        }

        /// <summary>
        /// The endpoint that resource URLs are built against, for a request that arrived on
        /// <paramref name="connection"/>.
        /// </summary>
        /// <remarks>
        /// Resolved through the device registry rather than taken straight from the connection, for two
        /// reasons. It guarantees the URL uses an address the server actually advertised over SSDP, so a
        /// renderer is never handed one it cannot reach. And it avoids emitting a raw IPv6 address, which
        /// would need bracketing to be a valid URL - a request arriving on the IPv6 loopback otherwise
        /// produces <c>http://::1:26852/...</c>, which no client can parse. Never the <c>Host</c> header:
        /// that is whatever the caller chose to send.
        /// </remarks>
        public static string ResolveEndpoint(
            IUpnpDeviceRegistry devices,
            ConnectionInfo? connection,
            int fallbackPort)
        {
            ArgumentNullException.ThrowIfNull(devices);

            var port = connection?.LocalPort ?? fallbackPort;

            try
            {
                var identity = devices.Resolve(connection?.LocalIpAddress);

                return $"{identity.Address}:{port}";
            }
            catch (InvalidOperationException)
            {
                // No advertised interface - only reachable over loopback, so say so plainly.
                return $"127.0.0.1:{port}";
            }
        }

        /// <summary>
        /// Where a renderer fetches a linked subtitle.
        /// </summary>
        /// <remarks>
        /// Ends in the subtitle's own extension: some televisions decide whether a URL is a subtitle they
        /// can read by how it ends, and the file server ignores that part of the path.
        /// </remarks>
        public static string SubtitleUrl(string endpoint, SubtitleFileDto subtitle)
        {
            ArgumentNullException.ThrowIfNull(subtitle);

            return SubtitleUrl(endpoint, subtitle.PublicId, Path.GetExtension(subtitle.RelativePath.AsSpan()));
        }

        /// <summary>
        /// The links whose type is still a configured subtitle type - the ones <c>GetSubtitle</c> will serve.
        /// </summary>
        /// <remarks>
        /// A type removed on Settings drops its links only at the next scan, while the file server refuses
        /// them at once. Filtering here keeps a television from being offered a subtitle that then 404s in
        /// between. Returns the list it was given when nothing is left out, which is the usual case.
        /// </remarks>
        public static IReadOnlyList<SubtitleFileDto> Offerable(
            IReadOnlyList<SubtitleFileDto> subtitles,
            IReadOnlyDictionary<string, DlnaMedia> subtitleTypes)
        {
            ArgumentNullException.ThrowIfNull(subtitles);
            ArgumentNullException.ThrowIfNull(subtitleTypes);

            for (var i = 0; i < subtitles.Count; i++)
            {
                if (!SubtitleMatcher.IsLinkablePath(subtitles[i].RelativePath, subtitleTypes))
                {
                    return subtitles.Where(s => SubtitleMatcher.IsLinkablePath(s.RelativePath, subtitleTypes)).ToArray();
                }
            }

            return subtitles;
        }

        /// <summary>
        /// The one subtitle a Samsung television is told about, which reads a single subtitle from
        /// <c>sec:CaptionInfoEx</c> or the <c>CaptionInfo.sec</c> header: the first SRT, the format it is
        /// surest to show, or else the first subtitle.
        /// </summary>
        public static SubtitleFileDto? PreferredCaption(IReadOnlyList<SubtitleFileDto> subtitles)
        {
            ArgumentNullException.ThrowIfNull(subtitles);

            SubtitleFileDto? chosen = null;

            foreach (var subtitle in subtitles)
            {
                if (subtitle.RelativePath.EndsWith(".srt", StringComparison.OrdinalIgnoreCase))
                {
                    return subtitle;
                }

                chosen ??= subtitle;
            }

            return chosen;
        }

        /// <summary>
        /// The container an object actually belongs to, for a reply that describes the object itself.
        /// </summary>
        public static string ParentIdOf(MediaFileBrowseDto file)
        {
            ArgumentNullException.ThrowIfNull(file);

            return file.DirectoryPublicId?.ToString() ?? RootObjectId;
        }

        /// <inheritdoc cref="ParentIdOf(MediaFileBrowseDto)"/>
        public static string ParentIdOf(MediaDirectoryDto directory)
        {
            ArgumentNullException.ThrowIfNull(directory);

            return directory.ParentDirectoryPublicId?.ToString() ?? RootObjectId;
        }

        /// <summary>
        /// Preview image for an item, falling back to a generic icon when none has been generated.
        /// </summary>
        /// <remarks>
        /// An image with no thumbnail yet points at the image itself, which is what the reference does -
        /// a renderer showing a full-size photo as its own preview is better than showing nothing.
        /// </remarks>
        private static ThumbnailReference? ResolveThumbnail(MediaFileBrowseDto file, string endpoint)
        {
            // Generated previews are written as .jpg, so this arm and the two icon arms are genuinely
            // JPEG and carry the thumbnail profile.
            if (file.ThumbnailPublicId is Guid thumbnailId)
            {
                return new ThumbnailReference(
                    $"http://{endpoint}/fileserver/thumbnail/{thumbnailId}",
                    DlnaProtocolInfo.ForThumbnail(DlnaMime.ImageJpeg, DlnaProtocolInfo.ThumbnailProfileName));
            }

            return file.Mime.ToMedia() switch
            {
                // The image itself, which is whatever it is - a PNG, a GIF, a BMP. This used to be
                // advertised as image/jpeg with DLNA.ORG_PN=JPEG_TN regardless, so a renderer was told
                // one type and handed another. A null profile lets ForThumbnail resolve the right one
                // from the MIME rather than asserting a JPEG profile over it.
                DlnaMedia.Image => new ThumbnailReference(
                    $"http://{endpoint}/fileserver/file/{file.PublicId}",
                    DlnaProtocolInfo.ForThumbnail(file.Mime, dlnaProfileName: null)),
                DlnaMedia.Video => new ThumbnailReference(
                    $"http://{endpoint}/icon/fileMovie.jpg",
                    DlnaProtocolInfo.ForThumbnail(DlnaMime.ImageJpeg, DlnaProtocolInfo.ThumbnailProfileName)),
                DlnaMedia.Audio => new ThumbnailReference(
                    $"http://{endpoint}/icon/fileAudio.jpg",
                    DlnaProtocolInfo.ForThumbnail(DlnaMime.ImageJpeg, DlnaProtocolInfo.ThumbnailProfileName)),
                _ => null,
            };
        }

        /// <summary>
        /// A preview URL together with the protocolInfo of what actually answers at it.
        /// </summary>
        private readonly record struct ThumbnailReference(string Url, string ProtocolInfo);

        // Both dimensions or neither: a renderer handed "1920x" reads it as malformed and some drop the
        // whole res element rather than just the attribute.
        private static string? FormatResolution(int? width, int? height)
        {
            if (width is not > 0 || height is not > 0)
            {
                return null;
            }

            return string.Create(CultureInfo.InvariantCulture, $"{width.Value}x{height.Value}");
        }

        // DIDL-Lite defines res@bitrate in BYTES per second while containers report bits, so this is the
        // one place the eight matters. Getting it wrong by that factor is what makes a renderer decide the
        // network cannot keep up and refuse to start a stream.
        private static string? FormatBitrate(long? bitsPerSecond)
        {
            if (bitsPerSecond is not > 0)
            {
                return null;
            }

            return (bitsPerSecond.Value / 8).ToString(CultureInfo.InvariantCulture);
        }

        /// <remarks>
        /// Zero is treated as absent, not as a value. ffprobe reports 0 channels or a 0 sample rate for a
        /// track it could not read properly, and <c>nrAudioChannels="0"</c> tells a renderer the file has
        /// no audio - which is worse than telling it nothing, because omitting the attribute leaves it
        /// free to find out for itself when it opens the stream.
        /// </remarks>
        private static string? FormatCount(int? value)
        {
            if (value is not > 0)
            {
                return null;
            }

            return value.Value.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Text safe to put in a DIDL-Lite element, with characters XML cannot represent removed.
        /// </summary>
        /// <remarks>
        /// Titles come off a volume anyone can write to, and a byte such as <c>0x01</c> is legal in a
        /// POSIX filename, legal UTF-8, and illegal in XML 1.0. <see cref="XmlWriter"/> throws on one -
        /// and because the SOAP <c>Result</c> is a property getter invoked while the response body is
        /// already being written, the status and headers are on the wire before it does, so no exception
        /// handler can turn it into a fault: the renderer gets a torn connection. One such file made
        /// every Browse of its folder fail, and since the root listing carries recently-added files it
        /// took the whole library with it.
        /// <para>
        /// Escaping is not an option - these characters have no XML representation - and nor is turning
        /// <see cref="XmlWriterSettings.CheckCharacters"/> off, which would emit bytes a renderer's parser
        /// rejects instead. Dropping them is the only thing that leaves a document on the wire.
        /// </para>
        /// </remarks>
        private static string ToXmlText(string value)
        {
            if (IsXmlSafe(value))
            {
                return value;
            }

            var kept = new StringBuilder(value.Length);

            for (var index = 0; index < value.Length; index++)
            {
                if (char.IsHighSurrogate(value[index]) && char.IsSurrogatePair(value, index))
                {
                    _ = kept.Append(value[index]).Append(value[index + 1]);
                    index++;
                    continue;
                }

                if (XmlConvert.IsXmlChar(value[index]))
                {
                    _ = kept.Append(value[index]);
                }
            }

            return kept.ToString();
        }

        /// <remarks>
        /// A codec name reaches us from ffprobe rather than from a filename, so it is far less likely to
        /// carry a character XML cannot hold - but it is still external input written into the same
        /// document, and the failure mode is the whole Browse response tearing mid-write.
        /// </remarks>
        private static string? ToXmlTextOrNull(string? value)
        {
            return string.IsNullOrEmpty(value)
                ? null
                : ToXmlText(value);
        }

        /// <remarks>
        /// Separate so the overwhelmingly common case - a title that is already valid - costs one scan
        /// and no allocation.
        /// </remarks>
        private static bool IsXmlSafe(string value)
        {
            for (var index = 0; index < value.Length; index++)
            {
                if (char.IsHighSurrogate(value[index]) && char.IsSurrogatePair(value, index))
                {
                    index++;
                    continue;
                }

                if (!XmlConvert.IsXmlChar(value[index]))
                {
                    return false;
                }
            }

            return true;
        }

        /// <returns>The URL given to <paramref name="caption"/>, when it is one of the subtitles added.</returns>
        private static string? AddSubtitleResources(
            List<DidlResource> resources,
            IReadOnlyList<SubtitleFileDto> subtitles,
            string endpoint,
            SubtitleFileDto? caption)
        {
            string? captionUrl = null;
            var mapped = 0;

            for (var index = 0; index < subtitles.Count; index++)
            {
                if (mapped == MaxSubtitleResources)
                {
                    break;
                }

                var subtitle = subtitles[index];
                var extension = Path.GetExtension(subtitle.RelativePath);

                if (DlnaMimeCatalog.TryGetByFileExtension(extension, out var mime))
                {
                    mapped++;

                    var url = SubtitleUrl(endpoint, subtitle.PublicId, extension);

                    resources.Add(new DidlResource
                    {
                        ProtocolInfo = DlnaProtocolInfo.ForSubtitle(mime),
                        Url = url,
                    });

                    if (ReferenceEquals(subtitle, caption))
                    {
                        captionUrl = url;
                    }
                }
            }

            return captionUrl;
        }

        private static string SubtitleUrl(string endpoint, Guid publicId, ReadOnlySpan<char> extension)
        {
            Span<char> buffer = stackalloc char[ExtensionBufferLength];

            return string.Create(
                CultureInfo.InvariantCulture,
                $"http://{endpoint}/fileserver/subtitle/{publicId}.{LowerBare(extension, buffer)}");
        }

        private static string BareLowerExtension(ReadOnlySpan<char> extension)
        {
            Span<char> buffer = stackalloc char[ExtensionBufferLength];

            return new string(LowerBare(extension, buffer));
        }

        // The extension without its dot, lower-cased into the buffer. An extension comes from a file name, so it is
        // short; a longer one is lowered into an array of its own and still gets the same answer.
        private static ReadOnlySpan<char> LowerBare(ReadOnlySpan<char> extension, Span<char> buffer)
        {
            var bare = extension.TrimStart('.');
            var lowered = bare.Length <= buffer.Length
                ? buffer
                : new char[bare.Length];
            var length = bare.ToLowerInvariant(lowered);

            return lowered[..length];
        }
    }
}
