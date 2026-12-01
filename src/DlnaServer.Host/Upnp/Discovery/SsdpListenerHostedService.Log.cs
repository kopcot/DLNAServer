using System.Net;

namespace DlnaServer.Host.Upnp.Discovery
{
    internal sealed partial class SsdpListenerHostedService
    {
        [LoggerMessage(
            EventId = 1,
            Level = LogLevel.Information,
            Message = "Listening for SSDP discovery requests on port {Port}")]
        private partial void LogListening(int port);

        [LoggerMessage(
            EventId = 2,
            Level = LogLevel.Warning,
            Message = "SSDP discovery is unavailable ({Reason}). Renderers can still reach the server "
                + "by address, but will not find it automatically.")]
        private partial void LogListenerUnavailable(string reason);

        [LoggerMessage(EventId = 3, Level = LogLevel.Warning, Message = "SSDP listener stopped ({Reason})")]
        private partial void LogListenerFailed(string reason);

        [LoggerMessage(
            EventId = 4,
            Level = LogLevel.Debug,
            Message = "Answered M-SEARCH for '{SearchTarget}' from {RemoteEndPoint} with {ResponseCount} response(s)")]
        private partial void LogSearchAnswered(string searchTarget, IPEndPoint remoteEndPoint, int responseCount);

        [LoggerMessage(
            EventId = 5,
            Level = LogLevel.Debug,
            Message = "Replying to {RemoteEndPoint} failed ({Reason})")]
        private partial void LogReplyFailed(IPEndPoint remoteEndPoint, string reason);

        [LoggerMessage(
            EventId = 6,
            Level = LogLevel.Error,
            Message = "Handling an M-SEARCH from {RemoteEndPoint} failed; discovery continues")]
        private partial void LogSearchFailed(IPEndPoint remoteEndPoint, Exception exception);

        [LoggerMessage(
            EventId = 7,
            Level = LogLevel.Debug,
            Message = "An SSDP receive failed ({Reason}); attempt {ConsecutiveFailures} - still listening")]
        private partial void LogReceiveFailed(string reason, int consecutiveFailures);


        [LoggerMessage(
            EventId = 8,
            Level = LogLevel.Warning,
            Message = "SSDP receive failed repeatedly ({Reason}); backing off {BackoffSeconds}s and "
                + "listening again. This used to end discovery for the life of the process, which a "
                + "network blip was enough to trigger.")]
        private partial void LogListenerBackingOff(string reason, int backoffSeconds);

        [LoggerMessage(
            EventId = 9,
            Level = LogLevel.Warning,
            Message = "Dropped an M-SEARCH from {RemoteEndPoint}: {MaxConcurrentReplies} replies are "
                + "already waiting out their MX delay. SSDP is best-effort and a renderer retries. Further "
                + "drops are counted and reported once a minute while this lasts.")]
        private partial void LogSearchDropped(IPEndPoint remoteEndPoint, int maxConcurrentReplies);

        // Takes the endpoint, not its text, so a flood from outside allocates nothing while Debug is off.
        [LoggerMessage(
            EventId = 10,
            Level = LogLevel.Debug,
            Message = "Ignored an M-SEARCH from {RemoteEndPoint}: it is not on the local network")]
        private partial void LogSearchFromOutsideIgnored(IPEndPoint remoteEndPoint);

        [LoggerMessage(
            EventId = 11,
            Level = LogLevel.Warning,
            Message = "Dropped {DroppedCount} more M-SEARCH(es) from {SourceCount} source(s) in the last "
                + "{IntervalSeconds}s: all reply slots were waiting out their MX delay")]
        private partial void LogSearchesDropped(int droppedCount, int sourceCount, int intervalSeconds);

        [LoggerMessage(
            EventId = 12,
            Level = LogLevel.Information,
            Message = "No M-SEARCH has been dropped for a minute; the next drop is logged on its own again")]
        private partial void LogSearchesNoLongerDropped();

        // Trace: most of what reaches port 1900 is other devices' NOTIFYs, several a second.
        [LoggerMessage(
            EventId = 13,
            Level = LogLevel.Trace,
            Message = "Ignored a {Length}-byte SSDP datagram from {RemoteEndPoint}: not an M-SEARCH for ssdp:discover")]
        private partial void LogNonSearchDatagramIgnored(IPEndPoint remoteEndPoint, int length);

        [LoggerMessage(
            EventId = 14,
            Level = LogLevel.Debug,
            Message = "Ignored an M-SEARCH from {RemoteEndPoint}: it has no ST header, so nothing can match it")]
        private partial void LogSearchWithoutTargetIgnored(IPEndPoint remoteEndPoint);

        [LoggerMessage(
            EventId = 15,
            Level = LogLevel.Debug,
            Message = "Built the M-SEARCH reply templates for {Address} ({TemplateCount} targets)")]
        private partial void LogReplyTemplatesBuilt(IPAddress address, int templateCount);
    }
}
