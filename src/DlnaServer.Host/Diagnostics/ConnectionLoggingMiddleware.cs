namespace DlnaServer.Host.Diagnostics
{
    /// <summary>
    /// Logs who connected, what they asked for, and what they got.
    /// </summary>
    /// <remarks>
    /// The reference calls a connection-logging helper by hand at the top of every controller action and
    /// SOAP operation. One middleware covers the same ground without the duplication, and it also covers
    /// the SOAP endpoints and anything added later, which a per-action call only does if somebody
    /// remembers.
    /// <para>
    /// <c>User-Agent</c> is the field the reference does not record and the one that matters most when
    /// two devices behave differently: it names the renderer, so a log can be read as "the television did
    /// this, VLC did that" rather than guessed at from request shapes.
    /// </para>
    /// <para>
    /// Debug level, so this is silent until <c>Dlna.Server.DebugMode</c> is turned on. A renderer
    /// streaming a film issues a request per byte range, and that volume is only wanted while a problem
    /// is being chased.
    /// </para>
    /// </remarks>
    internal sealed partial class ConnectionLoggingMiddleware
    {
        private readonly RequestDelegate _next;
        private readonly ILogger<ConnectionLoggingMiddleware> _logger;

        public ConnectionLoggingMiddleware(RequestDelegate next, ILogger<ConnectionLoggingMiddleware> logger)
        {
            _next = next;
            _logger = logger;
        }

        public Task InvokeAsync(HttpContext context)
        {
            ArgumentNullException.ThrowIfNull(context);

            // Nothing is formatted unless Debug is enabled, so the check keeps the cost off the hot path -
            // and the request's own task is handed back, with no state machine of this method around it.
            return _logger.IsEnabled(LogLevel.Debug)
                ? InvokeLoggedAsync(context)
                : _next(context);
        }

        private async Task InvokeLoggedAsync(HttpContext context)
        {
            var connection = context.Connection;
            var request = context.Request;

            // The path arrives decoded, so a %0D%0A in it is a real line break; the user agent is the client's too.
            LogRequestReceived(
                request.Method,
                LogText.Untrusted(request.Path.Value ?? "/"),
                request.QueryString.HasValue ? request.QueryString.Value! : string.Empty,
                connection.RemoteIpAddress?.ToString(),
                connection.RemotePort,
                connection.LocalIpAddress?.ToString(),
                connection.LocalPort,
                LogText.Untrusted(request.Headers.UserAgent.ToString()),
                request.Headers.Range.ToString());

            await _next(context);

            LogResponseSent(
                request.Method,
                LogText.Untrusted(request.Path.Value ?? "/"),
                context.Response.StatusCode,
                context.Response.ContentLength);
        }
    }
}
