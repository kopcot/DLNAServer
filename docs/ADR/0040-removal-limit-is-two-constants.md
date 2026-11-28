# 0040. The mass-removal limit is two constants, and covers rows outside every source folder

- **Status:** Accepted
- **Date:** 2026-11-28

Reporting this decision as a defect is a known false positive - see the [index](README.md).

## Context

Reconciliation deletes every indexed row whose file or folder is definitely gone, and a folder delete cascades into everything under it. The unusable-folder gate stops a pass whose *source folder* is missing or empty, but a mount nested inside a source folder that fails to come up leaves an empty folder behind while the source folder stays perfectly readable - and every row under it then reads as definitely absent (W-7, `docs/history.md` section 6zh). The maintainer accepted a breaker for it (decision D1 of the W batch plan) and settled its shape on 2026-11-28.

## Decision

**When one pass would remove more than 25 % of a group's indexed rows AND at least 200 of them, it removes nothing in that group and logs an Error.** A group is one configured source folder, with everything beneath it; files and folders count together, as rows, not as cascade results.

- **The two numbers are `const`s in `LibraryIndexer` (`MassDeletionMinimumRows`, `MassDeletionMaximumPercent`), not settings.** A setting nobody tunes is configuration surface to validate, document and show on the Settings page for no gain; a deployment that ever needs another value is a code change.
- **Rows that no configured source folder covers are one more group, under the same rule.** The maintainer chose this over exempting them ("Breaker covers them"). Taking a source folder out of the configuration, or narrowing one, removes every row indexed under it, so that group's share is often 100 % and it trips whenever it holds 200 rows or more. That is intended: the operator confirms with the override.
- **A one-time override, `POST /manage/allowNextDeletions`, lets the next pass through**, for every group, and starts that pass. It lives in memory (`IDeletionBreakerOverride` in `Core.Hosting`), a restart disarms it, and the next pass that reaches the check consumes it whether or not anything would have tripped.

## Consequences

- **"Make the limit configurable" is a false positive.** So is reporting the two numbers as magic values.
- **"Rows outside every source folder should be exempt" is a false positive** - it was the alternative on offer and was declined.
- While a group is held back, nothing under it is removed, pruned or has a subtitle link dropped; inserts, moves and content updates still apply. The admin pages do not yet show that removals are held back - that is open work in `docs/decisions.md` section 7b, not an oversight in this decision.
