# 0014. The NAS database memory settings are the operator's choice

- **Status:** Accepted
- **Date:** 2026-09-08, revised 2026-12-01
- **Formerly:** `docs/decisions.md` section 7b, standing decision 14

Reporting this decision as a defect is a known false positive - see the [index](README.md).

## Context

Decided 2026-09-08, while closing the last of the review documents deleted that day. Section 4 credits `mmap 128 -> 0` and `cache 32 -> 2` with the 563.4 -> 177.7 MB drop, so the live values read like drift. Revised 2026-12-01: the 2026-11-30 performance review found that the values this record named were no longer the ones the NAS runs (its item R-5), and its benches had to know which to use.

## Decision

**The live NAS `config.json` runs `Database.MemoryMapLimitInMegabytes` and `CacheSizeInMegabytes` at values of the operator's choice**, which need not be the `0` and `2` the tree ships. It reads like drift and is not. On 2026-09-08 they were `64` and `8`; the live file read on 2026-12-01 carries **`8` and `2`** - an 8 MB memory map and a 2 MB page cache. A benchmark of a database query measures at the values the live file carries when it is taken - `8` and `2` since 2026-12-01, first used by [0051](0051-pending-claim-reads-a-partial-index.md).

## Consequences

The sibling of [0011](0011-nas-byte-cache-limits-by-choice.md), and the same instruction: do not raise it, and do not "correct" the live file.
