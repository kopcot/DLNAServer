using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Globalization;
using DlnaServer.Core.Dlna;

namespace DlnaServer.Upnp.Constants
{
    /// <summary>
    /// Builds the <c>res@protocolInfo</c> string a renderer uses to decide whether it can play a resource.
    /// </summary>
    /// <remarks>
    /// Every value and format here is reproduced from the reference exactly. This string is matched
    /// literally by renderers, and getting a field wrong is the difference between a file playing and a
    /// TV refusing it with no explanation.
    /// </remarks>
    public static class DlnaProtocolInfo
    {
        /// <summary>
        /// <b>DLNA.ORG_PN</b><br />
        /// Profile every generated thumbnail is advertised under, in DIDL-Lite and in the
        /// <c>contentFeatures.dlna.org</c> header alike.
        /// </summary>
        public const string ThumbnailProfileName = "JPEG_TN";

        /// <summary>
        /// The 24 zeros that follow the eight significant hex digits of <c>DLNA.ORG_FLAGS</c>.
        /// </summary>
        /// <remarks>
        /// The field is 32 characters wide and only the first byte-and-a-half carries anything; the rest
        /// is reserved and always sent as zeros.
        /// </remarks>
        private const string ReservedFlagDigits = "000000000000000000000000";

        /// <summary>
        /// <b>DLNA.ORG_OP</b> for everything this server serves.
        /// </summary>
        /// <remarks>
        /// Time-seek only, which renders as <c>01</c>. The reference advertises exactly this even though
        /// its media endpoint serves HTTP byte ranges, so <see cref="DlnaOrgOperation.ByteSeekSupported"/>
        /// is deliberately under-declared: the devices in use were validated against this value, and
        /// adding byte-seek changes how a renderer scrubs. That is why the flag is named here and left
        /// out rather than simply forgotten.
        /// </remarks>
        public static readonly string OperationTimeSeekOnly = Format(DlnaOrgOperation.TimeSeekSupported);

        /// <summary>
        /// <b>DLNA.ORG_CI</b> for the media itself.
        /// </summary>
        public static readonly string ContentIndexNone = Format(DlnaOrgContentIndex.NoSpecificIndex);

        /// <summary>
        /// <b>DLNA.ORG_CI</b> marking a resource as a thumbnail rather than the item.
        /// </summary>
        public static readonly string ContentIndexThumbnail = Format(DlnaOrgContentIndex.Thumbnail);

        /// <summary>
        /// <b>DLNA.ORG_FLAGS</b> for audio and video: it may be streamed while it arrives.
        /// </summary>
        /// <remarks>
        /// Resolves to <c>21F00000</c> plus the reserved zeros, which is byte for byte what the reference
        /// sends. Spelling the bits out is the point - the hexadecimal said nothing about which
        /// capabilities were being claimed, and a wrong bit here is a television refusing a file with no
        /// explanation.
        /// </remarks>
        public static readonly string FlagsStreaming = Format(
            DlnaOrgFlags.ByteSeekOperation
            | DlnaOrgFlags.StreamingTransferMode
            | DlnaOrgFlags.InteractiveTransferMode
            | DlnaOrgFlags.BackgroundTransferMode
            | DlnaOrgFlags.ConnectionStall
            | DlnaOrgFlags.DlnaV15);

        /// <summary>
        /// <b>DLNA.ORG_FLAGS</b> for images: fetched on demand, never streamed.
        /// </summary>
        /// <remarks>
        /// <see cref="FlagsStreaming"/> without <see cref="DlnaOrgFlags.StreamingTransferMode"/>, which
        /// resolves to <c>20F00000</c>. There is nothing to stream in a photograph.
        /// </remarks>
        public static readonly string FlagsInteractive = Format(
            DlnaOrgFlags.ByteSeekOperation
            | DlnaOrgFlags.InteractiveTransferMode
            | DlnaOrgFlags.BackgroundTransferMode
            | DlnaOrgFlags.ConnectionStall
            | DlnaOrgFlags.DlnaV15);

        /// <summary>
        /// How many resources outside the catalogue tables are kept - operator profiles and extension fallbacks.
        /// </summary>
        public const int MaxUncataloguedResources = 256;

        // Declared after the flags and fields above: static fields initialise in textual order, and every
        // table is built from them.
        private static readonly FrozenDictionary<DlnaMime, DlnaResourceProtocolInfo> _byMainProfile =
            DlnaMimeCatalog.All
                .Where(static info => info.MainProfileName is not null)
                .ToFrozenDictionary(
                    static info => info.Mime,
                    static info => BuildResource(info.Mime, dlnaProfileName: null, fileExtension: string.Empty));

        private static readonly FrozenDictionary<(DlnaMime, string), DlnaResourceProtocolInfo> _byProfile =
            DlnaMimeCatalog.All
                .SelectMany(static info => info.ProfileNames.Select(profile => (info.Mime, profile)))
                .Distinct()
                .ToFrozenDictionary(
                    static key => key,
                    static key => BuildResource(key.Mime, key.profile, fileExtension: string.Empty));

        private static readonly FrozenDictionary<(DlnaMime, string), DlnaResourceProtocolInfo> _byExtension =
            DlnaMimeCatalog.All
                .Where(static info => info.MainProfileName is null)
                .SelectMany(static info => info.FileExtensions.Select(extension => (info.Mime, extension)))
                .Distinct()
                .ToFrozenDictionary(
                    static key => key,
                    static key => BuildResource(key.Mime, dlnaProfileName: null, key.extension));

        private static readonly FrozenDictionary<(DlnaMime, string?), DlnaResourceProtocolInfo> _thumbnails =
            DlnaMimeCatalog.All
                .SelectMany(static info => new (DlnaMime, string?)[] { (info.Mime, null), (info.Mime, ThumbnailProfileName) })
                .ToFrozenDictionary(
                    static key => key,
                    static key => BuildThumbnail(key.Item1, key.Item2));

        private static readonly ConcurrentDictionary<ResourceKey, DlnaResourceProtocolInfo> _uncatalogued = new();

        private static int _uncataloguedCount;

        /// <summary>
        /// Whether content of this kind may be consumed as it arrives rather than fetched whole.
        /// </summary>
        /// <remarks>
        /// The single decision behind two wire fields: it picks between <see cref="FlagsStreaming"/> and
        /// <see cref="FlagsInteractive"/> for <c>DLNA.ORG_FLAGS</c>, and it is what
        /// <c>DlnaResponseHeaders</c> answers <c>transferMode.dlna.org</c> with. Those were separate
        /// switches keyed off different sets of members, and they disagreed for <see cref="DlnaMedia.Subtitle"/>
        /// and <see cref="DlnaMedia.Unknown"/> - flags claiming the streaming bit while the header said
        /// <c>Interactive</c>. A renderer compares the header against the <c>protocolInfo</c> it browsed
        /// with, so that is a refusal to play with no diagnostic.
        /// <para>
        /// Everything but an image, which is the reference's own test
        /// (<c>BrowseItemMapper.GetResourceProtocolInfo</c>) and not to be widened without it: the flag
        /// values here are matched literally by devices that were validated against them.
        /// </para>
        /// </remarks>
        public static bool IsStreamed(DlnaMedia media)
        {
            return media is not DlnaMedia.Image;
        }

        /// <summary>
        /// Renders <c>DLNA.ORG_FLAGS</c>: eight hex digits, then the reserved zeros.
        /// </summary>
        public static string Format(DlnaOrgFlags flags)
        {
            return ((ulong)flags).ToString("X8", CultureInfo.InvariantCulture) + ReservedFlagDigits;
        }

        /// <summary>
        /// Renders <c>DLNA.ORG_OP</c>: two binary digits, byte-seek first then time-seek.
        /// </summary>
        public static string Format(DlnaOrgOperation operation)
        {
            return ((short)operation).ToString("B2", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Renders <c>DLNA.ORG_CI</c>: a single decimal digit.
        /// </summary>
        public static string Format(DlnaOrgContentIndex contentIndex)
        {
            return ((short)contentIndex).ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Both forms of a playable resource's feature list - <c>res@protocolInfo</c> and the
        /// <c>contentFeatures.dlna.org</c> header - from the precomputed tables or the bounded cache.
        /// </summary>
        /// <param name="mime">The resource's MIME type.</param>
        /// <param name="dlnaProfileName">The configured profile, if any.</param>
        /// <param name="fileExtension">The file's extension, which names the profile when nothing else does.</param>
        /// <param name="wasCached">
        /// False when the value was built for this call only, because the cache for profiles the catalogue
        /// does not know is full. The value returned is the right one either way.
        /// </param>
        /// <remarks>
        /// Shape: <c>http-get:*:&lt;mime&gt;:DLNA.ORG_PN=&lt;profile&gt;;DLNA.ORG_OP=01;DLNA.ORG_CI=0;DLNA.ORG_FLAGS=&lt;flags&gt;</c>,
        /// and the header is that string without its transport and MIME fields. Both come from one construction
        /// because a renderer compares the header against the <c>protocolInfo</c> it browsed with, and a mismatch
        /// - a differing seek or flags field - is a refusal to play with no diagnostic. When no profile is
        /// configured the reference falls back to the upper-cased extension without its dot, so that is kept.
        /// <para>
        /// Every catalogue MIME, with no profile or with each profile the catalogue lists for it, is built once
        /// by <see cref="BuildResource"/>, the same function a miss calls - so a cached value cannot differ
        /// from a fresh one. What is left is an operator's own profile or an extension fallback, held in a
        /// cache of at most <see cref="MaxUncataloguedResources"/> entries.
        /// </para>
        /// </remarks>
        public static DlnaResourceProtocolInfo GetResource(
            DlnaMime mime,
            string? dlnaProfileName,
            string fileExtension,
            out bool wasCached)
        {
            ArgumentNullException.ThrowIfNull(fileExtension);

            wasCached = true;
            ResourceKey key;

            // The same three branches ResolveProfile takes, so each key holds exactly what decides the value.
            if (!string.IsNullOrWhiteSpace(dlnaProfileName))
            {
                if (_byProfile.TryGetValue((mime, dlnaProfileName), out var byProfile))
                {
                    return byProfile;
                }

                key = new ResourceKey(mime, dlnaProfileName, Extension: null);
            }
            else if (_byMainProfile.TryGetValue(mime, out var byMainProfile))
            {
                return byMainProfile;
            }
            else
            {
                if (_byExtension.TryGetValue((mime, fileExtension), out var byExtension))
                {
                    return byExtension;
                }

                key = new ResourceKey(mime, Profile: null, fileExtension);
            }

            if (_uncatalogued.TryGetValue(key, out var uncatalogued))
            {
                return uncatalogued;
            }

            var resource = BuildResource(mime, dlnaProfileName, fileExtension);

            // ponytail: the cap is checked before the add, so racing callers can pass it by a few entries.
            if (Volatile.Read(ref _uncataloguedCount) >= MaxUncataloguedResources)
            {
                wasCached = false;

                return resource;
            }

            if (_uncatalogued.TryAdd(key, resource))
            {
                _ = Interlocked.Increment(ref _uncataloguedCount);
            }

            return resource;
        }

        /// <summary>
        /// Builds both forms of a playable resource's feature list, every time - the one construction the
        /// cached values come from.
        /// </summary>
        public static DlnaResourceProtocolInfo BuildResource(DlnaMime mime, string? dlnaProfileName, string fileExtension)
        {
            ArgumentNullException.ThrowIfNull(fileExtension);

            var profile = ResolveProfile(mime, dlnaProfileName, fileExtension);

            var flags = IsStreamed(mime.ToMedia())
                ? FlagsStreaming
                : FlagsInteractive;

            return Pair(
                mime,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"DLNA.ORG_PN={profile};DLNA.ORG_OP={OperationTimeSeekOnly};DLNA.ORG_CI={ContentIndexNone};DLNA.ORG_FLAGS={flags}"));
        }

        /// <summary>
        /// Builds both forms of a thumbnail resource's feature list, every time - the one construction the
        /// cached values come from.
        /// </summary>
        public static DlnaResourceProtocolInfo BuildThumbnail(DlnaMime mime, string? dlnaProfileName)
        {
            var profile = dlnaProfileName ?? mime.ToMainProfileName() ?? string.Empty;

            return Pair(
                mime,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"DLNA.ORG_PN={profile};DLNA.ORG_OP=00;DLNA.ORG_CI={ContentIndexThumbnail};DLNA.ORG_FLAGS={FlagsInteractive}"));
        }

        /// <summary>
        /// Builds the <c>protocolInfo</c> value for a thumbnail resource.
        /// </summary>
        /// <remarks>
        /// Thumbnails advertise no seek support and always use the interactive flags.
        /// </remarks>
        public static string ForThumbnail(DlnaMime mime, string? dlnaProfileName)
        {
            return Thumbnail(mime, dlnaProfileName).ProtocolInfo;
        }

        /// <summary>
        /// Builds the <c>protocolInfo</c> value for a subtitle or lyrics resource.
        /// </summary>
        /// <remarks>
        /// The fourth field is a bare <c>*</c>: a subtitle has no DLNA profile, and renderers that read
        /// subtitles from DIDL-Lite match on the MIME alone.
        /// </remarks>
        public static string ForSubtitle(DlnaMime mime)
        {
            return string.Create(CultureInfo.InvariantCulture, $"http-get:*:{mime.ToMimeString()}:*");
        }

        /// <summary>
        /// <b>contentFeatures.dlna.org</b><br />
        /// The header form of <see cref="ForThumbnail"/>, carrying the thumbnail content-index marker.
        /// </summary>
        public static string ContentFeaturesForThumbnail(DlnaMime mime, string? dlnaProfileName)
        {
            return Thumbnail(mime, dlnaProfileName).ContentFeatures;
        }

        /// <summary>
        /// Both forms of a thumbnail resource's feature list: precomputed for every catalogue MIME with no
        /// profile or <see cref="ThumbnailProfileName"/>, the only two any preview is advertised with.
        /// </summary>
        /// <remarks>
        /// Anything else is built per call rather than cached, since nothing in the server asks for it.
        /// </remarks>
        public static DlnaResourceProtocolInfo Thumbnail(DlnaMime mime, string? dlnaProfileName)
        {
            return _thumbnails.TryGetValue((mime, dlnaProfileName), out var thumbnail)
                ? thumbnail
                : BuildThumbnail(mime, dlnaProfileName);
        }

        /// <summary>
        /// <b>SourceProtocolInfo</b><br />
        /// Builds the comma-separated list ConnectionManager's <c>GetProtocolInfo</c> reports as
        /// <c>Source</c>: what this server can serve, one entry per distinct MIME type.
        /// </summary>
        /// <remarks>
        /// The fourth field is a wildcard rather than a <c>DLNA.ORG_PN</c> profile. A renderer matches an
        /// item's <c>res@protocolInfo</c> against these entries, so listing literal profiles would
        /// require an entry per profile and reject anything not enumerated - where <c>*</c> says "any
        /// profile of this MIME type", which is what is actually true.
        /// </remarks>
        public static string BuildSourceList(IEnumerable<DlnaMime> mimes)
        {
            ArgumentNullException.ThrowIfNull(mimes);

            var entries = new SortedSet<string>(StringComparer.Ordinal);

            foreach (var mime in mimes)
            {
                _ = entries.Add($"http-get:*:{mime.ToMimeString()}:*");
            }

            return string.Join(',', entries);
        }

        // The header form, and protocolInfo as transport, any network, MIME and that same feature list.
        private static DlnaResourceProtocolInfo Pair(DlnaMime mime, string contentFeatures)
        {
            return new DlnaResourceProtocolInfo(
                string.Create(CultureInfo.InvariantCulture, $"http-get:*:{mime.ToMimeString()}:{contentFeatures}"),
                contentFeatures);
        }

        private static string ResolveProfile(DlnaMime mime, string? dlnaProfileName, string fileExtension)
        {
            if (!string.IsNullOrWhiteSpace(dlnaProfileName))
            {
                return dlnaProfileName;
            }

            if (mime.ToMainProfileName() is string fromCatalog)
            {
                return fromCatalog;
            }

            return fileExtension.TrimStart('.').ToUpperInvariant();
        }

        // A profile, or the extension the profile falls back to - never both, so equal keys build equal values.
        private readonly record struct ResourceKey(DlnaMime Mime, string? Profile, string? Extension);
    }
}
