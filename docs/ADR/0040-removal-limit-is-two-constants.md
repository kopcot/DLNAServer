# 0040. The removal limit is two constants, and covers rows outside every source folder

- **Status:** Accepted
- **Date:** 2026-11-28

Reporting this decision as a defect is a known false positive - see the [index](README.md).

## Context

Reconciliation deletes every indexed row whose file or folder is definitely gone, and a folder delete cascades into everything under it. The unusable-folder gate stops a pass whose *source folder* is missing or empty, but a mount nested inside a source folder that fails to come up leaves an empty folder behind while the source folder stays perfectly readable - and every row under it then reads as definitely absent (W-7, `docs/history.md` section 6zh). The maintainer accepted a breaker for it (decision D1 of the W batch plan) and settled its shape on 2026-11-28.

## Decision

**When one pass would remove more than 25 % of a group's indexed rows AND at least 200 of them, it removes nothing in that group and logs an Error.** A group is one configured source folder, with everything beneath it; files and folders count together, as rows, not as cascade results.

- **The two numbers are `const`s in `LibraryIndexer` (`RemovalLimitMinimumRows`, `RemovalLimitMaximumPercent`), not settings.** A setting nobody tunes is configuration surface to validate, document and show on the Settings page for no gain; a deployment that ever needs another value is a code change.
- **Rows that no configured source folder covers are one more group, under the same rule.** The maintainer chose this over exempting them ("Breaker covers them"). Taking a source folder out of the configuration, or narrowing one, removes every row indexed under it, so that group's share is often 100 % and it trips whenever it holds 200 rows or more. That is intended: the operator confirms with the override.
- **A one-time override, `POST /manage/allowNextDeletions`, lets the next pass through**, for every group, and starts that pass. It lives in memory (`IDeletionBreakerOverride` in `Core.Hosting`), and a restart disarms it. **The next pass to start after it is armed takes it, at the start of the pass and under the index lock, whatever that pass then finds**: nothing over the limit uses it up idle, and a pass stopped before the check - an unusable source folder, a halt, a cancellation - spends it unused and logs that (`LibraryIndexer` EventId 22). Changed on 2026-11-28 by the B6b review from "the next pass that reaches the check": that wording let an override armed during an outage survive every gated pass and wave through whatever the first ungated pass found, and let a pass already walking when the override was armed take it from the one requested.

## Consequences

- **"Make the limit configurable" is a false positive.** So is reporting the two numbers as magic values.
- **"Rows outside every source folder should be exempt" is a false positive** - it was the alternative on offer and was declined.
- **A group is the whole source folder, and that is the limit's known gap.** A nested mount that fails is held back only when it is more than a quarter of its source folder: on a single source folder of about 25,500 files that is roughly 6,400 rows, so a 3,000-file sub-mount is still removed, logged only at Debug (EventId 19). A test pins that a vanish of about a tenth of the root is removed. Detecting the failed sub-folder itself is open work in `docs/decisions.md` section 7b, not a defect in this decision.
- **A source folder taken out of the configuration is no longer listed as one, held back or not.** The source-folder listing - Browse's root and the Library page, both `MediaDirectoryRepository.GetSourceRootsAsync` - keeps only the rows under a source folder configured at the moment it is read, with no stored state, so the folder leaves the listing when the settings change and returns when they name it again, scan or no scan; the repository's EventId 1 (Debug) names what it left out. Its rows stay until the override lets them go, and lookup by identifier is unaffected, so a renderer mid-stream is not cut off. On the application-folder fallback the folders kept from before are not listed either, which the maintainer accepted. Its files can still appear in the flat listings - recently added (the television's root included), both searches and the language filters - until the override lets them go; that is open work in `docs/decisions.md` section 7b. Replaced on 2026-11-28 a stored flag the breaker cleared (`LibraryIndexer` EventId 23, retired), which only a pass reaching the removal check could clear.
- While a group is held back, nothing under it is removed, pruned or has a subtitle link dropped; inserts, moves and content updates still apply. The admin pages do not yet show that removals are held back - that is open work in `docs/decisions.md` section 7b, not an oversight in this decision.
