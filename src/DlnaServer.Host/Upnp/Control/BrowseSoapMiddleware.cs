using System.Buffers;
using CommunityToolkit.HighPerformance;
using CommunityToolkit.HighPerformance.Buffers;
using DlnaServer.Core.Configuration;
using DlnaServer.Upnp.Constants;
using DlnaServer.Upnp.Soap.ContentDirectory;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;

namespace DlnaServer.Host.Upnp.Control
{
    /// <summary>
    /// Answers the ContentDirectory <c>Browse</c> action itself, in front of SoapCore, with the bytes SoapCore would
    /// send - and hands everything else to SoapCore untouched.
    /// </summary>
    /// <remarks>
    /// SoapCore writes each envelope into a <see cref="MemoryStream"/> that doubles as it grows, and binds the
    /// arguments through a stream per argument; a subtitled 32-item page then puts both the DIDL string and a
    /// 131,072-byte buffer on the large object heap. Here the DIDL stays in its pooled buffer and the envelope is
    /// written into a pooled one, framed with a <c>Content-Length</c> exactly as SoapCore frames it (ADR 0053).
    /// <para>
    /// Only what can be answered with certainty is answered: a POST to the control URL, <c>SOAPAction</c> naming
    /// Browse, <c>text/xml</c> in UTF-8 framed by its <c>Content-Length</c>, a small body
    /// <see cref="BrowseSoapRequest"/> reads strictly. Anything else - and a Browse that throws, or an envelope that
    /// cannot be written - is rewound and passed on, so SoapCore answers it, faults included, as it always did.
    /// <see cref="CompatibilityOptions.AnswerBrowseOutsideSoapCore"/> off passes every request on.
    /// </para>
    /// </remarks>
    internal sealed partial class BrowseSoapMiddleware
    {
        // A television's Browse request is about 600 bytes; anything far larger is not one this needs to answer.
        private const int MaximumRequestBytes = 16 * 1024;

        // Only a starting size. Escaping makes the envelope about a fifth larger than the DIDL's character count,
        // so a quarter more plus the envelope itself usually needs no regrowth.
        private const int EnvelopeOverheadBytes = 1_024;

        private const string BrowseAction = UpnpServices.ServiceType.ContentDirectory + "#Browse";

        private readonly RequestDelegate _next;
        private readonly IOptionsMonitor<DlnaOptions> _options;
        private readonly ILogger<BrowseSoapMiddleware> _logger;

        public BrowseSoapMiddleware(
            RequestDelegate next,
            IOptionsMonitor<DlnaOptions> options,
            ILogger<BrowseSoapMiddleware> logger)
        {
            _next = next;
            _options = options;
            _logger = logger;
        }

        public Task InvokeAsync(HttpContext context)
        {
            ArgumentNullException.ThrowIfNull(context);

            var request = context.Request;

            // Every request in the application passes here; only the control URL's are looked at. Ordinal, so a
            // spelling SoapCore might not route to itself is never answered here either.
            if (!HttpMethods.IsPost(request.Method)
                || !request.Path.Equals(UpnpServices.ControlPath.ContentDirectory, StringComparison.Ordinal))
            {
                return _next(context);
            }

            // Read per request, as the other Compatibility switches are, so a Settings save applies to the next one.
            if (!_options.CurrentValue.Compatibility.AnswerBrowseOutsideSoapCore)
            {
                LogPassedToSoapCoreBySetting();

                return _next(context);
            }

            return HandleAsync(context);
        }

        private async Task HandleAsync(HttpContext context)
        {
            var request = context.Request;
            var headerRefusal = RefuseByHeaders(request);

            if (headerRefusal != BrowseHeaderRefusal.None)
            {
                LogHeaderRefusal(headerRefusal, request);
                await _next(context);

                return;
            }

            // RefuseByHeaders admitted only a Content-Length of 1 byte to 16 KB, so it is present and fits an int.
            var length = (int)request.ContentLength!.Value;
            var body = ArrayPool<byte>.Shared.Rent(length);

            try
            {
                request.EnableBuffering(bufferThreshold: MaximumRequestBytes, bufferLimit: MaximumRequestBytes);
                var read = await request.Body.ReadAtLeastAsync(
                    body.AsMemory(0, length),
                    length,
                    throwOnEndOfStream: false,
                    context.RequestAborted);
                request.Body.Position = 0;

                if (read != length)
                {
                    LogPassedToSoapCore("the body is shorter than its Content-Length");
                    await _next(context);

                    return;
                }

                if (!BrowseSoapRequest.TryParse(body, length, out var browse, out var refusal))
                {
                    LogPassedToSoapCore(refusal);
                    await _next(context);

                    return;
                }

                using var envelope = await TryAnswerAsync(context, browse);

                if (envelope is null)
                {
                    // An abandoned request is not handed on: SoapCore would only run the same Browse again for nobody.
                    if (!context.RequestAborted.IsCancellationRequested)
                    {
                        await _next(context);
                    }

                    return;
                }

                context.Response.ContentType = request.ContentType;
                context.Response.ContentLength = envelope.WrittenCount;
                await context.Response.Body.WriteAsync(envelope.WrittenMemory, context.RequestAborted);
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(body);
            }
        }

        // Null when SoapCore should answer instead, or nobody is left to answer, having logged why.
        private async Task<ArrayPoolBufferWriter<byte>?> TryAnswerAsync(HttpContext context, BrowseSoapRequest browse)
        {
            var service = context.RequestServices.GetRequiredService<IContentDirectoryService>();
            ArrayPoolBufferWriter<byte>? envelope = null;

            try
            {
                using var response = await service.Browse(
                    browse.ObjectID,
                    browse.BrowseFlag,
                    browse.Filter,
                    browse.StartingIndex,
                    browse.RequestedCount,
                    browse.SortCriteria);

                envelope = new ArrayPoolBufferWriter<byte>((response.ResultLength / 4 * 5) + EnvelopeOverheadBytes);

                using (var stream = envelope.AsStream())
                {
                    BrowseSoapEnvelope.Write(response, stream);
                }

                LogAnswered(browse.ObjectID, response.NumberReturned, response.ResultLength, envelope.WrittenCount);

                return envelope;
            }
            catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
            {
                envelope?.Dispose();
                LogBrowseAbandoned(browse.ObjectID);

                return null;
            }
            catch (Exception exception)
            {
                envelope?.Dispose();

                // An abort can surface as the reader's or the connection's own exception rather than a cancellation;
                // the caller hands nothing on then, so a Warning saying SoapCore answers would be false.
                if (context.RequestAborted.IsCancellationRequested)
                {
                    LogBrowseAbandoned(browse.ObjectID);

                    return null;
                }

                // SoapCore runs the same Browse again, and turns its exception into the fault a renderer expects.
                LogBrowseFailedPassedToSoapCore(exception, browse.ObjectID);

                return null;
            }
        }

        // None when the headers alone allow answering; otherwise why not, with nothing formatted until it is logged.
        private static BrowseHeaderRefusal RefuseByHeaders(HttpRequest request)
        {
            var actions = request.Headers["SOAPAction"];

            if (actions.Count != 1 || !IsBrowseAction(actions[0]))
            {
                return BrowseHeaderRefusal.NotBrowseAction;
            }

            if (!IsUtf8Xml(request.ContentType))
            {
                return BrowseHeaderRefusal.NotUtf8Xml;
            }

            // A chunked body beside a Content-Length is framed by the chunks; SoapCore reads it that way.
            if (request.Headers.TransferEncoding.Count != 0)
            {
                return BrowseHeaderRefusal.TransferEncoded;
            }

            return request.ContentLength is > 0 and <= MaximumRequestBytes
                ? BrowseHeaderRefusal.None
                : BrowseHeaderRefusal.LengthOutOfRange;
        }

        private void LogHeaderRefusal(BrowseHeaderRefusal refusal, HttpRequest request)
        {
            switch (refusal)
            {
                case BrowseHeaderRefusal.NotBrowseAction:
                    LogNotBrowseAction(request.Headers["SOAPAction"]);
                    break;
                case BrowseHeaderRefusal.NotUtf8Xml:
                    LogNotUtf8Xml(request.ContentType);
                    break;
                case BrowseHeaderRefusal.TransferEncoded:
                    LogTransferEncoded(request.Headers.TransferEncoding);
                    break;
                case BrowseHeaderRefusal.LengthOutOfRange:
                    LogLengthOutOfRange(request.ContentLength, MaximumRequestBytes);
                    break;
                default:
                    // Not a throw: this runs before the request is handed on, and a refusal must still reach SoapCore.
                    LogPassedToSoapCore(refusal.ToString());
                    break;
            }
        }

        private static bool IsBrowseAction(string? action)
        {
            var value = action.AsSpan();

            if (value.Length >= 2 && value[0] == '"' && value[^1] == '"')
            {
                value = value[1..^1];
            }

            return value.Equals(BrowseAction, StringComparison.Ordinal);
        }

        private static bool IsUtf8Xml(string? contentType)
        {
            if (!MediaTypeHeaderValue.TryParse(contentType, out var parsed)
                || !parsed.MediaType.Equals("text/xml", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            foreach (var parameter in parsed.Parameters)
            {
                if (!parameter.Name.Equals("charset", StringComparison.OrdinalIgnoreCase)
                    || !HeaderUtilities.RemoveQuotes(parameter.Value).Equals("utf-8", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }

            return true;
        }
    }
}
