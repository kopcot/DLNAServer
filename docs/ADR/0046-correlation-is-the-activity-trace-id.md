# 0046. The request's correlation id is the `Activity` trace id

- **Status:** Accepted
- **Date:** 2026-11-30

Reporting this decision as a defect is a known false positive - see the [index](README.md).

## Context

An ASP.NET Core checklist asked for structured logging with correlation ids. The logging is already structured: Serilog behind `ILogger`, `[LoggerMessage]` source-generated messages in `Foo.Log.cs` siblings, named properties throughout. Serilog stamps every event with the trace and span id of `Activity.Current`, which ASP.NET Core starts for each request, and `logs/error.log` prints `TraceId` and `SpanId` under every entry. `Program.ConfigureLogging` also sets `ActivityTrackingOptions`, but the Serilog templates do not depend on it: a scratch logger with no `ActivityTrackingOptions` printed the trace id inside an `Activity` and nothing outside one. Until this decision `logs/app.log` left them out of its line format, so two lines in `app.log` from the same request could not be paired.

No client sends a correlation header. A television sends no `traceparent` and no `X-Correlation-Id`, so an id has to be made by the server, and ASP.NET Core already makes one per request: the `Activity` trace id. A client that does send `traceparent` has its trace id adopted, so a device on the LAN can choose the id its lines carry: the id correlates lines, it does not prove who sent the request. Background work - scans, the file watcher, media processing, the cache filler - runs outside any request and has no `Activity`. A Blazor circuit's handlers are believed to run inside the long-lived WebSocket request, and so to share its trace id; that was not measured.

## Decision

**The correlation id is `Activity.TraceId`. No correlation-id header, middleware or package is added.**

- **`logs/app.log`'s line format gains the trace id** (`Program.AppLogOutputTemplate`), in brackets, `[{TraceId}]`, after the source and before the message, so a request's lines can be paired there as they already can in `error.log`. One 32-character field per line, on a file capped at 32 MB a segment. A line logged outside a request renders `[]`, so the source is followed by `[]` and the message; the other fields keep their order.
- No JSON or other machine-readable log file is added. Nothing reads these logs but a person, so such a file would be a second copy of every line on the NAS share with no reader; one is added when something exists that would parse it.
- No `X-Correlation-Id` is read or echoed. A renderer would not send one and would ignore one in a response, and the admin UI has no client code that could use it.
- Background passes get no `ActivitySource` of their own. Their lines name the pass in the message already.

## Consequences

- "Add correlation-id middleware" is a false positive: the trace id is the correlation id, and it is on every request-scoped line in both files.
- A `TraceId` from `error.log`, or from the `traceId` of a 4xx ProblemDetails body ([ADR 0045](0045-no-problemdetails-registration.md)), can be found in `app.log` by its second segment, the 32 characters between the first two hyphens. Seen on 2026-11-30 on a scratch run: the 404 for an unknown file carried `traceId` `00-4a6fc5b48089922301897607595b7292-...`, and its `app.log` line read `[2026-11-30 18:55:38.860 WRN] [DlnaServer.Host.Controllers.FileServerController] 4a6fc5b48089922301897607595b7292 File "..." was requested by ::ffff:127.0.0.1 but is not in the index`, while the scan's lines around it carried none. That run printed the id without brackets; the brackets were added afterwards and are pinned by `AppLogOutputTemplateTest`.
- `AppLogOutputTemplateTest` renders through the server's own `app.log` sink configuration, `Program.ConfigureAppLog`, behind `ILogger`, inside and outside an `Activity`, so a sink that stops using the template turns it red.
- Any line logged from one circuit is expected to share that circuit's trace id, so an admin action is told apart by its message and time, not by its trace id.
