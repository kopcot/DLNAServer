# 0055. The Dashboard count and the file search judge hiding per folder, with the same result

- **Status:** Accepted
- **Date:** 2026-12-19
- **Supersedes:** [0019](0019-sql-exclusion-predicate-stays.md)

Reporting this decision as a defect is a known false positive - see the [index](README.md).

## Context

[ADR 0019](0019-sql-exclusion-predicate-stays.md) kept the SQL exclusion predicate as it was - a `LIKE` over every file's path, `'/' || replace(FullPath, '\', '/') || '/' LIKE '%/<entry>/%'`, once per entry - and asked to be reopened only with a measurement that contradicted it. Its evidence was a day of NAS logs with no slow command at all. The NAS's `slowQuery202612.log`, read on 2026-12-19 (history section 6zzk), now holds 19 entries for `MediaFileRepository.CountByKindAsync` (the Dashboard's counts, 75.6 ms p50, up to 1,084 ms) and 7 for `SearchAsync` (Search files, 74 ms p50, up to 146 ms), over 24,563 files in 1,118 folders with four hidden entries. Both read every file, and the per-file path test was most of their cost: decisions.md section 7b had already measured it at about 8 ms per entry per 25,000-row pass.

The maintainer's constraint for the change: **the set of hidden files stays exactly the same**, including a file whose own name is an entry, full and partial paths, either separator and ASCII-only case folding.

## Decision

**`CountByKindAsync`'s count by type and `SearchAsync` hide through `HiddenPathQuery.ExcludeHiddenFilesByDirectory`; every other read keeps `ExcludeHiddenFiles`, and the predicate's patterns are unchanged.** Amended the same day: `GetLanguagesAsync`, the search page's language lists, is the third read to use it (below).

- **Why the result is the same.** The indexer stores a file under its own folder with its own name, so a file's path is its folder's path, a separator and its name. A match of `'/<entry>/'` in the wrapped file path either lies inside the wrapped folder path, or ends on a segment of the name. The first is judged once per folder: a non-correlated `Id IN (SELECT Id FROM Directories WHERE <the same LIKE>)`, which SQLite builds once and probes through a Bloom filter. The second needs the name to equal the entry's last segment, under the same `LIKE` folding, or to hold a backslash, which the path test turns into a separator on Linux; only those files get the full path test, and so does a file with no folder row. The two arms together are the old test, not an approximation of it.
- **Pinned by tests that passed on the old query before the change.** `MediaFileRepositoryTest.SearchAndCountByKind_ForAnEntry_HideExactlyWhatThePathTestHides` runs 25 entry-and-file cases through both methods, each once in a folder row and once without one: folder names, a segment boundary (`PrivateL`), a file named by the entry (`secret.mkv`, `SECRET.MKV`), a partial path ending in a file name, a full path found inside a longer path, either separator, a Windows-style stored path, non-ASCII case (`été` against `ÉTÉ`), LIKE wildcards in an entry, and a name holding a backslash. `HiddenPathQueryTest` pins the name pattern as a literal.
- **A `NOT IN` per entry, not an `IN` of the visible folders.** The first version kept files whose folder was in the visible set; SQLite answered that with a `MULTI-INDEX OR`, one `IX_Files_DirectoryId_Title` seek per visible folder, and the count got slower (82 against 98 ms, one run).
- **No index.** The proposal paired the change with an index on `Files(DirectoryId, Mime)`, which makes the count of a folder-only predicate a covering scan. Under the constraint above the count must still read `FileName` and, for some rows, `FullPath`, so SQLite did not use the index - the plan stayed `SCAN f` - while a first fill of 24,563 files in 500-row batches took 15.1 s with it against 8.9 s without, one build each. No index means no migration, so upgrading costs nothing.
- **Only these reads.** The other callers - Browse, the folder listings, recently added - read one folder's rows or join from a small table, where the per-file test runs on few rows and the four subqueries over every folder would cost more than they save. The subtitle count inside `CountByKindAsync` starts from the links and keeps `ExcludeHiddenFiles` for that reason (0.8 against 3.0-5.4 ms).
- **`GetLanguagesAsync` joined them the same day** (history section 6zzo), once measured on the same synthetic database: it joins a file per audio or subtitle track, so the per-file test ran on every track before SQLite reached a language. Audio 60-63 against 35-36 ms, subtitles 43 against 29-30 ms, and after `ANALYZE` 83 against 40 ms and 45 against 32 ms; nothing hidden, 14 ms each. `MediaFileRepositoryTest.GetLanguagesAsync_ForAnEntry_HidesExactlyWhatThePathTestHides` runs the same 25 cases, each with and without a folder row, through the audio tracks, the embedded subtitle tracks and the linked subtitle files, and passed on the old query before the change.
- **What 0019 decided still stands everywhere else**: the predicate's patterns, and its per-file form on the listing and browse paths, where `ExcludeWithoutVisibleMedia` depends on a covering-index range seek.

Measured on a throwaway database built from the migrations in the NAS's shape (24,563 files, 1,118 folders, 162 subtitle links, four hidden entries hiding 138 files) at the NAS's 2 MB cache and 8 MB map, the shapes interleaved, medians of 30 rounds through EF on a Windows dev box - synthetic, not NAS numbers. Where a cell is a range, the higher end is the final code measured again on a busier box (the floor, nothing hidden, was 27 ms there):

| Read | per-file test | per folder |
| --- | --- | --- |
| Count by type (nothing hidden: 21-27 ms) | 112-156 ms | 46-66 ms |
| Search, a term matching nothing, no order | 107 ms | 38 ms |
| Search ordered by path as `SearchAsync` is, a term matching nothing | 241-286 ms | 159-204 ms |
| Search ordered by path, a term matching about 100 files | 337 ms | 232 ms |
| Search ordered by path, a term matching every file, 1,000 taken | 11.3 ms | 15.2 ms |

## Consequences

- **"The hiding rule is written twice" is a false positive** for these reads: the patterns come from the same `BuildPattern`, the name arm from `BuildNamePattern` over the same `PathExclusion.Canonicalise`, and the test above holds the two shapes to the same answer.
- **A search whose term matches more files than its page pays a few milliseconds** for the four folder subqueries; the narrow searches the NAS logged gain more.
- **The equivalence rests on the indexer's invariant** that a row's `FullPath` is its folder's `FullPath`, a separator and its `FileName`. A writer that stored a file under another folder, or under another name, or that rewrote a folder row's `FullPath` in place instead of inserting a new row, would make these two reads disagree with every other listing about that file. `LibraryIndexerTest.IndexAsync_AfterAMoveAndARename_StoresEveryFileAsItsFolderPathAndItsName` pins it, and the equivalence test also holds the two shapes to the same rows directly.
- **"Add an index on `Files(DirectoryId, Mime)`" is answered here**: it helps only a folder-only predicate, which would stop hiding a file named by an entry.
- Reopen with a NAS reading of the three reads after the change.
