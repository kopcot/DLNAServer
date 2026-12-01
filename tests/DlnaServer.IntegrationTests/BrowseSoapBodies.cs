namespace DlnaServer.IntegrationTests
{
    /// <summary>
    /// The SOAP request bodies a television posts to the ContentDirectory control URL, for the tests that post them.
    /// </summary>
    internal static class BrowseSoapBodies
    {
        /// <summary>
        /// The envelope a television sends: SOAP 1.1, the encodingStyle attribute, <paramref name="action"/> in its body.
        /// </summary>
        public static string Envelope(string action)
        {
            return "<?xml version=\"1.0\" encoding=\"utf-8\"?>"
                + "<s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\" "
                + "s:encodingStyle=\"http://schemas.xmlsoap.org/soap/encoding/\"><s:Body>"
                + action
                + "</s:Body></s:Envelope>";
        }

        /// <summary>
        /// A Browse action in the service namespace carrying <paramref name="arguments"/> as written.
        /// </summary>
        public static string BrowseWith(string arguments)
        {
            return Envelope("<u:Browse xmlns:u=\"urn:schemas-upnp-org:service:ContentDirectory:1\">" + arguments + "</u:Browse>");
        }

        /// <summary>
        /// A Browse with its six arguments in the order a television sends them.
        /// </summary>
        public static string Browse(
            string objectId,
            string browseFlag,
            string filter,
            string startingIndex,
            string requestedCount,
            string sortCriteria)
        {
            return BrowseWith($"<ObjectID>{objectId}</ObjectID><BrowseFlag>{browseFlag}</BrowseFlag><Filter>{filter}</Filter>"
                + $"<StartingIndex>{startingIndex}</StartingIndex><RequestedCount>{requestedCount}</RequestedCount>"
                + $"<SortCriteria>{sortCriteria}</SortCriteria>");
        }
    }
}
