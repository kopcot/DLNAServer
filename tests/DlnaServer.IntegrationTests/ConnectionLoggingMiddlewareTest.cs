using DlnaServer.Host.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace DlnaServer.IntegrationTests
{
    /// <summary>
    /// Covers the per-request connection log: silent and free with Debug off, both lines with it on.
    /// </summary>
    [TestFixture]
    internal sealed class ConnectionLoggingMiddlewareTest
    {
        [Test]
        public async Task InvokeAsync_WithDebugOn_LogsTheRequestAndTheResponse()
        {
            // Arrange
            var provider = new RecordingLoggerProvider();
            using var factory = LoggerFactory.Create(b => b.AddProvider(provider).SetMinimumLevel(LogLevel.Debug));
            var middleware = new ConnectionLoggingMiddleware(
                next: static context =>
                {
                    context.Response.StatusCode = StatusCodes.Status206PartialContent;
                    return Task.CompletedTask;
                },
                logger: factory.CreateLogger<ConnectionLoggingMiddleware>());
            var context = new DefaultHttpContext();
            context.Request.Method = HttpMethods.Get;
            context.Request.Path = "/fileserver/file/1";

            // Act
            await middleware.InvokeAsync(context: context);

            // Assert
            provider.Entries.Select(static e => e.EventId.Id).Should().Equal([1, 2],
                "because with Debug on every request logs what was asked and what was answered");
            provider.Entries.Last().Message.Should().Contain("206",
                "because the response line is written after the rest of the pipeline has set the status");
        }

        [Test]
        public void InvokeAsync_WithDebugOff_HandsBackTheNextDelegatesOwnTask()
        {
            // Arrange
            var provider = new RecordingLoggerProvider();
            using var factory = LoggerFactory.Create(b => b.AddProvider(provider).SetMinimumLevel(LogLevel.Information));
            var pending = new TaskCompletionSource();
            var middleware = new ConnectionLoggingMiddleware(
                next: _ => pending.Task,
                logger: factory.CreateLogger<ConnectionLoggingMiddleware>());

            // Act
            var returned = middleware.InvokeAsync(context: new DefaultHttpContext());

            // Assert
            returned.Should().BeSameAs(pending.Task,
                "because with Debug off the middleware adds nothing to a request, not even a state machine "
                + "around a request that completes asynchronously");
            provider.Entries.Should().BeEmpty("because the connection log is silent until Debug is on");
            pending.SetResult();
        }
    }
}
