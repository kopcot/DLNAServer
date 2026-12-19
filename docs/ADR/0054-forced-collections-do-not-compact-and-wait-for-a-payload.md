# 0054. Forced collections do not compact, and wait for a payload worth collecting

- **Status:** Accepted
- **Date:** 2026-12-02

Reporting this decision as a defect is a known false positive - see the [index](README.md).

## Context

Two places collect without an operator asking. An evicted film forces a collection about a second after its eviction (`ServedFileCache.CollectEvictedMediaAsync`), because on the NAS a film let go of stayed on the large object heap, 264.9 MB with the cache empty, until someone pressed *Empty the memory*. And the end of a processing run settles (`MediaProcessingHostedService.SettleAsync`): two forced collections, the SQLite pools cleared and `malloc_trim`. Both set `GCSettings.LargeObjectHeapCompactionMode` to `CompactOnce` and ran a blocking, compacting gen2.

The 2026-11-30 performance review (M-02, M-104, M-21) found three costs in that shape. Compacting slides every live large object behind the freed one with every thread suspended, which it measured at 266 ms for 1.75 GB moved on a dev box. Every evicted media payload asked for a collection, so a slideshow of photos or an album forced one gen2 a minute for a few megabytes each. And a processing run of one file - a single photo copied in - settled as a 25,000-file first fill does. The section 3 rule in [decisions.md](../decisions.md) still read "never force a GC in normal operation", which the code had not matched since the eviction collection was added. The maintainer chose "everything, GC too" on 2026-11-30, with a constrained Linux reading as the gate.

## Decision

**Neither automatic collection asks to compact.** Both call `GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: false)` and no longer touch `LargeObjectHeapCompactionMode`. The code never requests compaction; the runtime may still choose to compact the small object heap on its own heuristics, as for any full collection it finds fragmented, and the `compacted` that EventId 10 and EventId 11 log reports that choice, not the request ([history.md](../history.md) section 6zzk). What released the 264.9 MB was running the collection after the eviction callback had let go of the buffer, not compacting: a dead payload that owns its large-object-heap region - a film of hundreds of megabytes - has that region returned either way. That much is measured, and only under a heap hard limit (below). Smaller payloads sharing a region with live ones, which M-104 now also routes into this collection at the shipped 32 MB per-file limit, and a heap with no hard limit, as `NasBuild.sh` runs, are unmeasured: a non-compacting collection frees their space for reuse but may keep the region committed. That replay is open work in decisions.md 7b, and EventId 10 logs committed memory so a NAS log can answer it. *Empty the memory* still compacts, because an operator asked for everything back.

**An eviction forces a collection only once 32 MB of evicted media has piled up since the last gen2** (`ServedFileCache.EvictedBytesPerCollection`, about one large-object-heap region). The tally is cumulative and starts again whenever the gen2 count has moved, since any gen2 - the runtime's own or the last forced one - has already freed what it counted. A smaller eviction is logged (EventId 9, Debug) and left to the next collection the runtime makes on its own. The one-second deferral and the coalescing of a sweep's evictions into one collection are unchanged.

**A processing run settles only once it is worth it**: when at least 50 files (`SettleAfterFiles`) have been processed since the last settle, or the working set has grown by at least 64 MB (`SettleAfterGrowthInBytes`) over the passes that processed files since the last settle - summed per pass, so a film the served-bytes cache took or let go while the queue was idle does not count. A run below both is logged (EventId 12, Information) and its count carried into the next run, so a trickle of arrivals still settles once it adds up.

Every forced collection logs its pause and whether it compacted: `ServedFileCache` EventId 10 (Information), with the managed heap and the committed bytes either side, and `MediaProcessingHostedService` EventId 11 (Debug), with both of the settle's pauses.

Measured in a Linux container limited the way the NAS's smallest supported sibling would be (`DOTNET_GCHeapHardLimit=0x80000000`, `--memory 3g`, 4 CPUs, `MALLOC_ARENA_MAX=2`), replaying the 264.9 MB scenario ([history.md](../history.md) section 6zzh):

| Eviction | Compacting (before) | Not compacting (now) |
| --- | --- | --- |
| One 265 MB film, nothing else live | 10.8 ms, managed heap 275 -> 8 MB | 10.7 ms, 275 -> 8 MB |
| One of three films, 512 MB still live | 21.3 ms, 786 -> 520 MB | 6.1 ms, 786 -> 520 MB |

The memory released and the bytes committed afterwards were the same in both shapes (532.6 against 532.0 MB).

The settle thresholds were measured in the same container by copying JPEGs into the library in seven batches - 1, 1, 1, 10, 10, 50 and 200 files - with a Browse every 50 ms throughout, on the base (`0f10143`) and on this change:

| | Base: settle after every run | This change |
| --- | --- | --- |
| Settles | 7, each giving back 3-13 MB (194 -> 191 MB after one file, 207 -> 194 MB after 200) | 2: after the 50-file batch (61 files counted, 217 -> 196 MB) and after the 200 |
| Runs deferred | - | 5, the working set at most 26 MB above where the count started |
| Gen2 collections over the run | 16 | 6 |
| Working set after 5 idle minutes | 197.1 MB | 200.0 MB |
| Browse p50 / p99 | 7.6 / 17.4 ms | 7.0 / 15.4 ms |

A settle after a handful of photos bought back a few megabytes for two forced gen2 collections; deferring them cost 3 MB at rest. The 64 MB growth arm never fired on photos - it is there for a run of few but large files, which this run did not have.

## Consequences

- **"A forced `GC.Collect` in normal operation" is a false positive** for these two sites, and for *Empty the memory*. A fourth site needs its own ADR. What stays banned is the reference's shape: a compacting collect on every eviction through an unbounded chain.
- **"Compact the large object heap to give memory back" is answered here for films that own their region, measured under a heap hard limit**: the release was the same without compacting. It is not answered for small payloads sharing a region or for a heap with no limit (decisions.md 7b). Reopen with a reading where a non-compacting collection leaves freed memory committed - EventId 10 prints it.
- **Media evicted below 32 MB is not collected at once.** At the shipped 32 MB per-file limit, a single eviction reaches the threshold only at that size; at the NAS's 512 MB limit almost every film is above it, so the change there is that photos and songs stop forcing collections of their own.
- **A small run does not settle.** Its few megabytes stay borrowed until the count or the growth reaches the threshold, or until the runtime collects on its own; a settle after one to ten files gave back 3-10 MB in the measurement above.
- **The 32 MB, 50-file and 64 MB values are constants, not settings.** Change them with a constrained reading, not by feel.
