# Performance

The decisions taken for the machine this runs on - a NAS with mechanical drives
and limited memory - and what each one costs.

## The served-bytes cache

Its purpose is acoustic, not throughput: the NAS drives are mechanical and audible in the room, so a file
already sent should not wake a spun-down disc to be read again.

**It is sized by configuration, with the machine as a backstop.** `FileCache.MaxTotalSizeInMegabytes`
(256 MB by default and in the shipped `config.json`) is additionally clamped to **half** of what the
runtime reports as available, and `MaxFileSizeInMegabytes` (32 MB) to half of whatever budget that yields.
The available figure is already the runtime's own ceiling, so the clamp rarely binds: it is a guard against
a nonsensical value, and the configured number is the control. The NAS runs 5,120 / 512 by choice
([ADR 0011](ADR/0011-nas-byte-cache-limits-by-choice.md)), and raising either is an acoustic decision
taken knowingly - the memory buys a drive that stays asleep.

The startup line reports all three figures - configured, available and resolved - because the resolved
budget is not always the configured one, and without the comparison a clamped value looks like a bug:

```
Served-bytes cache holds up to 256 MB (configured 256 MB, machine reports 39907 MB)
```

A file above the per-file cap is never read into memory at all; it streams from the disc with range
support. `IServedFileCache` exposes `BudgetInBytes` and `MaxFileSizeInBytes` so the resolved values are
observable rather than inferred.

A cached film is one contiguous array on the large object heap - up to 512 MB at the NAS's per-file
limit - and that churn under the old 1 GB / 512 MB defaults is what took the working set to 5073 MB on a
box reporting 40 GB free, where the GC had no reason to collect. The budget and
the per-file share bound how many such payloads can be held at once; whether that is enough on a 2 GB
machine is a question for a measured constrained run, not for a default - see `docs/decisions.md` section 3b.

**Payloads are `ReadOnlyMemory<byte>` and are served with `AsStream()`** from
`CommunityToolkit.HighPerformance`. There is no `File(ReadOnlyMemory<byte>, …)` overload, and the
alternative — `ToArray()` — would copy the entire payload on every range request; a renderer issues one of
those per range. The cache therefore hands out a view over its own buffer, which is also what leaves it
free to hold a slice of a larger buffer later without changing a single caller.

**Concurrent callers for one path share one read.** The first starts it, the rest await the same operation,
so 32 renderers asking for one thumbnail at the same moment cost one disc read and one allocation instead
of 32 of each — measured, and the reason it matters on a 2-4 GB box is that duplicate payloads multiply
the transient peak. The shared read deliberately ignores the individual caller's `CancellationToken`, since
one request going away must not abandon the read the others are waiting on.

**What it holds is observable.** `GET /manage/filecache` reports the resolved budget, bytes held, entry
count, hit and miss counts, reads in flight, and **every cached path** - the last of these being the point,
because a byte total cannot distinguish a cache doing its job from a leak. `POST /manage/filecache/clear`
drops every payload and forces one compacting collection: cached payloads above 85 KB live on the large
object heap, which is reclaimed only on a Gen2 collection and never compacted by default, so clearing
without collecting would report success and hand nothing back to the operating system. That is the only
collection that asks to compact, and only ever on an operator's request.

**Two collections are forced without an operator, and neither asks to compact** (ADR 0054) - the runtime
may still compact one on its own heuristics, which is what their `compacted` log value reports. An evicted film is
released by one blocking collection about a second after the eviction - after the eviction callback has let
go of the buffer, which is what frees it - once 32 MB of evicted media has piled up since the last gen2, so
one photo or song no longer pays for a full collection of its own. A processing run that handled 50 files,
or grew the working set by 64 MB, settles once at its end. Compacting was dropped from both because it is
not what returns the memory: a dead film's region goes back either way - measured for films that own their
region, under a heap hard limit; small payloads and a heap with no limit are open work (decisions.md 7b) - and compacting slid every
live film behind the freed one with every thread suspended. In a 2 GB container with three films cached
(777 MB on the large object heap) and one evicted, both shapes went to 512 MB and 532 MB committed; the
pause was 21.3 ms compacting and 6.1 ms not. With only the one film live it was 10.8 against 10.7 ms. Each
forced collection logs its pause (`ServedFileCache` EventId 10, with committed memory either side, and
`MediaProcessingHostedService` EventId 11, both settle pauses).

Do **not** pool these payloads. Handing MVC a stream over a rented buffer would let eviction return that
buffer to the pool while a response is still writing it; GC-owned memory cannot fail that way, because the
stream holds a reference.

**A read in flight retires itself, once.** Every caller that joins one used to attach its own continuation
to remove the marker; the shared read now removes it in its own `finally`, so a joining caller costs 158
instead of 387 bytes (16 callers on one 64 MB read, medians of 12 rounds). The cache also reports a file it
found missing (`ServedFileLoad.IsMissing`), so a missing preview is stat'ed once rather than twice: 15.6
against 22.7 microseconds a request. A static resource - an icon, an SCPD file - is looked up in the cache
before anything is asked of the disc: 0.6 against 16.9 microseconds and 680 against 1,016 bytes a request
for a held icon. All on a Windows dev box, history section 6zz.

## Database queries

Measured on 2026-11-29 on a throwaway SQLite file built from the repository's own migrations and filled with synthetic data: 25,000 files in 100 folders, 37,891 audio tracks and 18,570 subtitle tracks, `.@__thumb` and `@Recycle` hidden as `DlnaOptionsDefaults` always adds them. The `Language` table below is the planner's run: medians of 40 executions of the SQL EF sends. The `HasSubtitleTracks` figures are a second run on a freshly seeded database of the same shape, medians of 60 to 200 executions through EF with materialisation, each scenario timed interleaved with a `Count`-to-`Count` control; its absolute figures run higher than the first run's, so compare within a run only. Both on a Windows dev box. The NAS's mechanical drives make random lookups dearer than here, so the direction of each result should hold there or widen; that is believed, not measured.

**There is no index on a stream's `Language`.** `IX_AudioStreams_Language` and `IX_SubtitleStreams_Language` were dropped by the migration `DropLanguageIndexes` (history section 6zq). SQLite chose them for one query only, the search page's language lists, and chose a slower plan with them: it walked every non-null language and looked each stream's file up at random, testing the hidden-folder patterns once per stream instead of once per file. The language filters never used them, because they correlate on `MediaFileId` first.

| Query, after `ANALYZE` | with the index | without |
| --- | --- | --- |
| `GetLanguagesAsync`, audio | 110.7 ms | 27.3 ms |
| `GetLanguagesAsync`, subtitles | 55.1 ms | 32.6 ms |
| `SearchAsync`, audio languages `kor`, `jpn` | 2.4 ms | 2.2 ms, same plan |
| `SearchAsync`, subtitle language `kor` | 31.3 ms | 27.4 ms, same plan |

With 90 % of the languages set to NULL, where the index is at its most selective, the language lists were still faster without it: 25.8 against 35.8 ms for audio, 21.3 against 23.4 ms for subtitles.

**A listing's audio fields are four subqueries, on purpose.** Duration's fallback, channels, sample rate and codec each find the default track again. A rewrite that finds it once, and an index that removes the per-row sort, were measured and declined: [ADR 0042](ADR/0042-default-audio-track-resolved-per-column.md) has the numbers.

**Browse reads a slimmer record than the rest of the server.** `MediaFileBrowseDto` carries the 21 columns a DIDL-Lite item is built from and leaves out the twelve no television sees - the processing stamps, suppression flags, failure counts, two dates, the cache flag and the embedded-subtitle `EXISTS`. Measured interleaved with a full-to-full control on 25,000 files, a Browse page of 32, 50 or 200 rows was about 24 % faster and allocated 42, 39 and 33 % less: 0.84 against 0.63 ms and 164 against 95 KB for 32 rows, on a Windows dev box ([history.md](history.md) section 6zv). The admin pages and `manage/*` JSON keep the full `MediaFileDto`; why the fourth copy of the projection is kept, and what not to report about it, is [ADR 0043](ADR/0043-browse-reads-a-slimmer-file-record.md).

**A media request reads a delivery record.** A renderer asks for a film one byte range at a time, and each request looked the file up through the full `MediaFileDto` - three joins and six subqueries - for eight columns. `GetDeliveryByPublicIdAsync` reads `MediaFileDeliveryDto`, compiled while nothing is hidden from delivery; a subtitle request asks `ExistsDeliverableAsync` instead of reading a record it threw away. On the 25,000-file database below at the live NAS settings, medians of seven rounds of 2,000 random lookups interleaved with a full-to-full control, on a Windows dev box: with the NAS's two temporarily hidden folders 438 against 110 microseconds and 105 against 35 KB a request (the existence check 83 microseconds), and with none 379 against 37 microseconds and 91 against 9 KB. Both plans are one `IX_Files_PublicId` seek; [ADR 0052](ADR/0052-media-requests-read-a-delivery-record.md).

**The hidden-folder lists are composed once per configuration.** `TemporaryFolderVisibility` built the combined listing list on every read - 37.7 ns and 88 B, now 4.8 ns and 0 B. `HiddenPathQuery` still builds every entry's LIKE pattern on every query, on purpose: memoising it (M-77) took the predicate for the NAS's four listing entries from about 7.2-8.5 to 6.7-7.2 microseconds and 9,760 to 9,248 B, three interleaved runs, which is about 0.5 microseconds and 256 B of a 110-microsecond delivery read - too little for a static cache, and dropped ([history.md](history.md) section 6zz). The expression tree, not the patterns, is most of that cost, and the patterns are unchanged ([ADR 0055](ADR/0055-scan-wide-reads-judge-hiding-per-folder.md), which superseded 0019).

**`HasSubtitleTracks` is `Subtitles.Any()`**, one `EXISTS`, where `Count != 0` compiled to two `COUNT` subqueries. Measured interleaved with a `Count`-to-`Count` control in two runs, it was 2-4 % faster in every listing scenario, about 1 ms of 20-23 ms on the 1,000-row search. CA1860 is disabled on those three lines because it is an in-memory rule. The search page's *Has subtitles* filter still uses `Count`; it was left alone and not measured.

**The pending-processing claim reads a partial index.** `GetPendingProcessingAsync` compares two columns of a row, which no plain index serves, so it walked `IX_Files_CreatedUtc` and fetched every row - each idle poll on a settled library, and again past the finished rows on every claim of a first fill. Since 2026-12-01 `IX_Files_PendingProcessing` holds only the rows the claim can return, and the claim's predicate is the index's filter word for word, the failure cap included as a literal, so SQLite can use it ([ADR 0051](ADR/0051-pending-claim-reads-a-partial-index.md), pinned by `PendingClaimIndexTest`). Measured on a throwaway 25,000-file database at the live NAS settings (`cache_size` 2 MB, `mmap_size` 8 MB, [ADR 0014](ADR/0014-nas-database-memory-settings-by-choice.md)), a fresh connection per run, medians of 41 runs of the SQL EF sends, on a Windows dev box:

| Claim | before | after | control: conjunct, no index |
| --- | --- | --- | --- |
| Settled, no statistics | 76.3 ms | 0.85 ms | 76.4 ms |
| Settled, after `ANALYZE` | 82.6 ms | 1.00 ms | 86.2 ms |
| First fill, half done | 41.1 ms | 1.30 ms | 43.4 ms |
| First fill, 90 % done | 65.8 ms | 1.15 ms | 59.0 ms |

That table was taken with the first version of the query, which repeated the filter as a separate conjunct and kept the cap out of it. Keeping the cap out kept a file retired after three failures in the index, and on a box without ffmpeg every audio and video file retires: with 40 % and with all of 25,000 rows retired, after `ANALYZE`, the idle claim read 23.2 and 52.6 ms that way, and reads 0.44 and 0.41 ms with the cap in the filter and the index empty.

The index costs about 17-21 % on a first fill's inserts: 25,000 rows in 500-row transactions took 1,634 and 2,702 ms with it against 1,346 and 2,304 ms without, in two interleaved builds. The idle poll's ceiling came down from 4 minutes to 30 seconds with it.

**A scan's subtitle sync reads the media of the listed folders from the folders.** `SubtitleRepository.SyncAutomaticAsync` read them as files joined to their optional folder, which EF wrote as a scan of every file with the folder list's `json_each` tested per file; it was the only recurring entry in the NAS's slow-query log, 437 ms p50 on every scan pass over 24,563 files in 1,118 folders (2026-12-01 to 12-07). It now starts from `Directories`, so the plan is one `IX_Directories_FullPath` seek per listed folder and one `IX_Files_DirectoryId_Title` seek for its files, with the same rows. Synthetic, not the NAS: a throwaway database built from the migrations in NAS shape (24,563 files, 1,118 folders, 162 subtitle links) at the NAS's 2 MB cache and 8 MB map, medians of 15 runs through EF on a Windows dev box, two runs: 20 listed folders 70-137 ms -> 0.7-1.7 ms, 60 folders 197-361 -> 5.5-13.8 ms, 120 folders 422-677 -> 12-23 ms, 207 folders 682-1,231 -> 22-33 ms. How many folders the NAS lists is not logged, so its gain is a range (history section 6zzk).

**The connection pragmas run once per pooled connection.** EF opens and closes the connection around every command, and `SqlitePragmaInterceptor` used to send its eight-pragma script on every open. It now runs once per SQLite handle and settings instance. 500 point lookups through EF, interleaved, medians of ten rounds: 56.2 ms before and 42.6 ms after, about 27 microseconds a query (history section 6zy).

**Small writes are one statement.** `MarkThumbnailNotApplicableAsync` (once per audio file on a first fill) and `MarkExcludedFromCacheAsync` are an `ExecuteUpdate` rather than a tracked load and a save, and `RecordProcessingFailureAsync` moves both failure counts in one `UPDATE`. The end-of-pass totals come from the reconcile walks rather than two `COUNT(*)`, except after a move or a folder delete; the file count had been 16 % of the NAS slow-query log.

**A Browse page reads its rows first and counts only when it must.** A page shorter than asked for already says how many rows there are, so the separate `COUNT` runs only when the page came back full: a short page is two SQL statements instead of four (history section 6zza). That the time saved matters on the NAS is believed, not measured.

## Browse and the SOAP layer

**A Browse is answered outside SoapCore.** `BrowseSoapMiddleware` sits in front of the ContentDirectory endpoint, answers a strictly read Browse with the bytes SoapCore would have written, from pooled buffers, and hands everything else to SoapCore ([ADR 0053](ADR/0053-browse-answered-outside-soapcore.md)). The DIDL-Lite document is serialised once, when it is assigned, into a pooled writer rented at a size taken from how many objects the page holds, so a full page does not grow through every size on the way, and the envelope copies it from there. `Dlna.Compatibility.AnswerBrowseOutsideSoapCore` off gives the old cost back, and the old path. A page of 32 films with four subtitles each went from 1.54-1.56 MB to 1.01-1.03 MB allocated a request, nothing on the large object heap where there had been 211 KB, and 0-2 instead of 7-9 gen2 collections per 300 requests; a plain 32-item page from 756-773 KB to 463-466 KB. That it is still the same answer is pinned by `ContentDirectoryWireCaptureTest`: 20 raw-HTTP captures recorded from the previous build, identical on Windows and Linux.

**The protocol-info strings are built once.** `DlnaProtocolInfo` keeps frozen tables for the catalogue's MIME types and a cache, capped at 256, for an operator's own profiles: 11.6 microseconds and 31.0 KB per 32 items before, 4.0 microseconds and none after, and the header pair from 432 B to none. The mapper presizes its lists and computes each subtitle's extension and URL once: a page map from 54.6 microseconds and 145 KB to 41.4 microseconds and 88 KB with the `*` filter, 38.4 and 83 KB with an LG television's filter. A DIDL document's namespaces are static, 656 against 40 B a document. `GetProtocolInfo` is cached per options instance, 27.6 microseconds and 22.8 KB against 0.43 and 32 B, and `description.xml` per identity and description, 73 microseconds and 61 KB against 1.9 and 640 B. Preview warming stops at the first refusal from a full backlog: 8.2 microseconds and 8.2 KB against 0.69 and 256 B.

## Discovery

**SSDP builds its messages once per identity.** The 28 NOTIFYs of an announcement cycle are encoded once and sent from one socket per identity, reopened after a fault, so a cycle went from about 102.6 KB to about nothing, and a search reply comes from a template, 2,608 B to none. An M-SEARCH is parsed from its bytes before it takes a reply slot, 1,568 against 80 B, checked against the old parser on two million generated datagrams with no difference; a dropped search logs its first line and then a count per minute. The interface list is re-read when the network changes, when a socket on an address fails to open or to send, or every five minutes, 288 reads a day where there were 2,880. All on a Windows dev box, history section 6zza; the cost on the NAS is believed, not measured.

## Indexing and the watcher

**A scan does not enter an excluded folder, and reads nothing about a file the index already holds.** Both walks prune `.@__thumb`, `@Recycle` and the rest before descending, and the indexer describes only the paths the index does not have: on a scratch tree of 20,000 media files with 1,000 preview folders the file walk went from 434 to 55 ms on Windows, and on Linux the walk's own `newfstatat` calls - the folders it opens - halved, 4,064 to 2,059 per run. Not describing a file the index already holds removes the per-file `lstat` the scan used to cost on Linux, 20,000 a pass on that tree, so an indexed file's status is read once a pass, by reconciliation. A new video costs two ffprobe runs instead of three, and its preview frame is scaled by ffmpeg, 547-909 ms to 318-560 ms a file over five samples. History section 6zzc.

**The walk stays on the thread pool.** Browse p99 during a 20,000-file first fill, `DOTNET_PROCESSOR_COUNT=4`, was 19.3-20.8 ms against 19.0 ms after it (17.6 ms with two processors), so moving the walk to a dedicated thread was measured and dropped (history section 6zzd).

**A file being copied is one queued change, not one per write.** Repeated content changes of a path still waiting in the watcher's queue fold into the waiting event, so 10,050 writes to one file queue one event and request no full scan, where they used to fill the 10,000-slot queue and force one mid-copy. The watch targets are re-resolved only when the configured folders change, not on every two-second tick, and the pending set gives its arrays back after a bulk import. All on a Windows dev box, history section 6zzd; the cost on the NAS is believed, not measured.

## Uploads

**An uploaded file is written in 64 KB blocks.** A multipart part's body returns at most its reader's buffer per read, 4 KB by default, and each read used to become its own unbuffered write. `UploadController` now gives the reader a 64 KB buffer and fills its 64 KB rental before each write. One 256 MB part into a temp file, medians of seven interleaved rounds on a Windows dev box: 2,773 ms and 65,537 writes before, 345 ms and 4,096 writes after (history section 6zz). On the NAS a gigabit link caps the transfer itself, so the gain there is CPU, not upload speed.

## Logging

**`app.log` is buffered and flushed every second.** Serving is logged at Information, a line per range request, and the file sink wrote each line to disc under its lock on the request thread: 5.2-9.9 microseconds a line against 1.6-1.9 buffered, three interleaved runs of 20,000 lines on a Windows dev box (history section 6zz). A crash loses at most the last second of `app.log`; `error.log`, `slowQuery.log` and `uploadSecurity.log` stay unbuffered. Merging the three controller endpoint filters was measured and dropped: 37.6 against 10.0 ns and no bytes a request.

## Admin pages

**An open Dashboard reads the library only when it changed.** One recount costs 36.5-38.9 ms with the NAS's four hidden entries (`.@__thumb`, `@Recycle` and two temporarily hidden folders) on a scratch 25,000-file database at the NAS's 2 MB cache, against 6.8 ms with nothing hidden - the hiding predicate is about 8 ms per entry per pass. Since 2026-12-19 the count by type tests each folder's path once instead of each file's, with the same files hidden ([ADR 0055](ADR/0055-scan-wide-reads-judge-hiding-per-folder.md)): 112-156 against 46-66 ms on a synthetic NAS-shaped database. What changed is how often it runs: the safety-net recount every ten minutes, 39 of November's 101 slow-query entries, is now once a day, a pass that changed nothing no longer forces one, and two Dashboards missing together count once. Between changes the five-second tick touches no database, and sends no render unless a figure on screen changed - leaving out the working set, managed heap and collection counts, which move on nearly every tick and are drawn with the rest at least once a minute. History sections 6zzf and 6zzg.

**The Library root re-reads *Recently added* only when it can have changed** - a library change, a hidden folder, the count to show, a file on it still waiting for its preview (not one whose processing was given up), or ten minutes - instead of thirty full records every thirty seconds per open tab. A media tile draws only when its file, link or the tooltip switch changed, so a keystroke in a search box no longer redraws every tile, and the search boxes take their text on Enter or when left rather than per keystroke. Search files reads its languages once per full page load instead of twice (the two halves of about 60 ms), and since 2026-12-19 judges hiding per folder there as well, with the same languages offered ([ADR 0055](ADR/0055-scan-wide-reads-judge-hiding-per-folder.md), history section 6zzo): audio 60-63 against 35-36 ms and subtitles 43 against 29-30 ms on a synthetic NAS-shaped database with four hidden entries, 14 ms each with nothing hidden, and Preview's prerender reads the file's details alone. The breadcrumb's one lookup per ancestor stays: 282-683 microseconds for 2-6 ancestors against a flat 330-350 for one recursive query, so it was measured and dropped (history section 6zzf).
