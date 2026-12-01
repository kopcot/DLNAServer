using System.ComponentModel.DataAnnotations;

namespace DlnaServer.Core.Configuration
{
    /// <summary>
    /// Escape hatches for renderer-specific behaviour. Each flag exists because the reference implementation
    /// behaved one way and the corrected or added behaviour is a risk to devices validated against the old
    /// one - most correct something the reference got wrong, and <see cref="SendSubtitles"/> turns off
    /// something it never did.
    /// </summary>
    public sealed class CompatibilityOptions
    {
        /// <summary>
        /// Send <c>contentFeatures.dlna.org</c> and <c>transferMode.dlna.org</c> on media responses.
        /// The reference never sent them; strict renderers expect them.
        /// </summary>
        public bool SendDlnaResponseHeaders { get; set; } = true;

        /// <summary>
        /// Offer subtitle files linked to a video, and lyrics linked to a song: as extra resources in
        /// DIDL-Lite, as Samsung's <c>sec:CaptionInfoEx</c>, and as a <c>CaptionInfo.sec</c> header on the
        /// media response. The reference never sent any, so a television that misbehaves on them can be
        /// given the old answer back.
        /// </summary>
        public bool SendSubtitles { get; set; } = true;

        /// <summary>
        /// Reproduce the reference's inverted SSDP M-SEARCH match, which answers for every service type
        /// except the one requested. Only for falling back if a device regresses on correct matching.
        /// </summary>
        public bool UseLegacyInvertedSearchTargetMatch { get; set; }

        /// <summary>
        /// Interval between SSDP alive announcements. The reference used 30 seconds against a
        /// <c>max-age</c> of 600, which is far more chatty than the spec suggests.
        /// </summary>
        [Range(1, 3600)]
        public int SsdpAliveIntervalInSeconds { get; set; } = 30;

        /// <summary>
        /// Also send SSDP announcements to the limited broadcast address, not just the multicast group.
        /// Non-standard, but the reference did it and some networks drop multicast.
        /// </summary>
        public bool AlsoNotifyBroadcastAddress { get; set; } = true;

        /// <summary>
        /// Maximum items returned for a single Browse request. A request for more is capped here;
        /// a request for zero means "all", bounded by this value.
        /// </summary>
        /// <remarks>
        /// Thirty-two, chosen to keep a serialised page off the large object heap. One DIDL-Lite item is
        /// ~1,100 characters escaped, measured from this project's own golden file, so a 100-item page is
        /// ~110,000 chars - and <c>StringWriter.ToString()</c> hands back a 220 KB string, 2.6x over the
        /// 85,000-byte threshold, which SoapCore then escapes into the envelope as a second one. That is
        /// ~400 KB of large-object allocation per full page, dead within milliseconds, with nothing
        /// compacting the LOH. Thirty-two plain items is ~70 KB, but the cap alone does not keep a page off it:
        /// each linked subtitle adds a resource and a caption element, and 32 films with two subtitles each
        /// already pass the threshold. What keeps every page off the large object heap is that neither string
        /// exists any more - the DIDL is serialised into a pooled buffer and Browse is answered outside SoapCore's
        /// buffering encoder (ADR 0053) - so the cap now bounds the work per request rather than the heap.
        /// <para>
        /// Nothing on the wire changes shape: renderers page anyway, and <c>RequestedCount=0</c> still
        /// means "the ceiling". A folder simply takes more round trips, each about three times cheaper.
        /// </para>
        /// </remarks>
        [Range(1, 10_000)]
        public int MaxBrowseRequestedCount { get; set; } = 32;

        /// <summary>
        /// Answer a Browse in front of SoapCore, from pooled buffers, with the bytes SoapCore would send.
        /// Off hands every ContentDirectory request to SoapCore, as before ADR 0053.
        /// </summary>
        /// <remarks>
        /// The reference had no such path; this switch exists because the answer is a re-implementation of
        /// SoapCore's envelope, proved byte-identical by capture rather than by a television. Turning it off costs
        /// the large-object-heap savings on subtitled pages and changes nothing a renderer receives.
        /// </remarks>
        public bool AnswerBrowseOutsideSoapCore { get; set; } = true;
    }
}
