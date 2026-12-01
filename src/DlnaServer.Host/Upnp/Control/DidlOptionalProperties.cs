namespace DlnaServer.Host.Upnp.Control
{
    /// <summary>
    /// Which of the optional DIDL-Lite properties a Browse <c>Filter</c> asked for - the only ones a filter can
    /// leave out, so the mapper never builds one only to drop it.
    /// </summary>
    /// <param name="Date"><b>dc:date</b>, on items.</param>
    /// <param name="AlbumArt"><b>upnp:albumArtURI</b>, on items and containers.</param>
    /// <param name="Icon"><b>upnp:icon</b>, on items and containers.</param>
    /// <param name="CaptionInfo"><b>sec:CaptionInfoEx</b>, on items.</param>
    internal readonly record struct DidlOptionalProperties(bool Date, bool AlbumArt, bool Icon, bool CaptionInfo)
    {
        internal const string DateProperty = "dc:date";
        internal const string AlbumArtProperty = "upnp:albumArtURI";
        internal const string IconProperty = "upnp:icon";
        internal const string CaptionInfoProperty = "sec:CaptionInfoEx";

        /// <summary>
        /// Everything: a <c>*</c> filter, and every <c>BrowseMetadata</c> reply, which has never been filtered.
        /// </summary>
        public static readonly DidlOptionalProperties All = new(Date: true, AlbumArt: true, Icon: true, CaptionInfo: true);

        /// <summary>
        /// What <paramref name="request"/>'s filter names, asked once per Browse rather than once per object.
        /// </summary>
        public static DidlOptionalProperties For(BrowseRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);

            return request.IncludesAllProperties
                ? All
                : new DidlOptionalProperties(
                    Date: request.Includes(DateProperty),
                    AlbumArt: request.Includes(AlbumArtProperty),
                    Icon: request.Includes(IconProperty),
                    CaptionInfo: request.Includes(CaptionInfoProperty));
        }
    }
}
