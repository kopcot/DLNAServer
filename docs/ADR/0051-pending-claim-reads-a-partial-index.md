# 0051. The pending-processing claim reads a partial index, and the idle poll waits at most 30 seconds

- **Status:** Accepted
- **Date:** 2026-12-01

Reporting this decision as a defect is a known false positive - see the [index](README.md).

## Context

`MediaFileRepository.GetPendingProcessingAsync` is how `MediaProcessingHostedService` finds files that still need metadata or a thumbnail. Its predicate compares two columns of the same row - `MetadataStamp != ContentStamp`, `ThumbnailStamp != ContentStamp` - which no ordinary index can serve, so SQLite answered `ORDER BY CreatedUtc LIMIT 25` by walking `IX_Files_CreatedUtc` and fetching every row it named. On a settled library that is every row, in an order a first fill makes random against the table ([0007](0007-first-fill-dating-not-gated-on-file-creation-setting.md)), on every idle poll; during a first fill each claim walked again past the rows already done. Production showed it as the one slow query every night at about 01:00 (0.5-0.64 s, 30 of 30 nights) after something on the NAS empties the page cache. [history.md](../history.md) section 6t had looked at that entry and left it alone, naming a partial index as the fix "if it ever matters"; the 2026-11-30 performance review measured it (finding M-01, four reviewers) and the maintainer chose "Partial index + migration" for it. The idle poll's 4-minute ceiling existed only because each empty poll was that full walk (finding M-20).

## Decision

**The claim is served by `IX_Files_PendingProcessing`, a partial index on `Files(CreatedUtc)`, added by the migration `20261201110857_AddPendingProcessingIndex`.** Its filter holds the rows the claim can return, with one exception named below:

```sql
(NOT ("IsMetadataSuppressed") AND ("MetadataStamp" <> "ContentStamp" OR "MetadataStamp" IS NULL) AND "MetadataFailureCount" < 3)
OR (NOT ("IsThumbnailSuppressed") AND ("ThumbnailStamp" <> "ContentStamp" OR "ThumbnailStamp" IS NULL) AND "ThumbnailFailureCount" < 3)
```

- **The claim's predicate is that filter, word for word.** SQLite uses a partial index only when a term of the WHERE matches the index's filter, so the filter text in `MediaFileEntityConfiguration` is EF Core 9's own SQL for the claim's predicate, without the table alias. The failure cap reaches the SQL as the literal `3` through `EF.Constant(maxFailureCount)`, so the match is textual. A parameter bound to 3 would also be matched - SQLite compares a bound value against the filter and re-prepares the statement when the binding changes, which the falsification run showed - but that is an optimiser detail no test of ours controls, and the literal is what the filter text says. The first version of this decision kept the cap out of the filter and repeated the filter as a first conjunct in front of the parameterised predicate; once the cap moved into the filter the two halves were the same text, so the repeat went.
- **The cap in the filter is `MediaProcessingHostedService.MaxFailureCount`.** `MediaProcessingHostedServiceTest.MaxFailureCount_IsTheCapInThePendingIndexFilter` reads the model's filter and fails when the two differ. Changing the cap therefore means a migration that recreates the index with the new number; a caller passing another cap still gets correct rows, only without the index.
- **The suppression flags are in the filter, as they are in the claim.** A folder-scope *Clear* sets the stamp to NULL and the flag to true; a filter without the flags would keep every cleared row in the index forever and walk them on every poll (the steelman's point on M-01).
- **Rows under `Library.ExcludeFolders` can stay in the index.** The claim filters hidden paths with its own terms, which a static filter cannot carry. A folder excluded after its files were indexed but before they were processed keeps those rows (reconcile keeps a row while its file exists), unprocessed, so they stay indexed and every idle poll steps over them. Believed rare - it needs an exclusion added mid-fill - and not measured; stamping or suppressing the rows an exclusion hides would close it, and is not done.
- **Retired rows leave the index.** A half that failed three times is out of the filter, so a file with both halves retired is not indexed at all. That is not a handful of broken files on every box: without ffmpeg every audio and video file fails its metadata - and a video its thumbnail - three times, so on such a box retired rows are most of the library. Recreating a file, letting it back in, or a change of content resets the counts, and the row re-enters the index with them.
- **`PendingClaimIndexTest` is the guard.** It reads the `EXPLAIN QUERY PLAN` of the command the repository really sends, without statistics, after `ANALYZE`, with `ExcludeFolders` set as on the NAS, and with and without recently failed files to skip, and fails unless the plan names the index. An EF upgrade that writes the null compensation differently, or an edit to either half, drops the claim back to the full walk with no other symptom; that test is what notices.
- **The idle poll's ceiling is 30 seconds** (`MediaProcessingHostedService._maxIdleDelay`, was 4 minutes), so a new file on an idle server waits at most that long for its preview. An empty poll now reads an empty index - about 2,900 of them a day.

**Rejected:**

- **(b) an `AnyAsync` probe before the claim.** No schema change and 3.6-12.9 ms in the review's benches, but still a full scan of `Files` on every poll, and it leaves both the nightly cold walk and the first fill's repeated walk in place.
- **(c) ordering so SQLite scans in row order (`+CreatedUtc`).** 17 ms settled, about 30 times worse on a first fill, changes the processing order, and EF cannot express it.
- **(d) skipping the query while `ILibraryChangeSignal.Generation` is unchanged** (finding M-19, marked a wrong fix). Correctness would depend on every requeue path marking the signal, and several do not; after the index the poll it would save costs about a millisecond.
- **A stored generated column `NeedsProcessing` with a partial index on it.** The sturdier shape if EF could not have emitted matching text; it did, and the plan test pins it, so the extra column is not needed.

## Consequences

Measured on a throwaway 25,000-file database built from the repository's migration script, at the live NAS settings `cache_size` 2 MB and `mmap_size` 8 MB, a fresh connection per run, medians of 41 runs with the exact SQL EF sends, `ExcludeFolders` set, on a Windows dev box (history section 6zy):

| Claim | before (no index, old SQL) | after (index + conjunct) | control (conjunct, no index) |
| --- | --- | --- | --- |
| Settled library, no statistics | 76.3 ms, `SCAN f USING INDEX IX_Files_CreatedUtc` | 0.85 ms, `SCAN f USING INDEX IX_Files_PendingProcessing` | 76.4 ms |
| Settled, after `ANALYZE` | 82.6 ms | 1.00 ms | 86.2 ms |
| First fill, half done | 41.1 ms | 1.30 ms | 43.4 ms |
| First fill, 90 % done | 65.8 ms | 1.15 ms | 59.0 ms |

The rows above carry no retired files. The first version of the filter kept retired rows, so on a box without ffmpeg every idle poll walked them all; the same bench shape with every audio and video row retired, `ANALYZE` run, idle claim returning nothing (history section 6zy):

| Idle claim, no ffmpeg | first version (cap outside the filter) | the cap in the filter |
| --- | --- | --- |
| 40 % of 25,000 rows retired | 23.2 ms, 10,000 index entries walked | 0.44 ms, 0 entries |
| Every row retired | 52.6 ms, 25,000 entries | 0.41 ms, 0 entries |

Both plans name `IX_Files_PendingProcessing`; the difference is how much of it there is. The same claim with no recently failed files to skip, the usual idle shape, reads 0.36-0.38 ms.

The index costs inserts: a first fill of 25,000 rows in 500-row transactions took 1,634 and 2,702 ms with it against 1,346 and 2,304 ms without, in two interleaved builds - about 17-21 %, paid once per first fill and per rescan from empty.

- **"The failure cap is a constant in the SQL rather than a parameter" is a choice, not a defect.** The literal keeps the match textual; SQLite would also match a parameter bound to 3, so turning it back into a parameter passes `PendingClaimIndexTest` and is not a regression either. It costs one more entry in EF's query cache per distinct cap, and there is one.
- **"The index filter is a hard-coded string" is a false positive** for the same reason: it has to match EF's text, and the tests, not a shared constant, are what keep the two together - EF writes the query, the migration writes the index, and the cap test ties both to the host's cap.
- **A finding that the plan no longer names the index** - after an EF or SQLite upgrade - is real: regenerate the filter from the SQL the test prints and add a migration that recreates the index with it.
- **Lowering the ceiling further, or adding a wake signal from the indexer**, is a new decision with its own measurement; 30 s was the review's figure.
- The `(IsExcludedFromCache, FullPath)` partial-index question in [decisions.md](../decisions.md) section 7b is a different index and is not decided by this.
