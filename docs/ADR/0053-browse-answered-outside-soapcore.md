# 0053. Browse is answered outside SoapCore, with SoapCore's bytes

- **Status:** Accepted
- **Date:** 2026-12-01

Reporting this decision as a defect is a known false positive - see the [index](README.md).

## Context

SoapCore 1.2.1.18 writes every envelope into a `MemoryStream` that doubles as it grows, sets `Content-Length` from it and only then copies it out, and binds each SOAP argument through a stream of its own. Browse is the action a television sends most, and its `Result` carried the whole DIDL-Lite document as one string. A page of 32 films with four linked subtitles each put that string - about 120 KB - and SoapCore's 131,072-byte buffer on the large object heap on every request. The 2026-11-30 performance review raised it as M-03, M-16, M-29 and M-61, and found no setting in SoapCore that streams. The maintainer approved option (b) on 2026-11-30: answer Browse outside SoapCore's encoder, with the framing a television receives today proved unchanged by a raw-HTTP capture of the whole response, headers included.

## Decision

**`BrowseSoapMiddleware` (`Host.Upnp.Control`), registered immediately in front of the ContentDirectory `UseSoapEndpoint`, answers a Browse it can read with certainty and hands every other request to SoapCore untouched.**

- **It answers only** a POST to `/ContentDirectoryService.asmx`, spelled exactly so, carrying one `SOAPAction` equal to `urn:schemas-upnp-org:service:ContentDirectory:1#Browse` (quotes optional), a `text/xml` body in UTF-8 (no charset, or `utf-8`), no `Transfer-Encoding`, a `Content-Length` from 1 byte to 16 KB, and an envelope `BrowseSoapRequest` reads strictly: every argument present once, unqualified and without attributes, as plain text and plain, optionally negative, integers; unknown sibling elements are skipped, as SoapCore skips them. Anything else - another action, a SOAP header, a comment, CDATA, a DTD, padded or namespaced arguments, a chunked body, a body it cannot read - is rewound and passed on, logged at Debug with the reason.
- **`Dlna.Compatibility.AnswerBrowseOutsideSoapCore`, on by default, turns it off.** Read per request through `IOptionsMonitor`, so a Settings save applies to the next Browse; off, every ContentDirectory request goes to SoapCore, logged at Debug. It is the escape hatch for a device that turns out to tell the two apart, which the captures say none can: `ContentDirectoryWireCaptureTest` runs once with it on and once off against the same captures.
- **It writes SoapCore's bytes**: the `CustomEnvelopeMessage` envelope (no XML declaration, `encodingStyle`, the `xsd` and `xsi` declarations), indented with the platform's newline as SoapCore's `IndentXml` default does, UTF-8 without a BOM, the request's `Content-Type` echoed back, framed by `Content-Length`, and no `SOAPAction` response header, because SoapCore sends none.
- **From pooled buffers.** Assigning `BrowseResponse.Didl` still serialises at once, so a serializer failure stays inside the service call and becomes a fault, but into a pooled character buffer (`PooledStringWriter`, `DidlSerializer.SerializeToPool`) that `BrowseResponse` returns when it is disposed. The envelope is written into an `ArrayPoolBufferWriter<byte>` and copied to the response once its length is known. `Result` still produces the string for the SoapCore path.
- **A Browse that throws is answered by SoapCore.** The middleware logs a Warning and passes the rewound request on; SoapCore runs the same `Browse` again and writes its fault. A request the renderer abandons during Browse is answered by nobody and not passed on, since SoapCore would only run the same Browse again for a connection that is gone; it is logged at Debug.
- **The other ContentDirectory actions, and the other three services, stay on SoapCore.** Their replies are a few hundred bytes.

Measured against the real Host in-process, 300 raw-socket Browse requests per round, three rounds, two runs each, on a Windows dev box ([history.md](../history.md) section 6zza):

| Page | Allocated per request, before | After | Large object heap per request, before | After |
| --- | --- | --- | --- | --- |
| 32 films x 4 subtitles (body 65.9 KB) | 1.54-1.56 MB | 1.01-1.03 MB | 211 KB, every request | 0 in steady state |
| 32 plain clips | 756-773 KB | 463-466 KB | 0 | 0 |

## Consequences

- **"The middleware duplicates SoapCore" and "remove the fallback to SoapCore" are false positives.** The duplication is the point - SoapCore cannot stream - and the fallback is what keeps every request shape this does not read, and every fault, byte-identical by construction.
- **`ContentDirectoryWireCaptureTest` is the proof and must stay green unchanged.** It starts the real Host and compares the whole HTTP response - status line, every header in order, body - for twenty requests against captures recorded from the code before this change, on Windows and in a Linux container, and asserts which side answered each. It also checks the masked `Content-Length` against the capture's own body and that the DIDL inside `Result` holds no line break, which the capture's rendering would otherwise hide. A capture is re-recorded only from the code before a deliberate change, never from the code being tested.
- **A SoapCore upgrade, or a change to `SoapEncoderOptions` or `IndentXml`, re-runs that test before it ships**: the envelope settings here are a copy, not a read of SoapCore's.
- **Widening what the middleware accepts** needs a scratch check of how SoapCore binds the new shape and a capture recorded before the change, as the first set was.
- **A failing Browse executes twice**, with two log lines and two sets of reads. Accepted for the error path.
- **Not a wire change.** No television check is needed while the captures hold; a renderer receives the same bytes.
