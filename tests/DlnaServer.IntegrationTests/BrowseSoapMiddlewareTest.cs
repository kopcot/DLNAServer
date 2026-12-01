using System.Text;
using DlnaServer.Core.Configuration;
using DlnaServer.Host.Upnp.Control;
using DlnaServer.Upnp.Didl;
using DlnaServer.Upnp.Soap.ContentDirectory;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DlnaServer.IntegrationTests
{
    /// <summary>
    /// Covers which requests the Browse middleware answers itself and which it hands to SoapCore, and that a
    /// handed-on request reaches SoapCore with its body intact.
    /// </summary>
    /// <remarks>
    /// The bytes it answers with are pinned against SoapCore's by <see cref="ContentDirectoryWireCaptureTest"/>;
    /// this fixture covers the decisions, with a recording service in place of the real one.
    /// </remarks>
    [TestFixture]
    internal sealed class BrowseSoapMiddlewareTest
    {
        private const string BrowseAction = "\"urn:schemas-upnp-org:service:ContentDirectory:1#Browse\"";
        private const string ContentType = "text/xml; charset=\"utf-8\"";

        private static readonly string _browseBody = BrowseSoapBodies.Browse(
            objectId: "42",
            browseFlag: "BrowseDirectChildren",
            filter: "*",
            startingIndex: "3",
            requestedCount: "7",
            sortCriteria: string.Empty);

        [Test]
        public async Task InvokeAsync_ForABrowse_AnswersItWithTheEnvelopeAndNeverCallsSoapCore()
        {
            // Arrange
            var service = new RecordingContentDirectoryService(failure: null);
            var logs = new RecordingLoggerProvider();
            var nextCalls = 0;
            var context = CreateContext(service: service, soapAction: BrowseAction, body: _browseBody);

            // Act
            await CreateMiddleware(logs: logs, options: new DlnaOptions(), next: _ =>
            {
                nextCalls++;

                return Task.CompletedTask;
            }).InvokeAsync(context: context);

            // Assert
            nextCalls.Should().Be(0,
                "because a Browse the middleware can read is answered by it, not by SoapCore");
            service.Calls.Should().Equal(["42|BrowseDirectChildren|*|3|7|"],
                "because Browse is called with the arguments exactly as SoapCore binds them, the empty sort included");
            var body = ((MemoryStream)context.Response.Body).ToArray();
            body.Should().Equal(ExpectedEnvelope(),
                "because the body is the envelope SoapCore would have written for the same reply");
            context.Response.ContentLength.Should().Be(body.Length,
                "because the response is framed by a Content-Length, as SoapCore frames it");
            context.Response.ContentType.Should().Be(ContentType,
                "because SoapCore echoes the request's Content-Type, and so must this");
            logs.Entries.Select(static e => e.EventId.Id).Should().Equal([1],
                "because an answered Browse logs its size at Debug and nothing else");
        }

        [Test]
        public async Task InvokeAsync_ForAnotherAction_PassesTheRequestToSoapCoreUntouched()
        {
            // Arrange
            var service = new RecordingContentDirectoryService(failure: null);
            var logs = new RecordingLoggerProvider();
            var context = CreateContext(
                service: service,
                soapAction: "\"urn:schemas-upnp-org:service:ContentDirectory:1#GetSystemUpdateID\"",
                body: _browseBody);
            string? seenBody = null;

            // Act
            await CreateMiddleware(logs: logs, options: new DlnaOptions(), next: async c => seenBody = await ReadAllAsync(c.Request.Body)).InvokeAsync(context: context);

            // Assert
            seenBody.Should().Be(_browseBody, "because SoapCore must read the request exactly as it arrived");
            service.Calls.Should().BeEmpty("because only SoapCore answers an action other than Browse");
            logs.Entries.Select(static e => (e.EventId.Id, e.Level)).Should().Equal([(4, LogLevel.Debug)],
                "because a routine hand-over is logged at Debug, with its reason");
            logs.Entries.Single().Message.Should().Contain("GetSystemUpdateID",
                "because the reason names the action that was not Browse, formatted only when it is logged");
        }

        [Test]
        public async Task InvokeAsync_WhenBrowseThrows_PassesTheRewoundRequestToSoapCoreForItsFault()
        {
            // Arrange
            var service = new RecordingContentDirectoryService(failure: new InvalidOperationException("broken"));
            var logs = new RecordingLoggerProvider();
            var context = CreateContext(service: service, soapAction: BrowseAction, body: _browseBody);
            string? seenBody = null;

            // Act
            await CreateMiddleware(logs: logs, options: new DlnaOptions(), next: async c => seenBody = await ReadAllAsync(c.Request.Body)).InvokeAsync(context: context);

            // Assert
            seenBody.Should().Be(_browseBody,
                "because SoapCore runs the same Browse again from the request, and turns its exception into a fault");
            context.Response.Body.Length.Should().Be(0,
                "because nothing may be written before SoapCore answers");
            logs.Entries.Should().ContainSingle(static e => e.EventId.Id == 3 && e.Level == LogLevel.Warning,
                "because a failed Browse is worth a Warning even though SoapCore still answers it")
                .Which.Exception.Should().BeOfType<InvalidOperationException>(
                    "because the log carries the exception the renderer's fault is made from");
        }

        [TestCase("text/xml; charset=\"iso-8859-1\"", BrowseAction, 5, TestName = "{m}(a charset other than UTF-8)")]
        [TestCase("application/soap+xml", BrowseAction, 5, TestName = "{m}(SOAP 1.2)")]
        [TestCase(ContentType, "\"urn:schemas-upnp-org:service:ContentDirectory:2#Browse\"", 4, TestName = "{m}(another service version)")]
        [TestCase(ContentType, "\"urn:schemas-upnp-org:service:ContentDirectory:1#browse\"", 4, TestName = "{m}(another spelling of Browse)")]
        public async Task InvokeAsync_ForHeadersItCannotBeSureOf_PassesTheRequestToSoapCore(
            string contentType,
            string soapAction,
            int expectedEventId)
        {
            // Arrange
            var service = new RecordingContentDirectoryService(failure: null);
            var logs = new RecordingLoggerProvider();
            var context = CreateContext(service: service, soapAction: soapAction, body: _browseBody);
            context.Request.ContentType = contentType;
            var nextCalls = 0;

            // Act
            await CreateMiddleware(logs: logs, options: new DlnaOptions(), next: _ =>
            {
                nextCalls++;

                return Task.CompletedTask;
            }).InvokeAsync(context: context);

            // Assert
            nextCalls.Should().Be(1, "because SoapCore decides what to do with a request the middleware is not sure of");
            service.Calls.Should().BeEmpty("because the middleware did not answer it");
            logs.Entries.Select(static e => e.EventId.Id).Should().Equal([expectedEventId],
                "because each header that leaves a request to SoapCore is logged under its own event");
        }

        /// <summary>
        /// A chunked body is framed by its chunks, not by a Content-Length beside them, so it is left to SoapCore.
        /// </summary>
        [Test]
        public async Task InvokeAsync_ForATransferEncodedBody_PassesTheRequestToSoapCoreUnread()
        {
            // Arrange
            var service = new RecordingContentDirectoryService(failure: null);
            var logs = new RecordingLoggerProvider();
            var context = CreateContext(service: service, soapAction: BrowseAction, body: _browseBody);
            context.Request.Headers.TransferEncoding = "chunked";
            string? seenBody = null;

            // Act
            await CreateMiddleware(logs: logs, options: new DlnaOptions(), next: async c => seenBody = await ReadAllAsync(c.Request.Body))
                .InvokeAsync(context: context);

            // Assert
            seenBody.Should().Be(_browseBody, "because the body is not read here at all");
            service.Calls.Should().BeEmpty("because the middleware did not answer it");
            logs.Entries.Select(static e => e.EventId.Id).Should().Equal([6],
                "because the Transfer-Encoding is the reason logged");
        }

        /// <summary>
        /// Dlna.Compatibility.AnswerBrowseOutsideSoapCore off hands even a Browse the middleware could read to SoapCore,
        /// unread - and it is read per request, so a Settings save applies to the next one.
        /// </summary>
        [Test]
        public async Task InvokeAsync_WithTheSwitchTurnedOffAndOnAgain_FollowsItFromTheNextRequest()
        {
            // Arrange
            var service = new RecordingContentDirectoryService(failure: null);
            var logs = new RecordingLoggerProvider();
            var options = new DlnaOptions();
            options.Compatibility.AnswerBrowseOutsideSoapCore = false;
            var nextCalls = 0;
            string? seenBody = null;
            var middleware = CreateMiddleware(logs: logs, options: options, next: async c =>
            {
                nextCalls++;
                seenBody = await ReadAllAsync(c.Request.Body);
            });

            // Act
            await middleware.InvokeAsync(context: CreateContext(service: service, soapAction: BrowseAction, body: _browseBody));
            var callsWhileOff = service.Calls.Count;
            options.Compatibility.AnswerBrowseOutsideSoapCore = true;
            await middleware.InvokeAsync(context: CreateContext(service: service, soapAction: BrowseAction, body: _browseBody));

            // Assert
            callsWhileOff.Should().Be(0, "because with the switch off the middleware answers nothing");
            nextCalls.Should().Be(1, "because the Browse sent while the switch was off went to SoapCore, and only that one");
            seenBody.Should().Be(_browseBody, "because SoapCore reads the request exactly as it arrived");
            service.Calls.Should().HaveCount(1, "because once the switch is on again, the next Browse is answered here");
            logs.Entries.Select(static e => e.EventId.Id).Should().Equal([9, 1],
                "because the hand-over for the setting is logged at Debug, then the answered Browse");
        }

        /// <summary>
        /// A renderer that walks away mid-Browse is answered by nobody: SoapCore is not asked to run the same Browse
        /// again for a connection that is gone - whether the abort surfaces as a cancellation or as the reader's own
        /// exception, which must not be logged as a failure SoapCore answers.
        /// </summary>
        [TestCase(true, TestName = "{m}(as a cancellation)")]
        [TestCase(false, TestName = "{m}(as another exception)")]
        public async Task InvokeAsync_WhenTheRendererAbortsDuringBrowse_NeitherAnswersNorCallsSoapCore(bool asCancellation)
        {
            // Arrange
            using var aborted = new CancellationTokenSource();
            Exception failure = asCancellation
                ? new OperationCanceledException(aborted.Token)
                : new InvalidOperationException("the connection was closed");
            var service = new RecordingContentDirectoryService(failure: failure)
            {
                OnBrowse = aborted.Cancel,
            };
            var logs = new RecordingLoggerProvider();
            var context = CreateContext(service: service, soapAction: BrowseAction, body: _browseBody);
            context.RequestAborted = aborted.Token;
            var nextCalls = 0;

            // Act
            await CreateMiddleware(logs: logs, options: new DlnaOptions(), next: _ =>
            {
                nextCalls++;

                return Task.CompletedTask;
            }).InvokeAsync(context: context);

            // Assert
            nextCalls.Should().Be(0, "because SoapCore would only run the same Browse again for a renderer that has gone");
            service.Calls.Should().HaveCount(1, "because Browse ran once, and was abandoned");
            context.Response.Body.Length.Should().Be(0, "because there is nobody to answer");
            logs.Entries.Select(static e => (e.EventId.Id, e.Level)).Should().Equal([(8, LogLevel.Debug)],
                "because an abandoned Browse is routine, logged at Debug and not as a failure");
        }

        [Test]
        public async Task InvokeAsync_ForABodyLargerThanABrowse_PassesTheRequestToSoapCoreUnread()
        {
            // Arrange
            var service = new RecordingContentDirectoryService(failure: null);
            var logs = new RecordingLoggerProvider();
            var padded = _browseBody + new string(' ', 17 * 1024);
            var context = CreateContext(service: service, soapAction: BrowseAction, body: padded);
            string? seenBody = null;

            // Act
            await CreateMiddleware(logs: logs, options: new DlnaOptions(), next: async c => seenBody = await ReadAllAsync(c.Request.Body)).InvokeAsync(context: context);

            // Assert
            seenBody.Should().Be(padded, "because an oversized body is not buffered or read here at all");
            service.Calls.Should().BeEmpty("because the middleware did not answer it");
            logs.Entries.Select(static e => e.EventId.Id).Should().Equal([7], "because the Content-Length is the reason logged");
        }

        [Test]
        public void InvokeAsync_ForAnotherPath_HandsBackTheNextDelegatesOwnTask()
        {
            // Arrange
            var logs = new RecordingLoggerProvider();
            var pending = new TaskCompletionSource();
            var context = new DefaultHttpContext();
            context.Request.Method = HttpMethods.Post;
            context.Request.Path = "/ConnectionManager.asmx";

            // Act
            var returned = CreateMiddleware(logs: logs, options: new DlnaOptions(), next: _ => pending.Task).InvokeAsync(context: context);

            // Assert
            returned.Should().BeSameAs(pending.Task,
                "because every request in the application passes here, and one for another path must cost nothing");
            logs.Entries.Should().BeEmpty("because only the ContentDirectory control URL is looked at");
            pending.SetResult();
        }

        [Test]
        public async Task InvokeAsync_ForTheControlUrlInAnotherCase_PassesTheRequestToSoapCore()
        {
            // Arrange
            var service = new RecordingContentDirectoryService(failure: null);
            var logs = new RecordingLoggerProvider();
            var context = CreateContext(service: service, soapAction: BrowseAction, body: _browseBody);
            context.Request.Path = "/contentdirectoryservice.asmx";
            var nextCalls = 0;

            // Act
            await CreateMiddleware(logs: logs, options: new DlnaOptions(), next: _ =>
            {
                nextCalls++;

                return Task.CompletedTask;
            }).InvokeAsync(context: context);

            // Assert
            nextCalls.Should().Be(1,
                "because whether another spelling of the path reaches the ContentDirectory at all is SoapCore's decision");
            service.Calls.Should().BeEmpty("because the middleware answers only the path exactly as advertised");
        }

        private static BrowseSoapMiddleware CreateMiddleware(RecordingLoggerProvider logs, DlnaOptions options, RequestDelegate next)
        {
            var factory = LoggerFactory.Create(b => b.AddProvider(logs).SetMinimumLevel(LogLevel.Debug));

            return new BrowseSoapMiddleware(
                next: next,
                options: new StaticOptionsMonitor<DlnaOptions>(options),
                logger: factory.CreateLogger<BrowseSoapMiddleware>());
        }

        private static DefaultHttpContext CreateContext(IContentDirectoryService service, string soapAction, string body)
        {
            var content = Encoding.UTF8.GetBytes(body);
            var context = new DefaultHttpContext
            {
                RequestServices = new ServiceCollection().AddSingleton(service).BuildServiceProvider(),
            };
            context.Request.Method = HttpMethods.Post;
            context.Request.Path = "/ContentDirectoryService.asmx";
            context.Request.ContentType = ContentType;
            context.Request.ContentLength = content.Length;
            context.Request.Headers["SOAPAction"] = soapAction;

            // Forward-only, as Kestrel's request body is, so the rewind really goes through the buffering.
            context.Request.Body = new TriggeredReadStream(content: content, triggerAt: long.MaxValue, onTrigger: static () => { });
            context.Response.Body = new MemoryStream();

            return context;
        }

        private static byte[] ExpectedEnvelope()
        {
            using var response = RecordingContentDirectoryService.CreateResponse();
            using var expected = new MemoryStream();
            BrowseSoapEnvelope.Write(response: response, output: expected);

            return expected.ToArray();
        }

        private static async Task<string> ReadAllAsync(Stream body)
        {
            using var reader = new StreamReader(body, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true);

            return await reader.ReadToEndAsync();
        }

        private sealed class RecordingContentDirectoryService : IContentDirectoryService
        {
            private readonly Exception? _failure;

            public RecordingContentDirectoryService(Exception? failure)
            {
                _failure = failure;
            }

            public List<string> Calls { get; } = [];

            // Runs inside Browse, before its answer - where a renderer walking away is noticed.
            public Action? OnBrowse { get; init; }

            public static BrowseResponse CreateResponse()
            {
                return new BrowseResponse
                {
                    Didl = new DidlDocument
                    {
                        Containers = [new DidlContainer { ObjectId = "1", ParentId = "0", Title = "Films & <Series>" }],
                    },
                    NumberReturned = 1,
                    TotalMatches = 9,
                    UpdateID = 1,
                };
            }

            public Task<BrowseResponse> Browse(
                string ObjectID,
                string BrowseFlag,
                string Filter,
                int StartingIndex,
                int RequestedCount,
                string SortCriteria)
            {
                Calls.Add($"{ObjectID}|{BrowseFlag}|{Filter}|{StartingIndex}|{RequestedCount}|{SortCriteria}");
                OnBrowse?.Invoke();

                return _failure is null
                    ? Task.FromResult(CreateResponse())
                    : Task.FromException<BrowseResponse>(_failure);
            }

            public GetSystemUpdateIdResponse GetSystemUpdateID() => throw new NotSupportedException();

            public GetSearchCapabilitiesResponse GetSearchCapabilities() => throw new NotSupportedException();

            public GetSortCapabilitiesResponse GetSortCapabilities() => throw new NotSupportedException();

            public IsAuthorizedResponse IsAuthorized(string DeviceID) => throw new NotSupportedException();

            public XGetFeatureListResponse X_GetFeatureList() => throw new NotSupportedException();

            public XSetBookmarkResponse X_SetBookmark(int CategoryType, int RID, string ObjectID, int PosSecond)
                => throw new NotSupportedException();
        }
    }
}
