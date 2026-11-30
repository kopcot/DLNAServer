# 0049. No `IHttpClientFactory`: the server makes no outgoing HTTP calls of its own

- **Status:** Accepted
- **Date:** 2026-11-30

Reporting this decision as a defect is a known false positive - see the [index](README.md).

## Context

An ASP.NET Core checklist asked for `IHttpClientFactory` on outgoing HTTP calls. Nothing under `src/` constructs or injects an `HttpClient`, `HttpRequestMessage`, `WebClient` or `SocketsHttpHandler`, or calls `AddHttpClient`. The server's outgoing traffic is SSDP over UDP multicast (`SsdpNotifierHostedService`, `SsdpListenerHostedService`). GENA never sends a NOTIFY, which is a recorded decision (`EventController`, section 2 of [decisions.md](../decisions.md)).

The one outgoing HTTP call in the process is inside a third-party library: `FFmpegProvisioner` calls `Xabe.FFmpeg.Downloader.FFmpegDownloader.GetLatestVersion`, a static API that takes no client and makes its own - the provisioner's own comment names "the downloader's HttpClient" and its timeout. It runs only when `Thumbnails.DownloadFFmpeg` is turned on by hand, and only when no ffmpeg is found beside the binaries. That setting ships off because the path runs an unverified binary.

The test projects use `HttpClient` (the UI tests' `AdminHost`). That is test code with the lifetime of one fixture.

## Decision

**`IHttpClientFactory` is not registered, because there is no client for it to manage.** The first outgoing HTTP call this server makes in its own code, whether a GENA NOTIFY, an update check or a metadata lookup, goes through `AddHttpClient` with a named or typed client, a timeout, and its own ADR.

## Consequences

- "Use `IHttpClientFactory`" is a false positive while the statement above holds.
- The ffmpeg downloader's internal client cannot be pooled or given a handler from outside, and is left alone: it is off by default, on an opt-in path.
