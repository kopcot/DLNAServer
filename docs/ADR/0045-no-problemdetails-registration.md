# 0045. No `AddProblemDetails()`: an unhandled exception stays an empty 500

- **Status:** Accepted
- **Date:** 2026-11-30

Reporting this decision as a defect is a known false positive - see the [index](README.md).

## Context

An ASP.NET Core checklist asked for `AddProblemDetails()`. `UseExceptionHandler` is the outermost middleware, with a delegate that sets 500 and writes nothing. That is deliberate, and the comment in `Program.ConfigurePipeline` says why: an exception page on a media server hands any device on the LAN the filesystem layout, and the paths in this server's exceptions are the library's.

The server already sends RFC 7807 bodies in one place without the registration. All seven MVC controllers carry `[ApiController]`, so a bare `NotFound()`, `BadRequest()` or `StatusCode(412)` comes back as `application/problem+json` with a `traceId`, on both ports, `FileServerController` included. Seen on 2026-11-30: a `GET /fileserver/file/<unknown id>` on the media port answered 404 with `{"type":"https://tools.ietf.org/html/rfc9110#section-15.5.5","title":"Not Found","status":404,"traceId":"00-4a6f...-00"}`. The reference server's controllers are `[ApiController]` too, so this matches it on the wire.

The UPnP control endpoints are SoapCore middleware. Their errors are SOAP faults that SoapCore writes itself, and a renderer understands nothing else.

## Decision

**`AddProblemDetails()` is not registered.**

- With an `ExceptionHandler` delegate set, the registration does not change how exceptions are answered. Measured on 2026-11-30, ASP.NET Core 8.0.34: with this server's exception-handler options, a throwing endpoint answered 500 with no `Content-Type` and an empty body, with `AddProblemDetails()` registered and without it. Making it change them means removing the delegate, which puts a JSON body on every unhandled 500 on the renderer port as well.
- Nothing on the admin side needs it. The admin UI is Blazor Server and reads the repositories in-process, so it never parses an HTTP error. `/manage` is read by people with `curl`, and its bare 4xx answers already carry a ProblemDetails body through `[ApiController]`.
- SOAP faults stay SoapCore's, and no ProblemDetails writer goes onto the SOAP paths.

## Consequences

- "Register `AddProblemDetails`" is a false positive unless something comes along that parses HTTP errors as JSON.
- **The `[ApiController]` client-error bodies that televisions receive are left as they are**, on the maintainer's decision of 2026-11-30. They are existing behaviour, shared with the reference, and this decision does not change them. Suppressing them for the renderer controllers (`SuppressMapClientErrors`) would be its own decision with its own ADR.
- A future JSON API meant for programs uses `Results.Problem`/`Problem()` on that endpoint only, and leaves the global exception handler's empty body alone.
