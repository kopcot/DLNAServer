# 0052. Media requests read a delivery record of their own

- **Status:** Accepted
- **Date:** 2026-12-01

Reporting this decision as a defect is a known false positive - see the [index](README.md).

## Context

A renderer asks for a film one byte range at a time - tens of requests per playback - and every one of them looked the file up through `GetByPublicIdAsync`, the full `MediaFileDto`: the folder, video and preview joins, the four default-audio-track subqueries and two `EXISTS`, to use eight columns. The 2026-11-30 performance review raised it as M-13 (two reviewers) and asked the maintainer whether a fifth hand-kept projection was acceptable against [ADR 0043](0043-browse-reads-a-slimmer-file-record.md), which kept delivery on the full record (question Q2); "fix all findings" took the review's recommended option, a slim read. The devil's advocate added that the live NAS has two temporarily hidden folders, so the compiled variant the review measured fastest never runs there (M-105); the bench below is at that shape too.

## Decision

**`/fileserver/file/{id}` and `/admin/media/file/{id}`, GET and HEAD, read `MediaFileDeliveryDto` (`Core.Contracts`) through `GetDeliveryByPublicIdAsync`, and nothing else does.**

- **Eight columns:** `PublicId`, `FullPath`, `Mime`, `DlnaProfileName`, `Extension`, `SizeInBytes`, `IsExcludedFromCache`, and `HasSubtitleFiles`, the one `EXISTS` a Samsung caption request needs. `IMediaContentResolver.Resolve` takes this record, so neither port can drift back to the wide read. `AdminMediaController.GetSubtitles` uses `FileName` and stays on `MediaFileDto`.
- **Hidden exactly as `GetByPublicIdAsync` is** - by `HiddenFromDelivery`, through the same `FilterFiles`, so a temporarily hidden file stops streaming and an excluded one does not.
- **Compiled while nothing is hidden from delivery, LINQ otherwise.** Each hidden entry adds its own `LIKE` term, so a non-empty list changes the query's shape and cannot be one compiled query; the compiled query carries the same [ADR 0041](0041-database-commands-tagged-with-class-and-method.md) tag.
- **The projection is a fifth hand-kept copy**, `MediaFileRepository._deliveryProjection`. This ADR narrows ADR 0043's scope sentence, "delivery ... keep `MediaFileDto`", for the two file actions, and ADR 0043 now says so; it is revised, not superseded.
- **The subtitle route asks `ExistsDeliverableAsync`** (an `EXISTS`, hidden the same way) rather than reading a record it discarded (M-32).

Measured through the repository on a scratch 25,000-file database at the live NAS settings (`cache_size` 2 MB, `mmap_size` 8 MB, [ADR 0014](0014-nas-database-memory-settings-by-choice.md)), random identifiers, medians of 7 rounds of 2,000 calls interleaved with a full-to-full control, on a Windows dev box ([history.md](../history.md) section 6zz):

| Hidden from delivery | Full record | Delivery record | Existence check |
| --- | --- | --- | --- |
| 2 entries (the NAS) | 438 us, 105.2 KB | 110 us, 35.4 KB | 83 us, 30.8 KB |
| none | 379 us, 91.1 KB | 37 us, 9.1 KB (compiled) | 36 us, 16.7 KB |

## Consequences

- **"Merge the delivery projection into the full one" and "delivery should read `MediaFileDto`" are false positives**: either undoes the measured saving on the request a film repeats most.
- **A column a media response starts reading is added to `MediaFileDeliveryDto` and `_deliveryProjection` together.** `MediaFileRepositoryTest` holds the copy: `MediaFileDeliveryDto_EveryProperty_IsOnTheFullRecordWithTheSameType` (and its count of eight), and `GetDeliveryByPublicIdAsync_AgreesWithTheFullProjection` for both branches, over the Browse seed with a linked and a removed subtitle, two types and two sizes.
- **What must not be undone:** the hiding rule is `HiddenFromDelivery`, never the listing rule; the compiled branch only for an empty list; the resolver takes the slim record.
- **A finding that brings a new measurement is not answered by this ADR** - re-measure the two shapes interleaved with a same-shape control, as above.
