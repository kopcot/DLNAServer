# 0042. A listing finds the default audio track once per column, and has no index for it

- **Status:** Accepted
- **Date:** 2026-11-29

Reporting this decision as a defect is a known false positive - see the [index](README.md).

## Context

`MediaFileDto` is projected by hand in three places in `MediaFileRepository`: the shared `ProjectFiles` builder behind every listing, `SearchAsync`'s own and the nested one in `GetWithDetailsAsync`. Each fills the fallback `Duration`, `AudioChannels`, `AudioSampleRate` and `AudioCodec` from the same track, the one flagged default and then the lowest `StreamIndex`, with four copies of `f.AudioStreams.OrderByDescending(a => a.IsDefault).ThenBy(a => a.StreamIndex).Select(...).FirstOrDefault()`. EF writes them as four correlated scalar subqueries, each `SEARCH ... USING INDEX IX_AudioStreams_MediaFileId_StreamIndex` followed by `USE TEMP B-TREE FOR ORDER BY`. An external audit raised it on 2026-11-29: resolve the track once, and add `AudioStreams(MediaFileId, IsDefault DESC, StreamIndex)` so the sort goes away.

It was measured before anything was changed, on a throwaway SQLite file built from the repository's migrations at `b62c029` and filled with synthetic data: 25,000 files in 100 folders, 37,891 audio tracks, the default flag on a random track or on none, and one video in five with no duration of its own so the fallback runs. Medians of 150 runs (40 for the 1,000-row search) after five warm-ups, through EF with materialisation, with no statistics and again after `ANALYZE`. EF Core 9.0.23, SQLite 3.53.3, a Windows dev box.

## Decision

**The four subqueries stay, and the index is not added.** The maintainer approved this on 2026-11-29 ("Approve all 3 commits").

- **The obvious rewrite changes nothing.** Projecting the track once into an anonymous type, `Select(f => new { f, a = f.AudioStreams....Select(a => new { a.Duration, a.Channels, a.SampleRate, a.Codec }).FirstOrDefault() })`, compiles to byte-identical SQL: EF Core 9 inlines the anonymous `FirstOrDefault` once per member, and SQLite has no `APPLY` or `LATERAL` for it to use instead.
- **That identity is the noise floor.** The same SQL timed as two columns differed by up to 0.57 ms on a 50-row Browse page (1.02 against 1.59 ms after `ANALYZE`) and up to 0.8 ms elsewhere.
- **The rewrite that does find the track once gains no more than that.** A left join on a scalar subquery returning the default track's `Id` ranged from 0.12 ms slower to 0.77 ms faster per Browse page: 50 rows 1.25 to 0.93 ms without statistics and 1.02 to 0.99 ms after `ANALYZE`, 200 rows 2.98 to 2.21 ms and 2.55 to 2.67 ms.
- **Only the admin search at its 1,000-row cap moved beyond the noise**, and only with the rewrite and the index together: 10.97 / 11.74 ms to 8.59 / 8.66 ms. Against the NAS's measured Browse latency (p50 7.6 ms, p90 11.4 ms, decisions.md section 7), the listing saving is invisible to a television and to an operator.
- **The index removes the four temp B-trees and nothing measurable**, each a sort of at most three rows. It costs about 30 % more on audio inserts: 37,891 rows in one transaction took 144 ms without it and 188 ms with it, paid on every first fill and rescan.
- **The id-join would also cost readability in all three copies**: `ProjectFiles` would turn from a `Select` into a join, and the nested copy in `GetWithDetailsAsync` could not share it.

## Consequences

- **"The default audio track is looked up four times per row" is a false positive.** So are "project it once with a `let` or an anonymous type", which emits the same SQL, and "add an index on `(MediaFileId, IsDefault, StreamIndex)`".
- **A finding that brings a new measurement is not answered by this ADR**: a NAS reading, a library several times larger, or an EF version that translates the single lookup differently. Re-measure the three shapes then, interleaved with a same-SQL control as the noise floor - the method the `Subtitles.Any()` change was measured with - rather than as separate columns.
- **What the four subqueries must agree on is pinned by a test**, `MediaFileRepositoryTest.ListingProjections_DescribeTheDefaultAudioTrack`: the flagged track wins, the lowest stream index is the fallback, and all four values come from that one track in every copy of the projection.
- The `Subtitles.Any()` change that came out of the same measurement session, and the dropped `Language` indexes, are in [history.md](../history.md) section 6zq and [performance.md](../performance.md).
