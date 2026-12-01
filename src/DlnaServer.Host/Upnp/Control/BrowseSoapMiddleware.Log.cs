using Microsoft.Extensions.Primitives;

namespace DlnaServer.Host.Upnp.Control
{
    internal sealed partial class BrowseSoapMiddleware
    {
        [LoggerMessage(
            EventId = 1,
            Level = LogLevel.Debug,
            Message = "Browse of {ObjectId} answered outside SoapCore: {NumberReturned} object(s), "
                + "{ResultLength} DIDL character(s), {EnvelopeBytes} envelope byte(s)")]
        private partial void LogAnswered(string objectId, uint numberReturned, int resultLength, int envelopeBytes);

        [LoggerMessage(
            EventId = 2,
            Level = LogLevel.Debug,
            Message = "ContentDirectory request passed to SoapCore: {Reason}")]
        private partial void LogPassedToSoapCore(string reason);

        [LoggerMessage(
            EventId = 3,
            Level = LogLevel.Warning,
            Message = "Browse of {ObjectId} failed outside SoapCore; passed to SoapCore, which answers with its fault")]
        private partial void LogBrowseFailedPassedToSoapCore(Exception exception, string objectId);

        // EventIds 4-7: why the headers alone left a request to SoapCore. The arguments are formatted only when
        // Debug is on, so the other ContentDirectory actions cost nothing here.
        [LoggerMessage(
            EventId = 4,
            Level = LogLevel.Debug,
            Message = "ContentDirectory request passed to SoapCore: SOAPAction '{SoapAction}' is not Browse")]
        private partial void LogNotBrowseAction(StringValues soapAction);

        [LoggerMessage(
            EventId = 5,
            Level = LogLevel.Debug,
            Message = "ContentDirectory request passed to SoapCore: Content-Type '{ContentType}' is not text/xml in UTF-8")]
        private partial void LogNotUtf8Xml(string? contentType);

        [LoggerMessage(
            EventId = 6,
            Level = LogLevel.Debug,
            Message = "ContentDirectory request passed to SoapCore: the body carries Transfer-Encoding '{TransferEncoding}', "
                + "so its Content-Length does not frame it")]
        private partial void LogTransferEncoded(StringValues transferEncoding);

        [LoggerMessage(
            EventId = 7,
            Level = LogLevel.Debug,
            Message = "ContentDirectory request passed to SoapCore: Content-Length '{ContentLength}' is absent or outside "
                + "1-{MaximumBytes} bytes")]
        private partial void LogLengthOutOfRange(long? contentLength, int maximumBytes);

        [LoggerMessage(
            EventId = 8,
            Level = LogLevel.Debug,
            Message = "Browse of {ObjectId} was abandoned by the renderer; nothing is answered, and SoapCore is not asked to "
                + "run it again")]
        private partial void LogBrowseAbandoned(string objectId);

        [LoggerMessage(
            EventId = 9,
            Level = LogLevel.Debug,
            Message = "ContentDirectory request passed to SoapCore: Dlna.Compatibility.AnswerBrowseOutsideSoapCore is off")]
        private partial void LogPassedToSoapCoreBySetting();
    }
}
