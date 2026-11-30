# 0043. Browse reads a slimmer file record

- **Status:** Accepted
- **Date:** 2026-11-30

Reporting this decision as a defect is a known false positive - see the [index](README.md).

## Context

Browse read every column of `MediaFileDto` and used 21 of its 33: the processing stamps, suppression flags, failure counts, `FileModifiedUtc`, `CreatedUtc`, `IsExcludedFromCache` and the `HasSubtitleTracks` `EXISTS` reach no DIDL-Lite item. The 2026-11-29 performance audit raised it as P3, and the maintainer chose to build it rather than record it as declined ("P3 BUILD the slim MediaFileBrowseDto", option (a) of the plan). Measured through the repository on a throwaway database of 25,000 files, interleaved with a full-to-full control, a Browse page of 32, 50 or 200 rows was about 24 % faster and allocated 33 to 42 % less, on a Windows dev box: a quarter of a millisecond per page, against the NAS's measured Browse p50 of 7.6 ms. The numbers and the method are in [history.md](../history.md) section 6zv. The review of the change on 2026-11-30 attacked its duplication from five directions, which is why it is recorded here.

## Decision

**Browse reads `MediaFileBrowseDto` (`Core.Contracts`), and nothing else does.**

- **Scope: Browse only.** `ContentDirectoryService` and `DidlMapper` read the file through `GetBrowseByDirectoryPageAsync`, `GetBrowseRecentlyAddedAsync` and `GetBrowseByPublicIdAsync`, the twins of `GetByDirectoryPageAsync`, `GetRecentlyAddedAsync` and `GetByPublicIdAsync` with the same filter, hiding rule, order and slice. `DidlMapper` takes only the slim record, so nothing on the Browse path can read a column it does not carry. `GET manage/directory/{id}` and `GET manage/fileLast`, `Library.razor`, delivery and the processing worker keep `MediaFileDto` and the three existing methods, and no JSON response changes shape.
- **The projection is a fourth hand-kept copy**, `MediaFileRepository._browseProjection`, beside the three [ADR 0042](0042-default-audio-track-resolved-per-column.md) describes. It keeps its own four default-audio-track subqueries, as that decision keeps them in the other three.
- **What the two shapes share is code, not a convention.** `FilterFiles` is the one definition of which rows a listing reads, used by `ProjectFiles` and the Browse reads alike. `OrderFolderFiles` is the one definition of a folder page's order, used by both page methods. It breaks a tie by the row key in the sort's own direction - two files can share a title, `Film.mkv` and `Film.mp4`, or a date - so the order is total by contract rather than by the plan SQLite happens to choose. SQLite already returned tied rows in rowid order, so the tiebreak moved nothing on the wire: the scratch probe with tied titles and dates was byte-identical before and after, and the query plans are unchanged apart from the added `ORDER BY` term, still served by the `(DirectoryId, Title)` and `(DirectoryId, FileCreatedUtc)` indexes. Both helpers are shared query builders under [ADR 0041](0041-database-commands-tagged-with-class-and-method.md): never tagged, their callers are.
- **The copy is guarded by tests, because the compiler guards only part of it.** Its 10 `required` members are checked by the build. Every other member is checked by `MediaFileRepositoryTest`:
    - the agreement tests compare each Browse method with its full twin, every shared member equal and the rows in the same order, for all four page sorts, recently added and the lookup by identifier, over a folder whose title, date and indexing orders differ and which carries a video duration that differs from its audio track's, a removed subtitle link, two file types and two sizes;
    - `MediaFileBrowseDto_EveryProperty_IsOnTheFullRecordWithTheSameType` fails when a member is renamed or retyped on one record and not the other, which the agreement tests cannot see, since they compare only the members both records have;
    - `ListingProjections_DescribeTheDefaultAudioTrack` reads the default track through the three Browse methods as well as the three full copies.
- **The bytes a television receives are pinned** by `ContentDirectoryBrowseTest.Browse_AFolderAFileAndTheRoot_SendTheRecordedDidl`: a folder listing, a `BrowseMetadata` and the root over a real index, compared with DIDL-Lite recorded at `c2c9d38`, before Browse read a record of its own, with identifiers, dates and the temporary folder name masked. It is not a reference-server capture, which is why it is not under `GoldenFiles/`.

## Consequences

- **"Merge the two projections" is a false positive.** So is "compose the Browse record from `ProjectFiles`": narrowing a projection after the fact is not guaranteed to drop its subqueries from the emitted SQL - the reason `GetPlayableNeighboursAsync` is not composed over it either - and the copy is what buys the saving.
- **"Put the twelve columns back" and "Browse should read `MediaFileDto`" are false positives** too: either undoes the measured saving for a record no television sees more of.
- **A column a DIDL-Lite item starts carrying is added to `MediaFileBrowseDto` and to `_browseProjection`.** The build insists only for a `required` member. An optional one left unset in the projection is caught by the agreement tests only when the seed gives it a value, so the seed (`SeedBrowseLibraryAsync`) gets one in the same change.
- **What the review found right, and a later change must not undo:** `DidlMapper` takes only `MediaFileBrowseDto`, so a `MediaFileDto` overload would reopen the wide read; the 10 `required` members stay required rather than being relaxed to shorten test seeds; `FilterFiles` stays the one row filter rather than being inlined back during a refactor; `BrowseMetadata` hides by `HiddenFromDelivery`, as delivery by identifier does, not by the listing rule; the recording test double throws for the Browse methods on purpose; recently added orders by the indexing date before projecting, because that date is not on the record.
- **A finding that brings a new measurement is not answered by this ADR** - a NAS reading, or a library several times larger. Re-measure the two shapes interleaved with a same-shape control, as 6zv did.
