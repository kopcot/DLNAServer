# Performance

The decisions taken for the machine this runs on - a NAS with mechanical drives
and limited memory - and what each one costs.

## The served-bytes cache

Its purpose is acoustic, not throughput: the NAS drives are mechanical and audible in the room, so a file
already sent should not wake a spun-down disc to be read again.

**It is sized against the machine, not against a constant.** `FileCache.MaxTotalSizeInMegabytes` (1 GB) is
additionally clamped to **half** of what the machine reports, and `MaxFileSizeInMegabytes` (512 MB) to half
of whatever budget that yields. Production servers have 2-4 GB in total, so on the smallest supported
machine the clamp and the configured value agree at 1 GB rather than one silently overriding the other.
This is a deliberately generous share: the acoustic goal is what the memory buys, and a spun-up drive is
the cost of being frugal here.

The startup line reports all three figures - configured, available and resolved - because the resolved
budget is not always the configured one, and without the comparison a clamped value looks like a bug:

```
Served-bytes cache holds up to 1024 MB (configured 1024 MB, machine reports 39907 MB)
```

A file above the per-file cap is never read into memory at all; it streams from the disc with range
support. `IServedFileCache` exposes `BudgetInBytes` and `MaxFileSizeInBytes` so the resolved values are
observable rather than inferred.

A cached film is one contiguous 512 MB array on the large object heap, and that churn is what took the
working set to 5073 MB on a box reporting 40 GB free, where the GC had no reason to compact. The budget and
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
because a byte total cannot distinguish a cache doing its job from a leak. `GET /manage/filecache/clear`
drops every payload and forces one compacting collection: cached payloads above 85 KB live on the large
object heap, which is reclaimed only on a Gen2 collection and never compacted by default, so clearing
without collecting would report success and hand nothing back to the operating system. That is the only
place in the application that forces a collection, and only ever on an operator's request.

Do **not** pool these payloads. Handing MVC a stream over a rented buffer would let eviction return that
buffer to the pool while a response is still writing it; GC-owned memory cannot fail that way, because the
stream holds a reference.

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

**The connection pragmas run once per pooled connection.** EF opens and closes the connection around every command, and `SqlitePragmaInterceptor` used to send its eight-pragma script on every open. It now runs once per SQLite handle and settings instance. 500 point lookups through EF, interleaved, medians of ten rounds: 56.2 ms before and 42.6 ms after, about 27 microseconds a query (history section 6zy).

**Small writes are one statement.** `MarkThumbnailNotApplicableAsync` (once per audio file on a first fill) and `MarkExcludedFromCacheAsync` are an `ExecuteUpdate` rather than a tracked load and a save, and `RecordProcessingFailureAsync` moves both failure counts in one `UPDATE`. The end-of-pass totals come from the reconcile walks rather than two `COUNT(*)`, except after a move or a folder delete; the file count had been 16 % of the NAS slow-query log.
