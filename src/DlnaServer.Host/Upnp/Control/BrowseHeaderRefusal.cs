namespace DlnaServer.Host.Upnp.Control
{
    /// <summary>
    /// Why the headers of a request to the ContentDirectory control URL leave it to SoapCore.
    /// </summary>
    internal enum BrowseHeaderRefusal
    {
        /// <summary>The headers allow answering it outside SoapCore.</summary>
        None = 0,

        /// <summary>There is not exactly one <c>SOAPAction</c>, or it does not name Browse.</summary>
        NotBrowseAction = 1,

        /// <summary>The body is not <c>text/xml</c> in UTF-8.</summary>
        NotUtf8Xml = 2,

        /// <summary>The body carries a <c>Transfer-Encoding</c>, so its <c>Content-Length</c> does not frame it.</summary>
        TransferEncoded = 3,

        /// <summary>The <c>Content-Length</c> is absent, or outside what a Browse request is.</summary>
        LengthOutOfRange = 4,
    }
}
