namespace DlnaServer.Upnp.Constants
{
    /// <summary>
    /// The two forms of one playable resource's DLNA feature list: as DIDL-Lite advertises it and as the media
    /// response's header repeats it.
    /// </summary>
    /// <remarks>
    /// Built together by <see cref="DlnaProtocolInfo.BuildResource"/>, so the header can never drift from the
    /// <c>protocolInfo</c> a renderer browsed with.
    /// </remarks>
    /// <param name="ProtocolInfo">
    /// <b>res@protocolInfo</b><br />
    /// <c>http-get:*:&lt;mime&gt;:</c> followed by <paramref name="ContentFeatures"/>.
    /// </param>
    /// <param name="ContentFeatures">
    /// <b>contentFeatures.dlna.org</b><br />
    /// The feature list alone: profile, seek support, content index and flags.
    /// </param>
    public sealed record DlnaResourceProtocolInfo(string ProtocolInfo, string ContentFeatures);
}
