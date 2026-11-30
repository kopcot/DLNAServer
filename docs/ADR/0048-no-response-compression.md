# 0048. No response compression, on either port

- **Status:** Accepted
- **Date:** 2026-11-30

Reporting this decision as a defect is a known false positive - see the [index](README.md).

## Context

An ASP.NET Core checklist asked for response compression. The reference registers `AddResponseCompression` (Brotli and gzip, `EnableForHttps`, the default MIME list) and `UseResponseCompression` globally. This server registers neither, and says so on `FileServerController` and in `docs/troubleshooting.md`. The reason both gave until this decision - and [history.md](../history.md) M6 still gives, since history is not rewritten - is that compressing a `206 Partial Content` changes the byte count promised in `Content-Range`.

That reason does not hold for the built-in middleware. A scratch app with the reference's registration, on ASP.NET Core 8.0.34, measured on 2026-11-30 with a client sending `Accept-Encoding: gzip`:

| Response | Compressed | Framing |
| --- | --- | --- |
| `206` with `Content-Range`, `text/xml` | no | `Content-Length` kept |
| `video/mp4` | no | `Content-Length` kept |
| `text/srt` | no | `Content-Length` kept |
| `text/xml`, `text/plain`, `application/json` | gzip | chunked, `Content-Length` dropped |

So ranges and media are left alone. What it would compress on the media port is text on the default list: SOAP and DIDL-Lite (`text/xml`), `description.xml` and the SCPD documents (`text/xml`), and `/manage` JSON. Subtitles go out under their own types - `text/srt`, `text/vtt` and their kin, none of which the default list holds - and `DlnaOptionsValidator` refuses a subtitle extension the MIME catalog cannot serve. Each compressed response goes out chunked, without `Content-Length`, to any renderer that sends `Accept-Encoding`.

Section 2 of [decisions.md](../decisions.md) decides that the wire stays byte-identical to the reference. For a renderer that sends `Accept-Encoding` it cannot be here: the reference's registration gzips those responses and sends them chunked, and this server answers it uncompressed with `Content-Length`, a divergence [dlna-compatibility.md](../dlna-compatibility.md) lists. Nothing confirms that every target television copes with a compressed or length-less SOAP body.

On the admin port, the only deployment that crosses a slow link, `2-admin-remote`, already compresses at Caddy (`encode zstd gzip`). The rest is believed rather than measured: that .NET 8 serves the Blazor framework script without precompressed variants, and that the circuit's WebSocket is not compressed, a default that arrived in .NET 9.

## Decision

**No response compression is registered, on either port.**

- **Media port:** a LAN Browse page is a few kilobytes to a few hundred, and a gzip pass per Browse is CPU on the NAS for no time a renderer would notice. It would also change the framing a television receives, which no capture here has tested.
- **Admin port:** one operator on a LAN, with the remote path already compressed by Caddy.
- The reason recorded on `FileServerController` and in `docs/troubleshooting.md` is corrected in the same change as this ADR: `FileServerController` now only says that none is registered and points here, and `troubleshooting.md` says the built-in middleware leaves ranges alone and that what is declined is compressing SOAP, XML and the other text renderers receive.

## Consequences

- "Add `UseResponseCompression`" is a false positive unless it comes with a measurement on the NAS, or a renderer capture showing `Accept-Encoding` and a compressed Browse working on every target television.
- Should the admin port ever want it, the scope is `UseWhen` on the admin port with the default MIME list, never global. Turning it on for the media port is a wire change and needs its own ADR.
