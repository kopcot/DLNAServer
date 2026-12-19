# DlnaServer - status and history

What has been built, what is deployed, and the batch-by-batch record of every change with its reasoning.
Append-only in practice: an entry here describes the moment it was written.

Its sibling is [decisions.md](decisions.md), which carries the conventions and the traps, and the standing
decisions are in [ADR/](ADR/README.md) - read those before working. Split out of `PLAN.md` on 2026-09-23.

**Section numbers are unchanged from `PLAN.md`** on purpose, so a reference to "section 6n" still
resolves.

## Where things stand

The server runs on the QNAP NAS and a television plays from it. Milestones 1 to 10 are complete, the
build is at 0 warnings, and **1,766 tests pass** (677 unit, 1,040 integration, 24 architecture, 25 admin UI).

**The NAS was last seen on `2.1.1201+56e7e08`.** Checked 2026-12-01, and again the same evening, against
`http://192.168.1.200:26853/admin/about`, which answered and reported `2.1.1201+56e7e08` on .NET 8.0.20; the server was redeployed with `NasBuild.sh` to `T:\apps\Dlna-server` on 2026-12-01 20:04 (section 6zzb has the readings). `56e7e08` is the commit before perf batch B3, so it is behind every later commit. A later product version leaves it behind again. That one request is the cheapest way to ask again later. Deploying is not a routine redeploy:
see "Deploying is not a routine redeploy" in section 8 of [decisions.md](decisions.md).

What is owed needs a person, a television or a quiet server rather than a patch, and the list lives in
section 7b of [decisions.md](decisions.md).

---

## 0. Status notices, 2026-09-02 to 2026-09-15 - SUPERSEDED, kept for what they record

This was the preamble of `PLAN.md`: eighteen months of "READ THIS FIRST" blockquotes laid down over each
other, several of which already said they were superseded by the ones below them. It is kept because it
records real findings - the stale `config.json` on the NAS, the deployment checks, the reasoning behind
decisions taken at the time - and deleting it would lose them.

**Do not read it as current status.** "Where things stand" above is current; this is the record of how it
got there, newest layer first, and every dated claim in it should be read with its date attached.

# DlnaServer rewrite — working plan

> **START HERE. This file is now the only project document.** On 2026-09-08 the review history, both
> worklists and both session records were deleted; everything from them that was still live - open work,
> standing decisions and traps - is in **section 7b**. Read that before doing anything, and read
> section 7 for the conventions.
>
> **Deployed and measured.** The build runs on the NAS, working set 563.4 MB → **177.7 MB** after the
> memory pass (section 3), and a television plays from it. **789 tests pass at 0 warnings** with no
> vulnerable packages. The NAS still runs the build before `1.1.0915` - section 6n is not deployed yet. The memory work turned on a finding worth remembering: the NAS was running a
> **stale `config.json`**, which `NasBuild.sh` preserves across every redeploy, so every memory fix
> shipped as a config change had never once executed there.
>
> **A third `/review-all --full` and its five-batch fix pass ran on 2026-09-08 - section 6i, read it
> before the older review sections.** It found two Blockers in the configuration-reload path: a failed
> or missing re-read blanked every setting and the next scan cascade-deleted the index, and one
> invalid value poisoned `IOptionsMonitor` for the life of the process. Both are fixed and tested.
> **The `Migrations/` folder was squashed to a single `InitialSchema`**, which means the next deploy
> discards the NAS database and rescans - deliberate, and costed in 6i.
>
> **DEPLOYED 2026-09-08 ~17:43 UTC and verified live on 192.168.1.100** - the server starts, reads the
> real `config.json`, rebuilt its database to 25,596 files, serves a correct SOAP Browse, and an LG
> television plays films, photos and music from it. Section 6i carries what was checked and how.
> A `FileCreatedUtc` anomaly spotted during that check was chased down and is **not a defect** - it
> is what `Library.UseFileCreationDateTime: false` means. Section 6i records the evidence and the
> reasoning so it is not re-investigated.
>
> **What is owed.** Two things need a person or a quiet server, not a patch: confirmation of the four
> DIDL fields **on a real television** (they are on the wire - read off the live server on 2026-09-08 -
> so what is left is whether a set honours them), and a **quiet memory reading** once the metadata pass
> finishes. One needs a database: **W9**, whether the two `Language` indexes earn their keep, which is
> two `EXPLAIN QUERY PLAN` statements written out in section 7b. And one needs the application running:
> **the two Blockers from 6i are config-shaped**, so a green build and a green suite do not verify them -
> section 7b lists the exact steps.
>
> **The preview player now says why a file will not play** rather than showing a dead one - 679 files,
> `.avi` mostly. The server and the configuration were both correct all along; standing decisions 20 and
> 21 carry the proof, so do not go looking for a MIME bug.
>
> **Everything else from the review documents is closed.** The 2026-09-08 pass fixed B3, B4, B6, B7, B8,
> B9, B10 and B12, decided W6 and W10, added the missing `.AsSplitQuery()`, and covered the M2
> unreadable-folder guard that had been called untestable. **It is deployed and live** - the maintainer redeployed
> at 12:34 local (10:34 UTC) on 2026-09-08, confirmed by `/manage/thumbnail` answering with the
> `nextAfter` and `mediaFileFullPath` that only the B8 fix produces.
>
> **Four findings from the third pass were deliberately NOT applied**, and one of them was simply wrong.
> They are standing decisions 22-27 and the closing part of section 6i: UPnP error 701, the SSDP
> local-address resolution, the `LibraryScanner` walk rewrite, the retroactive `GenerateFor*` re-enable -
> and the `DLNA.ORG_OP` rename, which was a **false positive** that would have introduced the very
> inversion it reported. Do not re-raise any of them without reading why.

> **Five admin-UI asks landed 2026-09-12 - section 6m**, with the overlay's zoom corrected the same day
> after the maintainer found it enlarging photographs smaller than the screen and calling that 100%, and **corrected
> again on 2026-09-14**: fitted and zoomed are now mutually exclusive modes rather than one expression
> setting `zoom` and `max-width` together, which moved the cap with the level and squashed a growing
> picture. A photograph opens larger on a click: an overlay
> with zoom on a desktop, `/admin/photo/{id}` on a phone, and **CSS decides which**, so there is no
> user-agent sniffing and no JavaScript. `ProcessingActions` now starts shut on both pages, and on the
> preview page it sits above the file facts. **Reset reopens the filter panel, reversing the 2026-09-10
> decision in section 6k** - do not restore it without reading 6m. Two new pages, `/admin/help` and
> `/admin/about`, and a copyright line at the foot of the sidebar. Nothing on the renderer path changed.

**This file is the single source of truth for the rewrite.** It is written so that work can resume from
this file alone after a disconnect or a lost session. Update the status table and the milestone notes as
each piece of work finishes.

Last updated: 2026-09-23 (sections 6p to 6s; version `1.1.0923`). The line below is from 2026-09-15 and
is part of the superseded block - the newest work is section 6s.

Last updated: 2026-09-15 (section 6n - uploading, folds, provenance tooltips; version `1.1.0915`).
**Read section 6n first for the newest work**, and section 6i for the third
`/review-all --full` and the five-batch fix pass that followed it, including the two configuration-reload
Blockers and the migration squash. **Section 6h** carries the last of the review documents being closed.
Sections
**6c to 6g** carry the detail of the work since 2026-09-03: one
library for both surfaces, folders with no media gone from the index and from every listing, the
exclusion list no longer doubling on every save, the thumbnail sub-folder required and always skipped by
scanning, ffmpeg's absence made visible, the Maintenance page's two rebuilds, and — in **6g** — the
move/rename fix, audio cover art, the admin tile icons and the open-ended file-metadata feature.

**THREE `/review-all --full` passes have run**: two on 2026-09-03 with a deduplication pass the same day,
and a whole-tree one on 2026-09-08 whose findings and fixes are section 6i. Round 1's
53 findings, round 2's 32 and the dedup pass's 12 defects are now **all closed but one**, and round 3's
are closed except the four in section 6i that were deliberately not applied: W9 is what remains, and needs
a query plan read off a real database. W6 and W10 were closed as decisions rather than patches, and both
decisions are recorded in section 7b so they are not re-raised. The reports themselves were deleted on
2026-09-08.

**Do not trust a test count written in a document** — re-run `dotnet test`. It has moved repeatedly
(477 → 488 → 487 within one hour, 534 on 2026-09-04, 586 then 664 then 697 on 2026-09-08).

**The build is deployed and was verified live** — media port 26852, admin 26853, zero errors since
start, `config.json` read correctly, and Browse past the end of a container answers 200/0 instead of
tearing the connection.
**And `ffmpeg` is now present on the NAS**, so the item described below as the largest open one in the
repository is closed - see the note on section 6d.

### Deployment state at the end of 2026-09-03 - READ THIS BEFORE TRUSTING THE NAS

The NAS was deployed **once**, mid-session, so it is running the middle of the day's work, not the end.

**Deployed and confirmed live** (section 6c): the exclusion-list duplication fix, one library for both
surfaces, empty folders pruned at index time and hidden at read time, and the search-files scroller. The
first scan after it removed **7001 directories and 0 files** - `index now holds 25504 file(s) in 1055
directory(ies)`, against 8056 directories before. The unchanged file count is what proves the pruning did
not cascade into content, and `excludeFolders` now reads four entries with no repeats.

**Built, verified locally, NOT deployed:**

- the language-filter empty state and the dashboard's ffmpeg warning, plus `IMediaCapabilities` (6d)
- the Maintenance page's *Rebuild index* and *Recreate database*, plus `IDatabaseResetSignal`,
  `ILibraryScanSignal` and `IIndexMaintenance` (6e)

How to tell which build is answering, without guessing - the older build has no such panel:

```bash
curl -s http://192.168.1.100:26853/admin/maintenance | grep -c 'Rebuild from scratch'
```

**The one thing that matters more than any of it: ffmpeg is missing on the NAS, so the library has no
video metadata at all** - no durations, resolutions, codecs, audio tracks or subtitles across 25,504
files, and that is why the language filters had nothing to show. It needs a decision from the maintainer rather
than code. **Section 6d, "What is still outstanding".**

**A full `/review-all --full` pass was run and its findings fixed (2026-09-02).** 15 reviewers over the
whole solution; every Blocker, Major, Warning and Suggestion is addressed. The changes with consequences
for anything already deployed:

- **`ExcludeFolders` now hides content on READ, not only during import** - a folder can be retired from
  the library without deleting rows or rescanning. Delivery by identifier is unaffected, and the
  indexer's own reads are never filtered (filtering `GetExistingPathsAsync` would make the next scan
  re-insert every hidden path and violate the unique index).
  **The opt-in half of this is SUPERSEDED 2026-09-03** - it read "opt-in per call site: DLNA browse and
  media processing hide, the admin UI and `/manage` still show everything". Hiding is now unconditional
  on every listing, the `excludeHidden` parameter is gone from both repository interfaces, and the admin
  UI is not exempt. See section 6c.
- **Two migrations.** `ThumbnailContentOwnedByThumbnail` inverts the thumbnail/blob foreign key so
  deleting a thumbnail deletes its bytes - the cascade ran the wrong way, so every deleted thumbnail and
  every deleted media file orphaned a blob in a database that is never vacuumed. It backfills, then
  **deletes the orphans already accumulated**.
- **Every mutating `/manage` endpoint is now `POST`.** They were `GET` on the renderer-facing port, so
  `<img src="http://nas:26852/manage/stop">` on any page an operator visited would stop the server, and a
  link unfurler or browser prefetch would do it by accident. No in-repo caller changed; external scripts
  and bookmarks will need the verb.
- **`config.json` changed materially**: `mmap_size` 64 -> 0 MB, `cache_size` 32 -> 8 MiB,
  `temp_store=MEMORY` off, `FileCache` 1024/512 -> 256/32 MB, `DownloadFFmpeg` -> false,
  `UseFileCreationDateTime` -> false. Together those remove ~96 MB of committed native memory and the
  1 GB cache authorisation.
- **`DownloadFFmpeg` now defaults OFF.** Video metadata and video thumbnails need ffmpeg; ship the
  binaries with the deployment or turn it back on knowingly. It downloaded and executed an unverified
  binary from a third-party API.
- **`UseFileCreationDateTime` is honoured** and shipped as `false`, so `CreatedUtc` is indexed-time. That
  changes "recently added" ordering for the existing index until the next rescan - and is what makes it
  work at all for an imported library.
- **`DatabaseInitializerService` is renamed `DatabaseInitializerHostedService`** and derives from
  `BackgroundService`.

**Resuming after a context reset, read these six things in this order:**

0a. **Section 7b FIRST** - the open work, standing decisions and traps inherited from the review
    documents deleted on 2026-09-08.
0b. **Parts of the sections below describe code that has since changed.** 53 review findings were fixed
    after they were written - the source-folder gate, the options validator, the hosted-service ordering,
    the SSDP services, the file watcher, the thumbnail rebuild path and the byte cache all behave
    differently now. **The source is authoritative where they disagree**; the record that used to hold
    the detail was deleted on 2026-09-08.

0. **"Deployment state at the end of 2026-09-03" at the top of this file, and then section 6d.**
   **Both are now superseded on the two points that mattered.** The NAS runs the post-review build, and
   **ffmpeg is present and generating video thumbnails** - it downloaded at 14:08 once
   `Thumbnails.DownloadFFmpeg` was turned on. So the "largest open item needing a decision, not code"
   described below is closed; what remains of it is turning that switch back off, per finding 8. Read
   6d for the reasoning it records, not for the state. Section 8's "Do these next" now starts with it. The older "Deployment state at the
   end of 2026-09-02" note further down is **superseded** - keep it for the traps it records, not for what
   is running.
1. **Section 3b's fifth reading.** The memory question is no longer open in the way this file used to say.
   The cache holds **906 MB in four entries - three films and one icon, with every thumbnail evicted** - so
   it is now defeating its own purpose, not merely costing memory. "Cache thumbnails and static assets
   only" has gone from the cheapest of three options to the only one that does the job. Section 8 item 1 is
   now a confirmation rather than a decision.
2. **Section 7 -> "The admin UI's shared components".** Eight components now carry markup that used to be
   copied - a tile, a stat, a folder list, a form field, a collapsible panel and more. Reach for one before
   writing that markup again.
3. **Section 7 -> "Test traps found the hard way"** before writing a repository test. Three of them cost
   real time in that session, and one is invisible on the NAS because it only shows on Windows.

M1-M8 are complete; the build is at **0 warnings**. The test count is in flux while Admin work is in
flight - re-run `dotnet test` rather than trusting a number here.

---

## 1. Context

The reference implementation is a **working** DLNA/UPnP MediaServer (v6.1) that streams media from a QNAP NAS
to TVs. It is **read-only** — never modify anything under it. It is the behavioural specification: what
goes on the wire must stay compatible so the TVs that work today keep working.

**It no longer lives in this repository.** It was a `Reference/DLNAServer/` folder here until 2026-09-21,
when this repository was flattened and prepared for GitHub; its own repository, `T:\repos\DLNAServer_Legacy`, carries
the identical source. Every `Reference/...` path below is a path inside that repository.

**Always check the Reference implementation before changing behaviour.** It is in production and its
oddities are usually load-bearing. Read first, then decide deliberately whether to keep or diverge.

The rewrite lives at the repository root. It sat in a `Current/` subfolder until 2026-09-21, so a
`Current/x` path in the history below means `x`. It is a redesign, not a port.

---

## 4. Status

| # | Milestone | Status |
| --- | --- | --- |
| 1 | Skeleton — solution, options, logging, two-port Kestrel | **DONE** |
| 2 | Persistence — model, migrations, repositories, DTO boundary | **DONE** |
| 2a | Entity/DTO split, int Id + Guid PublicId | **DONE** |
| 2b | Database corruption recovery | **DONE** |
| 2c | Architecture governance tests | **DONE** |
| 2d | Config resilience — backup + recreate on corrupt `config.json` | **DONE** |
| 3 | Indexing — scanning, reconciliation, file watcher | **DONE** |
| 4 | Media processing — ffprobe metadata, thumbnails, background queue | **DONE** |
| 5 | UPnP core — description.xml, SCPD, SSDP, Browse + DIDL-Lite, golden files | **DONE** |
| 6 | Delivery — streaming with range + DLNA headers, byte cache, icons | **DONE** |
| 7 | Remaining SOAP + GENA | **DONE** |
| 8 | Admin UI + `/manage` endpoints incl. `/manage/memory` | **DONE** - all 24 endpoints plus the Blazor admin UI on the admin port |
| 9 | Memory tuning pass — measure against the targets above | **DONE 2026-09-06, PROVEN ON THE NAS. 563.4 -> 177.7 MB working set, below the reference's 248.1 MB on the same box at the same moment.** The byte-cache budget stays at 5120/512 by the operator's explicit choice - do not change it. A reading with the library quiet would close the caveat that the after-row was taken at 255 s - the 2026-09-08 row in section 3b (282.9 MB at 1891 s) does not, because a metadata pass was running through all of it. **No restart is owed for it:** the live byte-cache and database values are deliberate (standing decisions 11 and 14), so the next quiet moment is enough. The history: The answer to "why is this server heavier than the reference" is not code: the NAS was running a **stale `config.json`** carrying `mmap 128` / `cache_size 32` / byte cache `5120`, where the tree ships `0` / `2` / `256`, and `NasBuild.sh:83-98` preserves that file across every redeploy - so the tuning below had never executed on the NAS at all. Live before-reading: **563.4 MB working set against 44.0 MB GC-committed**, i.e. ~518 MB native, versus the reference's 249.0 MB on the same box at the same moment. The four values were corrected live on 2026-09-06 but the process was not restarted, so the after-reading is still owed. **The first admissible heap-limited reading also exists now** (138.7 MB, dev box, `-HeapLimitPercent 25`), which closes this section's long-standing complaint that no row qualified. Two code levers were added because config alone cannot reach them: `IIndexMaintenance.ReleaseMemoryAsync` (`PRAGMA shrink_memory` + `SqliteConnection.ClearAllPools`, because a pooled connection keeps its whole page cache and the pool prunes only after two 120-240 s ticks) and `NativeHeapTrimmer.TryTrim` (`malloc_trim`, because SQLite's page cache is allocated in ~4 KiB chunks that sit *below* the `MALLOC_MMAP_THRESHOLD_` the deployment sets, so it comes from a glibc arena and is never returned without asking). Both are wired into `Empty the memory` on `/admin/cache` and `POST /manage/filecache/clear`, which now reports working set either side. **Remaining: deploy, restart, re-read.** The earlier structural work, unchanged: `MaxFileSizeInMegabytes` 512 -> 32 and `MaxTotalSizeInMegabytes` 1024 -> 256 (so films no longer fit and thumbnails are what the cache holds), `mmap_size` and `temp_store=MEMORY` off, `cache_size` 32 -> 8 MiB, and `System.GC.ConserveMemory` set in a `runtimeconfig.template.json` rather than through an SDK property that was being silently dropped. **`HeapHardLimitPercent` is NOT set in the deployment and should not be** - this row claimed it was, and section 3b now records why the claim was wrong and why the absence is correct. **What remains is the measurement**, re-run through `tools/measure-memory.ps1 -HeapLimitPercent` for a dev-box reading, because every reading in the trend table below was taken without a heap limit and is inadmissible under this section's own rule |
| 10 | Deployment + verification against a real TV | **DONE 2026-09-04** - the LG lists, plays, shows thumbnails and seeks; VLC likewise. Verified against the **2026-09-03 23:11** build. The NAS now runs the **2026-09-08 12:34** build, which carries everything through section 6h - deployment confirmed live via `/manage/thumbnail`, but **no television has seen it**, so the four DIDL fields and the B6 transfer-mode change are still unproven against a real set. **Everything through 6m is on the NAS; section 6n is not** - the deployed About page answers and reports `1.0.0`, which means it carries 6m (About arrived with it) and predates the version property added in 6n. Checked 2026-09-15; see "Where things stand" in section 8 |

Current test count: **1,766** (677 unit, 1,040 integration, 24 architecture, 25 admin UI), as of 2026-12-02 after section 6zzi. The figure after section 6zzh, the same day, was **1,763**. The figure after section 6zzg, the same day, was **1,741**. The figure after section 6zzf, the same day, was **1,735**. The figure after section 6zze, the same day, was **1,707**. The figure after section 6zzd, the same day, was **1,699**. The figure after section 6zzc, on 2026-12-01, was **1,690**. The figure after section 6zzb, the same day, was **1,663**. The figure after section 6zza, the same day, was **1,628**. The figure after the review fixes of section 6zz, the same day, was **1,438**. The figure after its first part, the same day, was **1,399**. The figure after section 6zy, the same day, was **1,394**. The figure after section 6zx, the same day, was **1,373**. The figure after section 6zw, on 2026-11-30, was **1,369**. The figure after section 6zv, the same day, was **1,367**. The figure after section 6zu, the same day, was **1,347**. The figure after section 6zt, on 2026-11-29, was **1,344**. The figure after section 6zs, the same day, was **1,339**. The figure after section 6zr, the same day, was **1,335**. The figure after section 6zq, the same day, was **1,334**. The figure after section 6zp, the same day, was **1,330**. The figure after section 6zn, the same day, was **1,328**. The figure after section 6zm, the same day, was **1,323**. The figure after section 6zl, the same day, was **1,317**. The figure after section 6zj, on 2026-11-28, was **1,315**. The figure after section 6zi, the same day, was **1,309**. The figure after section 6zh, the same day, was **1,301**. The figure after section 6zg, on 2026-11-15, was **1,272**. The figure after the first group of section 6zf, on 2026-11-14, was **1,263**. The figure after section 6ze, the same day, was **1,240**. The figure after section 6zd, the same day, was **1,225**. The figure after section 6zc, the same day, was **1,204**. The 2026-11-10 figure this line used to carry was **1,189**, after section 6z. The 2026-09-23 figure this line used to carry was **798**, after the batches in sections 6p to 6s. The 2026-09-17 figure this line used to carry was **789**. The 2026-09-15 figure this line used to carry was **772** after the
section 6n batch. Build must stay at **0 warnings** - and verify that with a CLEAN rebuild, because an
incremental one hid a real warning during that pass.
This line read 308 for some time after the count had moved twice, which is exactly the drift the review
flagged: section 8 step 3 below was telling a cold-start session to expect a number two revisions old.

**The server is live on the NAS.** It builds, deploys, starts, and serves media to VLC and to the LG
television. Work has moved from building milestones to fixing what real devices and real operators reveal -
see "Where things stand" in section 8 for the ordered list of what to do next, and read the deployment-state
note there first: **part of the current tree is not on the NAS.**

---

## 5. What exists now

```
DlnaServer.sln, Directory.Build.props, Directory.Packages.props, global.json (SDK 8.0.414, latestPatch)
NasBuild.sh, NasBuild.usage.txt, .editorconfig, .gitignore
Dockerfile, docker-compose.yml, docker-compose.admin-remote.yml, Caddyfile, Docker.usage.md
README.md                                the landing page; the detail is under docs/
CONTRIBUTING.md, LICENSE, THIRD-PARTY-NOTICES.md, release-notes.md
.github/                                 workflows (dotnet, release), dependabot, SECURITY.md, templates
tools/measure-memory.ps1                 memory trend capture (section 3b)

docs/                                    README.md (index), architecture, dlna-compatibility,
                                         configuration, operations, performance, troubleshooting,
                                         and this file's sibling decisions.md

src/DlnaServer.Core/                     no dependencies (CommunityToolkit is now the Host's alone)
  Configuration/    DlnaOptions + Server/Library/Thumbnail/FileCache/Compatibility/Database options
  Contracts/        the repository DTOs, and only those - the set held immutable by the
                    architecture tests
  Contracts/Scanning|Watching|Processing
                    parameter objects, filesystem events, media-processing results
  Dlna/             DlnaMime, DlnaMedia, DlnaItemClass, DlnaMimeCatalog (one lookup table)
  Files/            ContentStamp, PathExclusion (IsExcluded = scan, IsHidden = read), BackupFilePath,
                    ThumbnailSize, VideoCaptureTime
  Hosting/          IRestartSignal/RestartSignal, IDatabaseResetSignal/DatabaseResetSignal,
                    ILibraryScanSignal/LibraryScanSignal, IAdminOperationGate
  Delivery/         IServedFileCache, CachedContentClass, ServedFileCacheReport
  Diagnostics/      IApiBlocker, IMediaCapabilities
  Gena/             ISubscriptionStore, EventSubscription
                    (these four folders hold abstractions the Admin RCL needs and the Host implements -
                    see section 7, "Seams that exist only so the admin UI can reach the host")

src/DlnaServer.Persistence/              entities and DbContext are INTERNAL to this assembly
                    root: IDatabaseInitializer(+Result/Outcome, now with Reset),
                    IIndexMaintenance/IndexMaintenance/IndexClearResult (public, for the admin UI)
  Entities/         MediaFileEntity, MediaDirectoryEntity, Audio/Video/SubtitleStreamEntity,
                    ThumbnailEntity(+Content), ServerInstanceEntity - every entity ends in Entity
  Configurations/   EntityBaseConfiguration<T> + one per entity, named for it
                    (MediaFileEntityConfiguration), found by ApplyConfigurationsFromAssembly
  Repositories/     IMediaFileRepository, IMediaDirectoryRepository (+ impls)
  Interceptors/     SqlitePragmaInterceptor, SlowQueryInterceptor
  Migrations/       InitialSchema
  DlnaDbContext, DatabaseInitializer, PersistenceServiceCollectionExtensions

src/DlnaServer.Media/                    no EF, no ASP.NET
  Scanning/         ILibraryScanner, LibraryScanner
  Watching/         IFileSystemChangeWatcher, FileSystemChangeWatcher
  Processing/       IMediaProcessor, MediaProcessor, MediaProcessingSettings
  Processing/Thumbnails/    ImageThumbnailGenerator, ThumbnailRequest
  Processing/Provisioning/  IFFmpegProvisioner, FFmpegProvisioner - NOT named FFmpeg, that
                            namespace shadows Xabe's FFmpeg class

src/DlnaServer.Upnp/                     no EF, no ASP.NET, no hosting - this is what makes it testable
  Constants/        XmlNamespaces, UpnpServices, DlnaProtocolInfo
  Didl/             DidlDocument, DidlItem, DidlContainer, DidlResource, DidlSerializer,
                    DidlMetadata.md - what each property becomes on the wire, plus the reference's
                    own metadata survey and which of its rows are not real DIDL-Lite properties
  Description/      DeviceDescription, DeviceDescriptionBuilder
  Soap/             CustomEnvelopeMessage - the SoapCore envelope override that carries encodingStyle
  Soap/<Service>/   one namespace per SOAP endpoint (ContentDirectory, AvTransport,
                    ConnectionManager, MediaReceiverRegistrar): its service interface plus that
                    service's response contracts, which map 1:1 onto its actions
  Ssdp/             SsdpMessageBuilder, UpnpServerSignature, UpnpDeviceIdentity,
                    LocalAddressProvider, UpnpDeviceRegistry

src/DlnaServer.Admin/                    Blazor Server admin UI (Razor class library), referenced
                                         by the Host as of M8 and served on the admin port only
  App/Routes/Shared/       root component, router, layout and navigation
  Pages/                   Dashboard, Library, Preview, FileCache, Settings, Maintenance
  wwwroot/admin.css        palette sampled from the server's own device icon

src/DlnaServer.Host/                     the only executable; nothing references it
  Program.cs        two-port Kestrel, config guard, logging, DI, SOAP endpoint
  Configuration/    ConfigurationFileGuard + result types, DlnaOptionsDefaults, DlnaOptionsValidator,
                    SettingsWriter (the admin Settings page writes config.json through this)
  Controllers/      MediaController (description.xml), StaticResourceController (SCPD + icons),
                    FileServerController (media + thumbnails, renderer port),
                    AdminMediaController (/admin/media, admin port - same sources, no DLNA headers),
                    EventController (GENA SUBSCRIBE), ManageController (all 24 /manage endpoints)
  Delivery/         DlnaResponseHeaders, IMediaContentResolver + MediaContentResolver +
                    MediaContentSource (the ONE delivery decision, shared by both ports)
  Delivery/Caching/ ServedFileCache (implements Core.Delivery.IServedFileCache)
  Delivery/Prefetch/IMediaCacheBacklog + MediaCacheBacklog, MediaCacheRequest,
                    MediaCacheFillHostedService
  Diagnostics/      ApiBlocker (expiry-based, implements Core.Diagnostics.IApiBlocker),
                    ApiBlockingMiddleware (503 + Retry-After, /manage exempt),
                    AdminSurfaceMiddleware (confines /admin, /_blazor, /_framework, /_content to the
                    admin port - middleware because an endpoint filter does NOT apply to Blazor),
                    ConnectionLoggingMiddleware - one Debug line per request with remote and local
                    address:port, User-Agent and Range. Replaces the reference's per-action helper
                    calls, and covers the SOAP endpoints too. Silent unless Server.DebugMode is on
  Gena/             ISubscriptionStore + SubscriptionStore, EventSubscription, GenaHeaders,
                    GenaTimeout, GenaCallback, HttpSubscribe/HttpUnsubscribe attributes
  Hosting/          DatabaseInitializerService
  Indexing/         LibraryIndexer, LibraryIndexHostedService, FileWatcherHostedService,
                    MediaProcessingHostedService
  Upnp/             ContentDirectoryService, ConnectionManagerService, AvTransportService,
                    MediaReceiverRegistrarService, DidlMapper, BrowseRequest,
                    SsdpAdvertisement, SsdpNotifierHostedService, SsdpListenerHostedService
  Resources/        images/icons (13 files), xml (4 SCPD) - byte-identical to the reference
  config.json, appsettings.json

tests/DlnaServer.UnitTests/              Dlna/, Media/, Persistence/, Upnp/
tests/DlnaServer.IntegrationTests/       config guard, indexer, SSDP advertisement
tests/DlnaServer.ArchitectureTests/      layering, entity boundary, contract immutability
```

### Verification commands

```bash
dotnet build DlnaServer.sln            # must be 0 warnings, 0 errors
dotnet test  DlnaServer.sln            # all green
dotnet run --project src/DlnaServer.Host
```

Ports come from `config.json` → `Dlna.Server`. Currently **26852** (media) and **26853** (admin).
Health probes: `GET /health` on the media port, `GET /admin/health` on the admin port.

---

## 6. Milestone detail

### M2d — Config resilience (DONE)

`ConfigurationFileGuard` (Host/Configuration) runs **before** `AddJsonFile`, because the configuration
provider throws on malformed JSON while the host is being built — too late to recover, the process just
dies with a parse error.

- Missing file → defaults written.
- Unreadable or malformed → moved to `config.json.corrupt-<yyyy-MM-dd_HHmm>`, defaults written.
- Valid → left byte-for-byte alone.

Deliberate design points:
- **Only JSON well-formedness is checked**, not deserialization. The configuration binder accepts values
  a strict deserializer rejects (`"Port": "26851"` as a string), so binding here would condemn a working
  file. Wrong *values* are caught by options validation, which reports them instead of overwriting them.
- **Writes use `FileMode.Create`.** The reference used `CreateNew`, which throws when the file exists, so
  every save over an existing config fell into its catch and silently wrote defaults over the user's settings.
- **`BackupFilePath.CreateUnique`** (Core/Files) appends a numeric suffix when a backup name is taken.
  Timestamps carry minutes but not seconds by convention, so two failures inside one minute collided and
  the second backup destroyed the first. A test caught this. The database initializer uses the same helper.
- **The outcome is reported before options validation runs.** `ValidateOnStart` throws before hosted
  services start, so a warning raised from a hosted service would never be seen — exactly when the
  operator most needs to know their config was replaced.
- **Serilog now owns console and file.** Previously `AddSimpleConsole` handled the console and Serilog the
  files, so a message written directly to the Serilog logger (startup notices, before the host exists)
  never reached the console.

Verified live: a corrupt `config.json` is backed up, defaults are written, the warning appears on console
and in `logs/`, and startup then fails with a precise message naming `SourceFolders` as the thing to set.

### M3 - Indexing (DONE)

- [x] `ILibraryScanner` / `LibraryScanner` (Media) - streams files and directories, segment-based
      exclusions, extension-to-MIME from configuration.
- [x] `ContentStamp`, `PathExclusion`, `BackupFilePath` (Core).
- [x] `LibraryIndexer` (Host) - adds new files, reconciles removals, re-stamps changed files.
- [x] `LibraryIndexHostedService` - startup pass, off the startup path so the server listens immediately.
- [x] `FileSystemChangeWatcher` (Media) + `FileWatcherHostedService` (Host).
- [x] 8 scanner tests, 8 indexer tests.

**Startup behaviour:** the server walks every source folder on start and adds any file not already in the
database. New and changed files are stored with a null metadata/thumbnail stamp, which is exactly what
`GetPendingProcessingAsync` selects - so M4's processor picks them up with no extra plumbing.

**Watcher timing - both reference bugs fixed:**
- Reference de-duplication compared `lastEventTime - UtcNow` against 100 ms. Always negative, so the guard
  was always true and every repeat of a path was dropped permanently, including the successive writes of
  a file copy. Here events are coalesced per path, newest wins.
- Reference debounce waited a flat 30 s per event instead of the remaining time, capping a single-threaded
  reader at one event per 30 s. Here a path is acted on once it has been quiet for 10 s, measured from its
  own last event.
- The queue is **bounded** (10,000). The reference used an unbounded channel, so a bulk copy queued
  unbounded memory. On overflow - or an OS watcher buffer overflow - a full rescan is requested instead,
  because losing individual events is recoverable and unbounded growth on a NAS is not.

**Three bugs found by running it, not by tests:**
1. Directories inserted with `parent=None` - the batch only flushed at 500 rows, so the key map was empty
   while children were built. Now inserted one depth level at a time.
2. `config.json` overrode environment variables - `AddJsonFile` appended its provider after the default
   environment provider. Environment variables are now re-applied last, restoring normal precedence.
   This would have broken any NAS deployment configured through the environment.
3. Overlapping or duplicated source folders (`/share/Media` plus `/share/Media/Movies`) discovered the
   same file twice in one pass and failed the unique index. Source folders are now normalised - absolute,
   de-duplicated, nested ones dropped - and each insert batch is de-duplicated as defence in depth.

**Verified live:** startup scan added 2 files; a file added while running was indexed within the settle
window (+1); a deleted file was reconciled away (-1); repeated passes added nothing. Zero errors
throughout - including zero `UNIQUE constraint` failures, the error that dominates the reference's
production logs at 1390/day.

**Deliberately deferred:** the watcher currently triggers a full rescan rather than a targeted single-path
update. Correct and cheap at this library size; revisit if a scan becomes slow on the real 20k library.

### M4 - Media processing (DONE)

- [x] `FFmpegProvisioner` - locates or downloads ffmpeg once, caches the result. Never fatal: without it
      the server still indexes, browses and streams; only video metadata and video thumbnails are skipped.
- [x] `ImageThumbnailGenerator` - SkiaSharp, every handle disposed on the statement that creates it.
- [x] `MediaProcessor` - ffprobe metadata, video frame grab, dispatch by media kind.
- [x] `MediaProcessingHostedService` - background queue, **one file at a time**, never on the Browse path.
- [x] Repository: `SaveMetadataAsync`, `SaveThumbnailAsync`, `MarkThumbnailNotApplicableAsync`,
      `RecordProcessingFailureAsync`.
- [x] Reference icons and SCPD XML copied byte-for-byte (see "Static assets" below).
- [x] 15 unit tests for thumbnail sizing and capture-time tiers.

**Verified live** against three generated JPEGs: metadata extracted, thumbnails produced at 120x90
(unchanged - smaller than the box), 180x360 (bounded by height) and 480x270 (bounded by width, 16:9
preserved), all stored on disk and in the database, zero errors.

**A bug found by running it:** thumbnails failed silently three times per file and backed off. The resize
forced `SKColorType.Rgb888x`/`Opaque`, and Skia returned null rather than converting. Now the source's own
colour and alpha types are preserved, and the resize and encode failures log separately so the next such
failure names itself. Debug-level logging is what surfaced it - the failure counter had already hidden it.

**Deliberate differences from the reference:**
- Processing is off the Browse path entirely. The reference generated metadata and thumbnails *inside*
  the ContentDirectory Browse call; its own logs show that phase averaging 23.2 ms on slow requests.
- One file at a time. Skia and ffmpeg allocate natively, so concurrency multiplies resident memory
  without improving throughput on a NAS.
- `ConversionPreset.VeryFast` for the single-frame grab. The reference used `VerySlow`, an encoding-effort
  setting that buys nothing for one still.
- Linear sampling instead of `SKFilterMode.Nearest`, the cheapest and worst resample.
- Thumbnails are written **beside the media**, into `Thumbnails.SubFolderName` (`.@__thumb`), named
  `<media file name>.jpg` - `Films/.@__thumb/Film.mkv.jpg`. This is the reference's layout, adopted after
  the first NAS deployment showed why it matters: a cache under the application folder is discarded every
  time the server is published to a new directory, so an entire library's previews regenerate. Keeping
  them with the media also means an existing library arrives already previewed. Scanning skips the folder
  by name, which is what stops the previews being re-ingested as media.
  **Both halves of that sentence changed on 2026-09-03 - see section 6c.** `SubFolderName` is now
  `[Required]` and is added to `ExcludeFolders` after binding whether or not it is listed, so the
  validation rule that failed startup when the two settings disagreed is gone. Blank `SubFolderName` used
  to select a central `CacheDirectory` with a two-level fan-out (`38/16/3816....jpg`) as the escape hatch
  for a read-only media volume; that path is now unreachable and is kept, marked as such in its XML docs,
  rather than removed. Beside the media, each folder holds only its own previews and no fan-out is
  needed.
- **An existing thumbnail is adopted, never regenerated.** The processor checks the target path first and
  reads the file's dimensions from its header if it is already there, exactly as the reference does. For
  video this is the difference between adopting a file and running ffmpeg across the whole library.
- Audio files are marked thumbnail-not-applicable rather than left pending forever.

### Static assets copied from the reference

Copied **byte-for-byte** and verified by SHA-256, so renderers see no difference between old and new:

| Source | Copied | Why |
| --- | --- | --- |
| `Resources/images/icons` (13 files) | Yes | Advertised in `description.xml`'s `iconList` and used as DIDL-Lite fallback thumbnails |
| `Resources/xml` (4 SCPD files) | Yes | Service contracts renderers fetch and parse |
| `Resources/images/icons/.@__thumb` | No | Reference-generated thumbnails of the icons, not source assets |
| `Resources/configuration/config.json` | No | The reference's flat schema; this server ships its own grouped `config.json` |
| `Resources/executables` | No | Empty; ffmpeg is provisioned at runtime into `ffmpeg/` |

All of it is wired through a `Content Include="Resources\**\*"` item with `PreserveNewest`, so it reaches
the publish output - 17 files confirmed in the build output.

### M5 - UPnP core (DONE)

> **Browse changed after deployment.** The root listing's `parentID` was wrong and hid the library from an
> LG television - see M10, "The television saw the server and none of its content". The rule it broke is
> now written down in section 7, "DIDL-Lite rules that renderers actually enforce".

**Protocol layer** in `DlnaServer.Upnp` - no EF, HTTP or hosting dependency:
- [x] `XmlNamespaces`, `UpnpServices`, `DlnaProtocolInfo` (flags verified by arithmetic: `21F00000`).
- [x] `DidlItem`, `DidlContainer`, `DidlResource` - every property documents its wire name.
- [x] `DeviceDescriptionBuilder`, `UpnpServerSignature`, `SsdpMessageBuilder`.
- [x] `LocalAddressProvider`, `UpnpDeviceRegistry`, `UpnpDeviceIdentity`.
- [x] 39 golden tests over whole datagrams and document bytes.

**HTTP surface** (`DlnaServer.Host/Controllers`):
- [x] `MediaController` - `description.xml` at `/` and `/media/description.xml`,
      `Content-Type: text/xml; charset="utf-8"`.
- [x] `StaticResourceController` - `/SCPD/{file}` and `/icon/{file}`, resolved through
      `Path.GetFileName` and a root-prefix check so a crafted name cannot escape the folder.
- [x] Verified live: SCPD 6430 bytes and icon 3009 bytes, both matching the reference exactly;
      `/SCPD/..%2f..%2fappsettings.json` returns 404.

**SSDP** (`DlnaServer.Host/Upnp`):
- [x] `SsdpNotifierHostedService` - one socket per interface, seven notification types, multicast and
      broadcast, `ssdp:byebye` on shutdown.
- [x] `SsdpListenerHostedService` - answers M-SEARCH, replies unicast.
- [x] `SsdpAdvertisement.ShouldAnswer` - **the inverted match is fixed**, with
      `Compatibility.UseLegacyInvertedSearchTargetMatch` reproducing the old behaviour exactly.

**Verified live against real multicast**, by sending genuine M-SEARCH datagrams:

| ST sent | Replies received |
| --- | --- |
| `ssdp:all` | all 7 targets |
| `urn:schemas-upnp-org:device:MediaServer:1` | exactly that one |
| `upnp:rootdevice` | exactly that one |

The reference would have answered the two targeted searches with the *other six* types while omitting the
one requested. A renderer that validates `ST` on the reply discarded all of them.

**Two deliberate divergences added here:**
- **Stable device identity.** `UpnpDeviceIdentity.CreateStableDeviceId` derives the UUID from machine name
  plus address, so it survives a restart. The reference called `Guid.NewGuid()` at every start, so each
  restart looked like a new device and renderers listed the server twice until the old entry's `max-age`
  lapsed. Deterministic, so nothing is stored.
- **A failed SSDP send no longer restarts the process.** The reference tore down and rebuilt the whole
  host when a datagram failed - its production logs show `SSDPNotifierService` doing exactly that. A
  transient network blip should not cost the index and every open stream.
- Header parsing splits on any line ending. The reference split on `Environment.NewLine`, which on Linux
  is a bare newline while SSDP uses CRLF, leaving a trailing carriage return on every parsed value.

**ContentDirectory Browse - done and verified live:**
- [x] `IContentDirectoryService` (SoapCore), `BrowseResponse`, DIDL-Lite serialisation into `Result`.
- [x] `DidlMapper` - containers and items, `res` URLs built from the advertised address.
- [x] `BrowseRequest` - interprets `BrowseFlag`, `Filter`, `SortCriteria`, `RequestedCount`.
- [x] Root container: source folders plus the synthetic recently-added listing.
- [x] Per-request timing log mirroring the reference's telemetry.

| Behaviour | Reference | Here (verified by real SOAP calls) |
| --- | --- | --- |
| `BrowseMetadata` | Ignored, returned a child listing | Returns the object itself |
| `RequestedCount=0` | Clamped to 1 | Returns all, bounded by the configured maximum |
| `RequestedCount=2` | - | 2 returned, `TotalMatches` still 4 |
| `Filter=dc:title` | Ignored | `albumArtURI` and `dc:date` omitted |
| `SortCriteria` | Ignored | Honoured - **except for the root listing's recently added files**, which always stay in indexing order. See section 6f |

**Three bugs found by running it, not by tests:**
1. **Sync-over-async.** The first implementation blocked on `.GetAwaiter().GetResult()` inside the SOAP
   operation. The `cs-writeguard` hook flagged it and was right - that risks thread-pool starvation under
   concurrent browsing. SoapCore supports `Task`-returning operations, so the contract is async throughout.
2. **SOAP parameters bound nothing.** camelCase parameter names produced `ObjectID: null, BrowseFlag: null`
   on every call - SoapCore binds by matching the parameter name to the SOAP body element, and renderers
   send `<ObjectID>`. Parameters are PascalCase for this reason, against the usual convention, and the
   contract documents why. Only visible because the timing log printed the arguments.
3. **Invalid IPv6 resource URLs.** A request arriving on the IPv6 loopback produced
   `http://::1:26852/...` - unbracketed, unparseable. Resource URLs now come from the device registry, so
   they always use an address the server actually advertised over SSDP.

### M6 - Delivery (DONE)

- [x] Stream media and thumbnails with range support (`206`, `Content-Range`).
- [x] DLNA headers behind the compatibility flag - `transferMode.dlna.org`, `contentFeatures.dlna.org`,
      `realTimeInfo.dlna.org`, built from the same `DlnaProtocolInfo` call that produces `res@protocolInfo`
      so header and browse result cannot drift.
- [x] **No response compression is registered at all** - nothing to scope away, and that is now recorded
      on `FileServerController` so it does not get added later. The reference registers it globally, which
      is hazardous over `206 Partial Content`: compressing a range changes the byte count promised in
      `Content-Range`.
- [x] Byte cache following the serving rule below - `ServedFileCache`, its own `MemoryCache` with its own
      byte budget, three retention classes.
- [x] No forced GC on eviction. No post-eviction callback exists, so there is nothing to schedule a
      collect from.
- [x] `HEAD` answered as well as `GET` on both endpoints (a divergence - see below).
- [x] Static assets routed through the cache as their own retention class.
- [x] 37 new tests (6 protocol, 8 repository, 12 cache, 8 headers, 5 backlog); 183 total.

**Deliberate divergences from the reference:**
- **`HEAD` is answered.** MVC does not route `HEAD` to a `[HttpGet]` action, so the reference replies 405
  to the size-and-type probe several renderers send before committing to a transfer. Both endpoints now
  carry `[HttpHead]`, and ASP.NET suppresses the body while keeping `Content-Length` correct.
- **`Cache-Control` is `private`, not `public`, on thumbnails and static assets.** With `Location = Any`
  the response-caching middleware keeps its own copy of exactly the payloads the byte cache already holds -
  a second, separately-bounded 100 MB of duplicate memory for a 20,000-thumbnail library. The renderer
  still caches for the same duration. `description.xml` keeps `Any`, because it is generated rather than
  byte-cached, so there the middleware is a real saving.
- **Per-response logging is level-split.** A renderer issues one request per byte range, so a single
  playback would fill the log at Information. The start of a transfer (no `Range` header) logs at
  Information; the ranges that follow log at Debug.
- **`JPEG_TN` is one constant.** `DlnaProtocolInfo.ThumbnailProfileName` is now the single source for the
  thumbnail profile, used by `DidlMapper` and by the response header.

**Thumbnail source order is memory -> database -> file**, reproducing the reference: a stored blob is
served rather than a second seek to the thumbnail file. The blob is then stored in the byte cache under
the *file* path, so a later request hits memory whichever source filled it. Verified live: first request
logged `from database`, second `from cache`.

**Two bugs found by running and testing it, not by writing it:**
1. **`BoundedChannelFullMode.DropWrite` silently accepted overflow.** `TryWrite` returns **true** while
   discarding the item, so an overflowing request left its path marked as waiting for a read that never
   happened - and `Release` is only called by the filler, so that file could never be cached again for the
   life of the process. `FullMode.Wait` makes `TryWrite` return false instead, which is what the code
   already assumed. Caught by `MediaCacheBacklogTest`, which was written to check the bound held.
2. **A doc comment was orphaned from its method.** Inserting the static-asset helper split
   `ResolveResourcePath` from its own XML doc, leaving the new method carrying two summaries. Cosmetic,
   but it is the failure mode of inserting by pattern rather than reading the surrounding file.

**Verified live** against a running server and real HTTP:

| Request | Result |
| --- | --- |
| `GET /fileserver/file/{id}`, first touch | `200`, `Accept-Ranges: bytes`, all three DLNA headers; log says `from disc` |
| `HEAD` the same file, immediately after | `200` with `Content-Length` and no body; log says `from cache` - the backlog filled it behind the first response without it waiting |
| `Range: bytes=0-99` | `206`, `Content-Range: bytes 0-99/1722719`, exactly 100 bytes; logged at Debug, not Information |
| `transferMode.dlna.org: Background` sent | Echoed back as `Background` |
| `contentFeatures.dlna.org` | `DLNA.ORG_PN=JPEG;DLNA.ORG_OP=01;DLNA.ORG_CI=0;DLNA.ORG_FLAGS=20F0...` - byte-identical to the `res@protocolInfo` the same item was browsed with |
| `GET /fileserver/thumbnail/{id}` | `200`, `CI=1` in `contentFeatures`, `Cache-Control: private,max-age=3600` |
| `GET /icon/folder.jpg` | `200`, 23184 bytes, `Cache-Control: private,max-age=86400` |
| `GET /SCPD/..%2f..%2fappsettings.json` | `404` - the traversal guard still holds after the rewrite to serve from cache |
| Unknown file and thumbnail identifiers | `404` each, one warning line naming the requester |

Zero errors in the log across the whole session; the only warnings were the ones the negative tests
provoked.

#### Serving rule - cache on first touch, never block on it

Reproduce the reference's behaviour exactly. For every media request:

1. **Is the file in the byte cache?**
2. **No** - start caching it in the background, and **stream this request straight from disk meanwhile**.
   Never wait for the cache to fill. The first request is served from disk either way; making it wait
   would add latency and gain nothing.
3. **Yes** - serve it from the cache and do not touch the disk at all.

Only files at or below `FileCache.MaxFileSizeInMegabytes` are cached. Anything larger always streams from
disk, by design.

**Why this matters, and it is not latency.** The NAS uses mechanical drives, and they are **audible**. A
disc that has spun down and is woken again to re-read a file the server already served is noise in the
room. Caching on first touch means a file is read from the platter once; every replay after that is
silent. This is a comfort requirement, not a throughput optimisation, and it changes the design
priorities:

- **Prefer retaining over evicting.** A cached file that survives is the whole point. The sliding
  expiration should be generous enough to cover a viewing session, not tuned for minimum footprint.
- **Never force a collection to reclaim cache memory.** Beyond the pause it causes, dropping cached bytes
  early is the exact outcome this rule exists to prevent.
- **Eviction is bounded by the memory budget, not by time-since-use alone.** Section 3 sets the working
  set target; the cache lives inside it, and `FileCache.MaxTotalSizeInMegabytes` is the knob.
- **The trade-off is explicit:** memory held for cached bytes buys silence. When the budget and this rule
  conflict, say so and let the size limits arbitrate rather than quietly shrinking the cache.

#### Settings - one-to-one with the reference

The four reference settings that govern this already have equivalents, with **identical defaults**, so a
production `config.json` ports across by renaming:

| Reference | Here (`Dlna.FileCache`) | Default | Meaning |
| --- | --- | --- | --- |
| `UseMemoryCacheForStreamingFile` | `Enabled` | `true` | Master switch. Off means every request reads the disc. |
| `MaxUseMemoryCacheInMBytes` | `MaxTotalSizeInMegabytes` | `1240` | Total budget for cached file bytes. |
| `MaxSizeOfFileForUseMemoryCacheInMBytes` | `MaxFileSizeInMegabytes` | `512` | Files larger than this always stream from disc. |
| `StoreFileInMemoryCacheAfterLoadInMinute` | `SlidingExpirationInMinutes` | `10` | Sliding lifetime, refreshed on each access. |

Two further behaviours to reproduce, both implemented in `ServedFileCache`:

- **Clamp the budget against available memory.** The reference sets the cache size limit to
  `Math.Min(availableMemoryBytes / 2, MaxUseMemoryCacheInMBytes)`, so a machine with less RAM than the
  configured budget does not promise memory it does not have. Kept - `ResolveBudgetInBytes`, read once at
  construction because `MemoryCacheOptions.SizeLimit` cannot be changed afterwards. The resolved budget
  is logged at startup (`Served-bytes cache holds up to 1024 MB`), so what the process actually promised
  is visible rather than inferred from configuration.
- **Three retention classes, not one.** The sliding lifetime is chosen per content class, because a value
  that suits a two-gigabyte film is wrong for a three-kilobyte icon:

  | Class | Sliding | Absolute | Setting | Why |
  | --- | --- | --- | --- | --- |
  | Media files | **10 min** | **1 h** | `FileCache.MediaSlidingExpirationInMinutes` | Large; a few films exhaust the budget. Refreshes during playback, so one item stays cached throughout. |
  | Thumbnails | **1 h** | **12 h** | `FileCache.ThumbnailSlidingExpirationInMinutes` | Small, re-requested whenever a renderer redraws a folder. Grows with the library, so kept below the static class. |
  | Static assets (icons, SCPD) | **1 h** | **1 day** | fixed, not configurable | A few hundred KB total, referenced by nearly every response. No deployment benefits from tuning them. |

  This diverges from the reference deliberately. It used a **1-day** sliding lifetime for both thumbnails
  and static assets under a 12-hour absolute cap. One day per thumbnail is generous for a class that has
  one entry per file: at a few KB each, a 20,000-file library is tens of megabytes held for a day. One
  hour keeps the redraw case fast while letting the class fall back out of memory when browsing moves on.

  Only the first two sliding values are configurable. The three absolute caps and the static class's
  sliding value are fixed properties on `FileCacheOptions` - `MediaAbsoluteExpiration`,
  `ThumbnailAbsoluteExpiration`, `StaticAssetSlidingExpiration`, `StaticAssetAbsoluteExpiration` - so all
  six values sit in one place and none of them is a deployment knob nobody has a reason to turn.

  **Eviction order is set by priority, not only by expiry.** Media is `Low`, thumbnails `Normal`, static
  assets `High`, so filling the budget with films cannot purge the small classes: one film is worth
  thousands of thumbnails by size, and trading many cheap hits for one expensive one is the wrong way
  round. Note the caveat on `MediaAbsoluteExpiration` in "Open questions" - 1 hour is what section 6
  specifies and what is implemented, but it interacts badly with a long film.

A per-file opt-out also exists on both sides: the reference's `FileEntity.FileUnableToCache` is
`MediaFileDto.IsExcludedFromCache` here, set when a read into the cache has already failed once so the
attempt is not repeated on every request.

**Open question for M9.** `MediaSlidingExpirationInMinutes` governs media files only. Sliding expiration
refreshes while a file is being read, so a long film stays cached throughout. What 10 minutes does not
cover is the gap *between* items - finishing one episode, browsing, then starting the next twenty minutes
later finds the cache cold and wakes the disc again. Worth measuring against real usage, and worth
deciding with the acoustic goal in mind rather than the memory number alone.

Raising it is a separate decision from thumbnail or static-asset retention. The three classes exist
precisely so one can be tuned without disturbing the others.

### M7 - Remaining SOAP + GENA (DONE)

- [x] ConnectionManager - all five actions, `GetProtocolInfo` populated (see below).
- [x] AVTransport - all seven actions, no side effects, replies reporting an idle transport.
- [x] MediaReceiverRegistrar - `IsValidated` and `RegisterDevice`. The reference declares this interface
      with **no operations at all** while advertising the service and serving its SCPD.
- [x] ContentDirectory - `X_GetFeatureList` and `X_SetBookmark`, the two Samsung extensions the SCPD
      advertises and nothing here implemented.
- [x] GENA at `/event/eventAction/{serviceId}` - `TIMEOUT` as `Second-1800`, UNSUBSCRIBE actually removes.
- [x] 33 new tests (3 protocol, 8 timeout, 8 callback, 10 store, 4 others); 216 total.

**The SCPD was the specification, not the reference implementation.** Answered as a decision: a renderer
fetches the SCPD document and builds its requests and its parsing from that, so where the reference's code
disagreed with the SCPD it serves, the document won.

| Action | SCPD says | Reference code | Here |
| --- | --- | --- | --- |
| `GetCurrentConnectionIDs` | out arg `ConnectionIDs` | emits `ConnectionID` | `ConnectionIDs` |
| `Seek` | in arg `Unit` | parameter named `SeekMode` | `Unit` |
| `GetTransportInfo` | 3 out args, no `InstanceID` | emits `InstanceID`, all state null | the 3 declared args, populated |

The `Seek` one is the M5 defect again: SoapCore binds each argument from the body element of the same
name, so the reference's `SeekMode` binds nothing and a renderer's `<Unit>` arrives null. Verified live -
`Seek` with `<Unit>REL_TIME</Unit>` logs `in units of REL_TIME`.

**`GetProtocolInfo` now answers.** The reference returns `Source` and `Sink` both empty, which reads as
"serves nothing" to a renderer that pre-filters on the list. `Source` is built from the configured
`MediaFileExtensions` through `DlnaProtocolInfo.BuildSourceList`, one entry per distinct MIME type:

```
http-get:*:audio/mp4:*,http-get:*:image/jpeg:*,http-get:*:image/png:*,http-get:*:video/3gpp:*, ...
```

The fourth field is a wildcard rather than a `DLNA.ORG_PN` profile deliberately. A renderer matches an
item's `res@protocolInfo` against these entries, so listing literal profiles would need one entry per
profile and would reject anything not enumerated; `*` says "any profile of this MIME type", which is what
is actually true. `Sink` stays empty - a MediaServer sources content and receives none.

**AVTransport answers with valid state rather than nothing.** A MediaServer has no transport, but the
service is advertised, and an advertised action that faults tells a television the device is broken. Every
action acknowledges without side effects; `GetTransportInfo` reports `STOPPED` / `OK` / `1` and
`GetPositionInfo` reports `0:00:00`, all values the SCPD's own `allowedValueList` permits. The reference
returns empty objects, so its `GetTransportInfo` reply carries no state elements at all. Every call logs
at Information: the reference's own comment on these actions is "not found operation in real usage", so if
a renderer does call one, that is the evidence that would justify implementing the service properly.

#### GENA - four more defects than the two this milestone was scoped for

`description.xml` has always advertised `eventSubURL` for all four services. **Nothing served that path**,
so every SUBSCRIBE was answered with a 404 until now.

| Behaviour | Reference | Here |
| --- | --- | --- |
| `TIMEOUT` header | `00:30:00` - a `TimeSpan.ToString()`, not a value the grammar allows | `Second-1800`, via `GenaTimeout` |
| UNSUBSCRIBE | returns `200` and removes nothing | removes, or `412` if the identifier is unknown |
| Renewal (SID, no CALLBACK) | `400` - it demands CALLBACK on every request, so every renewal fails | `200` with the same SID and the newly granted lifetime |
| `CALLBACK` value | stored verbatim, angle brackets included | parsed to absolute HTTP URLs; unusable header is `412` |
| Response body | the text `subscribed` | empty, with `Content-Length: 0` |
| Status codes | `400` for everything | `400` incompatible headers, `412` missing/unusable, `503` store full |
| Subscription store | the shared `IMemoryCache` with `Size = 1` - the meaningless-size defect section 3 names | its own bounded store, 64 subscriptions, lapsed entries pruned on add |

`NT` is validated only when present. The specification requires it on a new subscription, but the
reference never looked at it, so demanding it could refuse a renderer that works today - a wrong value is
rejected, an absent one is not.

**Still no NOTIFY.** Unchanged decision (section 2). What the endpoint owes a renderer is an honest
handshake: an identifier the server recognises later, a lifetime in the form the grammar defines, and an
UNSUBSCRIBE that forgets. It now does all three.

**Verified live** with real SOAP calls and real `SUBSCRIBE` / `UNSUBSCRIBE` methods:

| Request | Result |
| --- | --- |
| `GetProtocolInfo` | 11 source entries from the configured extensions |
| `GetCurrentConnectionIDs` | `<ConnectionIDs>0</ConnectionIDs>` - the plural name the SCPD declares |
| `GetCurrentConnectionInfo` | `Direction: Output`, `Status: OK`, ids `-1`; the reference sends `"0"` for all of them |
| `GetTransportInfo` | `STOPPED` / `OK` / `1` |
| `Seek` with `<Unit>REL_TIME</Unit>` | bound and logged; the reference's `SeekMode` would arrive null |
| `IsValidated` | `<Result>1</Result>` - previously a fault, the interface had no operations |
| `X_GetFeatureList`, `X_SetBookmark` | both answer; previously faults |
| `SUBSCRIBE` new | `200`, `SID: uuid:…`, `TIMEOUT: Second-1800`, `Content-Length: 0` |
| `SUBSCRIBE` renewal, SID only | `200`, same SID, `TIMEOUT: Second-600` (the reference answers `400`) |
| `UNSUBSCRIBE`, then again | `200`, then `412` - it actually removed |
| `SUBSCRIBE` with SID **and** CALLBACK | `400` |
| Unbracketed CALLBACK / wrong `NT` / no SID on UNSUBSCRIBE | `412` each |
| Browse, `description.xml`, `/fileserver/file`, `/icon` | unchanged - 6 items, `200`, `200`, `200` |

Zero errors in the log; every warning was one a negative test provoked.

**Two analyzer suppressions, both because the name is the wire contract:** `CA1716` on
`IAvTransportService` (`Stop` is a reserved word in some languages) and `CA1707` on
`IContentDirectoryService` (`X_` prefixes carry an underscore). Renaming either would make the action
unreachable, since SoapCore dispatches on the name. Each suppression carries that justification in place.

### M8 — Admin UI and management endpoints

- [x] `/manage/stop` - graceful shutdown, mirroring the reference's `/Manage/stop`. Built ahead of the
      rest of this milestone because deployment needed it. Verified live: the reply is delivered, then the
      process exits. It clears the restart signal first, so a stop arriving after a restart request stops
      rather than silently restarting.
- [ ] `/manage/memory` reporting the same statistics as the Reference (required for comparison).
- [ ] `/manage/configuration`, `/manage/database`, indexing status, clear thumbnails/metadata, rescan.
- [ ] Blazor admin on the admin port: library browser, config editor, indexing status.
- [x] **Decided:** `/manage` stays unauthenticated on the media port, as in the reference. That is now a
      stated choice rather than an inherited one, and `/manage/stop` makes it consequential - any device
      that can browse the library can shut the server down. Recorded on `ManageController` itself. Revisit
      only if the server is ever exposed beyond a trusted LAN.
- [ ] Decide the same for the destructive endpoints still to come (`restart`, rescan, clear thumbnails),
      which are a bigger exposure than `stop`: a rescan can be triggered repeatedly to keep the disks busy.
- [ ] Reference's `/manage/thumbnail` returns every thumbnail **with its blob** — unbounded response.

### M8 - management endpoints (DONE 2026-09-02)

All 24 endpoints, covering the reference's whole `/manage` surface. **Every one is unauthenticated, on the
media port** - confirmed as a decision on 2026-09-02: the application is for a trusted internal network.
That is now a stated position rather than an inherited one, and it is load-bearing, because `stop`,
`restart` and the `clearAll*` family are reachable by anything that can browse the library.

`README.md` -> "Management endpoints" lists them. Four diverge from the reference on purpose, each because
its version does not survive a real library:

- **Listings page by `after`, not offset.** An offset shifts when a row is inserted ahead of it, and a
  full scan inserts thousands. The reference returns whole tables in one response.
- **`thumbnailData` takes an identifier.** The reference dumps every stored blob at once - gigabytes of
  base64 on a previewed library, which on a 2-4 GB machine is an outage rather than a diagnostic.
- **`block/{hours}` returns immediately**, because the block is state with an expiry rather than an
  awaited `Task.Delay` inside the request. The reference's call hangs for hours and loses the block if the
  connection drops. `/manage` is exempt from the block, or it could not be lifted without a restart.
- **`recreateAllFilesInfo` returns once the records are cleared**, leaving regeneration to the background
  pass. The reference holds the request open for the whole rebuild and blocks the API throughout.

New components: `IApiBlocker`/`ApiBlocker` (singleton, expiry-based) and `ApiBlockingMiddleware`
(503 with `Retry-After`, `/manage` exempt). New repository methods: `ClearAllMetadataAsync`,
`ClearAllThumbnailsAsync`, `ResetProcessingAsync`, `GetThumbnailPageAsync` - the two bulk ones use
`ExecuteUpdateAsync`/`ExecuteDeleteAsync`, and both reset the **failure counts** as well as the stamps,
without which the pending-work query would skip precisely the files that had failed three times and most
needed re-reading.

`clearAllThumbnails` leaves the images beside the media alone: they are the reference's layout, a rescan
adopts them, and deleting them turns a cheap reset into a full ffmpeg pass.

### M8 - Blazor admin UI (DONE 2026-09-02)

Blazor Server, in-process, on the admin port at `/admin`, no login - the same trusted-network assumption
the `/manage` endpoints make. Pages: Dashboard, Library, Preview, FileCache, Settings, Maintenance.
`README.md` -> "Admin UI" is the reference for what each does.

**Library search** was added under `/admin/library/search`: name (case-insensitive), kind, exact MIME,
modified-date range, size range, minimum video width, codec. `MediaFileRepository.SearchAsync` builds the
query conditionally and **escapes `%` and `_`** before the `LIKE` pattern - filenames are full of
underscores and an unescaped one matches any character, so the failure mode is wrong rows rather than no
rows. `Media` cannot be compared in SQL because the kind is derived from the MIME rather than stored, so
the matching MIME values are resolved first. Six tests cover it, including the wildcard case.

**Two defects the first deployment found, both invisible locally:**

- **`GetThumbnailByPublicIdAsync` takes the thumbnail's identifier, not the media file's.** The admin
  pages passed `MediaFileDto.PublicId`, which matches no row, so every tile and every video poster 404ed
  and the images silently did not appear - a broken `<img>` looks exactly like a library whose thumbnails
  have not been generated yet, which is why this survived a local run. The identifier is on
  `MediaFileDto.ThumbnailPublicId`; `DidlMapper` had it right all along, so renderers were never
  affected. Verified after the fix: the file's identifier still 404s on that route, the thumbnail's
  returns `200 image/jpeg`. The `/manage/thumbnail/{id}` doc said "the file it belongs to" and was wrong
  in the same way - corrected.
- **`width: 100%` with `max-height` distorts an image.** The width is fixed and the height then clamped
  on its own, so the picture is squashed - a `<video>` cannot suffer this because it letterboxes inside
  its box, which is why only the photos looked wrong. Images now take the page width with `height: auto`,
  so the ratio is the file's own.

The library tiles also fall back the way `DidlMapper` does: an image with no thumbnail yet is its own
preview, so a folder of photos looks right before the thumbnail pass has reached it.

**Four things worth carrying forward from building it:**

- **An endpoint filter cannot confine Blazor to a port.** Endpoint filters run in the routing pipeline
  controllers and minimal APIs use; Razor component endpoints are not dispatched through it. Applying
  `RequirePortEndpointFilter` to `MapRazorComponents` compiles cleanly, reads exactly as though it works,
  and was **measured doing nothing** - every admin page still answered 200 on the media port.
  `AdminSurfaceMiddleware` does the job instead, because middleware runs whoever ends up handling the
  request. It covers `/admin`, `/_blazor`, `/_framework` and `/_content`.
- **`UseAntiforgery()` must sit between `UseRouting()` and the endpoints.** Interactive components carry
  anti-forgery metadata, and with the call in the wrong position every admin page fails at *request* time
  with a 500 while startup reports nothing wrong. This pipeline has an explicit `UseRouting()`, so
  "anywhere in the middleware chain" is not good enough.
- **Controllers now straddle both ports**, so `MapControllers` can no longer be pinned to one:
  `AdminOrMediaPortEndpointFilter` decides per request by path prefix. A controller bound to the wrong
  port answers 404 exactly as a missing file does, which is why this was worth a named type rather than
  an inline lambda.
- **Delivery must be one implementation, not two.** The admin controller was written reading the cache
  but never filling it, reasoning that an operator glancing at a file should not disturb what a renderer
  is streaming. That was wrong: watching a film through the admin page is the same workload as watching it
  on a television, and the difference made the acoustic goal depend on which port the request arrived on.
  `MediaContentResolver` is now the single decision for both, covered by `MediaContentResolverTest`, and
  the responsive layout, the thumbnail identifier and this all came from the maintainer using the deployed UI -
  none of the three was visible from a local run.
- **The admin UI does not link to the media port at all.** `AdminMediaController` serves previews from
  `/admin/media/*`, reading the same sources as `FileServerController` - cache, then database copy, then
  file. A second door onto the same content, not a forwarding hop: an HTTP proxy to the other port would
  leave that port equally reachable and add a round trip. This is also what lets the UI work where only
  the admin port is reachable.

**Abstractions moved into Core** so the Razor class library could consume them without referencing the
Host (nothing references the Host): `IServedFileCache`, `CachedContentClass`, `ServedFileCacheReport`
(-> `DlnaServer.Core.Delivery`), `IApiBlocker` (-> `DlnaServer.Core.Diagnostics`), and
`ISubscriptionStore` with `EventSubscription` (-> `DlnaServer.Core.Gena`). All are interfaces or records
with no implementation dependencies, so Core remains dependency-free and this is where the layering story
already said abstractions belong. `ISettingsWriter` is new in `Core.Configuration`, implemented by
`SettingsWriter` in the Host.

**Settings persistence.** `SettingsWriter` rewrites only the `Dlna` section of `config.json`, so anything
else a deployment keeps in that file survives an edit; it copies the previous file aside first, and writes
through a temporary file that is then moved into place - the configuration provider watches this path, and
a partial write would be read as corrupt by the very reload the write triggers.

**Palette** sampled from `Resources/images/icons/large.png` rather than invented: the icon is
overwhelmingly `#b9e1fa` with `#9cd4f9` as its saturated edge and `#f9f8f6` as its warm white, so the
admin pages and the icon a television shows are recognisably the same product.

### M9 — Memory tuning pass

**Status 2026-09-03: the settings changes are APPLIED and NONE of them is measured.** Review findings
31-35, 39 and 40 landed as one batch, and the build carrying them is
**not on the NAS** - every reading in section 3b predates it. So the next M9 action is a deploy plus a
run under `-HeapLimitPercent`, not another edit. Writing more memory code before that reading would be
guessing, and this section's own rule already says a reading without a heap limit is inadmissible.

- [ ] Measure `/manage/memory` after indexing 20k files and a few days of use. **Partly done 2026-09-04**
      - a 12.9 h reading on 25,504 files, plus a controlled before/after across one forced collect
      (§3b, "Sixth reading"). Neither is admissible: no heap limit, and 12.9 h is not "a few days".
- [x] ~~Compare Server GC vs Workstation GC~~ - **decided: workstation GC, concurrent on**, set in the
      Host csproj (the only place that works - see section 3a) and verified in the generated
      `runtimeconfig.json`. `System.GC.ConserveMemory` stays at 5. **Now MEASURED on the NAS too
      (2026-09-04), so this item is closed rather than merely decided**: `isServerGc: False` read live off
      a 12.9 h process, **20 threads** against the 27-30 every Server-GC row here reports, and the 288.1 MB
      post-collect working set is a workstation-GC figure. The "re-open it if the numbers disagree"
      condition is not triggered - they agree. The `isConcurrentGc: False` worry is closed: that field
      describes the last collection, not the configuration.
- [ ] Check RSS after a large thumbnail batch on Linux, with and without `MALLOC_TRIM_THRESHOLD_`.
      **`MALLOC_ARENA_MAX` is now 2 rather than a no-op 32**, so this measurement means something it did
      not before. **PROMOTED 2026-09-04 to the most valuable open item in this milestone.** After the
      forced collect the managed heap is **19.4 MB against a 288.1 MB working set**, so **~269 MB - 93% of
      the footprint - is native or non-heap**, which is exactly what this item measures and what findings
      33/34/35 target. The GC half of M9 is effectively finished; the remaining gap is native.
- [x] ~~Confirm Gen2 collection rate is far below the Reference's ~60/day~~ - **MEASURED 2026-09-04 and it
      FAILS.** 42 collections in 12.9 h is ~**78/day**, *above* the reference's ~60 and 4x the <20/day
      target. (50 by the time of the second reading, but 8 of those were the operator's `Clear and
      collect`; 42 is the unassisted count.) Two things before this is acted on. The box is the anomaly
      this section keeps warning about - 9,977 MB visible, no heap limit - and **a heap limit will push
      this number UP, not down**, because pressure is what triggers collection. And the <20/day target was
      written to indict the reference's forced blocking collect on *every cache eviction*, not to
      constrain a healthy GC. **So §3's <250 MB working set and <20 Gen2/day targets pull against each
      other on this workload, and this file has never reconciled them** - the low RSS reading came *from*
      collecting. Decide which target is real before treating 78/day as a defect.
- [x] **The cache-architecture decision is settled: whole-file media buffering stays.** The maintainer chose to
      keep `MediaCacheBacklog` / `MediaCacheFillHostedService` / `CachedContentClass.Media` rather than
      take the review's deletion, with the limits at 32 MB per file and a 256 MB budget - which admit no
      film, so a film is measured once, recorded as excluded, and never re-enqueued. The machinery is
      inert rather than churning and media takes the `SendFileAsync` path. **Do not raise
      `MaxFileSizeInMegabytes` back to a film-sized value without measuring**: that is the 5,073 MB
      mechanism, and it needs a replacement for the LOH compaction this server dropped.

### M10 — Deployment

- [x] `NasBuild.sh` run on the NAS for the first time - it failed, and the three defects it exposed are
      fixed and recorded under "Deployment traps" in section 7. The fixed publish command is verified
      locally for linux-x64: only the Host is renamed, every dependency keeps its own name, and
      `libSkiaSharp.so` and `libe_sqlite3.so` are both in the output.
- [x] **The server builds, deploys, starts and serves on the NAS.** It took four runs and six distinct
      defects, every one of them recorded under "Deployment traps" in section 7: a compile failure, a
      publish failure, a publish folder missing a third of its assemblies, and a startup crash. The script
      now verifies its own restore graph *and* its own published output, so each of those fails loudly at
      the step that caused it rather than silently three steps later.
- [x] `nohup` does not exist on this NAS. The run step uses plain redirection plus `disown`, which is
      what the reference does - with the redirect added, so a failed start leaves a `stdout.log` behind
      instead of writing to a terminal that is about to close.
- [x] **VLC**: discovers the server, browses the tree, plays files.
- [x] **LG television**: lists the library, plays a file, shows thumbnails, and seeks - **confirmed by
      the maintainer 2026-09-04** against the 2026-09-03 23:11 build. The listing defect described below is history.
- [x] Verify the rest against real TVs: playback, seek, thumbnails - **confirmed 2026-09-04** on the LG.
      Two limits on that evidence, stated rather than implied: which media *kinds* were played was not
      enumerated, and it was the 2026-09-03 23:11 build, so none of the 2026-09-04 work has been seen by
      a television.

**A deployment with no source folder now starts.** `DlnaOptionsDefaults` (Host/Configuration) serves
`AppContext.BaseDirectory` when `Library.SourceFolders` names nothing usable, and excludes the thumbnail
cache folder and `Resources` from that library. Both exclusions are necessary rather than tidy: the cache
defaults to a subdirectory of the application folder, so without the first the fallback trips the validator
rule it would otherwise satisfy; and `Resources/images/icons` holds 13 JPEGs, so without the second a fresh
deployment offers the server's own artwork to a television as a photo album - observed on the first run,
which indexed exactly those 13 files. Verified live on a fresh database: the server starts, warns which
folder it fell back to, and indexes 0 files.

#### The television saw the server and none of its content

The log separated the two renderers cleanly, which is what made this findable: VLC browses with
`RequestedCount: 5000` and descends into containers; the television browses `ObjectID: 0` with
`RequestedCount: 100`, receives 31 objects, and asks again - three times, never descending.

**Cause: the root listing declared the wrong `parentID`.** The root surfaces the most recently indexed
files alongside the source folders, and each of those files was declaring the folder it physically lives
in. A renderer browsing container `0` was handed objects claiming to belong somewhere else. The
specification requires every object in a `BrowseDirectChildren` listing of C to declare `parentID` = C,
and the reference satisfies it by construction with `isRootFolder ? "0" : realParent`. VLC ignores the
violation; the television rejected the listing.

Fixed by making the parent an argument rather than deriving it: `DidlMapper.MapContainer`/`MapItem` take
the browsed container, and `DidlMapper.ParentIdOf(...)` supplies the object's real parent for
`BrowseMetadata`, which is the one reply where the object describes itself. Covered by `DidlMapperTest`
and verified on the wire - every object in a root listing now reports `parentID="0"`.

**Two hypotheses were tested and discarded first**, both plausible enough to be worth recording: that the
`Filter` implementation was stripping required properties (it only ever removes `albumArtURI`, `icon` and
`dc:date`, never `upnp:class`, `dc:title` or `res`), and that the Samsung `X_` extensions were involved
(they are not LG's). The reference's own mapper settled it.

**Still unconfirmed on the device.** If the television still shows nothing after a redeploy, turn on
`Dlna.Server.DebugMode` and read the new per-request log described below - it names the renderer.

#### Per-request connection logging

`Diagnostics/ConnectionLoggingMiddleware` logs one Debug line per request: method, path, remote and local
`address:port`, `Range`, and **`User-Agent`**. The reference calls a connection-logging helper by hand in
every controller action and SOAP operation; one middleware covers the same ground plus the SOAP endpoints
and anything added later. `User-Agent` is the field the reference does not record and the one that matters
most here - it names the renderer, so a log reads as "the television did this, VLC did that" instead of
being inferred from request shapes. The Browse telemetry line also carries the requester and the `Filter`
now. All of it is silent until `Dlna.Server.DebugMode` turns Debug logging on.

#### Thumbnails moved to the media, and are reused

Changed to the reference's layout after deployment showed why it matters - see the M4 section for the
detail. Two things were verified live: thumbnails land at `Films/.@__thumb/Film.jpg.jpg`, and after wiping
the database and re-indexing from scratch their timestamps were **unchanged**, so existing previews are
adopted rather than regenerated. For a library the old server has already previewed, that means no
thumbnail work at all - and for video, no ffmpeg.

#### FriendlyName

`ServerOptions.FriendlyName` already defaulted to `ZEN DLNA Server ({Environment.MachineName})`, matching
the reference, but the shipped `config.json` pinned it to the bare name so the default never applied. The
pin is gone from the repository copy. **A deployed `config.json` survives redeployment**, so an existing
installation keeps the old value until that line is deleted by hand.

**Open on the NAS, from the first run's log:**
- **A fallback library records empty directories.** Serving the application folder indexes 89 containers
  (`runtimes/linux-x64/native` and friends) with no media in them, so a renderer browsing an unconfigured
  deployment sees a tree of empty folders. Harmless, and the startup warning says what to do about it, but
  a directory that contains no media at any depth arguably should not become a container at all. Pre-dates
  this change - it is how M3 indexing has always worked.
- **`global.json` is pinned to SDK 8.0.414 with `rollForward: latestPatch`.** It was briefly removed so
  the NAS could build, then restored in this form: the NAS resolves exactly 8.0.414, a developer machine
  resolves the newest 8.0.4xx it has (8.0.424 here), and neither can silently drift onto the .NET 9 or 10
  SDK. **Removing it is not free** - with no pin, the dev machine selected SDK 10.0.303 and the solution
  went from 0 warnings to 10, all `CA1873` from a new analyzer in pre-existing M4/M5 code, with no source
  change at all. The 0-warning gate only means something while both machines are on one SDK band.

---

## 6b. Backlog raised 2026-09-02

The maintainer's notes from the night, each checked against the code and the reference before being written down
here. The items that turned out to be defects were promoted into "Do these next" in section 8; what
remains is real work with no urgency attached yet. This section is the source of truth.

| # | Item | Verdict | Effort |
| --- | --- | --- | --- |
| 1 | `soap:encodingStyle` missing, LG could not see content | **Done** - fixed, and now tested | — |
| 2 | No log line when a thumbnail or metadata is created | **Fixed 2026-09-02** - `LogMetadataStored` at Information mirrors the reference; `GeneratedThumbnail.WasAdopted` now separates adoption (Debug) from generation (Information) | — |
| 3 | Log levels differ from the reference | **Fixed 2026-09-02** - per-range serving moved to Debug; the polled `GetTransportInfo`/`GetPositionInfo` split off `LogActionRequested` into a Debug `LogStateQueried` | — |
| 4 | Must keep running through a per-file failure, as the reference does | **Fixed 2026-09-02** - section 8 item 1 | — |
| 5 | Classes too mixed up - whole-project structure, not one namespace | **DONE 2026-09-02** - namespaces split and every suffix reconciled - see below | — |
| 6 | Slow queries belong in their own file | **Fixed 2026-09-02** - `logs/slowQuery.log` via a filtered sub-logger, and excluded from `app.log` | — |
| 7 | Split `HttpHead` from the other verbs | **Fixed 2026-09-02** - `HeadFile` and `HeadThumbnail` are their own actions and touch neither the cache nor the backlog | — |
| 8 | Resource translations, English only for now | **Deferred to M8, deliberately** - see below | medium |
| 9 | Cache eviction only happens on the next access | **Correct** - see below | medium |
| 10 | Why a private `MemoryCache` rather than the DI `IMemoryCache`? | **Answered** - see below | — |
| 11 | `/manage/memory` differs from the reference | **Fixed 2026-09-02** - added the fields that answer the memory question, including per-generation size and fragmentation | — |
| 12 | Music videos can carry an embedded thumbnail or lyrics-as-subtitles | **Needs a sample file first** - see below | medium |
| 13 | Why more than 5 GB on the live server? | **Answered** - section 3b, "Second reading" | — |

**Item 8 is deferred to M8 on purpose, not forgotten.** Nothing user-facing is localisable yet: log
messages are not translated, and DIDL-Lite, `description.xml` and the SCPD documents are protocol text
that must never be. The only real consumer is the Blazor admin UI, which does not exist. Building an
`IStringLocalizer` layer with no caller is the speculative abstraction section 2 rules out, and it is not
free either: `Directory.Build.props` sets `InvariantGlobalization=true` and
`SatelliteResourceLanguages=en`, the second deliberately, to kill 234 `NETSDK1188` warnings and 13 locale
folders on the NAS. Reversing both is a deployment decision. **Do it as part of M8, with the first
component that actually shows a string** - and note that leaving `SatelliteResourceLanguages=en` in place
would silently strip any non-English satellite assembly at publish, so translations would work locally and
never ship.

**Item 12 needs a sample file before any code.** Nothing in the tree touches embedded art or lyrics -
confirmed by grep - so this is new work rather than a defect. Two unknowns decide the shape and neither
can be settled by reading: whether `Xabe.FFmpeg`'s `IMediaInfo` surfaces a stream's `attached_pic`
disposition (if not, the cover has to come out through a conversion, `-map 0:v -frames:v 1`), and whether
the lyrics in the actual files are a text subtitle stream - which the pipeline already maps into
`SubtitleStreamInfo` - or an ID3 `USLT` tag, which nothing reads today. Writing it blind would mean
shipping unverifiable guesses through the media pipeline. **Put one music video with embedded art and
lyrics somewhere readable and name it here**, then the work is small: adoption already short-circuits
thumbnail generation, so embedded art is another source ahead of ffmpeg's frame grab.

**Item 5, first half done: the five namespace splits landed 2026-09-02** as pure moves, no type renamed,
0 warnings and every test still green. `README.md` → "Layout" carries the resulting map. Two things came
out of doing it that were not visible from reading:

- **`Media.Processing.FFmpeg` does not compile as a namespace name.** It shadows Xabe's `FFmpeg` *class*,
  so `FFmpeg.GetMediaInfo(...)` resolves to the namespace and every call under it breaks. Renamed to
  `Media.Processing.Provisioning`. Any namespace segment that matches a type name in a package this code
  calls statically will do the same.
- **`ContractImmutabilityTest` matched the contracts namespace with `==`.** Moving DTOs into
  `Core.Contracts.Scanning` and friends would have quietly exempted them from the immutability rule -
  the governance would have shrunk while the test stayed green. Now `StartsWith`, so every sub-namespace
  is covered. Worth checking any architecture rule that names a namespace before moving types into it.

`SoapContractWireNameTest` was added to hold the assumption the move relied on: all 21 response contracts
pin their element name with `[XmlRoot]`/`[MessageContract]`, so the CLR namespace is not part of the
contract. Verified across all 21 before moving, and mutation-checked afterwards by removing one attribute.

**The rename half is next**, and the entity suffix is done: every EF entity now ends in `Entity`
(`MediaFileEntity`, `ThumbnailEntity`, …), which also frees the navigation properties to keep the bare
name - `MediaFileEntity.Thumbnail` is a `ThumbnailEntity`. That rename is exactly where a blind
find-and-replace does damage, because `MediaFile` and `Thumbnail` were each both a type *and* a
navigation property on the other entity; the replacement was restricted to type positions and the two
property names verified afterwards. **`dotnet ef migrations has-pending-model-changes` is the proof that
matters here** - it reported "No changes have been made to the model" before and after, so the rename
touched no column, key or relationship. Run it after any entity edit; it needs
`--startup-project src/DlnaServer.Persistence` because the Host does not reference the Design package.

**The rename half is now complete too.** The stream entities dropped their redundant `Info`
(`AudioStreamEntity`, `VideoStreamEntity`, `SubtitleStreamEntity` - `*Entity` already says what the type
is); the configurations track the entity type name including its suffix
(`MediaFileEntityConfiguration` maps `MediaFileEntity`), which is safe because
`ApplyConfigurationsFromAssembly` finds them by reflection rather than by name; and the two parameter
objects wearing the config-binding suffix became `BrowseRequest` and `LibraryScanRequest`, so `*Options`
now means exactly one thing: bound from `config.json`.

**`MediaProcessingSettings` deliberately kept its name.** It was renamed to `MediaProcessingRequest` and
reverted, because `*Request` misdescribes it: it is built once per *batch* and handed to every file in the
pass, so it outlives a single call - and `MediaProcessor.GenerateThumbnailAsync` already holds a local
named `request` for its `ThumbnailRequest`, which the parameter would have collided with. `README.md` now
gives `*Settings` its own row - options *resolved* for one operation - so the suffix has a defined role
rather than being an unresolved duplicate of `*Options`.

The renames touched no schema: table names come from explicit `ToTable(...)` calls, and
`has-pending-model-changes` reported "No changes" after each pass.

**The original finding, for reference.** First recorded as "`Upnp.Soap` holds
26 types", which was too narrow: the complaint is that types of unlike kind sit together throughout, so a
folder does not tell you what you are looking at. 173 top-level types across 28 namespaces, and the
crowding was by **role mixing** as much as by count:

| Namespace | Types | What is mixed |
| --- | --- | --- |
| `Upnp.Soap` | 26 | 4 service interfaces + 21 response contracts + the SoapCore envelope. Split by service (`.ContentDirectory`, `.AvTransport`, `.ConnectionManager`, `.MediaReceiverRegistrar`) gives 8/8/6/3 |
| `Core.Contracts` | 19 | Repository DTOs + scanning parameter objects + watching events + processing results. Only the DTOs should be reachable from persistence, which would sharpen the architecture test too |
| `Host.Upnp` | 9 | SOAP control implementations + SSDP discovery services + DIDL mapping - three unrelated jobs, where `DlnaServer.Upnp` already models the `Soap`/`Ssdp` split properly |
| `Host.Delivery` | 8 | The byte cache and the prefetch backlog, two subsystems |
| `Media.Processing` | 7 | ffmpeg provisioning + image encoding + orchestration |

Every response contract pins its own wire name through `[MessageContract]`/`[XmlRoot]`, so the CLR namespace
is not part of any contract and these are pure moves - verified across all 21. The naming half of the same
problem is now written down in `README.md` → "Class name suffixes", which also records the three suffixes
that currently mean two different things (`*Options` as both config and parameter object, `*Settings`
duplicating `*Options`, `*Info` as both entity and value). Fix the names and the folders together: a move
that keeps a misleading suffix has not finished the job. This touches committed code across every project,
so it needs agreeing before it starts, and it wants its own pass rather than riding along with a fix.

**Item 7 is not only tidiness.** `GetFile` carries `[HttpGet]` and `[HttpHead]` on one action, so a HEAD
probe runs the entire GET body - including `_cacheBacklog.TryEnqueue(...)`, which queues a **whole-file
read into memory**. Renderers probe with HEAD for size and type before committing to a transfer, so a
probe the renderer may never follow up on can pull up to `MaxFileSizeInMegabytes` (512) into the LOH. A
separate HEAD action that sets the headers and the content length, and touches neither the cache nor the
backlog, fixes the crowding complaint and one contributor to section 3b at the same time.

**Item 9, and what the reference actually does.** `MemoryCache` expiration is lazy: an entry past its
sliding window is not evicted until something touches the cache or the 30 s `ExpirationScanFrequency`
sweep runs (*it only runs when something touches the cache - see section 6t*), and until then it keeps its payload reachable - so with the byte cache that is up to 512 MB
per entry held past its own expiry. The reference's
`MemoryCacheHelper.ScheduleCacheKeyEviction` is **not** a timer on the entry and never removes the key it
is given. It is a fire-and-forget `Task.Run` that waits `delay + clamp(delay/2, 2s, 10s)`, writes a
*decoy* entry under `_ScheduleCacheKeyEviction <key>`, waits that decoy's own 10 s sliding window, then
removes it - two cache touches whose only purpose is to make the lazy scan notice the real entry has
expired. The eviction callback it thereby triggers is what fires the LOH compaction discussed in section
3b. Worth reproducing the *effect* - prompt release of large payloads - without reproducing the shape:
its `AddOrUpdate(key, addValue: new CancellationTokenSource(), ...)` allocates a `CancellationTokenSource`
on every call and abandons it undisposed on the update path, and the `finally` races the `using` against
another thread's `Cancel()`, which is why `ObjectDisposedException` needs its own catch arm. A timer or a
`PostEvictionCallback` is the honest version.

**Item 10 - why `ServedFileCache` owns a private `MemoryCache`.** Three reasons, in order of weight:
1. **`SizeLimit` is a property of the store, not of an entry.** Setting it on the shared `IMemoryCache`
   would impose it on every other consumer, and once a store has a `SizeLimit`, `MemoryCache` **throws**
   for any entry added without a `Size`. A shared store therefore forces a size contract onto unrelated
   code, and the byte budget would be shared with whatever else caches.
2. **`Clear()` and `Count` are on `MemoryCache`, not on `IMemoryCache`.** The clear-on-disable behaviour
   that makes the section 3b measurement possible cannot be written against the interface.
3. **Lifetime and disposal are ours** - `ExpirationScanFrequency` is tuned for byte payloads, and the
   store is disposed with the cache rather than with the container.

The cost is that the store is not injectable, so tests go through `IServedFileCache`. That is the seam
they should use anyway, so nothing is lost.

## 6c. Backlog raised 2026-09-03 (second batch) - ALL DONE

Four items, each verified against the code **and** against the live NAS before being worked on. Three were
real defects, one was already correct and is now pinned by a test.

| # | Item | Verdict |
| --- | --- | --- |
| 1 | Same response to a TV and to the admin portal | **Fixed** - hiding is unconditional on every listing |
| 1b | A deleted file must leave the database even under an excluded folder | **Already correct** - now covered by a test |
| 2 | A folder with no media under it must not be shown | **Fixed** - at index time and at read time |
| 3 | Every save adds another `.@__thumb` and `@Recycle` | **Fixed** - the binder was appending to a non-empty default |
| 4 | Search files scrolls the whole page, search folders scrolls only its results | **Fixed** - results sit in a `.scroller` |
| 5 | `Thumbnails.SubFolderName` must be required and always skipped by scanning | **Fixed** |

Every one of them was then exercised against a running server on a purpose-built tree, not only against
the test suite - which is how the pruning cascade above was found. The whole set of readings is in the
"Verified by running it" note at the end of this section.

### One library, not two (items 1 and 1b)

**Every call site already passed `excludeHidden: true`** - the claim in section 4's summary that "the admin
UI and `/manage` still show everything" was stale. What was actually leaking was the three methods that had
no such parameter at all: `MediaFileRepository.SearchAsync`, `MediaDirectoryRepository.SearchAsync` and
`GetSourceRootsAsync`. Both admin search pages therefore returned content the browse tree had hidden.

The fix is not another `true` at those three sites. **The `excludeHidden` parameter is gone from both
repository interfaces** and hiding is applied inside the repository, because a flag with one legal value is
a way for the two surfaces to drift apart again. A television and the admin UI are now answered by the same
methods, and there is no argument that can make them differ.

What stays unfiltered, and why each one matters:

- **Lookup by identifier or by path.** A renderer mid-stream is not cut off when its folder is hidden, and a
  hidden file's preview page still opens from a link. `GetByPathAsync` is also how the indexer reads.
- **`GetExistingPathsAsync`.** It decides what to insert. Hiding an indexed row from it makes the next scan
  re-insert that path and violate the unique index.
- **`GetIndexedPageAsync`.** It decides what to **delete** - and this is item 1b. Filtering it would strand
  a hidden folder's rows permanently after the files were deleted from disc. It was already unfiltered, so
  item 1b needed no change; `IndexAsync_WhenAHiddenFolderesFileIsDeleted_StillRemovesItsRow` now pins it,
  because nothing stopped a future change from "tidying" that filter in.

**The exclusion MATCHING rule changed on 2026-09-03, from a customer report**.
An entry is now a folder name, a partial path or a full path as it reads on the server, matched on
**whole path-segment boundaries**, with both separators treated as equivalent. Before, hiding was a raw
substring over the whole path - what the reference does - so an entry of `path1` also hid `path1L` and
`path10`, while scanning compared single segments and carried on importing that folder, and an entry
containing a separator was refused by `DlnaOptionsValidator` outright. So the operator could neither
name one branch precisely nor see that far more was hidden than they had asked for.
**Both halves now share one rule**: `PathExclusion.IsExcluded` in memory, and in SQL a LIKE over
`'/' || replace(FullPath, '\', '/') || '/'` against `%/entry/%`, which is what makes the boundary
alignment expressible in one clause per entry. `PathExclusion.IsHidden` forwards to `IsExcluded`, so the
deliberate scan/read asymmetry the old comments describe is gone. Three predicates carry the SQL form -
one in `MediaFileRepository`, two in `MediaDirectoryRepository` - and they must stay in step with the
matcher; `MediaFileRepositoryTest` asserts the SQL half separately for that reason, since a
segment-aligned rule in C# and a substring in SQL would pass every `PathExclusionTest` and still ship
the bug. `DlnaOptionsDefaults` de-duplicates on a canonical form (separators folded, surrounding ones
trimmed) so the same folder cannot be listed twice through the admin UI, which rewrites the list on
every save.

**One more listing was leaking, found by the 2026-09-03 review and closed the same day (finding 53).**
`GetLanguagesAsync` queried `AudioStreams` / `SubtitleStreams` directly, so a hidden folder's audio and
subtitle languages still populated the search page's filter dropdowns - which both told the operator what
was in there and offered a tick that then matched nothing visible. It now reaches those tables **through
`Files`**, `ExcludeHidden(...)` then `SelectMany` over the navigations, because the predicate is written
against `IQueryable<MediaFileEntity>` and a query rooted at the stream tables could never use it.
**There are now no unfiltered listings left** - only the three deliberate exemptions above.

### Folders with no media, at both ends (item 2)

Live evidence first: the source root's nine children included `/share/Media/.@upload_cache` (0 subfolders,
0 files) and `/share/Media/.streams` (66 subfolders, 0 files). Both were being offered to the television.
The cause is that `LibraryScanner.EnumerateDirectories` walked the volume and yielded **every** folder.

Fixed at **both** ends, deliberately, because neither half covers the other:

**Index time.** `EnumerateDirectories` now derives its set from the files: each folder holding an indexable
file, plus its ancestors up to the source root, which is always yielded. Candidates are matched on the path
alone - no `FileInfo`, so the pass costs no `stat` calls; the size and timestamp reads still happen once, in
`EnumerateFiles`. A new `LibraryIndexer.PruneEmptyDirectoriesAsync` then removes any indexed folder that
set no longer contains. **Because insertion and removal read the same set, the pass is idempotent** - a
folder cannot be pruned on one scan and re-added by the next. Measured on a purpose-built tree: an empty
three-level chain collapsed in one scan (`-1 file(s) and -3 directory(ies) removed`), and the scan after it
reported `-0 and -0`.

**It prunes LEAVES ONLY, repeatedly, and that shape is load-bearing.** The first version removed every
not-discovered folder in one sweep, exempting the ones `ExcludeFolders` hides. It was wrong, and only
**running the server** showed it: excluding `Private` correctly exempted `Films/Private`, then `Films` -
which now led to nothing discovered and was *not* itself excluded - was removed, and the cascade took the
exempt folder and its file with it. The index went from 5 directories and 2 files to 3 and 1. So the
exemption held for one folder and undid itself one level up.

Pruning only folders with nothing indexed under them closes it by construction: the excluded folder is
never removed, so its parent never becomes a leaf, so the exemption actually holds. Each pass collapses one
level, bounded by `MaxPrunePasses` (64) so a cycle in the parent data cannot spin inside a scan.
`IndexAsync_WhenOnlyAnExcludedChildHoldsMedia_KeepsBothItAndItsParent` is the regression guard; note that
the test I wrote *before* finding this passed against the broken code, because it put the excluded folder
directly under the source root, which is always discovered. **A test for an exemption has to put the
exempt thing where its ancestor can also be pruned.**

`ReconcileDirectoriesAsync` keeps only its two original tests - the folder is gone from disc, or
configuration no longer covers it - and is now documented as deliberately not caring about emptiness.

**Read time**, because exclusion is a runtime setting and index-time pruning cannot see it: a directory is
listed only when its subtree holds a **visible** file. That is what covers the reported case - media moved
under an excluded folder leaves its parent an empty container - and it takes effect on the next request
rather than waiting for a rescan.

**The read-time predicate is a path range, not a prefix match, and that was the whole design problem.**
`f.FullPath LIKE d.FullPath || '/%'` cannot use an index: SQLite's LIKE optimisation needs a literal or a
bound parameter, not a value from the outer row, so it would scan all 25,504 file rows once per candidate
folder. Written as `f.FullPath > d.FullPath || '/' AND f.FullPath < d.FullPath || '0'` it is a range, and
`0` is `/` plus one so the range holds exactly the subtree - a sibling named `Films2` sorts above the upper
bound and is excluded, which a lower bound alone would not do. **Both separators are tried** (`\` paired
with `]`), because a stored path carries the separator of whichever host indexed it and reading
`Path.DirectorySeparatorChar` would match nothing at all on a Windows box holding a NAS index, silently.

Verified rather than assumed - `EXPLAIN QUERY PLAN` over the emitted SQL, with the exclusion predicates
present:

```
SCAN d
MULTI-INDEX OR
INDEX 1
SEARCH f USING COVERING INDEX IX_Files_FullPath (FullPath>? AND FullPath<?)
INDEX 2
SEARCH f USING COVERING INDEX IX_Files_FullPath (FullPath>? AND FullPath<?)
```

A covering-index range seek per candidate folder, one per separator.

**Then measured on the real library, because a right plan is not the same as a small constant.** Against
25,504 files in 1,055 directories, over the root browse, all seven top-level folders and fifteen `Films`
subfolders: **not one entry in `logs/slowQuery.log`**, whose threshold is 50 ms. End-to-end request times
over the network were 27-66 ms, the slowest subfolder 50 ms, and the one 320 ms outlier was `Films`
serialising 41 full file DTOs rather than anything the predicate did. The cost is real but it is not on
the order that matters.

### The exclusion list doubled on every save (item 3)

Confirmed live, `GET /manage/configuration`:

```
"excludeFolders": [".@__thumb", "@Recycle", ".@__thumb", "@Recycle", "Personal", "Films/Private"]
```

**`ConfigurationBinder` adds to an existing `IList<string>` instead of replacing it.** `LibraryOptions`
declared `ExcludeFolders = [".@__thumb", "@Recycle"]` as a property initializer, so `config.json`'s two
entries landed on top of the two defaults; the admin UI then saved the four-entry list back, and the next
reload made it six. The "shows `.@__thumb` twice" note under section 8's display defects blamed
`DlnaOptionsDefaults` for this, which was wrong - that method only adds anything when no source folder is
configured.

The initializer is now `[]` and `DlnaOptionsDefaults` seeds the pair **only when configuration names none
of its own**, so an operator who lists their own exclusions gets exactly those and can drop `@Recycle` if
they want to. It de-duplicates case-insensitively either way, which is what heals the file already on the
NAS on its next load. `Apply_AppliedTwice_ChangesNothingTheSecondTime` is the test that matters: binding,
`PostConfigure` and a save through the admin UI form a loop, and any pass that adds something turns that
loop into unbounded growth.

**Watch for this shape anywhere else** - a collection property with a non-empty initializer that is bound
from configuration. `SourceFolders` is already `[]` and is the only other one.

### `Thumbnails.SubFolderName` is required, and always skipped (item 5)

It is now `[Required(AllowEmptyStrings = false)]`, and `DlnaOptionsDefaults` adds it to `ExcludeFolders`
unconditionally - listed or not. The validator rule that **failed startup** when the two settings disagreed
is gone, because there is nothing left for them to disagree about.

Two consequences worth knowing:

- **`Thumbnails.CacheDirectory` is now unreachable.** Blank `SubFolderName` used to select it, for a
  read-only media volume. The setting, its validation and the central-cache branch in
  `MediaProcessingHostedService.BuildThumbnailPath` are all **kept and marked as unreachable in their XML
  docs**, so restoring that path is a one-line change rather than a redesign. Removing them is a decision
  for the maintainer, not a tidy-up.
- The name reaches `ExcludeFolders`, so it is written into `config.json` on the next save and shows on the
  settings page. That is once, de-duplicated, and self-documenting.

### Search files now scrolls like search folders (item 4)

`SearchFolders` renders its results through `FolderList`, which wraps them in `.scroller`
(`max-height: 60vh`); `SearchFiles` rendered a bare `.tiles` grid, so the page itself grew and the `<h1>`
scrolled off the top. The tiles now sit in the same `.scroller`.

Measured in a browser on 61 results, 900 px viewport: the results box is 540 px and scrolls internally
(content 2424 px), and with the filter panel collapsed the **page** overflow is 0 - only the results move.
With the panel expanded 242 px of page scroll remains, because the files page has ten filter fields to the
folders page's two and the panel alone is 444 px of the viewport. The pinned panel keeps the filters on
screen through it. Closing that last 242 px means giving `main` a viewport-height flex column so the
results box takes the space actually left instead of a flat 60vh - that changes the scroll behaviour of
**every** admin page, and section 7's pinned-panel note records that page scroll was the deliberate choice
there, so it is a decision rather than a tidy-up.

### Verified by running it, not only by the suite

Local run on a purpose-built tree - `movies/action/film.mkv`, `Films/Private/hidden.mkv`,
`@Recycle/gone.mkv`, `extras/notes.txt`, `movies/.@__thumb/film.mkv.jpg`, and an empty
`empty/nested/deeper` chain:

| Reading | Result |
| --- | --- |
| First scan | 2 files in **5** directories - `empty/nested/deeper` and `extras` never indexed (would have been 9 before) |
| `excludeFolders` after two runs | 3 entries, no repeats, unchanged between runs |
| Excluding `Private` on the second run | `-0 file(s) and -0 directory(ies) removed`; `Films`, `Films/Private` and `hidden.mkv` all still indexed |
| Root children, same call the TV and the admin UI both make | `['movies']` - `Films` hidden because its only media is hidden |
| Recently added | `['film.mkv']` - `hidden.mkv` filtered out |
| Deleting the only file in the three-level chain | `-1 file(s) and -3 directory(ies) removed`, then `-0 and -0` on the next scan |

**One trap the local run exposed that the NAS does not have.** The read-side exclusion is a plain substring
test, so it is **separator-sensitive**: the entry `Films/Private` matches the stored path
`/share/Media/Films/Private` on the NAS and matches nothing at all on a Windows host, where the same folder
is stored as `...\Films\Private`. It fails silently - the folder simply stays visible. The maintainer's live
configuration is fine because the NAS stores forward slashes. Worth fixing if this ever runs on Windows
for real; the fix is normalising separators on both sides of the comparison, and in SQL that means
`replace()` on the column, which these `instr` predicates already cannot index anyway.

## 6d. ffmpeg is absent on the NAS, and nothing said so (2026-09-03)

> **CLOSED later the same day.** `Thumbnails.DownloadFFmpeg` was turned on, ffmpeg and ffprobe
> downloaded into `publishNAS/ffmpeg/` at 14:08 (~157 MB, 4 seconds), and video thumbnails are being
> generated - one confirmed at 479x269 from an `.mp4`. Everything below describes how the absence was
> diagnosed and made visible, which is still worth reading; it no longer describes the state.
> The residue is a security one, not a capability one: the download switch is still on, and it fetches
> and executes an unverified third-party binary.


**Reported as "in the search-files, I do not see filter for audio/subs languages selections".** The
filters were working exactly as designed; there was nothing to offer. Behind that lay a whole capability
missing from a 25,504-file library, and the only trace of it was one log line from the day before.

The chain, each link confirmed against the live server:

1. `publishNAS/ffmpeg/` is **empty**, and `Thumbnails.DownloadFFmpeg` is `false` - so
   `FFmpegProvisioner` logged, once, at 2026-09-02 23:18:43:
   `ffmpeg is unavailable (not present and downloading is disabled). Indexing, browsing and streaming
   continue; video metadata and video thumbnails will be skipped.`
2. No ffprobe means **no video or audio metadata for anything**. A sampled `.mp4` reads
   `"metadataStamp": null`, `"audioStreams": []`, `"video": null`, `"subtitles": []`, `"duration": null`.
   Its thumbnail is there, adopted from the existing `.@__thumb` image, which is what makes the gap so
   easy to miss - the library *looks* processed.
3. Only images have metadata, because `ImageThumbnailGenerator` uses SkiaSharp and needs no ffmpeg. The
   `Stored metadata for ...` lines in `app20260902.log` are **all** `.jpg` and `.png`.
4. No audio or subtitle streams means `GetLanguagesAsync` returns two empty lists, and `SearchFiles.razor`
   rendered the whole language block only when at least one was non-empty. So the controls vanished.

**Two fixes, and the second is the one that matters.**

- **The empty case now explains itself.** `SearchFiles.razor` always renders a language field; with nothing
  indexed it reads "Nothing to offer yet" and the hint names ffprobe and `Thumbnails.DownloadFFmpeg`. A
  control that disappears is indistinguishable from a feature that was never built - which is precisely how
  this was reported.
- **`IMediaCapabilities` (Core) and a dashboard warning.** `FFmpegProvisioner` now also implements
  `IMediaCapabilities.IsVideoProcessingAvailable`, and the Dashboard raises a bad `Notice` when it is
  `false`. In Core because `DlnaServer.Admin` references only Core and Persistence - the same reason
  `IServedFileCache` and `IApiBlocker` live there.

**It is deliberately three-state, `bool?`, and that is not a technicality.** Availability resolves on
*first use*, so a freshly started server has not asked yet; reporting that as unavailable would put a
false alarm on the dashboard of every restart. Reading the property never triggers resolution either -
otherwise opening a page could start downloading a third-party binary as a side effect of rendering.
Verified all three states by running it: with ffmpeg present, no warning; with it renamed away but before
anything needed it, still no warning (`null`); after forcing a metadata pass with
`/manage/recreateAllFilesInfo`, the warning appears.

**What is still outstanding, and it is the maintainer's call.** Getting the binaries onto the NAS is a deployment
decision, and the reason `DownloadFFmpeg` was turned off in the first place is that it downloads and
executes an unverified binary from a third-party API:

- put `ffmpeg` and `ffprobe` into `publishNAS/ffmpeg/` - QNAP has them in QPKGs, or copy a linux-x64
  static build - and note that `NasBuild.sh` must not wipe that folder on a redeploy; or
- set `Thumbnails.DownloadFFmpeg` to `true` once, knowingly, let it fetch them, and turn it back off.

Either way, **the existing 25,504 files then need their metadata read**: Maintenance -> *Recreate
metadata*, or `/manage/recreateAllFilesInfo`. Expect it to take a long while, one file at a time, and
expect the language lists to stay short even afterwards - a stream contributes a language only if it
carries the tag, and downloaded `.mp4`s frequently do not.

Related, and now visibly the same class of problem: section 8's open question "Metadata extraction logs
nothing on success, at any level. The only evidence ffprobe is working is the absence of a warning."

## 6e. Rebuilding the index from the Maintenance page (2026-09-03)

Two actions, because they answer different problems and only one of them is cheap. Both discard the whole
index and scan again; the index is derived data, so neither touches a byte of media.

| | Rebuild index | Recreate database |
| --- | --- | --- |
| What goes | Every indexed row | The database file itself |
| Mechanism | `DELETE` + `VACUUM` + a scan request | Signal, restart, delete at startup, migrate, scan |
| Restart | No | Yes |
| Page survives | Yes, and reports what it removed | No, it loses its connection |
| Schema | Kept, already migrated | Rebuilt from the migrations |
| Use it when | Any time the index looks wrong | The *file* is the problem - a schema that will not migrate, space a rebuild did not reclaim |

### The file is deleted at startup, not when the button is pressed

This is the whole design, and it is the answer to "do not forget to close connections before deleting the
database". **The safe moment to delete a database file is when nothing holds it open**, and inside a
request handler is the opposite of that: every other scope's `DbContext`, the pooled SQLite connections
(`Pooling=True`, so a connection outlives the context that opened it) and any renderer query in flight
would all be pointing at a file that had just gone - and SQLite would quietly create an empty replacement
with no schema in it.

So `IDatabaseResetSignal` (Core) carries the request instead. `DatabaseResetSignal` is built in
`Program.Main` and handed to `BuildApplication`, exactly like `RestartSignal`, so it outlives the container
it was raised in - **with one difference: the loop does not clear it per iteration.** `DatabaseInitializer`
reads it before its health checks, deletes the file and its `-wal`/`-shm` sidecars, and only then clears
the request - a throw before that point leaves the request standing, so the next start retries rather than
opening the database it was told to discard. New outcome `DatabaseInitializationOutcome.Reset`, distinct
from `Recreated` because nothing was *wrong* with the file: it is deleted rather than kept aside, since an
operator reclaiming space does not want the old copy left behind.

**The sidecars are the part that is easy to miss.** A `-wal` left beside a deleted database is replayed
into the empty file SQLite then creates, so the rows the operator asked to be rid of come back.
`InitializeAsync_WhenAResetIsRequested_RemovesTheWriteAheadSidecars` covers it - and note that writing a
fake `-wal` in that test needs `SqliteConnection.ClearAllPools()` first, or the seed context's pooled
handle blocks the write on Windows.

### `ILibraryScanSignal` - the seam that lets the admin UI start a scan

Scanning lives in the host and the admin project references only Core and Persistence, so this joins
`IRestartSignal` and `IServedFileCache` in Core for the same reason. `LibraryIndexHostedService` now runs
its startup pass and then loops on the signal, so a scan can be asked for without a restart.

Two details that are decisions rather than details:

- **Requests collapse.** `LibraryScanSignal` is a `SemaphoreSlim(0, 1)` and `RequestScan` swallows
  `SemaphoreFullException` - that throw *is* the answer. A pass serialises against every other pass
  through `LibraryIndexer`'s process-wide gate, so queueing one per click would make an impatient operator
  wait through all of them and every pass after the first would find nothing to do. Checking
  `CurrentCount` first and releasing only when it is zero reads tidier and is a race.
- **The click does not await the scan.** A pass over 25,000 files takes minutes and would hold the
  circuit's `DbContext` for the duration. Fire and forget; progress is in the log.

### Two things found by running it

- **`ExecuteDelete` under-reports a cascade.** `DELETE FROM Directories` over a parent and its child
  returned **1**, not 2: SQLite implements a foreign-key cascade as a trigger, and trigger-deleted rows do
  not reach `changes()`. The operator would have been told half the truth about what had just happened, so
  `IndexMaintenance` counts both tables *before* deleting.
- **`VACUUM` is allowed to fail.** It needs the database to itself and this server is still serving, so
  `SQLITE_BUSY` is an expected outcome, never a reason to report the clear as failed - `IndexClearResult`
  carries `SpaceReclaimed` and the page says "the file kept its size because another connection was using
  the database". It also cannot run inside a transaction, which is why it follows the deletes.

### Verified end to end, and one pre-existing rough edge confirmed

Driven in a browser against a running server on a six-file tree. *Rebuild index* reported
`Removed 6 file(s) and 4 folder(s) and reclaimed the space`, the log showed `+6 added` moments later, and
the page stayed connected throughout. *Recreate database* restarted the host and the log read
`Applying migration 'InitialSchema'` ... `Applied 4 pending database migration(s)` then `+6 added` - four
pending migrations is the proof the file was genuinely gone, since a surviving database would have had
none. Each panel's confirm arms independently: arming a rebuild left `Restart server` / `Stop server`
untouched.

**One `[ERR] An error occurred using the connection to database 'main'` appears on shutdown when the
metadata pass is mid-write.** It is **pre-existing and not caused by this work** - confirmed by control
experiment, not by argument: a plain `/manage/restart` with pending processing reproduced it. Harmless
(the file's stamp is simply not updated, so the next pass retries it) but it is an ERR-level line that
looks alarming in a log. Worth a `catch` around the shutdown path in `MediaProcessingHostedService`
sometime.

## 6f. Backlog raised 2026-09-03, closed 2026-09-04 (third batch)

Three items. One was the maintainer's own fix needing verification, two were real gaps.

| # | Item | Verdict |
| --- | --- | --- |
| 1 | Recently added must stay in indexing order, not be re-sorted | **The maintainer's fix is correct and live** - verified on the NAS, then pinned by a test |
| 2 | Some `config.json` settings are not on `/admin/settings` (Database, for example) | **Fixed** - 11 settings added plus a full editor for the file-type map |
| 3 | No way to search for files with no metadata or no preview | **Fixed** - two filters and a status column |

### Recently added: the fix was right, the invariant was unprotected

Verified live rather than by reading: the root listing comes back `CreatedUtc` strictly descending, titles
not alphabetical, `FileCreatedUtc` not monotonic. `GetRecentlyAddedAsync` orders by `CreatedUtc`
descending and `Paginate` preserves order through `GetRange`.

**But the ordering was carried by the order of two statements** - the sort runs while the file list is
still empty, and the recently added files are appended after it. Moving the append above the sort restores
a customer-reported bug with nothing failing to compile. So the composition is now
`ContentDirectoryService.ComposeRoot`, `internal` for the same reason `Paginate` is, and
`ContentDirectoryRootListingTest` pins it under a title sort **and** a date sort. Mutation-checked: the
reintroduced defect fails 2 of its 3 cases.

**A date-sort case is not redundant with a title-sort case**, and the first version of that fixture proved
it - built with the file date ascending along the list, an ascending date sort reproduced the given order
by coincidence and the case could not see the defect. Both dates now descend along the list.

**Deliberate divergence:** for the root listing only, `SortCriteria` orders the folders and is ignored for
the recently added files. M5's table is annotated.

**Still open, not applied:** `Sort` is now only ever called with an empty file list, so its file-sorting
half is unreachable. Dropping it would remove the trap entirely rather than pin it - a change to committed
code that wants the maintainer's say-so, not a tidy-up.

### The settings page had eleven settings missing, and one of them can empty the library

Found by diffing every options class against the page rather than by looking: the whole **`Database`**
section, three server identity strings, `Library.UseFileCreationDateTime`, `Thumbnails.DownloadFFmpeg`,
`Compatibility.AlsoNotifyBroadcastAddress`, and `Library.MediaFileExtensions`.

**The four `FileCacheOptions` absolute expirations are deliberately still absent** - M6 states they are
not deployment knobs, so adding them would contradict a decision rather than close a gap.

**`Library.MediaFileExtensions` got a real editor** (`Shared/ExtensionMapEditor.razor`), with the
conversion and validation in `Configuration/ExtensionMap.cs` - a plain class, because a Razor component
cannot be unit tested in this solution and this is the half that can be got wrong. It refuses an empty
map, a duplicate extension and a line with no type chosen, each naming the line. **An empty map is the
one edit on that page that empties the whole library**: the map is read in exactly two places -
`LibraryIndexer` deciding what counts as media, and `ConnectionManagerService.GetProtocolInfo` advertising
what the server serves - and nothing seeds a default. A misspelt type is now impossible, where before
`Enum.TryParse` failed and the indexer skipped that extension in silence.

**The four `Database` ranges also gained plain-language `ErrorMessage`s.** They carried DataAnnotations'
own wording, so a refused value printed `The field CacheSizeInMegabytes must be between...` on a page
whose rule is that no property name reaches an operator. Those messages had been unreachable from the UI
until the fields went on the page.

### A blank profile and a null profile are the same thing on the wire

Worth stating because it is easy to conclude otherwise from the two `??` operators in the indexer, and
doing so produces a false alarm about changing what televisions receive.

`DlnaProtocolInfo.ResolveProfile` tests `!string.IsNullOrWhiteSpace(...)` before falling back to the
catalog, so a stored `""` and a stored `null` both resolve to the type's main profile and **emit identical
bytes**. The indexer's `configured.ProfileName ?? mime.ToMainProfileName()` does keep `""` as `""` in the
database - but the wire layer then treats it as absent anyway, so nothing downstream can tell.

The one place that uses `??` rather than `IsNullOrWhiteSpace` is `ContentFeaturesForThumbnail`, where a
`""` would emit a bare `DLNA.ORG_PN=`. It is unreachable: all three call sites -
`DidlMapper` and `FileServerController` twice - pass the fixed `ThumbnailProfileName`, never a file's own
profile. Checked, because it is the only path where the inconsistency would show.

### The whole reference MIME table, and profiles you can pick from

The catalog carried **36** of the reference's **138** MIME types, and three of the lists it did carry were
truncated - `.mp4` offered 8 of the reference's 33 profiles. Fine while a profile was a free-text box
nobody filled in; wrong once the editor offers a menu. All of it is now here: **102 types added, 138
total**, generated from `Reference/.../DlnaMime.cs` rather than typed.

**Two things made this dangerous, and both are now pinned by `DlnaMimeCatalogGrowthTest`.**

`MediaFileEntity.Mime` is stored with `HasConversion<int>()`, so **every existing number is in the
database** for 25,504 rows. New members therefore take fresh numbers at the top of their own band and
nothing was renumbered - verified by diffing the enum before and after, not by inspection. The test pins
all 37 original values.

**And a new type can steal an extension from an existing one.** `CreateExtensionIndex` is
first-writer-wins ordered by enum value, and the bands run Video &lt; Audio &lt; Image - so a *new video*
type outranks an *existing audio* one. `.mp3` briefly resolved to `VideoXMpeg` instead of `AudioMpeg3`,
which the existing suite caught. A new entry now never claims an extension that already resolves
somewhere; it keeps the rest of its list. The 16 contested extensions are pinned.

Three of the reference's members were **not** added: `AudioXmswma`, `SubtitleTtmlxml` and
`SubtitleXsubrip` are the same types this project already carries under corrected PascalCase and the same
MIME string. Adding them produced three `CA1708` case-collision warnings, which is how they were spotted.

### `DLNA.ORG_*` fields are computed from named flags now

`FlagsStreaming = "21F00000000000000000000000000000"` said nothing about what was being claimed. The
fields are built from `DlnaOrgFlags`, `DlnaOrgOperation` and `DlnaOrgContentIndex` - one documented bit
per capability, in the reference's own shape - and `DlnaProtocolInfo.Format` renders each in its own
notation: hex for flags, binary for the operation pair, decimal for the content index.

**The wire output is byte-identical**, which the golden tests already prove and
`DlnaProtocolInfoFlagsTest` now states outright: `21F00000...` and `20F00000...`, `01`, `0` and `1`, plus
a case per bit position. A flag added or removed by accident fails there rather than on a television.
`CA1711` objects to a type ending in `Flags`; suppressed in place, because `DLNA.ORG_FLAGS` is the name
of the field and renaming it away from the wire name is the only thing that would make it harder to read.

One thing the change makes visible that a comment had been carrying: **byte-seek is deliberately
under-declared**. `DlnaOrgOperation.ByteSeekSupported` exists, is understood, and is left out because the
televisions in use were validated against `01` - so the omission now reads as a decision rather than a
gap.

### Searching for what still needs work

Two filters, *Details read* and *Preview made*, each any / yes / not yet, plus a status row saying why -
waiting its turn, turned off, or a count of failed attempts.

**"Missing" is the absence of a stamp**, which covers a file never reached and one that failed every
attempt, and excludes a file that can never have a preview: `MarkThumbnailNotApplicableAsync` stamps audio
without producing an image, so reading the thumbnail row instead would hand an operator a whole music
collection as outstanding work.

`ExcludeFolders` needed no work - `SearchAsync` applies hiding before any filter - and a test pins that
for the new filters, because a filter added later could be written against an unfiltered query.

### Verified by running it, and the browser caught what the tests could not

520 tests pass at 0 warnings, and the filters still did nothing: `@bind` discards a `bool?` on a
`<select>` (section 7, "Blazor binding traps"). Live readings on a throwaway instance afterwards:

| Reading | Result |
| --- | --- |
| Settings page | 7 panels, 14 extension rows, 37 type options per row, all 11 new fields present |
| Every extension removed, then Save | refused - "At least one file type is needed..." and **nothing written to disc**, confirmed by re-reading the file |
| A line with no type, then Save | refused, naming `'.foo'` |
| A real save | `.foo` written with a null profile; `Database` and the server identity untouched |
| `Database` lookup cache set to 99999 | refused with "Lookup cache must be between 0 and 4096 MB per connection" - no property name |
| *Details read* = not yet | the two unreadable videos |
| *Details read* = yes | the photo, which SkiaSharp could read without ffmpeg |
| Preview page status rows | "no - 3 attempts failed" |
| Console | no errors, no warnings |

## 6g. Backlog raised 2026-09-06, closed 2026-09-08 (fourth batch)

All five items are implemented, deployed and verified on the NAS. A sixth piece of work - open-ended
file metadata - was asked for during the same session and is described below with them.

### 1. A file over the cache limit was recorded as permanently uncacheable

`IsExcludedFromCache` is written to the database and cleared only when the file's content changes, so a
film that did not fit under `FileCache.MaxFileSizeInMegabytes` stayed on the platter for good - even
after the operator raised the limit. An earlier fix had narrowed the flag to *only* the size case, on the
reasoning that size was "the one permanent reason". That is exactly backwards: the limit is the one
reason an operator can change.

Size now records nothing. `MediaContentResolver` compares `SizeInBytes` against the **live** limit, so
raising it is enough on the very next request, with no rescan and nothing to clear. The flag keeps the
meaning its name implies - set only when reading the file genuinely fails, proven by opening it.

### 2. Moving a file created a second row

Identity is `FullPath` and nothing else, so a move was an insert plus a delete in the same pass, `~ms`
apart, with nothing correlating them. Lost with the old row: the `PublicId` - and therefore the DLNA
ObjectID, the media URL and any renderer bookmark - the extracted metadata, the suppression flags, and
`CreatedUtc`, so a moved file also jumped to the top of *Recently added*. The old preview was orphaned on
disc forever.

Reconciliation now pairs a vanished row against a path **this pass inserted**, matching on `ContentStamp`,
and carries the original row across. The insert-set test is what makes it safe: a stamp is size and mtime,
not a hash, so two byte-identical copies share one - and without it, deleting one copy would "move" the
deleted row onto the survivor and destroy an untouched file's identity. A test pins exactly that.

Named after the watcher's own vocabulary, as the maintainer asked: `MoveOrRenameAsync`, and the log says *moved*
when the folder changed and *renamed* when only the name did.

### 3. Audio cover art was never extracted

Embedded artwork is carried as a single-frame video stream with the `attached_pic` disposition, so an MP3
with a cover reports one video stream and one without reports none - which is what tells them apart, and
why no tag reader is needed. Behind `Thumbnails.GenerateForAudio` (on by default). A file with no cover is
marked not-applicable rather than counted as a failure, decided from the stored metadata so it costs no
probe.

**This shipped inert and had to be fixed twice.** Every audio file already carried
`ThumbnailStamp == ContentStamp`, written by the old "nothing to make" branch, and the new code is gated
on that stamp differing - so not one existing file was ever revisited. The
`RequeueAudioThumbnails` data migration clears it once. Proven on the NAS afterwards: a real 360x360 JPEG
cover, and 354 thumbnails created in one pass.

### 4 and 5. Admin tiles - fallback icon and media-kind badge

`MediaTile` falls back to the existing `Resources/images/icons/file{Audio,Movie,Image}.jpg` - the same
images `DidlMapper` already hands televisions - instead of printing the bare word "audio". Those icons
404ed on the admin port because `AdminOrMediaPortEndpointFilter` keys on the `/admin` prefix, so `GetIcon`
gained a second `/admin/icon/{fileName}` route, exactly as the favicon already does. Each tile also
carries a 20px circular badge with an inline SVG glyph, driven by `Mime.ToMedia()` and never by whether a
preview exists, so a track showing its cover art still reads as music.

### 6. All metadata a file carries about itself

A `MediaFileTags` table (`StreamIndex` / `Name` / `Value`), shown in a collapsed **All metadata** panel on
the file page, gated by `Library.ReadContainerTags`, with purge/rebuild on Maintenance and per-file in
`ProcessingActions`.

- **Audio and video** go through ffprobe (`-show_entries format_tags:stream=index:stream_tags -of json`),
  which the Xabe object model cannot replace - it surfaces only the handful of tags it has properties for.
- **Pictures go through MetadataExtractor**, a new package. ffprobe reports a JPEG as an `image2`
  container holding an `mjpeg` stream and walks straight past the EXIF block, and SkiaSharp exposes only
  dimensions, colour type and EXIF *orientation*. Verified on the NAS: a Nikon photograph returns 107
  tags including make, model, software, date taken and exposure time. Reading a picture spawns no process
  at all.
- **The table is purely additive** - the relationship is declared from the tag entity's side with
  `HasOne<MediaFileEntity>().WithMany()`, so no existing entity or configuration was touched and the
  migration contains only `CreateTable`/`CreateIndex`.
- `RequeueImageMetadata` re-queues pictures that hold no tags, for the same reason as
  `RequeueAudioThumbnails`.

**The lesson worth carrying:** this is three instances in one session of the same trap - *a feature gated
on a stamp or flag that existing rows already carry does nothing until something clears it.* Ship the
backfill migration in the same change; do not rely on the operator knowing which button to press.

---

## 6h. The last of the review documents, closed 2026-09-08

Everything section 7b listed as open, except the one item that needs a database. **Deployed the same
day**, at 12:34 local, and verified live rather than assumed: `/manage/thumbnail` answers with the
`nextAfter` and `mediaFileFullPath` that only the B8 fix produces. The B10 fallback is therefore live on
the real library - see standing decision 16 for what that widens, and note that a scan after the
redeploy had **not** changed the file count (25,595) as of 11:24 UTC.

**Two rules that existed twice each now exist once.** `StoredPath.IsSeparator` is the single definition of
"this character separates two path segments", and the indexer's own copy - built from
`Path.DirectorySeparatorChar`, so on Linux it did not recognise `\` at all - is gone (**B3**).
`FileSystemDate.Resolve` is the single definition of the birth-time plausibility rule, moved out of
`LibraryScanner` into `DlnaServer.Core.Files` because the folder half of the first-fill rule lives in the
host and could not reach a private method in another project.

**Folders are dated like their files now (B4), and nothing else had ever found this.**
`MediaDirectoryCreateDto` carried no date at all, so every row took the one `nowUtc` that
`StampTimestamps` computes per `SaveChanges` - a 500-row batch shared a single timestamp while its files
correctly took filesystem dates, and Browse's date sort over containers therefore degenerated into
insertion order after any bulk import. It now mirrors the file mechanism exactly: an optional
`IndexedUtc` on the DTO, `CreatedUtc = IndexedUtc ?? default` in the repository so the conditional stamp
still fills an ordinary arrival, and `firstFillRoots` threaded into `IndexDirectoriesAsync` - the value
already existed one line above the call and was simply not passed. One `DirectoryInfo` stat per **new**
folder, only on a first fill; `EnumerateDirectories` still yields bare strings and touches no disc.
**Verified by mutation:** forcing `IndexedUtc = null` fails two of the new tests, so they are not passing
vacuously.

**A television is no longer told two different things about the same file (B6).** The `DLNA.ORG_FLAGS`
switch and the `transferMode.dlna.org` switch were keyed off different sets of `DlnaMedia` members and
disagreed for `Subtitle` and `Unknown`: the flags claimed the streaming bit, the header answered
`Interactive`, and a renderer that finds those contradicting refuses to play with no diagnostic. The
fix went the **opposite way from what the review implied** - see standing decision 15 - because
`ContentFeaturesFor` matches the reference byte for byte and the header is the net-new half. Both now
read `DlnaProtocolInfo.IsStreamed`.

**The MIME catalog is a real fallback (B10), which three doc comments had been describing for weeks.**
`LibraryScanner.TryResolveMime` consulted only configuration, so `.webm`, `.flac` and `.ts` were not media
unless an operator had typed them into `config.json`, and nothing said so. Configuration still wins
outright; the fallback admits video, audio and images only, and `ConnectionManager`'s `Source` list
widened to match so the server cannot serve a MIME it never claimed. **This is the one change here with a
large blast radius - 137 extensions become media** - and standing decision 16 carries the count, the
reasoning, the deliberate subtitle exclusion and the short list of extensions that are not media in any
useful sense.

**The B9 reorder had a second half, and only the simplification pass found it.** Moving `File.Exists`
after the cache in `GetFile` left `HeadFile` still checking it first, so a deleted-but-still-cached film
answered **404 to a HEAD probe and 200 to the GET behind it** - and most renderers HEAD before they GET,
so the fix would have stopped playback through the other verb. `HeadFile` now falls back to the cache
too, and returns the payload rather than `PhysicalFile` in that case, because `PhysicalFile` takes its
`Content-Length` from a directory entry the file no longer has. It still never touches the backlog, which
is the cost that action exists to avoid. **The lesson: reordering one verb's guard is not done until the
sibling verb is read.**

**Four smaller ones.** `/manage/thumbnail` echoes a `NextAfter` and is pageable at last (**B8**) - the
blocker was that `ThumbnailDto` carried only the `.@__thumb` image path while the read orders and seeks
on the media path, so it gained a `MediaFileFullPath` and the endpoint pages on that; its keyset predicate
is also spelled the way its two siblings are. `FileServerController` checks `File.Exists` **after** the
cache now (**B9**), matching `/admin/media` and `IServedFileCache.Evict`'s promise that deletion is not a
reason to evict - checking first turned a still-cached, still-streamable film into a 404 on the one port a
television uses. The Settings page validates through `ISettingsPreflight` (**B7**), which applies the
startup defaults to a *copy* and then validates, so the page no longer refuses configurations the server
boots from happily - the copy is what keeps the seeded exclusions out of the file it is about to write.
And both entities' `FullPath` docs said "compared case-insensitively by database collation" where the
configuration says `// Case-SENSITIVE` in as many words (**B12**); the docs were wrong, not the code.

**`GetWithDetailsAsync` splits its query.** Found in the live log rather than by a test - EF warns at
runtime, and the warning was sitting in the NAS log at 10:00:19. Two projected collections mean a file
with 5 audio tracks and 4 subtitles built 20 rows instead of 9, each repeating a `FullPath` declared at
4096 chars. `SaveMetadataAsync` had already split for the same reason.

**The M2 unreadable-folder guard is covered, and this file was wrong to call it untestable.** It said the
test needs a folder that exists and refuses to enumerate, which is not portable between Windows and the
NAS. It does not: `FindUnusableSourceFolders` asks the injected `ISourceFolderChecker`, so a checker
reporting the folder unusable exercises the guard anywhere. The test deletes both indexed files and
asserts neither row goes.

**W6, W10 and the `Ordinal` finding were closed as decisions**, recorded as standing decisions 17, 18 and
19 so they are not raised again. W10's evidence is worth keeping: a full day of live logs over 25,532
files holds **zero** "Slow database command" entries against a registered 50 ms threshold.

**A new finding, from reading the artifact rather than the source.** This file claimed twice that
`System.GC.HeapHardLimitPercent` was set permanently in `runtimeconfig.template.json`. It never was -
see the correction in section 3b. The absence is correct; the document was not.

**Test count 586 → 664**, 0 warnings throughout.

**The preview page says why a file will not play, instead of showing a dead player.** Reported as "why
will this not play" against an AVI, and the answer was that nothing was wrong - the browser has no AVI
demuxer, the server was serving it correctly, and the page had no way to say so (standing decision 20).
`BrowserPlayback` (`DlnaServer.Admin/Playback`) now decides from the **container**, never the MIME,
because Chrome ignores `Content-Type` for media and sniffs the bytes - proved by this server's own
`.mp3 → audio/mp4` workaround playing perfectly. Video and audio use a **deny**-list so an unmeasured
container still gets a player: wrongly hiding one breaks a file that worked, wrongly showing one is only
the behaviour that already shipped. Images use an **allow**-list, the opposite way round, because the web
image formats are a short closed set while the ones a browser refuses are not - and the B10 fallback
above makes TIFF, PICT, PCX, CMU raster and AutoCAD drawings indexable without anyone asking, each of
which would have rendered as a broken image.

Measured in Chrome 152 against the live server, which is what the lists are built from rather than
opinion: `.mp4`, `.mkv`, `.mov`, `.m4v`, `.3gp` and `.flac` play; `.avi`, `.wmv`, `.flv` and `.mpg` fail
with `DEMUXER_ERROR_COULD_NOT_OPEN`. **`.3gp` playing is why the count is 679 and not 688** - an earlier
census had assumed those 9 files were unplayable. So: 666 `.avi`, 9 `.wmv`, 2 `.flv`, 2 `.mpg`.

**Verified by running it, not by reading the markup** (recurring check 2, and check 7 - a rendered
element is not a working one). A local host on spare ports over a folder of three placeholder files:
`.avi` and `.wmv` render the message with the kind icon and no `<video>` element, `.mp4` still renders a
player with no message. Screenshot taken, server stopped, scratch folder and database removed.

**Two duplications left standing, both in committed code, both needing a decision rather than a patch.**
`MediaFileRepository.GetPlayableNeighboursAsync` hand-rolls
`s.Mime.ToMedia() is DlnaMedia.Video or DlnaMedia.Audio or DlnaMedia.Image`, which is character-for-character
the body of the new `DlnaMimeCatalog.IsPresentableMedia` - so a rule introduced as "one definition" already
has a third copy. It is in-memory LINQ after `ToListAsync`, so the extension translates fine there.
And `DlnaOptionsDefaults.Canonicalise` is a second definition of `PathExclusion.Canonicalise`, whose own
remarks argue that both halves now derive from one place; they are equivalent today (trim-then-fold and
fold-then-trim agree on every input either can see), so it is a drift risk rather than a defect - but
`SettingsPreflight` now makes that rule reachable from the Settings page as well as from startup.

## 6i. Third `/review-all --full` pass and its fix pass, 2026-09-08

A whole-tree audit - 355 `.cs` files, 14 agents and 3 skills - then five staged batches of fixes, each
gated on `dotnet build` at 0 warnings and the full suite. **664 tests → 697**, all green, clean rebuild.

**Read this before reading the findings below: the tree did not compile when the pass started, and the
audit never noticed.** `ServedFileCache.cs` used `GCSettings` with no `using System.Runtime;`, added at
09:34 that morning with the per-eviction `GC.Collect` block. Every reviewer had been told not to build,
so twenty of them read the file and none of them found it. The claim of "0 warnings" in this document was
false for most of that day. **A review that never compiles the code cannot report that it compiles**, and
an incremental build hid a second warning later in the same pass - only `Remove-Item obj\Debug` then a
rebuild surfaced it. That is the same class as the `runtimeconfig.json` trap in section 7.

### The two Blockers, and why one mechanism could not fix both

Both live in the configuration-reload path, and between them they could destroy the index.

**A failed or missing re-read blanked every setting.** `FileConfigurationProvider.Load(reload: true)`
replaces `Data` with an empty dictionary **before** it consults `OnLoadException`, and raises its change
token afterwards regardless - so `context.Ignore = true` suppressed the rethrow and nothing else. This
was proved by experiment during the audit, not inferred: rewriting the file as `{ this is not json` made
`configuration["Dlna:Server:Port"]` return null, and deleting the file returned null **with no callback at
all**. With the section blank, `DlnaOptionsDefaults` falls `SourceFolders` back to the application folder,
**validation passes**, the watcher moves onto the publish folder, `logs/` churns, a scan runs, and
`ReconcileDirectoriesAsync` cascade-deletes every indexed directory - `PublicId`s and `CreatedUtc`
included. The log line said the server was "still running on the values it started with", which was false.

Fixed by `LastGoodJsonConfigurationSource`/`LastGoodJsonConfigurationProvider`, which capture `Data`
before `base.Load()` (every framework path assigns a *new* dictionary, so the reference stays valid),
restore it when the read was lost, and raise the token a second time so consumers rebind onto the
restored values rather than the defaults they were just given. Three cases, deliberately distinguished:
unparseable → restore; **missing → restore** (the silent variant, which an ordinary `vim` save reaches
because `backupcopy=auto` renames a temporary over the target); `{}` → **do not** restore, because an
operator emptying the file is asking for defaults. All three are tested.

**An invalid-but-parseable value poisoned every reader for the life of the process.**
`OptionsCache.GetOrAdd` stores a `Lazy<TOptions>` in `ExecutionAndPublication`, which caches the
exception and rethrows the same instance forever. One `"Port": 0` therefore made every `CurrentValue`
read throw - every database connection, every listing, every Browse, every media response, SSDP
announcements - **including the Settings page that would have repaired it**, leaving SSH as the only way
back. `LastGoodDlnaOptionsMonitor` serves the last options that validated instead. Startup is
deliberately unprotected: there is no last good value yet, so `ValidateOnStart` still refuses the boot.

**An options-level decorator alone could not have fixed the first one**, which is worth stating because
it looks like it should: blanked options are *valid* options, so nothing at that layer can tell them from
a deliberate minimal configuration. The provider-level fix is not redundancy.

### Everything else that changed

**Configuration.** `ConfigurationFileGuard` and `SettingsWriter` were **stricter than the parser they
protect** - default `JsonDocumentOptions` reject comments and trailing commas that
`JsonConfigurationFileParser` accepts, so a hand-edited file was condemned, moved to `backup/` and
replaced with defaults. Both now share `DlnaConfigurationJson`, which also ends the two `_writeOptions`
disagreeing about enum encoding (the guard wrote names, the admin UI wrote numbers, into one file).
`Path.GetFullPath` no longer throws out of validation; the minimum-length rule no longer blames the
operator for the `SubFolderName` entry `DlnaOptionsDefaults` injects; the last `Directory.Exists` inside
validation is gone, which `ValidateSourceFolders`' own remark had argued against for the rest of the
class. `SettingsWriter` gained a lock around its read-mutate-write and its first tests.

**The watcher, where three defects made it permanently deaf.** `WatchTargets` recorded the folders that
were *asked for*, not the ones that *attached*, and `Start` skipped a missing folder silently - so the
comparison was request-against-previous-request, always matched, and a source folder absent at startup
stayed unwatched for the life of the process. With `UsePeriodicRescan` shipping off, nothing would ever
have noticed. `Start` now returns what it attached to and the loop retries on an interval. A throwing
`Restart` no longer loops: `watched` is assigned *before* the rebuild. A rename **into** an excluded
folder now publishes the departure - that is what a QNAP delete looks like, and dropping it left the row
listed and unplayable. A successful pass consumes a pending resync instead of paying for a second full
walk. And `ReadWatchTargets` normalises through `LibraryIndexer.NormaliseSourceFolders`, so the watch and
the index finally agree on what a source folder is.

**The settle and coalesce windows moved to a monotonic clock.** They were wall-clock, so an NTP step - which
a NAS without a battery-backed clock takes on every boot - either stalled indexing for the length of the
step or marked everything settled at once and **indexed files mid-copy**, the one thing
`FileSettleSeconds` exists to prevent. This touched three files: the watcher, `FileChangeEvent`, and
`MutableTimeProvider`, which overrode only `GetUtcNow` and would otherwise have stopped being able to
drive the window at all.

`FileWatcherHostedService` had **no test file**. It has one now, driven through `CollectSettled` and
`ScanIfDueAsync` directly - the loop is paced by `Task.Delay` and `MutableTimeProvider` does not override
`CreateTimer`, so it cannot be fast-forwarded. Making those two `internal` follows the precedent
`ResolveIdleDelay` and `FileSystemChangeWatcher.Publish` already set, and avoided adding a package.

**Delivery and persistence.** `ResolveMaximumFileSizeInBytes` is clamped to `int.MaxValue`, which makes
the `(int)info.Length` cast provably safe and `ResolveBucketSize`'s comment true - and an existing test's
own expected value proved the overflow was reachable, resolving to **8,507,281,408 bytes** on a
development machine. `ObjectDisposedException` joined the read's catch filter, closing the shutdown race
the `_isDisposed` remark already claimed was caught, and `TryGet` honours `_isDisposed` as that remark
also claimed. A `DatabaseReadyMiddleware` answers 503 + `Retry-After` while migrations run, instead of
Kestrel serving bare 500s. `ResolveScopeAsync` uses the half-open range this same file already uses in
`AnyUnderPathAsync`. `FileCache.razor` inherits `AdminPageBase` and gates its `DbContext` work, so it
stops being the one admin page that can tear the Blazor circuit.

**UPnP.** The video-thumbnail ffprobe runs under the ffmpeg timeout - `FromSnippet.Snapshot` takes no
token and probed internally anyway, so building the conversion by hand costs the same one probe and makes
it cancellable. The audio path's leftover-`.frame.png` pre-delete now applies to video too. A PNG is no
longer advertised as `JPEG_TN`. DIDL serialization happens when the document is assigned rather than in a
property getter during the body write. `SecurityElement.Escape` strips illegal XML control characters, and
`description.xml` ends in a fixed `"\n"` rather than `Environment.NewLine`. `ObjectID` echoes the parsed
GUID, because `Guid.TryParse` trims `\v` and `\f` - whitespace to it, illegal in XML - and the raw string
went into `parentID`.

**Security.** `RejectRemoteManagementEndpointFilter` refuses `/manage` from a non-private remote address.
See standing decision 22 for why this was reachable at all.

**Tests added beyond the two Majors:** a reflection test that every `DlnaOptions` section is actually
validated (`Database` and `Compatibility` were both missing once, which took the library offline for
every renderer), one pinning `AdminSurfaceMiddleware`'s media-only list against the `ControlPath`
constants it now uses instead of re-typed literals, three layering rules `CLAUDE.md` states that
nothing enforced, and `ContractImmutabilityTest` extended to arrays, dictionaries and sets.

### Migrations squashed to one

`Migrations/` was replaced with a single `20260908162737_InitialSchema`, on an explicit decision that this
is pre-customer. It made the unused-index work free: `EntityBaseConfiguration`'s `CreatedUtc` index is
opt-in now, so **`IX_Files_CreatedUtc` is the only one that exists** and the other eight are never
created rather than created and dropped. The two `Requeue*` data migrations went with it - there is
nothing to re-queue in a database built from scratch. The covering indexes survive because they were
always declared in the entity configurations; **W9's two `Language` indexes survive too**, because W9 is
still open and nothing is dropped on speculation.

**The cost, and it is not optional: the live NAS database will be discarded and the library rescanned.**
Its `__EFMigrationsHistory` does not contain the new migration, so `MigrateAsync` fails against existing
tables and the documented corruption path moves the file aside and rebuilds it empty. Every `PublicId` is
regenerated, so a renderer holding a cached listing gets 404s until it re-browses. Thumbnails are adopted
rather than rebuilt, so that part is cheap; ffprobe metadata and tags are not.

### Deployed and verified live, 2026-09-08 ~17:43 UTC

The maintainer deployed 6i to the NAS (`192.168.1.100`, media 26852, admin 26853) and it came up. Checked over
HTTP while the metadata and thumbnail pass was still running, so every memory figure here is a **loaded**
reading and none of it closes the quiet-reading item.

**Verified working:**

- **The server starts.** Both Blockers touched startup; `/health` and `/admin/health` both answer 200.
- **`/manage/configuration` reads the real file** - `sourceFolders: ["/share/Media"]`, **not** the publish
  folder. That is the single most useful signal available: had the last-good provider misfired on a real
  start, the source-folder fallback is exactly what would have shown up here.
- `excludeFolders` is exactly `[".@__thumb", "@Recycle"]` - two entries, so the `ConfigurationBinder`
  list-doubling fix is still holding after a fresh first fill.
- **The port split survives the `AdminSurfaceMiddleware` change to `UpnpServices.ControlPath`.**
  `/manage/database` answers 200 on 26852 and 404 on 26853; `/admin` answers 200 on 26853 and 404 on
  26852.
- **`RejectRemoteManagementEndpointFilter` admits a private address** - the LAN check reached `/manage`
  normally. The refusal half is still unproven; it needs a request from a non-private source.
- **The migration squash worked.** The database rebuilt and re-indexed to **25,596 files / 1,069
  directories**, and thumbnails are being written with `hasStoredContent: true`.
- **The wire is intact after batch 4.** A live SOAP Browse returns 200 with the envelope's
  `encodingStyle` present, `parentID="0"` on root children, and `DLNA.ORG_OP=01` - which is the value
  standing decision 25 predicts and is the concrete proof that the rename that decision refuses would
  have been wrong.
- **An LG television lists and plays films, photos and music.** Photos matter most here: that is the arm
  where `ResolveThumbnail` now advertises the image's real MIME instead of asserting `JPEG_TN` over it.
- Byte cache live at the operator's 5120/512 (decisions 11 and 14), so the new `int.MaxValue` clamp is
  not binding on this deployment and changes nothing here.

**Loaded memory readings**, for the trend only: 295.4 MB working set at 248 s uptime, 309.6 MB at 384 s;
managed heap 20.3 → 53.0 MB; gen2 23 → 29. Do not compare these to the 177.7 MB figure in section 3.

**`isServerGc: false` and `isConcurrentGc: false` are both correct and neither is a finding.** Workstation
GC is set deliberately in `DlnaServer.Host.csproj`, and `GCMemoryInfo.Concurrent` describes the *last
collection* rather than the configured setting - `ManageController` already documents that a 2026-09-03
review misread it. The generated artifact says `System.GC.Concurrent: true`, which is the value that
counts.

### Checked and NOT a defect: `FileCreatedUtc` holding the scan instant is what `UseFileCreationDateTime: false` means

Raised during the live check on 2026-09-08 and resolved the same session. **Recorded because the
evidence looks alarming and someone will find it again.**

What was seen, from `/manage/file/...` with the process started at 17:43:19 - and two files in one
Browse differing only in the seventh decimal, which is `DateTime.UtcNow`, not a filesystem value:

```
fileCreatedUtc    2026-09-08T17:43:30.9102193Z   <- the scan instant
fileModifiedUtc   2026-09-08T16:13:23.4108896Z
createdUtc        2026-09-08T16:13:23.4108896Z   <- the filesystem date, via first-fill dating
```

**That is the configured behaviour.** `LibraryScanner.TryDescribe` sets
`CreatedUtc = options.UseFileCreationDateTime ? fileSystemCreatedUtc : DateTime.UtcNow`, and
`LibraryIndexer` maps `ScannedFile.CreatedUtc` onto `MediaFileCreateDto.FileCreatedUtc`. The live
`config.json` has `useFileCreationDateTime: false`, so the scan instant is the correct value.
`LibraryOptions` says as much where the setting is declared.

The reason the default is off is in `TryDescribe`'s own comment: on a filesystem that records no birth
time - common on Linux, and true of this NAS - turning it **on** pins every file to 1970 in the one
field Browse's date sort uses. So the scan instant is the deliberate lesser evil, and a `dc:date` of
"when the library was indexed" is a consequence of that choice rather than a bug.

**Both fields were behaving correctly**, which is the part worth keeping: `createdUtc` took the
filesystem date through the first-fill rule (so *Recently added* survived the rebuild, which is exactly
what that rule exists for), and `fileModifiedUtc` matched `contentStamp`'s ticks.

If a renderer's date column is ever the complaint, the lever is `Library.UseFileCreationDateTime` - and
the 1970 trap above is what to expect on this hardware. **It is not a code defect and there is nothing
to fix.**

### Not applied, and why - reporting one of these as an oversight is wrong

- **UPnP error 701 for an unknown `ObjectID`.** There is no SOAP-fault mechanism in this codebase, so
  adding one is new wire behaviour on the hottest path, against renderers that were validated against the
  reference's behaviour. Not shippable without a television to test it.
- **The SSDP listener resolving identity from the local address.** `UdpReceiveResult` carries no local
  address and `UpnpDeviceIdentity` carries no subnet mask, so a real fix needs
  `SocketOptionName.PacketInformation` or one listener per interface - it reworks discovery. Inert on a
  single-NIC box. The limitation is now commented at the call site so it is not misread as working.
- **The `LibraryScanner` exclusion-before-recurse rewrite.** `EnumerateFiles` with recursion cannot skip a
  subtree, so the fix is a hand-rolled walk of the most performance-sensitive enumeration here - on a
  claim ("roughly double the filesystem calls") that is arithmetic rather than measured. Standing
  decision 19's own standard applies.
- **Making `GenerateFor*` re-enable retroactive.** Not stamping the disabled kinds would leave them
  permanently pending, so the queue never drains and `SettleAsync` never fires - worse than the bug. The
  remedy already exists as *Recreate thumbnails* on Maintenance, and the Settings page now says so.

## 6j. Browse warmed previews from the wrong place, 2026-09-09

Browse queues a folder's previews into the byte cache as it replies (`ContentDirectoryService.WarmPreviews`
-> `MediaCacheBacklog` -> `MediaCacheFillHostedService`). The drain reached the cache only through
`IServedFileCache.LoadAsync`, **which reads the filesystem and nothing else** - while the serve path,
`FileServerController.GetThumbnail`, prefers the copy the database holds and only falls back to the image
beside the media. With `Thumbnails.StoreInDatabase` defaulting to **true**, the database branch is the
normal one, so the prefetch was waking the platter for bytes already in SQLite. That is the exact opposite
of the acoustic goal the prefetch exists for, and it was invisible: both paths fill the same cache entry
under the same key, so the only symptom was disc activity nobody was measuring.

Not a false positive against section 7b - warming from disc only was never a standing decision, and the
`WarmPreviews` remark that argues for a *derived* path is about keeping Browse free of queries, which it
still is.

**The fix, in three parts.**

- `MediaCacheFillHostedService.LoadAsync` is new and owns the source decision: anything that is not a
  preview goes straight to the filesystem as before, and a preview goes cache -> database -> disc, which is
  `GetThumbnail`'s order. The lookup is `IMediaFileRepository.GetThumbnailContentAsync`, already existing,
  and `PublicId` carries a unique index on every entity (`EntityBaseConfiguration`), so it is a seek.
- `MediaCacheRequest.PublicId` now means the **thumbnail** row for a `Thumbnail` request and the media file
  for a `Media` one, and `WarmPreviews` passes `ThumbnailPublicId` accordingly. This is the load-bearing
  half and it fails **silently** when wrong - the media file's identifier matches no thumbnail row, the
  lookup returns nothing, and the warm quietly falls back to disc with no error anywhere. Covered by
  `ContentDirectoryPreviewWarmingTest`.
- `LogFilled` gained a `{Source}` field carrying `cache` / `database` / `disc`, mirroring
  `FileServerController`'s own constants, because otherwise there is no way to see from the outside which
  branch ran.

`WarmPreviews` became `internal static` taking `(files, options, backlog)` so it can be tested directly -
the shape `ContentDirectoryService.Paginate` already uses in the same class, for the same reason.

**Verified**: 702 tests at 0 warnings, and the new coverage was mutation-checked - disabling the database
branch fails exactly the one test that asserts it, while the disc-fallback and media-file tests stay green.

**Still duplicated, deliberately not collapsed.** `GetThumbnail` and this drain now both encode
"cache -> database -> disc". The shared piece is only the ordering; the controller must additionally build
an `IActionResult`, log a source, and hand a missing file to `PhysicalFile`. `IMediaContentResolver` is the
precedent for extracting it - it exists precisely so `/fileserver` and `/admin/media` cannot drift - and a
`ThumbnailContentResolver` shaped the same way would be the honest end state. Left as a suggestion rather
than applied, because it reshapes a committed controller on the hot path for a three-line ordering rule.

### The Recently-served page said "from disc" for reads that came from the database

The same day, and the reason the fix above was hard to see from the outside. `/admin/cache` showed a tile
labelled *From memory / from disc* carrying `Hits / Misses` straight off `MemoryCache.GetCurrentStatistics()`
- and a preview taken from SQLite still **misses** the memory cache on its way past, so it was counted as a
disc read. Every one of the three paths that prefer the database copy (`FileServerController`,
`AdminMediaController`, and now the Browse prefetch) was reported as touching the platter.

`ServedFileCacheReport.DatabaseHits` is the new counter, and the tile is now
*Memory / disc / database* = `Hits / (Misses - DatabaseHits) / DatabaseHits`. `/manage/filecache` carries
the raw field alongside `Misses` rather than the subtraction, because that endpoint reports what was
counted.

**Counted inside `IServedFileCache.Store`, not at the call sites.** Every production caller of the public
method is handing over bytes it read out of the database; the cache's own disc reads go to a new private
`StoreCore` and are not counted. So a fourth such site is counted without having to remember to, which
matters given `AdminMediaController`'s own comment already records that its ladder and
`FileServerController`'s had drifted once.

**The disc figure is an upper bound, deliberately.** A serve that finds neither memory nor the database
probes the cache twice on its way to disc - once directly, once inside `LoadAsync` - so one such read
registers two misses. Making it exact needs a cache-probe-skipping overload on a committed public
interface; the caveat is documented on the property instead.

**Verified by running it, and the browser caught what the suite could not.** Three generated PNGs, a real
SOAP Browse, then `/admin/cache`: `0 / 0 / 3` - all three previews warmed from the database, no disc reads
- and a following thumbnail request over the media port moved memory to 1 while disc and database stayed
put, which is the whole point of the prefetch. The first attempt labelled the tile
*Served from memory / disc / database*, which wrapped onto two lines and dropped *Reading now* onto a row
of its own; the label is short for that reason and there is a comment saying so.

### The dashboard rate counted a database read against itself

`Dashboard.razor`'s *Served from memory* tile was `Hits / (Hits + Misses)`, and a preview taken from SQLite
lands in `Misses` - so the one figure on the dashboard that exists for an **acoustic** reason was counting
a read that never touched a drive as though it had. The tile is now **Served without the disc** =
`(Hits + DatabaseHits) / (Hits + Misses)`. The denominator is unchanged on purpose: the database reads are
already inside `Misses`, so adding them there too would count each one twice.

Measured live on the three-file library: after one Browse the rate reads **50%** where the old formula said
0%, and after serving a warmed preview **70%** against the old 40%.

### Audit - nothing reads a preview off the disc before the database

Asked for after the fix above, and the answer is clean. Every path that turns a thumbnail into bytes goes
cache -> database -> disc:

| Path | Order | Note |
| --- | --- | --- |
| `FileServerController.GetThumbnail` | cache -> database -> disc | the renderer's path |
| `AdminMediaController` thumbnail | cache -> database -> disc | its own comment already records that this ladder and the one above had drifted once |
| `MediaCacheFillHostedService` | cache -> database -> disc | fixed above |
| `ManageController.GetThumbnailDataAsync` | database only | deliberate - it exists to inspect the **stored** blob, and 404s when there is none |
| `ImageThumbnailGenerator.Describe` / `Generate` | disc only | generation and adoption, where the disc is the only source there is |

The remaining `PhysicalFile(thumbnail.FilePath, ...)` calls are the last-resort fallbacks, correctly
positioned after both. `ImageThumbnailGenerator` already materialises the encoded bytes once and uses them
for both destinations, so the write-then-read-back is gone too.

One asymmetry is real but harmless and left alone: the two controllers test `HasStoredContent` before
querying, the drain queries unconditionally. That is the `StoreInDatabase`-off cost noted below.

**Not addressed**: with `StoreInDatabase` off, every warm now costs one query that returns null before
falling back to disc. Gating on the option was rejected - rows written while it was on would then never be
found - and the service does not inject `IOptionsMonitor<DlnaOptions>` today. A unique-index seek per
preview on a background thread is not worth the guard.

## 6k. Two operator asks, 2026-09-10

**`FileCache.WarmPreviewsOnBrowse` turns the prefetch of section 6j off.** On by default, so nothing
changes for a deployment that does not set it. Deliberately separate from `FileCache.Enabled`: that one
decides whether anything is held in memory at all, while this one decides only whether the cache is filled
*ahead* of the request - which is the half that spends disc reads on previews a renderer may never draw,
since a television paging straight through a folder pays for every image in it. The guard sits at the top
of `WarmPreviews` rather than at the call site, so the switch is covered by the same direct test the rest
of that method is. `MediaCacheFillHostedService` still checks `IServedFileCache.IsEnabled` itself, so the
cache-off case was already handled and is untouched.

**Both search pages shut their filter panel when a search runs.** The panel is tall - the file search
carries fourteen controls - and it was costing the results below it that height on every search.
`CollapsiblePanel.Collapse()` is new and renders itself, because the caller is a parent event handler and
a parent re-render does not reach a child whose parameters have not changed; the fold is internal state,
by that component's own design. `SearchPanel` forwards it, and each page calls it from `RunAsync` rather
than from the Search button, because Enter in a filter box runs the same search without going through the
button - `RunAsync` is the one entry point both paths share, which is what its existing re-entrancy
comment already says. Placed after the `try`/`finally` so the re-entrancy guard turning a call away leaves
the filters where the operator had them. Reset deliberately does **not** reopen the panel; the Footer keeps
Search and Reset reachable while it is shut, and the heading carries the filter summary.
**Reversed 2026-09-12 on the operator's ask - see section 6m.** Reset now reopens it.

Verified by running the server, not only by the tests: the button and the Enter key both collapse on both
pages, the summary reads back the live filter, the new checkbox renders under *Recently served files*,
and saving it wrote `"WarmPreviewsOnBrowse": false` into `config.json` and read back off through
`IOptionsMonitor` with no restart and no validation fallback.

**The admin port's root redirects to `/admin`.** It answered **404**, because confinement keys on the path
as well as the port: `AdminOrMediaPortEndpointFilter` sends anything not under `/admin` to the media port,
and `/` is mapped there to `description.xml` - some renderers fetch the root instead of the LOCATION that
SSDP advertises. So the one URL an operator actually types was refused on the one port whose only purpose
is the admin UI, and behind Caddy's password prompt that reads as a broken deployment rather than a wrong
URL. `AdminSurfaceMiddleware` does it, because it already knows the admin port and runs *before* routing -
a `MapGet("/")` would have collided with `MediaController`'s existing `[HttpGet("/")]` at request time.
302 rather than 301: a browser keeps a permanent redirect until its cache is cleared, so it could not be
taken back. The media port's root is untouched.

Verified against the running server rather than inferred, since the last two guards to ship here compiled
cleanly and did nothing: `26853/` answers `302 Location: /admin` and follows to the Dashboard in a real
browser; `26852/` still answers 200 `text/xml` with the description; `/admin` and `/_blazor/negotiate`
still 404 on the media port; `/manage/database` still 200 on the media port and 404 on the admin port.

## 6l. Temporarily hidden folders, and a runtime-only settings group, 2026-09-10

`Library.ExcludeFolders` does two jobs at once - it stops the scanner descending into a folder **and**
hides what is already indexed under it. That is right for a recycle bin, and wrong for content an operator
wants kept current but normally out of sight: an excluded folder is never enumerated, so its files get no
metadata, no thumbnails, and no notice when they change.

**`Library.TemporarilyHiddenFolders`** is the other half. Same entry form, same segment-boundary rule, same
`PathExclusion` / `HiddenPathQuery` implementation - but **indexed normally**. It is absent from every
listing, and refused by delivery; the scanner, the watcher and the processing queue never see it.

**Three sets, and the table is the design.** `ITemporaryFolderVisibility` (`Core/Diagnostics`, implemented
in `Host/Diagnostics`, modelled on `IApiBlocker`) composes them once so the two lists cannot drift the way
the three hand-synced exclusion copies did before M1:

| Consumer | Set | Why |
| --- | --- | --- |
| The 8 file + 5 directory listing methods, and `ExcludeWithoutVisibleMedia` | `HiddenFromListings` = excluded + temporarily hidden | One library, whether a television or the admin UI is asking |
| `GetByPublicIdAsync` (files and directories), `GetWithDetailsAsync`, `GetThumbnailByPublicIdAsync` | `HiddenFromDelivery` = temporarily hidden only | **The deliberate departure.** Excluded folders stay exempt so a renderer mid-stream is not cut off; here the exemption would defeat the setting, since a television keeps the identifiers it saw in an earlier listing |
| `GetPendingProcessingAsync` | `ExcludeFolders` only | The one place they differ the *other* way - these files must still get metadata and thumbnails, or revealing shows a wall of blank tiles |
| `LibraryScanRequest`, `FileWatcherHostedService`, `PruneEmptyDirectoriesAsync` | `ExcludeFolders` only | The whole point: scanned and watched normally. Nothing changed here |
| `GetByPathAsync`, `GetExistingPathsAsync`, `GetIndexedPageAsync`, every write | nothing | Unchanged. `GetByPathAsync` is the indexer's, so it cannot join the delivery row above - hiding it re-inserts the file against the unique index |

`HiddenPathQuery` gained a third arm, `ExcludeHiddenThumbnails`, keyed off the media file's path rather than
the preview's own - the preview lives in a sub-folder that is itself excluded from scanning, so matching on
`ThumbnailEntity.FilePath` would test the wrong path against the wrong rule.

**The reveal window is not in `DlnaOptions`, and that is structural rather than tidiness.** `SettingsWriter`
serialises the whole options graph with `JsonIgnoreCondition.Never`, so any property reachable from
`DlnaOptions` is written to `config.json` on every save - there is no per-property opt-out. A setting that
must never be persisted therefore has to live outside the tree entirely, which is what `IApiBlocker`,
`IRestartSignal` and the other runtime signals already do. Absolute UTC expiry cleared lazily on read, no
timer, `TimeProvider` for the clock.

**It reads the options monitor on every access rather than caching off the change token.** The first
implementation cached and recomputed in `IOptionsMonitor.OnChange` - which is wrong here, and the existing
suite caught it. `LastGoodDlnaOptionsMonitor` serves the last options that *validated* while its `OnChange`
forwards whatever was last **bound**, so a cache built on the notification would hide by rules an invalid
`config.json` had introduced and that nothing else in the server agrees with - the same failure class as
the section 7 configuration-reload Blockers. Reading through costs nothing on an ordinary library: with no
temporarily hidden folders the answer is the `ExcludeFolders` instance itself, pinned by a `BeSameAs` test.

**A new page, `/admin/settings/temporary`**, holds the minutes field and *Show now* / *Hide now*. It is a
navigation **sub-item under Settings** - `<li class="sub">` in `NavMenu`, the same shape the two search
pages use under Library - rather than a panel on the Settings page, so that everything reachable from
Settings is written by its Save button and everything on this page is not. `Settings`' own `NavLink` gained
`Match="NavLinkMatch.All"` for the same reason Library's has it: without it the parent stays highlighted on
the child page. It is the home for anything similar later - note that Maintenance's "Television traffic"
block is the same class of setting and is the obvious candidate to move here. (Done 2026-11-10 - section 6zb.)

**Verified against the running server**, on a three-file library with `Private` temporarily hidden:
`/manage/database` counted all 3 files including the hidden one; a SOAP `Browse` of the root returned
`dlna-media, open2, open1` and, after *Show now*, `dlna-media, secret1, open2, open1`; direct delivery
answered 404 on both `/FileServer/file/{id}` and `/admin/media/{id}` while hidden, 200 while shown, and 404
again once the window lapsed at the time the panel had displayed; and Save round-tripped
`"TemporarilyHiddenFolders": ["Private"]` into `config.json` with no trace of the window anywhere in the file.
`LibraryIndexerTest` covers the part that cannot be seen from a listing - a file added to a hidden folder is
indexed and one deleted from it is reconciled away, while the folder stays absent from every listing.

**Open, and stated rather than fixed:** `SystemUpdateID` and every container `UpdateID` are hardcoded to
`1`, so a television sitting on a folder listing is never told the library changed and will not notice a
reveal or an expiry until it browses again. And a stream in progress stops when the window lapses, which
follows directly from blocking delivery. Hiding remains a listing-and-delivery control, not an access
control: anything with filesystem access to the machine still sees the files.

## 6m. Five operator asks, 2026-09-12

All five are admin-UI only. Nothing on the renderer path changed - no DIDL-Lite, no SSDP, no delivery, no
schema - so this batch cannot regress a television.

### A photograph opens larger, and "larger" depends on the screen

**Desktop: an overlay.** Clicking the picture on the preview page opens a fixed, full-screen viewer with the
photograph **at the width of the screen**, a toolbar carrying zoom out / level / zoom in / *Fit to screen* /
*Close*, and the stage scrolling when the picture is larger than it. Escape closes.

**Phone: `/admin/photo/{fileId}`** (and `/admin/photo/{directoryId}/{fileId}`), a page holding the picture, a
*Back to the file* link and nothing else. A toolbar costs height a phone has none of, and the browser's own
pinch-zoom does the job better than anything that could be built here.

**Which of the two a click reaches is decided by CSS, not by the server, and that is the load-bearing part.**
The markup is one `<img>` inside an `<a href="/admin/photo/...">`, with a transparent `<button>` absolutely
positioned over it. On a desktop the button covers the picture and takes the click; at `max-width: 760px` the
button is `display: none` and the click lands on the link underneath. The alternative - rendering a link and
a button and hiding one - **fetches the photograph twice**, because a browser still loads an `<img>` inside a
`display: none` subtree. One element, one request, no user-agent sniffing, no JavaScript.

The wrapper is `width: fit-content; margin-inline: auto` so the button matches the *picture's* box rather
than the panel's - a landscape photograph in a tall panel would otherwise be clickable well outside itself.

**Fitted and zoomed are two mutually exclusive MODES, and the viewer opens fitted.** Fitted is `max-width`
alone: the picture at its own size, brought down only if it is wider than the stage. Any change of level
leaves that mode for `zoom` alone - a percentage of the file's own pixels with nothing capping the width, so
the stage scrolls and the panning is the browser's. *Fit to screen* is what returns, and levels are steps of
25 between 25 and 400.

**One custom property, and a class picks which of the two spends it:**

```css
.lightboxstage img { display: block; height: auto; margin-inline: auto; }
.lightboxstage img.fitted       { max-width: var(--zoom, 100%); }
.lightboxstage img:not(.fitted) { zoom: var(--zoom, 100%); }
```

The page passes `style="--zoom:N%"` plus the class and spends no arithmetic of its own. **This is what makes
the viewer possible with no JavaScript** (section 7, "no JS interop"): the fit is expressed in CSS rather
than measured, so the browser resolves the screen's width and the page never learns it. `zoom` and not
`transform: scale()`, which leaves the layout box behind and would cost the stage its scrollbars and the
arrow-key panning that comes with them.

**The fitted state is a MODE, not a level**, and the toolbar says so rather than showing a number. The level
readout reads **`Fitting`** while fitted and `N%` otherwise, and the `Fit to screen` button is **not rendered
at all** while fitted rather than rendered disabled - it is the one control with nothing to do in that state.
Both were asked for on 2026-09-14, and the readout carries `min-width: 7ch` so the zoom buttons do not
shuffle as the text swaps between the word and a level (measured: the `+` button sits at the same x in every
state).

A number would be a lie there, which is the point: levels are percentages of the file's own size, and fitted
is that size *capped to the stage*, so a picture wider than the screen is not at 100% of anything the operator
can see. **Fitted is decided by the mode, never by measuring** - the maintainer chose this explicitly over "the photo
currently fits inside the stage", which would have needed JavaScript to measure and would have flipped the
label back to `Fitting` on a big picture zoomed far enough out. So `25%` stays `25%` even when the result
happens to fit, and `Fit to screen` is gated on `_viewerFitted` and never on `_zoomPercent == 100`: zooming
back out to 100% is the file's own size uncapped, a different rendering from fitted whenever the picture is
wider than the stage, so the button must still be there.

**Setting both properties at once was a defect, corrected 2026-09-14.** The 2026-09-12 version was
`zoom: var(--zoom); max-width: var(--zoom);` on one element, on the reasoning that `max-width`'s percentage
resolves against the containing block *divided by* the zoom and so always works out to the stage's width -
making every level a percentage of `min(natural, stage)`. The arithmetic is real and the rendered *width* is
right at every level, which is exactly what the verification measured; what it never looked at was the
*shape*. The cap moves with the level, so a picture growing past the stage is squashed rather than panned.
The maintainer reported it as "incorrect showing a scale". The lesson is recorded in the personal log: measuring the
one number a hypothesis is about is not verifying the rendering.

Verified 2026-09-14 twice. First against the CSS alone on a 600-pixel stage with a 2,000x1,000 and a 320x160
picture: fitted renders 600 (capped, `zoom` unset) and 320 (true size, not blown up), neither scrolling; at
125% `max-width` is `none`, the big one renders 2,500 and the stage scrolls; zoomed back to 100% the big one
renders 2,000, still scrolling, which is the case that proves the button must follow the mode.

Then against a running instance on 27852/27853 over a scratch library of five generated photographs
(4000x3000, 2400x900, 900x2400, 320x240, 120x90), each carrying a drawn square grid so a distortion is
visible rather than inferred - **the check the 2026-09-12 pass skipped**. At 1440px the 4000x3000 opens
`Fitting` at 1,425 with square cells and no `Fit to screen` button; `+` gives `125%`, the button, 5,000
rendered pixels, both scrollbars and an aspect ratio of 1.3333 against the file's 1.3333; `-` walks 75% then
50%; `Fit to screen` returns to `Fitting` at 1,425. Fitted widths across the library: 1,425 / 1,425 / 900 /
320 / 120, so every picture narrower than the stage is at its true size and neither of the small ones is
enlarged.

**Three things this got wrong first, each found by running it rather than by the suite:**

- **The page behind scrolled.** The overlay is `position: fixed`, so a wheel over a picture that does not
  overflow scrolled the document underneath, and closing landed the operator somewhere they never chose.
  `html:has(.lightbox) { overflow: hidden; }` is the fix - `:has` is what reaches *upward* from the overlay
  to the root scroller, and the folder list already depends on it.
- **Escape stopped working after any toolbar click.** The handler was on the stage, which is what takes the
  focus when the overlay opens; clicking a toolbar button moved the focus out of that element. It is on the
  overlay root now, and `keydown` bubbles, so it catches the key whatever is focused inside.
- **Closing dumped the keyboard at the top of the page.** Focus now moves into the stage on open - which is
  also what makes the arrow keys pan a zoomed picture, with no handler of our own - and back onto the
  picture on close. One flag per direction, cleared in `OnAfterRenderAsync`, so a later render cannot steal
  the focus back from wherever the operator put it.

### `ProcessingActions` starts shut, on both pages that host it

Six buttons that throw stored work away are not what either page is for - the preview page is for looking at
the file, the library page for walking the tree - and open by default they sat between the operator and
that. It is a `CollapsiblePanel` now with no parameter: both call sites want the same thing, and a
destructive-action panel folded by default is the right default for any third.

On the preview page it also moved **above** `MediaFileFacts`, which the ask named explicitly. Shut, it is one
line, so it names what the page can do to this file without costing the facts underneath it any height.

### Reset reopens the filter panel

This **reverses** the 2026-09-10 decision recorded in section 6k. The reasoning there was that the Footer
keeps Search and Reset reachable and the heading carries the summary - true, but it misses that after a Reset
there is nothing left to read on a shut panel: no results, and a summary that says *no filters set*. The
panel stayed folded over an empty page, so Reset looked like it had done nothing. `CollapsiblePanel.Expand()`
mirrors `Collapse()` exactly, including rendering itself for the same reason, and `SearchPanel` forwards it.

### Help and About

**`/admin/help`** is the operator's manual: what the server is, getting media in (source / excluded /
temporarily hidden folders), previews and file details and the ffmpeg dependency, the four ways of finding
things, memory, what each Maintenance button costs, why a television might not see the server, why a file
plays on a television but not in the browser, and where the settings, index, previews and logs live.

Deliberately **plain `Panel`s rather than `CollapsiblePanel`**: a manual is read straight through and searched
with the browser's own Ctrl+F, and text inside a shut `CollapsiblePanel` is not in the DOM to be found. Also
paragraphs with bold lead-ins rather than `MetaList`, even where the shape is label-and-value - `dl.meta dd`
carries `word-break: break-all` so a file path never widens a table, and on a sentence that breaks words at
every line end.

**`/admin/about`** carries the build (product, informational version, runtime, machine, OS) and, more usefully,
**what the televisions are told** - friendly name, model, manufacturer, contact and both ports, straight off
`ServerOptions`. Some renderers key their own quirks off the model and manufacturer strings, so an operator
chasing a television that behaves oddly needs to see the exact values it was given.

Both pages are **statically rendered**. Neither has a control, so neither opens a SignalR circuit - the rule
`App.razor` states, and the same reason `Dashboard` is static.

### The copyright line

`Copyright.Notice` in `DlnaServer.Admin`, shown at the foot of the sidebar and on About. Held there by the
menu claiming the column's spare height (`.sidebar` is a flex column, `.nav` is `flex: 1 1 auto`), so it sits
at the bottom of the screen on a short menu and below the last item on a long one - never floating mid-column.
Hidden in the phone layout, where the sidebar is a bar across the top; About carries it there.

**Deliberately not taken from `ServerOptions.ManufacturerName`**, which looks like the same fact and is not:
that string is the identity the device advertises, an operator is free to change it, and some televisions key
quirks off it. Who holds the copyright does not change when a deployment renames its device. The year is read
once when the type is first touched, so a server running across New Year shows the old year until it restarts
- stale by a few days beats a notice that has to be edited every January and will not be.

### Verified by running it

A throwaway instance on 27851/27852 against a scratch library (three generated JPEGs - 1600x900, 800x1400 and
120x90 - plus random-byte `.mp4`, `.mp3` and `.avi`), driven in a real browser. 0 build warnings, 721 tests
green, no console errors, no `ERR`/`FTL` in the server log.

Checked at 1280px: the zoom button's box matches the picture's box exactly on all three photographs; the
overlay opens fitted; 150% gives both scrollbars and enables *Fit to screen*; Escape closes
**with the focus on a toolbar button**, the focus returns to the picture and `html` goes back to
`overflow: visible`; *This folder* and *This file* are shut on arrival and open on one click; the six buttons
and *Include every subfolder* come back intact; Search collapses and Reset reopens on **both** search pages.
Checked at 390px: `.photozoom` and `.sitefoot` are both `display: none`, and tapping the picture navigates to
`/admin/photo/{id}`. *This file* was confirmed shut above *File* on an image, on audio, and on an unplayable
`.avi`, so the ask's "all media-kind" is covered rather than assumed.

**This paragraph used to record the upscaling as "one consequence worth knowing, not a defect" - reading the
ask's "scale of the picture up to the width of the screen" as licence to enlarge a small photograph. The maintainer
called it on 2026-09-12 and he was right**, which is why the zoom paragraph above now describes a fitted
default and percentages of the picture. Worth keeping as a reminder that "the ask literally says so" is a weak
defence for behaviour that looks wrong on screen.

Re-verified 2026-09-12: a 320x240 photograph opened at 320 rendered pixels labelled 100%, and zoomed out to
240 / 160 / 80 against 75 / 50 / 25%. A 4000x3000 one opened at 1361 in a 1376 stage, 75% rendered 1021, and
175% rendered 2382 with the stage pannable. Escape closed and returned the focus to the picture. **Those
numbers were all correct and the rendering was still wrong** - the widths were right while the picture was
being squashed, which is the 2026-09-14 correction above. The current mode split is verified in that section;
the overlay has not been re-checked against a running instance since, only against the CSS in a browser.

**A row of buttons between panels needed a panel's own gap below it.** `.actions` carried no margin at all, so
the preview page's *Previous / Next / Download* row sat flush against *This file* underneath while every panel
around it was spaced by 18px - reported the same day. `.content > .actions` now carries `margin-bottom: 18px`,
scoped to a direct child of the page so the rows that live INSIDE a panel keep their container's spacing. The
only other page with a top-level row is Settings, where the row is last and the margin is trailing space.

## 6n. Uploading, folds and provenance tooltips, 2026-09-15 (`1.1.0915`)

The whole of the backlog's open list, closed in one batch: collapsible listings (1), a file
upload page with its own settings, remembered destination, security log, overwrite/skip and a report
(2 and 2a-2f), provenance tooltips behind a temporary switch (3, 3a), an assembly table on About (4), and
`release-notes.md` (5). Three of the five are admin-UI only and cannot regress a television. **Uploading is
not**: it is the first code in this server that writes into the media tree, and the first HTTP endpoint
outside SOAP that reads a request body.

### Uploads are a streamed form post, not a circuit

The files never touch the Blazor circuit. `Pages/Upload.razor` is **statically rendered** and posts a plain
`multipart/form-data` form to `UploadController`, which walks it with `MultipartReader` and streams each
part straight to disc. A circuit moves a body in 32 KB SignalR messages through this process's memory,
which is the wrong shape for a film; a form post is also what makes the page work identically from an
Android phone, a Windows laptop and a Linux desktop, with the browser drawing its own progress.

The form's fields sit **before** its file input, deliberately: a multipart body arrives in document order,
so the destination is known by the time the first byte of the first file does. Otherwise every file would
have to be buffered before the endpoint could learn where to put it.

Three things had to be got right for this to work at all, and each was found by running it:

- **The endpoint cannot share the page's path.** A Razor component endpoint answers `POST` as well as
  `GET`, so `/admin/upload` matched both the page and the controller and every upload was an
  `AmbiguousMatchException` and a 500 - while the `GET` carried on working, because the controller has no
  `GET`. The route is `/admin/upload/files`.
- **MVC reads the whole form before the action runs.** The form value providers call `ReadFormAsync` for
  any request with a form content type, whether or not the action binds anything from it, so the body was
  already consumed and spooled to temporary files and `MultipartReader` threw *"Unexpected end of Stream,
  the content may have already been read by another component"*. `DisableFormValueModelBindingAttribute`
  removes those factories for this one action. Without it an upload cannot stream at all.
- **Turning uploads OFF must remove the controller, not silence it.** The first version cleared the
  controller's selectors, which left an action carrying `[ApiController]` with no attribute route - and
  `MapControllers` refuses that outright, so **the server did not start in its default configuration**,
  since uploads ship off. `DisabledUploadConvention` is an `IApplicationModelConvention` that removes the
  controller from the model. `DisabledUploadConventionTest` pins it.

None of the three produced a build warning or a failing test.

### What the endpoint refuses, and why the page is not trusted

The form is a text field a browser can be made to say anything in, so `UploadDestination` re-derives the
allowed folders from configuration and checks the choice against them: the root must be one this server
offers, the sub-folder must be relative, free of `.` and `..`, and must resolve to somewhere under that
root, and the result must not be a folder `ExcludeFolders` hides - a file written into `.@__thumb` would be
accepted and then never appear. `UploadFileName` reduces the name to its last segment (a directory upload
sends `Holiday/DSC_0001.jpg`, an old browser the whole local path) and accepts only extensions the library
would index, configuration first and then the catalog, which is the same two tiers the scanner resolves a
MIME with. Each file is written as `<name>.uploading` and moved into place, so the watcher sees one arrival
rather than a growing file and a scan running mid-upload walks past it.

`Upload.MaxSizeInMegabytes` is enforced **while copying**, per file, and Kestrel's global 256 KB body cap
is lifted for this one request only. A per-request total would fail a batch of ten legitimate files for
being large together.

**`UploadDestination.Roots` answers full paths.** It did not at first, and the symptom was not a refusal:
everything worked and the destination was simply never offered again, because the page showed the root as
configured while the endpoint recorded the resolved path. A short 8.3 path on Windows is what exposed it.
`UploadRootsTest` is that case.

### Remembering where the files went

Two places, and the second is the point: a cookie carries the destination per browser, and
`UploadDevices` - one row per device, keyed by a hash of address and user agent - answers when the cookie
has been cleared. The row also records the address, user agent, accepted language, last destination and a
running file count. It is the **second migration** on top of `InitialSchema`, additive, so no rescan.

`logs/uploadSecurity.log` is the lasting record: one line per file with everything known about the sender.
It is a **security** record rather than a diagnostic one - someone looking at a file that should not be in
the media folders needs to see how it arrived - which is why it holds more about the sender than the
feature needs and why it is filtered out of `app.log` by source category, exactly as the slow-query log is.
The `ByExcluding` arm on `app.log` had to learn the new category too, or every line would be in both files.

### Provenance tooltips

`Shared/Provenance.razor` wraps a value and, while the period is running, renders it as
`<span class="tech" data-tech="...">`; the tooltip is a CSS `::after`, since this project ships no
JavaScript and a `title` attribute cannot be styled, waits a second and never appears on a touch screen.
`StatTile` and `MetaRow` took an optional `Source` parameter, which is what made annotating every page one
attribute per value rather than a rewrite.

The bubble is `position: fixed` with no offsets, and that is not a preference. A panel is
`overflow-x: auto`, which makes its other axis scrollable too, so an absolutely positioned bubble would be
clipped by its own panel and put a scrollbar on it; a fixed box with auto offsets is laid out at its static
position and no overflow ancestor clips it.

**Every annotation follows one grammar**, and the first pass did not - the three in the ask were bare
identifiers while a dozen of mine had grown an explanatory clause (`... - every indexed row`,
`..., read by ffprobe`). Reported as a defect, and it is one: a tooltip that explains itself in prose on
one page and names a column on the next leaves the reader unable to tell which they will get. The rule,
written on `Provenance.Source` where the next annotation will find it:

| Kind of value | Form | Example |
| --- | --- | --- |
| Runtime figure | its metric name | `Working Set (MB)`, `GC Collections Gen0/Gen1/Gen2` |
| Setting | key path under the file holding it | `config.json Dlna.Server.ManufacturerUrl` |
| Indexed value | `database <Table>.<Column>` | `database Files.SizeInBytes (MB)` |

A unit or rendering goes in brackets at the end - `(MB)`, `(UTC)`, `(%)`. No clause after a dash or a
comma; the page's own label and hint are where prose belongs. `ShowMore` takes the source from its caller
for this reason: the component counts whatever it is given, so only the caller can name it.

The switch is `ITechnicalTooltips`, a copy of `ITemporaryFolderVisibility`'s shape - a singleton outside
`DlnaOptions` holding one expiring window, cleared lazily on read. Outside the options tree because
`SettingsWriter` serialises the whole graph, so anything reachable from `DlnaOptions` reaches `config.json`
on the next save.

### Verified by running it

Both defects above were found this way, and so was the root-spelling one. On a live server: a two-file
upload wrote the `.jpg` and refused the `.txt` with a reason; skip left a 3,009-byte file alone and
overwrite replaced it with 5,002 bytes; `..`, an unoffered root and an absolute sub-folder were each
refused with a 400 and nothing was written outside the library; the scan that follows an upload indexed the
new file (+1, 5 files in 4 directories); the destination prefilled from the cookie and, with no cookie
sent, from the database; `logs/uploadSecurity.log` carried a line per file including a real browser's user
agent and language; with uploads off the server started, the endpoint answered 404 and the nav entry was
gone. In a browser: Folders collapsed to *"1 folder(s)"*, the assembly group listed 171 rows including
`DlnaServer.Host 1.0.915.0 / 1.0.0915`, and the three tooltips from the ask read *Working Set (MB)*,
*GC Collections Gen0/Gen1/Gen2* and *config.json Dlna.Server.ManufacturerUrl*.

### Checking the upload folder

*Upload folder* on Settings has the *Check* button *Source folders* has, wired to the same
`ISourceFolderChecker` and rendering through the same `.checkrow` / `.checks` markup. Nothing new was
built for it: the checker already takes a collection and answers per path, so the field passes its single
value.

Two things it deliberately does not do. It does not check that the folder sits inside a source folder -
that is `DlnaOptionsValidator.ValidateUploadFolder`'s rule, it never touches the disc, and the save is
already refused with a message naming it. Keeping the split is the point: the button answers "is it
there", the save answers "is it allowed". And a **blank value is answered in words rather than handed to
the checker**, which would return `"Blank."` and paint a legitimate setting as a fault - empty means every
source folder is offered, which is what the hint under the field already says.

`.checkrow` had to learn about `input` as well as `textarea`: `.field input[type=text]` pins a 320 px
width, so without the added selector the box sat stubby beside the button instead of filling the row.
Verified in a browser at 914 px in a 994 px row, identical to the Source folders textarea above it.

### The 403 the `fetch` probe could not see

Reported from the NAS on 2026-09-16: every upload answered **403**. The whole feature was dead, and the
tree was green - 0 warnings, 772 tests. `1.1.0916` fixes it with one word.

Two facts have to be held at once, and neither is visible from the source.

**Fetch metadata never arrives here.** `Sec-Fetch-Site` is sent only to potentially-trustworthy origins,
and this server is plain HTTP on a LAN address. So `RejectCrossSiteEndpointFilter`'s primary check never
runs in any browser - the `Origin` branch, written as a fallback for Safari 15.x, decides every request.
Confirmed against Chrome 153: no `Sec-Fetch-*` on either a form post or a `fetch` to `:26853`.

**This server's own response header then blanked the `Origin`.** A navigation-mode `POST` serializes its
`Origin` as the literal `null` when the document's referrer policy is `no-referrer` - which `Program.cs`
set on every response. `Uri.TryCreate("null", …)` fails, so the filter refused the operator's own form.
The fix is `Referrer-Policy: same-origin`, which nulls the `Origin` only when the request really is
cross-origin - exactly the signal the filter wants - and still lets no referrer leave this origin.

**Why the earlier verification missed it, and the lesson.** A `fetch` runs in cors mode, and cors mode
always sends the true serialized origin whatever the referrer policy says. So the one probe that had been
used passed while every real form failed. The open item above named this gap in plain words and it was
still not the thing that got checked. **A guard is verified only by the exact request shape a user makes** -
for a form, a form, submitted by a browser, over the origin it will actually be reached on. Testing it on
`localhost` would also have passed, because localhost is trustworthy and does send fetch metadata.

Verified 2026-09-16 on a live server reached over a LAN IP: the picker took a real file and the browser
posted it (303, `Uploaded`, 160 bytes on disc byte-identical), while a form posted from a different origin
still got its 403. `Post_WithAnOpaqueOrigin_Is403` pins `Origin: null` as refused, so the 403 cannot later
be "fixed" by relaxing the filter - a sandboxed frame and a `data:` URL send that value too.

The filter is the only thing in the server that answers 403; every other guard answers 404. A 403 from
this server therefore always means this filter, which is worth knowing before reading anything else.

### Help

`Pages/Help.razor` gained *Adding files from a browser* and *Where a number on these pages comes from*,
and the Library folds, the assembly group and `logs/uploadSecurity.log` are named in the sections that
already covered their pages. It was missed in the first pass and reported: the manual is the one page an
operator reads to find out a feature exists, so a feature absent from it is, for them, not shipped.

### Open

- ~~A real browser has not driven the file picker.~~ Closed 2026-09-16, and closing it is what found the
  403 below. `fetch` was the wrong instrument precisely because it is not a form: see "The 403 the `fetch`
  probe could not see".
- **Nothing limits how much can be uploaded in total**, only how large one file may be. A disc fills.
- **The endpoint is as unauthenticated as the rest of the admin surface.** Decision 1 in section 7b still
  holds - trusted LAN - but this is the first endpoint where that decision lets a device on the network
  write to the filesystem rather than read from it. `Upload.Enabled` shipping off is the control.

## 6o. Four operator asks, 2026-09-17 (`1.1.0917`)

The backlog's open list, closed. One is a defect with a real cost on disc; three are admin-UI
features. The fifth item on that list - a *Check* button for the upload folder - was **already built** on
2026-09-16 and is described in 6n under "Checking the upload folder"; the inbox row was stale, and nothing
was written for it.

### A deleted file left its preview behind forever

**Reported by a customer**, and the cost is unbounded rather than cosmetic: previews live beside the media
in `Thumbnails.SubFolderName`, which scanning is configured to skip, so an image whose media file is gone
is not merely untidy - it is unreachable. Nothing enumerates that folder, nothing adopts an image with no
file to belong to, and no rebuild or rescan ever revisits it. A library that churns files accumulates them
until the disc is full.

The move path had been right since 6g: `MoveOrRenameAsync` returns the abandoned image's path and
`LibraryIndexer.TryDeleteAbandonedThumbnail` removes it, evicting it from the byte cache first and
swallowing `IOException`/`UnauthorizedAccessException` so housekeeping can never cost the pass. The delete
path never learned the same trick, because `RemoveByPublicIdsAsync` answered a count and the thumbnail rows
vanished by cascade with their paths still in them.

So `RemoveByPublicIdsAsync` now answers `(int Removed, IReadOnlyList<string> AbandonedThumbnailPaths)` -
deliberately the shape `MoveOrRenameAsync` already uses in the same interface, rather than a second method
a caller can forget to call. It projects the one column over the same set the delete matches, **before**
the delete, because the cascade is what destroys the evidence. The indexer destructures and loops the
existing helper.

The split is the one persistence keeps everywhere: the repository names the files, the caller deletes them.
Persistence does not touch the disc.

**Not changed, and reporting it as an oversight is wrong**: `ClearThumbnailsAsync` and
`ClearAllThumbnailsAsync` still leave the images alone. That is the standing decision in section 7 under
"Clearing versus recreating" - the media is still there, a rescan adopts the image, and that is what makes
a redeploy cheap. Only a file that is *gone* orphans its preview.

### Correcting one file's type and profile

`Files.Mime`, `Files.DlnaProfileName` and `Files.UpnpClass` are written once, when the file is first
indexed, from the extension map - and nothing re-derives them. That is what makes an edit here durable
rather than fragile: it survives every rescan - though **not** *Rebuild index* or *Recreate database*,
which delete every row unconditionally and re-derive these three columns from the extension map. It is
also the only way to correct a single file without
changing the map for every file sharing its extension.

`UpdateDlnaMappingAsync` takes the MIME and the profile and **recomputes the UPnP class itself**, from
`DlnaMimeCatalog.ToDefaultItemClass` - the same call `LibraryIndexer` makes at insert. The class is not an
independent choice, and a picture retyped as video that kept `imageItem` would advertise one thing in its
class and another in its type, which is precisely the disagreement that hides content from a television.
Confirmed in a browser: retyping a `.mkv` to `image/jpeg` moved the *Kind* row from *Video* to *Photo*
without the page asking for it. A blank profile is stored as `null`, because empty and "the standard
profile for this type" are the same thing in `res@protocolInfo`, and an empty string would be advertised
as a profile named nothing.

`Shared/FileTypeEditor.razor` is its own component for the reason `ProcessingActions` is one: it writes to
the library, and it is hosted by `MediaFileFacts`, which also states facts for listing tiles and must stay
read-only and repository-free. So `MediaFileFacts` gained one optional `RenderFragment Actions` rendered
under its `MetaList`, and the preview page passes the editor into it - the correction sits **inside** the
group it corrects, under the two rows it rewrites.

Two details worth keeping. The controls seed **once per file**, keyed on `PublicId`, not on every parameter
set: the preview page re-renders on every sibling step and every completed action, and re-seeding there
would throw away a half-made edit. And the profile control is a `datalist`, not a `select`, exactly as the
Settings extension map does it - the known profiles for the chosen type are offered, the list follows the
type, and a renderer wanting something not on the list can still be given it by typing.

### Letting a file back into memory

`Files.IsExcludedFromCache` is a latch. `MediaCacheFillHostedService` sets it when reading a file has
genuinely failed - it proves the failure by opening the file rather than inferring it from an empty answer -
and the only thing that ever cleared it was `UpdateContentAsync`, when the file's own bytes changed. A file
that was briefly unreadable, because a share was unplugged or a permission was wrong, therefore stayed
barred from the cache for the life of its row however healthy it had since become, with the page saying
*Kept in memory: no* and offering no way out.

`ResetCacheExclusionAsync(MediaFileScope)` is the way out, and it takes a scope rather than an identifier
because the plumbing for that already exists and a wrongly-mounted share bars a folder, not a file. It is
narrowed to `f.IsExcludedFromCache`, so the number reported is what was let back in rather than how many
files the scope covered - the admin UI shows that number to the operator, and counting untouched rows would
claim a folder of healthy files had just been repaired.

It is a seventh button on `ProcessingActions`, which means it appears under *This folder* on Library as
well as *This file* on Preview. That was chosen deliberately. It is the one button there that throws
nothing away, so the panel's lead paragraph says so.

### Searching for the files it happened to

`MediaFileSearchRequest.IsKeptInMemory` is written in the operator's direction, which is the **opposite** of
the column's. The negation lives in exactly one place, the SQL predicate, so nothing else has to reason
about a double negative, and both directions are pinned by a `TestCase` pair - a single inverted comparison
would otherwise pass one of them.

The filter is **not** paired with *Details read* / *Preview made*, though it looks like it belongs there.
Those two ask what has not been produced yet; this asks what the server has already failed to read, which
is a different question with a different remedy - the button above. Pairing them would invite the wrong
conclusion, which is the exact reasoning `FieldPair` exists for.

### The second review pass, and what it changed (2026-09-17)

A second `/review-all --full` ran once six reviewers that had been project-scoped to another repository
were installed globally. They found four things twelve reviewers had not, and all four are fixed here.

**Retyping across media KINDS now re-queues the file.** `UpdateDlnaMappingAsync` wrote the three mapping
columns and nothing else, so the stamps still matched and the file was never re-probed - and both the
metadata probe and the thumbnail generator dispatch on the kind. A video retyped to a picture kept
advertising `res@duration` and `upnp:videoCodec` on an `imageItem`, which is the same class of DIDL
self-contradiction that once hid a library from an LG television. Worse, `FileServerController` takes its
`Content-Type` from the stored MIME, so the bytes went out labelled as the new type. A same-kind
correction (a container or profile fix) deliberately still costs nothing.

**The editor now offers only what the server advertises.** It enumerated `DlnaMimeCatalog.All`, which
includes subtitle types - these collapse the item to a bare `object.item` - and types with no file
extension, which `GetProtocolInfo` never lists, so a renderer filtering on `SourceProtocolInfo` drops the
item. `DlnaMimeCatalog.IsServable` is now the one definition, read by the editor and by
ConnectionManager; `DlnaMimeCatalog.Servable` is the sorted list, built once, which also retired the
per-render sort the two search/editor dropdowns were each doing. The repository gates on the same
predicate plus `Enum.IsDefined`, because the dropdown is client-side - `LibraryIndexer.BuildScanOptions`
already carries that guard, and its comment names the admin editor as the validation that was assumed and
was not enough.

**`DlnaProfileName` is validated.** It is interpolated verbatim into `DLNA.ORG_PN={profile};DLNA.ORG_OP=`,
so a `;` appends fields of its own. `HasMaxLength(128)` bounds nothing: SQLite ignores a declared text
length and EF Core validates none. Letters, digits and underscores, 128 at most, checked at the write.

**The tracked read became load-bearing, so it had to go.** A Blazor circuit holds one DI scope for its
whole life, so the pooled context's identity map accumulates across every click and a tracked read
returns the cached copy rather than the row. Comparing the old kind reads a *value*, and the
`ExecuteUpdate` siblings bypass the tracker entirely - so the comparison is now an `AsNoTracking`
projection and the write is `ExecuteUpdateAsync`, matching every sibling.

**Two writers of `DlnaProfileName` disagreed.** Insert stored the catalogue default eagerly, the update
stored null. Invisible on the wire (`ResolveProfile` re-derives it) but visible in the admin facts row,
where two files identical on the wire read differently. The update now matches the insert.

**Still open, deliberately.** The delete path is not atomic: `ExecuteDeleteAsync` commits and the
abandoned-path list then lives only in process memory, so a crash in that window re-orphans a preview
with no log trace. A two-phase commit between SQLite and the filesystem is not available, and per-file
logging on a 25,000-file pass costs more than it is worth. The realistic fix is a Maintenance sweep of
`SubFolderName` for images whose row is gone - which is also the only thing that would reclaim previews
orphaned *before* `1.1.0917`, since those have no row to name them. `release-notes.md` says so plainly
rather than promising a sweep that does not exist.

### Verified by running it

The suite was 783 at 0 warnings when this batch first shipped, up 11 from 772; the second review pass in
this section took it to 789. But three of these are UI and the fourth is a filesystem
side effect, so all four were driven in a browser against a live server on a throwaway tree, with a
**genuinely barred file** rather than a seeded flag: `icacls /deny` on one `.mkv`, then a request for it,
which made `MediaCacheFillHostedService` record the exclusion through its own code path.

- The search filter found 3 files for *yes* and 0 for *no*, then exactly the barred file once there was one -
  and the choice survived collapsing and reopening the panel, so it is hidden rather than cleared. That is
  the check that matters on this page: `@bind` on a `select` does not round-trip a `bool?`, which is why the
  page's `Presence` enum exists, and it fails silently.
- Retyping a file moved *File type*, *Compatibility profile* and *Kind* together.
- *Allow in memory again* reported `1 file(s)` and flipped the facts row to *yes*, on the file panel and on
  the folder panel.
- A real JPEG was indexed, given a preview at `.@__thumb/photo.jpg.jpg`, then deleted from disc. The
  watcher-driven pass removed the row and the image with it, and the thumbnail folder ended empty.

Nothing in the repository was touched by the run: the database, the thumbnail cache, the source folder and
both ports were all overridden to the scratchpad, per section 7's "Running a throwaway instance".

## 6p. Upload containment and a split package pair, 2026-09-23 (`1.1.0923`)

Two items, both small, neither a feature. The first is the only genuine defect the external review pass of
2026-09-23 produced; the second is why pull request #11 had been sitting red.

### An upload could be written through a symlink, out of the library

`UploadDestination` did every containment check on the spelling of the path. `Path.GetFullPath` makes a
path absolute and collapses `.` and `..` **as text** - it never reads the filesystem - so the ordinal
prefix test in `TryCombine` compared two strings that both began with the root and passed. A sub-folder
that happened to be a symlink was an ordinary segment to every guard in the file: not rooted, no dot
segment, inside the root by prefix. The write then followed the link.

The fix is one filesystem check, `HasLinkedSegment`, walking the segments between the root and the resolved
destination and refusing the first one carrying `FileAttributes.ReparsePoint`. The root itself is
deliberately exempt - an operator may configure a link as a source or upload folder, and the string it
resolves to is shared by both sides of the comparison anyway.

**Refusing links here is consistent with the scanner rather than in tension with it**, and that is what
makes the fix safe to take. `LibraryScanner` puts `ReparsePoint` in `AttributesToSkip`, so a folder reached
through a link is never enumerated and never indexed. A file uploaded behind one would not have appeared in
the library under any circumstances, so nothing an operator wants is lost. It was briefly read the other
way while planning this batch - as though the scanner followed links and the fix would break a normal QNAP
layout - which is worth recording because the comment at that call site explains at length why skipping is
a *downside*, and it reads as though it describes the behaviour rather than the cost of it.

The file-name half needed the same treatment for a narrower reason: on Linux
`Path.GetInvalidFileNameChars()` is only `{'\0', '/'}`, so a name is not a way out, but `FileMode.Create`
follows a link sitting at that name and writes through it. `UploadController` now clears whatever is at the
`.uploading` path first - deleting a link removes the link, not its target - and opens with
`FileMode.CreateNew`, so anything still there is an error rather than a target.

**Severity, recorded so it is not re-litigated:** uploading ships off, needs a restart to enable, is
refused off-LAN, and planting the link needs write access to the media tree already, which the upload
endpoint itself cannot grant. Defence in depth, not a remote hole.

Covered by `UploadDestinationLinkTest` in the integration project rather than beside the nine existing
cases in `UploadDestinationTest`: that fixture works on strings that are never created on disc, which is
exactly why it could not have caught this. One of its assertions pins the premise - the lexical check still
passes for the linked path - so a later reader can see which check is doing the refusing. Creating a
symbolic link needs developer mode or elevation on Windows, so the helper calls `Assert.Ignore` with the
reason rather than failing; on this machine the three cases ran rather than skipping.

### SkiaSharp 3 to 4, both halves of it

Pull request #11 bumped `SkiaSharp` to `4.152.1` and left
`SkiaSharp.NativeAssets.Linux.NoDependencies` at `3.119.1`. SkiaSharp checks the native library's version
the first time anything touches it, so the build was clean and two tests died at run time in
`ImageTagReaderTest.CreateJpeg` constructing an `SKBitmap`: *the version of the native libSkiaSharp library
(119.0) is incompatible ... supported versions are in the range [152.0, 153.0)*.

Both versions now move together and a comment in `Directory.Packages.props` says why, since the failure
mode is a green build. Note what the local suite does **not** prove: a Windows run never loads the Linux
native package, so the half that was actually broken is verified by CI, not here.

## 6q. A library breakdown and a dashboard that refreshes itself, 2026-09-23 (`1.1.0923`)

Two operator asks, and the second one reverses a decision this project had made on purpose.

### What the library is made of

The Dashboard's *Library* panel had two figures, *Files* and *Folders*. It now splits the files by kind -
video, music, photos, and an *Other* tile that appears only when something lands in it.

The kind is **not stored**. `DlnaMedia` is derived from `DlnaMime` through `DlnaMimeCatalog.ToMedia()`,
which is a dictionary lookup and cannot be translated to SQL, and neither `Mime` nor `UpnpClass` is
indexed. `CountByKindAsync` therefore does what the media filter in `SearchAsync` already does: it groups
on the stored MIME in SQL and folds the groups to kinds in memory. One query, no new index, no new
abstraction.

**The trap here was consistency, not the query.** `CountAsync` counts every row and does **not** hide
`Library.ExcludeFolders`, while every listing does - so the old *Files* tile could already disagree with
the Library page. Had the new per-kind counts filtered while the total did not, the tiles would visibly
fail to add up and read as a bug. `CountByKindAsync` returns the total as the sum of its own parts, so the
panel is consistent by construction, and the tile now agrees with the Library page for the first time.
`CountAsync` itself was deliberately left alone: `LibraryIndexer` reconciles against it and needs every
row, so the two answers are allowed to differ and now do so on purpose.

### The Dashboard refreshes itself

Both pages read everything once in their initialise handler and never again. They now tick.

**The Dashboard was statically rendered, and `App.razor` argues for that**: static by default, interactive
per page, because a circuit owns a DI scope holding a `DbContext` and a pooled SQLite connection - and the
Dashboard is the landing page, the one most likely to sit open in a tab. It is now
`@rendermode InteractiveServer`, which is that cost accepted rather than overlooked.

What makes it affordable is that the two halves refresh at different rates. `IServedFileCache.Describe()`
is synchronous, touches no database and no disc - counters and `_cache.Count` - so the memory and
cache tiles tick every five seconds. The counts are a database round trip and refresh on every sixth tick,
through `AdminPageBase.RunGatedAsync`, because on a timer the race the gate exists for is no longer
hypothetical.

*Superseded 2026-09-24: the counts now re-read only when `ILibraryChangeSignal` has moved or the hidden folders changed - see the trap on it in `docs/decisions.md` section 7.*

*Recently added* is not a page: it is a `CollapsiblePanel` on `Library.razor`, which was already
interactive, so it costs nothing new. It re-reads **only** that list. Reloading the page would rebuild
`_folders` and `_files` and throw away every page the operator had pulled in with *Show more*.

**No push seam was built, deliberately.** There is no backend-to-UI notification path today and adding one
was not warranted: `ILibraryScanSignal` is a single-consumer `SemaphoreSlim`, so a UI waiter would steal
the indexer's wake-up, and `IDatabaseReadySignal` latches rather than repeating. These are counters, not
events. During a scan they change continuously, so a push per indexed row would be thousands of messages a
second and the interval is what coalesces them.

The timers hang off the existing `AdminPageBase` plumbing rather than new lifetime code: the loop waits on
`PageToken`, which the base already cancels on dispose, and each page overrides `Dispose(bool)` to call
base first - so the token is cancelled and the loop unwinding before the timer it waits on goes away.

## 6r. What is being served, and what the configuration file did, 2026-09-23 (`1.1.0923`)

Two logging asks. Neither adds a mechanism; both make something the server already knew say so.

### Serving a media file is now Information

`MediaContentResolver.Resolve` already returned `MediaContentSource.IsCached`, and
`FileServerController.LogServed` already fanned out to a transfer line and a range line carrying a
`cache` / `disc` / `database` label. Only the level changed.

**On the maintainer's decision, both lines moved to Information** - the range line as well as the
transfer. The two costs recorded at those declarations were put to him and are unchanged by the decision:
one line per file served, kept for a rolling week, is a viewing history in plaintext on a share anyone on
the LAN can read; and a renderer issues one request per byte range, so a single film produces hundreds of
the range line, which is how 32 MB of `app.log` filled in a day the last time this was at Information.

Thumbnails stay at Debug, as asked, and that is the only reason `LogServedThumbnail` exists as a second
fan-out: `[LoggerMessage]` fixes the level at compile time, so one shared pair of declarations could not
carry two levels. A browsing television asks for a preview per tile, so those outnumber the media lines by
orders of magnitude and none of them says anything about what is being watched.

**The retention note this forces.** `app.log` rolls daily at a 32 MB cap with
`retainedFileCountLimit: 14` and `retainedFileTimeLimit: 7 days`, and Serilog applies both. The comment on
that constant said the count "only bounds a pathological day" - which was true only because the measured
32 MB day had this logging ON. Several segments a day is now the ordinary case, so **the count can reach
back less than seven days on a busy one**. Left at 14 rather than raised: 14 x 32 MB is already 448 MB in
a publish folder on an SMB share, so the trade taken is a shorter window on heavy days, not more disc.
Raising the count, lowering the per-file cap, or accepting the shorter window is the open choice.

### The configuration file says what happened to it

`ConfigurationFileGuard` already backed up and replaced an unusable `config.json` (Warning, naming the
backup) and already wrote defaults when none existed (Information). Two cases were missing.

**A clean read said nothing at all**, so "the file was read and taken" was indistinguishable from the
guard never having run. `ConfigurationFileStatus.Valid` now logs at Information.

**A file that parses but carries no `Dlna` section** bound to nothing and the server ran entirely on
defaults looking healthy. The likeliest cause is named in `CLAUDE.md`: the reference server's
`config.json` is flat, every key at the root, and the two schemas are not compatible. The new
`Unrecognised` status reports it and **leaves the file exactly as it was** - nothing is wrong with it as a
file, so replacing it would destroy settings the operator may only have mis-shaped, which is what makes
this a different outcome from `Replaced` rather than another reason for it.

An empty object is deliberately still `Valid`: it carries no settings to lose, and the missing source
folder it produces is already reported by `ReportSourceFolderFallback`. Two warnings for one situation is
noise.

## 6s. The README split into docs/, 2026-09-23 (`1.1.0923`)

Both external reviews of 2026-09-23 reached the same conclusion independently, and it was already open in
the inbox: a 494-line README was carrying architecture, conventions, an operator manual, protocol
compatibility, performance rationale and implementation history at once. It is now 94 lines and links out.

### What moved, and what deliberately did not

Six documents under `docs/`, indexed by `docs/README.md`: `architecture.md`, `dlna-compatibility.md`,
`configuration.md`, `operations.md`, `performance.md` and a new `troubleshooting.md`.

**The moved prose was moved, not rewritten.** The sections were relocated by line range so the committed
text survives byte for byte - the point of the exercise is where a reader finds something, not a fresh
pass over wording that was already good. One thing genuinely changed place: a blockquote about the
grouped configuration schema had been sitting at the end of the library-filtering section, and it now
sits under `## Configuration` where it belongs.

**The review proposed about 35 files across six folders plus nine ADRs. That was cut to six documents and
no ADRs at all.** `docs/decisions.md` section 7b is already the decision record; a second one in `docs/decisions/`
would drift from it, and the drift would be silent. For a single-maintainer repository the 35-file tree is
a maintenance liability rather than an information architecture.

`troubleshooting.md` is the only document that is new writing. Its seven symptoms are the failure modes
this project has actually hit - bridge networking swallowing SSDP, ffmpeg absent and silent, cache churn
in the working set, a setting that needs a restart - not a generic checklist.

### The rules that keep it from growing back

Two paragraphs were added to `CONTRIBUTING.md` rather than to a document nobody reads before writing code.

**Documentation explains *why*, tests enforce *what*.** Anything `ArchitectureTests`, a golden wire test
or a migration already guarantees is stated in `docs/` as a fact with its reasoning and never restated as
a rule. A rule written twice eventually disagrees with itself, and the prose copy is the one that goes
stale without anything failing.

**The abstraction threshold**, which is the one recommendation from the review pass worth taking wholesale:
a new abstraction needs a real boundary, more than one implementation, an independent lifetime,
independently testable behaviour, a dependency violation it prevents, or a meaningful domain concept. It
is a brake on adding rules, not a loosening of the existing ones.

### Version statements, and the ones that must not be swept

Inbox item 3a asked for "updating all other notes, readme-files and other md-files" on a version bump.
Taken literally that corrupts the record: `history.md`'s batch headings, `decisions.md`'s trap entries, and
`release-notes.md`'s section headings, are **historical references** and are correct as written.

Exactly two statements track the current build - the version line near the top of `README.md`, which was
stale at `1.1.0917` against `1.1.0922` when this started, and the example release tag in
`CONTRIBUTING.md`. `.github/SECURITY.md` carries a `Major.Minor` support table that moves on a Minor bump
only. That distinction is now written into `CONTRIBUTING.md` under "Versioning and releases".

### THIRD-PARTY-NOTICES.md

The one commercial-legal item that applies to a public MIT repository. **Every row was read from the
`<license>` element of the package's own `.nuspec` in the local NuGet cache rather than asserted from
memory**, which is what caught the three that do not declare a plain SPDX expression: SQLitePCLRaw ships
a licence file, Xabe.FFmpeg points at a URL, and NetArchTest declares nothing at all.

Two are not simply permissive and are called out: **Xabe.FFmpeg**'s free tier is non-commercial, and
**FluentAssertions** became paid for commercial use at version 8 - test-only, so not distributed, but a
commercial build pipeline is still a use of it. ffmpeg itself is not distributed at all.

**Not done, and a judgement call left open:** `DlnaServer.Host.csproj` copies `release-notes.md` and
`LICENSE` into the output so a deployment carries them. `THIRD-PARTY-NOTICES.md` is not in that list. It
arguably should be if the server is ever redistributed.

## 6t. Operator asks raised after 2026-09-25 (`1.1.0926`)

The inbox batch in `NOTES.local.md` headed "after 25.09.2026". This section records it as it closes.

### Columns, labels, a page title and a phone menu (items 1-4, 6, 8)

**The tile grid has four fixed columns** (`.grid` in `admin.css`), two at 1200 px of viewport and below. It was
`repeat(auto-fit, minmax(180px, 1fr))`, which stretched every panel's tiles across its own row: a two-tile
panel put its second figure half-way across the page, so no figure lined up with the one above it. The
operator had started on this with an empty `<div/>` padding the Dashboard's kinds row to four cells when
*Other* is absent. It is kept at the operator's request, but under fixed tracks it has no visual effect -
the grid now does what it was reaching for. With fixed columns the pinned panel on the *Recently served
files* page (`/admin/cache`) falls into exactly the layout asked for - *In use / Limit / Largest file kept
/ Files kept* on the first row, the served counts and *Reading now* on the second.

**The breakpoint is 1200 px, not 1000 px.** It is a viewport width, and the viewport carries the 220 px
sidebar and 64 px of padding the grid does not get: at 1000 px four columns came to about 160 px each, which
wraps a figure such as `2026-09-26 09:22` and puts its first line above its neighbours' - the misalignment
the change was for. At 1200 px each column still gets about 200 px.

**A tile is now a flex column with its figure at the foot**, so a label that wraps to two lines no longer
pushes its figure below its neighbours'. That is what made a longer label affordable:
*Memory / disc / database* became *Times served from memory / disc / database*, with a sentence under the
grid saying what the three counts are. The comment that had kept the label short "so Reading now does not
drop onto its own row" was only true under auto-fit, and was updated with the change.

*Tidy-ups so far* became *Memory tidy-ups so far*.

**Page title.** `App.razor` carried a static `<title>`; it is gone, `MainLayout` renders a default
`<PageTitle>` ahead of `@Body`, and the preview page and the phone's photo page render
`<file title> - ZEN DLNA Server`. The static element had to go, not merely be overridden: once any
`<PageTitle>` renders, `HeadOutlet` adds a `<title>` of its own, and with two in the head the browser shows
the first. **Preview is interactive while `HeadOutlet` is static**, so its title reaches the tab through the
prerender and through enhanced page loads, which is also how *next* and *previous* arrive; with
prerendering off the tab would keep the default. Verified on the running server - one `<title>` element,
the file's name in the tab, and the name following a step to the next file.

**The phone menu is a checkbox and a label, with no JavaScript**, in keeping with the rest of the admin UI.
The label is the button; the stylesheet shows the menu while the checkbox is ticked. The layout is
statically rendered, so an interactive toggle would have cost a SignalR circuit on every page - the
reason `App.razor` gives for keeping the router static. **Enhanced navigation re-renders the checkbox
unticked, so choosing a page closes the menu** - verified in the browser rather than assumed, since
`checked` is a property and not every DOM-patching scheme resets one. A reload or a back-forward restore
does not go through enhanced navigation, and Firefox restores a checkbox's state on both, so it carries
`autocomplete="off"`. On a phone the checkbox is visually hidden rather than `display:none`, so it stays
reachable from a keyboard; on a wide screen it is `display:none`, so it is not an invisible tab stop.

### `CONTRIBUTING.md` became `docs/development.md` (items 5, 5a)

The operator's reading was right: the file was a developer guide - setup, the two hard rules, test layout,
versioning and releases - under a name that promises something else. It moved to `docs/development.md`,
and **`CONTRIBUTING.md` was recreated as a short page
naming who contributes** - the maintainer, and Claude Code as the assistant the maintainer works with.
The name is kept at the root rather than dropped because GitHub links to that exact file from its
new-issue and new-pull-request pages; a plain rename would have removed the link. Because the old name
still exists, git records the move as a new file, so the guide's earlier history is in the log of
`CONTRIBUTING.md`.

Every other Markdown file was checked name against content (5a). None needed renaming. What the audit did
find was an index with gaps: `docs/README.md` now lists `development.md` and the two deployment guides,
`Docker.usage.md` and `NasBuild.usage.txt`, which it had never mentioned. Moving those two into `docs/` was
considered and left alone - about twenty references across the `Dockerfile`, both compose files, the
solution, `.dockerignore`, `NasBuild.sh` and a C# comment, for a gain of one folder. The README version line
and the example release tag were both still `1.1.0923` against a host at `1.1.0924`, and were corrected.

Left as found: this file carries a second `#` heading, *DlnaServer rewrite — working plan*, which opens the
archived plan inside it. Demoting it would put it on the same level as the `##` sections it contains.

### Memory the served-bytes cache kept after it was done with it (metrics pass)

The live server was read on 2026-09-26 at `1.1.0924`, 14 h 38 min after its deploy: **1310.4 MB** working
set, **1088.9 MB** of it in the served-bytes cache - 24,305 entries, 24,298 of them previews, loaded by one
television paging through every folder with `WarmPreviewsOnBrowse` on, **12.5 hours after its last
request**. Thumbnails slide out after 60 minutes and films after 10; nothing had left.

**Expired entries were never removed from an idle server.** `MemoryCache` looks for expired entries only
when it is read or written; `ExpirationScanFrequency` rate-limits that look, it does not schedule one.
Section 6h item 9 described the 30 s scan as a sweep that "runs", which was the misreading. `Describe()`
reads `Count` and `Keys`, neither of which triggers the scan, so the dashboard reported the held bytes
faithfully and nothing released them. One request for `contentDirectory.xml` dropped the cache from
24,305 entries to 1. **`ServedFileCache` now runs a timer every minute that removes a key it never
stores**, which is the cheapest call that starts `MemoryCache`'s own scan - and that scan, unlike
`Compact(0)`, allocates nothing: `Compact` sorts every live entry into three lists before removing the
expired ones, about 1.5 MB of large-object garbage a minute at the NAS's 24,305 entries. The scan runs on
the cache's own task, so nothing it could throw reaches the timer, where an unhandled exception would end
the process. The store's clock now comes from the injected `TimeProvider`, so a test can move past an
expiry rather than wait an hour for it.

**The collection an evicted film triggers could never free that film.** The media post-eviction callback
forced its compacting collection from inside the callback, and `MemoryCache` holds the evicted entry - so
its buffer - until the callback returns. Read on the NAS afterwards: **264.9 MB on the large object heap
with 0 MB and 2 entries in the cache**, 733.9 MB working set. *Empty the memory*, which collects outside
any callback, took it to **0.5 MB and 200.2 MB**. The collection now waits a second and then runs once:
by then the callback has returned, and any other film the same sweep evicted is released by that one
collection rather than each paying for its own. It replaces two back-to-back blocking compacting
collections, the first of which ran while the entry was still held and so paid the pause for nothing. The
`SemaphoreSlim` beside the in-progress flag went with it - the flag already admitted one collection at a
time, and the semaphore's `Wait` result was ignored before `Release`, which on a timeout would have thrown
from a task nobody observes. A film evicted while a collection is already running sets a second flag, and the running
collection goes round once more rather than leaving that film for some later, unrelated eviction.

**The sweep also empties a cache that has been switched off.** Only `IsEnabled` releases the payloads when
`FileCache.Enabled` goes false, and only the request path read it - so switching the cache off to reclaim
memory did nothing on a server nobody was using. The sweep reads it first. `ExpirationScanFrequency` is now
derived as half the sweep interval rather than written as its own 30 s, because the sweep only works while
it is shorter: the scan a tick asks for runs only if the last one is older than that frequency.

Both are covered by tests that fail on the old code - verified by putting the collection back inside the
callback and removing the sweep: 2 of 21 `ServedFileCacheTest` cases fail, and all pass with the fix. A
third covers the switched-off cache. The repeated collection has no test of its own: provoking an eviction
inside the one-second window of a running collection is a timing test, and the code is five lines.
The sweep test stores both of its entries before moving the clock, because any write after the clock
has moved lets the cache start its own scan and would make the test pass or fail on thread timing. The eviction test holds only a `WeakReference` to a 4 MB payload and waits for it to die without
forcing a collection of its own.

**The startup log names the build.** `Starting ZEN DLNA Server <informational version> on <runtime>`, on
every start including an in-process restart; until now a deploy could only be dated from the DLL
timestamp.

**Looked into and left alone, with the reason:**

- **The nightly 01:00 slow query** - 452.6 ms on 09-16, 585.9 ms on 09-26, once a night and never
  otherwise. It is `GetPendingProcessingAsync`, the idle poll of `MediaProcessingHostedService`, which walks
  every row by design. Warm, it stays under the 50 ms threshold; the one slow run a night is the first poll
  after something on the NAS around 01:00 pushes `dlna.sqlite` out of the operating system's cache. Rows
  grew 0.2% over the period while the time grew 29%, which fits a cold walk through a 909 MB file whose
  `Files` pages sit ever further apart between stored preview images, not a query that got worse. Half a
  second a night on a background thread nobody waits for; if it ever matters, a partial index matching the
  pending predicate, checked with `EXPLAIN QUERY PLAN` alongside W9.
- **Capping preview warming** - not needed at these numbers. 580 MB is 11% of the NAS's 5120 MB budget;
  thumbnails outrank films in eviction priority, so warming could only push a film out once about nine
  films were live at the same moment. What made it look expensive was the retention fixed above: with the
  sweep, a full crawl costs about 580 MB for an hour and then nothing. Lowering
  `ThumbnailSlidingExpirationInMinutes` shortens that hour without code. Revisit if the budget drops below
  about 1.5 GB. One consequence belongs with the maintainer rather than with this change: films are cached at
  `Low` priority and previews at `Normal`, deliberately, so if warming ever does fill the budget, the film
  being watched is what gives way first - its response is unaffected, but its next range request reads the
  disc.

### Test projects version themselves (maintainer's correction)

Review found the `Tests`-conditioned `<Version>` in `Directory.Build.props` still at `1.1.0923` while
`docs/development.md` said test projects take the product version from it. The maintainer's ruling: they do
not track the product version at all - every assembly carries its own version and is bumped only when that
project is touched. Each test `.csproj` now sets its own `<Version>`: `DlnaServer.IntegrationTests` at
`1.1.0926`, since this batch changed it, and the other two unchanged at `1.1.0923`. `docs/decisions.md`
section 7, `docs/development.md` and `CLAUDE.md` say so.

### Screenshots for the repository (item 9)

Seven pictures of the admin UI now sit in `docs/screenshots/`, and the README shows them under *What it looks like*: Dashboard, Library, a film's page and its subtitle section, *Search files*, Settings, and the phone menu. Nothing in them comes from the NAS. The library is generated:
- painted landscapes (Pillow);
- tones encoded to tagged MP3s, with a lyrics file;
- `testsrc`/`smptehdbars`/`mandelbrot` colour-bar videos, the films with two dubbed audio tracks and two subtitle files each.

The library was served from a throwaway server at `C:\DemoMedia`, a neutral path, since the pages show folders. ffmpeg was downloaded for that run only, on the maintainer's go-ahead, so that videos have previews and the dashboard shows no ffmpeg warning.

**The machine name must never appear in a committed picture or note** (maintainer ruling). *Friendly name* shows it when left blank, so the server ran with `Dlna.Server.FriendlyName` set to `ZEN DLNA Server`. Every page used was checked for the host name before it was captured. The About page names the machine and is deliberately not among the shots.

Shooting found one defect: on a phone, the menu button reaches the screen's right edge, so its keyboard focus outline lost its right side. The outline is now drawn inside the button (`outline-offset: -2px`).

### An architecture picture that matches the code

The maintainer supplied a generated diagram (`diagram.png`, gitdiagram.com, 21.09.2026) to be put on the architecture page if it was right. Most of it was, but three arrows were not:
- The admin UI does not call `/manage`. Its pages inject the repositories directly and use the restart and scan signals; `/manage` is plain HTTP for an operator or a script.
- `LibraryScanner` does not write the index. It only reads the disc, and `LibraryIndexer` writes.
- `EventController` keeps subscriptions in the in-memory `SubscriptionStore`, not in the database.

The picture also predated the subtitles and left out the repositories' own database and the cache-fill service. `docs/architecture.md` therefore gained *How the pieces talk*: a Mermaid flowchart drawn from the code, in the same colours as the original, with the picture rendered from it as `docs/architecture.png`. The Mermaid sits under the picture as its source, so a change to one is a change to both. The original `diagram.png` was then deleted from the repository root and from the solution items, on the maintainer's instruction, since it had been replaced and was wrong. The ready signal is drawn as each background service "waits for" it: pointing the edges the other way pulled the persistence group to the top of the layout.

### Subtitles: linked by name, served, edited, found (items 7-7j)

The batch's largest item, and the first time anything about subtitles goes on the wire: the reference
declared `SubtitleFileExtensions` and marked it "not implemented", and this server indexed the tracks
inside a file without ever advertising them. **None of it is confirmed on a television yet**; that is the
open item it leaves.

**Where a link lives.** A table of its own, `SubtitleFiles` (migration `AddSubtitleFiles`), rather than
rows in `SubtitleStreams`, which every metadata re-read clears - an operator's link or language edit has
to survive re-reading the file. The path is stored relative to the media file's folder with forward
slashes, so a film moved together with its subtitles keeps them. `Source` is `Automatic`, `Manual`, or
`Removed`: the last is an automatic link the operator took away, kept as a marker so the next scan does not
add it back.

**Matching** (`SubtitleMatcher`, pure, in Core). A subtitle belongs to a media file when its name without
the extension is the media's, or the media's followed by a dot and anything. Candidates are filtered by
kind first - `.lrc` only for music, the rest only for video - and the longest media name then wins, which
is rule 7b: `film.1.en.srt` goes to `film.1.mkv` when there is one, and a `film.1.mp3` cannot take it. Two
videos with one name both get the link. The language is read only from what follows the media's name,
right to left past `forced`/`sdh`/`cc`/`hi`/`default`, so `The.Office.US.srt` does not become `us`. A
`.sub` with an `.idx` beside it is VobSub - pictures - and is left alone.

**Found by the scan that was already running.** The scanner reported only media and dropped everything
else before it left the walk; it now reports subtitle-like files too, flagged `IsSubtitle`, from the same
walk, so no second pass wakes the discs. Folder discovery is untouched, so a folder holding only subtitles
does not become a container. The indexer keeps those out of the insert batch - a `Subs` folder has no
directory row and would otherwise log a missing parent for each file - and links them **after
reconciliation**, because a move keeps the old row and deletes the new one, and **under the same gate**,
so an unmounted volume cannot look like every subtitle deleted. The match is tried in the subtitle's own
folder first and then in the folder directly above, never further - the maintainer asked for both one
folder down and for a subtitle that arrives a week after its video to be linked by itself, which the
watcher's rescan does. An automatic link is dropped only when its media no longer matches it or its file is
definitely gone. The indexer test for an unreachable folder passes even without the gate, because the
definitely-gone check alone keeps a link whose file is still there; the gate is what covers a volume whose
files really have vanished from the mount point.

**On the wire**, behind `Compatibility.SendSubtitles`, on by default: an extra `res` per linked file after
the media `res` (so a renderer reading the first `res` still gets the film), Samsung's
`sec:CaptionInfoEx` for one of them - an SRT when there is one - and a `CaptionInfo.sec` header on the
media response when the request carries `getCaptionInfo.sec`. Browse makes one batched lookup per page,
and none on a page where no file has a linked subtitle file. The file is served from `fileserver/subtitle/{id}.{ext}`
on the media port; the extension is there for televisions that judge a URL by its ending. The stored path
is re-checked before serving, because it may have come from what an operator typed. Golden wire files are
unchanged: an item with no subtitles is exactly what it was.

**One defect only running it found**: `XmlSerializer` writes an attribute without its prefix when the
attribute's namespace is the element's own, so the first Browse came out as `<sec:CaptionInfoEx
type="srt">`. `Form = XmlSchemaForm.Qualified` makes it `sec:type`, and `DidlSerializerTest` pins the
exact string.

**The file's page** has a *Subtitle files* group for video and music: each link with its language
(editable), whether it was found by name or added by hand, and *Remove*; and an add row with *Check* and
*Add*. A path is accepted in the file's folder or one folder below, never climbing out, never into a folder
the library hides - a temporarily hidden one only while it is shown. Adding one replaces the automatic
links in one transaction, and its language is guessed from the name the same way. Hand-made links are
operator data that *Rebuild index* discards with the files; the Maintenance page says so.

**Has subtitles** (7i, 7j) means a track inside the file or a live linked file. It is a `required` member of
`MediaFileDto`, so none of the three hand-kept projections could leave it silently false - the compiler
named exactly those three the first time it built. *Search files* has a *Subtitles* filter, and the Library
tiles carry a second badge under the kind badge when it is true.

Verified on a throwaway server over a library built for the rules: four links from the first scan
(same folder, one below, the 7b pair, lyrics) and none for the VobSub pair; the DIDL above read back from a
real Browse; the subtitle served as `text/srt`; the header answered; an unknown id and the admin port both
404; in the browser the badges, both sides of the filter, every *Check* refusal, a manual add replacing the
automatic links, a language edit, and an automatic link removed and still removed after a rescan.

**What the review changed before it was committed.** The `/review-all --full` pass on this diff raised
these, all applied:
- **A subtitle swapped for a symlink was served.** `SubtitlePath` is lexical, and both the page's check
  and the file server then followed links on disc: an automatic `film.en.srt` replaced by a link to the
  database stayed linked - the scanner skips links, so the next scan saw the name vanish while
  `IsDefinitelyAbsent` still found the link entry - and was served on the media port without a password.
  `SubtitlePath.ExistsWithoutLinks` now refuses a link as the file and as the one sub-folder, and both
  callers use it. Covered by `SubtitleFileCheckerTest`, which creates real links.
- **`CaptionInfo.sec` was built from the `Host` header**, which the caller chooses, while the DIDL used the
  advertised address. `DidlMapper.ResolveEndpoint` is now the one resolution both use.
- **Windows spellings.** A segment ending in a dot or a space, or containing `~`, is refused: Windows drops
  the first two and resolves an 8.3 name, so each could reach a hidden folder under a name the hidden-folder
  test does not read.
- **At most 8 subtitle resources per item**, so a folder of language variants does not lengthen every
  Browse of it. `CaptionInfoEx` and the header still choose from all of them.
- **`HasSubtitleFiles`** is a second `required` flag beside `HasSubtitles`, linked files only. Browse and
  the header query the links on it: `HasSubtitles` includes embedded tracks, so on an MKV library almost
  every page had queried for nothing. The badge and the search filter keep `HasSubtitles`.
- Smaller: the matcher reads each media file's name stem once per folder rather than once per subtitle
  and media pair; the scanner no longer stats a subtitle file, since linking needs only its name - so an
  empty subtitle file is now linked like any other; the sync looks names up in a set; the "SRT first"
  choice is one `DidlMapper.PreferredCaption` for both callers; and the page's language guess is
  `SubtitleMatcher.GuessLanguage(subtitle, media)`, on the same `BelongsTo` rule the scan uses.
- The Browse-time lookup, `GetForFilesAsync`, now resolves the files' ids first and filters on
  `MediaFileId`, so its plan cannot depend on join order.

**The second full review, before the commit.** A second `/review-all --full` over the fixed diff, with all
17 agents and all 5 skills, found no blocker. Its findings were in the rules for which links a scan keeps,
drops and brings back. Every item below except the last is covered by `SubtitleRepositoryTest`, which
exercises the real repository:
- **A hand-picked link and an automatic one could end up side by side for good.** The sync kept every
  automatic link that still matched before it asked whether its media had a manual one. A scan that read the
  table just before the operator pressed *Add* therefore re-inserted the automatic link, and no later scan
  took it away. The manual test now comes first.
- **Removing a hand-added link could undo itself.** *Remove* deleted a manual row outright. If that file also
  matched by name, the next scan linked it straight back as automatic. *Remove* now leaves the same
  `Removed` marker for both kinds, and the marker goes once its file does. Removing the last hand-picked link
  still lets the automatic ones come back, which is the point of having removed it.
- **A folder excluded after its subtitles were linked kept them for good**, and still offered and served
  them. The scan never walks an excluded folder, so its files are never seen. Their links were therefore
  kept, and probed on disc on every pass, waking that disc to change nothing. The sync now takes the scan's
  `ExcludeFolders` and drops an automatic link into one without probing. A `Removed` marker there stays,
  for when the folder is shown again.
- **A first fill wrote every link in one save**, where the indexer writes in 500s. It now inserts in 500s.
- **A language set on a linked file could not be searched for.** The *Search files* subtitle-language filter
  and its dropdown read only the tracks inside files. Both now include live linked files.
- **`.smi` went out as SMIL** (`application/smil`), an unrelated format. It is SAMI, now `application/x-sami`;
  whether a television accepts that is part of the open television check.
- **The file's page:** a path the filesystem refuses, such as one containing a NUL, used to throw in *Check*
  and end the operator's session. It is now a refusal. A failed write no longer clears what was typed or
  announces a change, and an *Add* for a file that has left the library says so.
- Smaller:
  - `MediaFileDto.HasSubtitles` is computed from a `required` `HasSubtitleTracks` and `HasSubtitleFiles`,
    so the two can no longer disagree, and each projection makes one EXISTS where it made two. The tracks
    half keeps `Count != 0` because CA1860 flags `Any()` there.
  - `SubtitlePath.TryLocate` is the one lexical-then-disc check for both callers.
  - `.Cut`, `.DC`, `.HD` and `.UHD` no longer read as languages.
  - `.ttml` stays unlinkable, now with the reason in the code: it would be served as XML, which a browser
    renders.
  - Stale `using`s in the touched files are gone, and `CaptionInfo.sec` has its own wire-doc.
  - `DlnaServer.UnitTests` moved to `1.1.0926` with this work, after the paragraph above recorded it
    unchanged.
- **The maintainer's rulings on what the review left open:**
  - **A hand-added link no longer outlives its file.** A manual link used to be kept whatever became of its file, so a film moved without its subtitle, or a subtitle deleted by hand, left a link that 404s. A scan now drops a manual link whose file is definitely gone, or which points into an excluded folder, which such a link may never do. Until that scan runs, the file's page marks the link with the reason it cannot be served, for hand-added links only. The film's automatic links then come back one scan later, not in the same pass.
  - **The check-then-serve gap is accepted**, and recorded in `docs/decisions.md` 7b.
  - **No shared expression** for the "not removed" predicate: the hand-kept projections stay as they are.
  - The whole-table read in the sync is recorded as W10 in `docs/decisions.md` 7b.

## 6u. Fourth whole-tree review and the asks around it (2026-09-26, `1.1.0926`)

A fourth `/review-all --full`, this time over the **whole tree** rather than a diff: 18 agents and 5 skills, the suite and a live drive of an isolated copy. Everything below was verified against the code before it was fixed; the report is kept out of the repository, as before. The maintainer asked for every valid finding to be fixed, and for four features alongside.

### Features asked for in the same batch

- **Subtitle filter with kinds.** `MediaFileSearchRequest.HasSubtitles` is a `SubtitlePresence?` - `Yes`, `Embedded`, `Linked`, `No` - rather than a `bool?`. `Embedded` and `Linked` ask whether the file has that kind, not only that kind: the maintainer's ruling was that a film with both may appear under either, but a file with only a linked subtitle must never appear under *embedded*.
- **Subtitle download on the preview page.** `GET /admin/media/subtitles/{id}` on `AdminMediaController` serves the one linked file as itself, or several as `<film>.subtitles.zip` with each entry under its path from the film's folder, so `film.en.srt` and `Subs/film.en.srt` stay apart. Only links `ISubtitleFileChecker` accepts are offered - the same rule the page counts with, so the button's wording (*Download subtitle* / *Download subtitles (zip)*) matches what arrives. Zipped into a temporary file that is deleted as the response closes - `.sub` is a default type and VobSub files run to tens of MB (the pre-commit review below).
- **Dashboard.** `LibraryCountsDto.Subtitles` counts live links of visible files, reached through `Files` like `GetLanguagesAsync` so a hidden folder's links stay hidden. It is not part of `Total`. *Other* moved to its own row, still shown only when a file of no kind exists (the maintainer's ruling, after first asking for it always).
- **Subtitle types setting.** `Library.SubtitleFileExtensions` maps an extension to `Video` (a subtitle) or `Audio` (lyrics), with no default on the property - `DlnaOptionsDefaults` seeds `SubtitleFileExtensionDefaults` only when configuration names none, for the `ExcludeFolders` reason in `CLAUDE.md`. `SubtitleMatcher` and `SubtitlePath` take the map as a parameter, so Core stays free of options. The validator accepts only extensions the catalog knows as subtitles (never TTML) and refuses one that is also a media type. Settings has a *Subtitle types* panel with *Restore the default subtitle types*, which fills the form like its File types twin. **Removing a type** refuses its links at once in serving and in what televisions are offered (`DidlMapper.Offerable`), and the next scan deletes them, hand-added ones included - the same rule as a manual link into an excluded folder; a `Removed` marker stays.

### Findings fixed

- **A metadata timeout was saved as success.** `MediaProcessor` returned `MediaMetadataResult.Empty` on the ffprobe timeout, and only `null` counts as a failure, so the save wiped every stream row and stamped the file done. It returns `null` now. An internal constructor takes the probe as a delegate, because Xabe refuses to run without real binaries before it ever reads the token.
- **A wrong-typed `config.json` value escaped the last-good net.** Reproduced live before the fix: `"DebugMode": "yes"` gave `/health/ready` 500 and an `InvalidOperationException` from `ConfigurationBinder` in every reader. `LastGoodDlnaOptionsMonitor` now also serves last good for an `InvalidOperationException` whose `Source` is the binder's assembly, and nothing else. After the fix the same edit answers 503 "running on the last settings". It had no tests at all; it has four.
- **A share unmounting mid-reconcile could still empty the index.** `FindUnusableSourceFolders` ran once, before a reconcile that pages through every row; an empty mountpoint makes `IsDefinitelyAbsent` take its `DirectoryNotFoundException` arm, which answers "gone". The check now runs again per page that has missing rows, and the rest of the pass stops the moment it fires.
- **Uploads:** form fields are read at most 4 KB and a post carries at most 1000 parts (one huge field was an out-of-memory); the partial file is `<name>.<guid>.uploading`, so same-name uploads cannot delete each other's, and the move honours *keep existing*; a dropped client leaves no partial; the scan is requested before the device is remembered; a name with a control character is refused and every field in `uploadSecurity.log` is escaped; `ValidateUploadFolder` refuses a folder the library excludes. Because partials are now unique, a crashed upload's leftover is no longer overwritten by the next one of that name, so a successful upload removes partials of its own name idle for an hour.
- **Stop discarded a pending Recreate database.** Refused now - 409 on `/manage/stop`, a message on the page - while `IDatabaseResetSignal` is set. Keeping the restart flag instead would have turned Stop into a restart, the very thing `Reset()` exists to prevent.
- **The admin port answered the internet over IPv6.** `AdminSurfaceMiddleware` refuses admin-port requests from off the local network. The socket's own peer is recorded before `UseForwardedHeaders` rewrites it, so the Caddy path on loopback keeps working and a forged `X-Forwarded-For` does not; `X-Original-For` was not usable, since the forwarder leaves a client-sent one alone. A global IPv6 peer in the server's own /64 counts as local. The same `LocalNetworkAddress` helper now also filters SSDP (a reflector otherwise) and caps GENA subscriptions at 8 per device.
- **Large-object-heap churn:** the Dashboard built a sorted copy of every cache key every 5 s for a list it never showed (`ServedFileCache.ListPaths()` is separate now); `DidlSerializer` reserved 1,536 *chars* per object, a 98 KB buffer per full Browse page, on the false belief that a growing StringBuilder copies (it chains chunks). `BrowseResponse` serialises its empty Result once per process.
- **Persistence:** the scan-long context now forgets entities after `UpdateContentAsync` and `MoveOrRenameAsync`, as `InsertAsync` already did; the four delete-then-clear-stamp pairs run in transactions; `DbUpdateException` is unwrapped to its `DbException` where a caller catches the latter; `UploadDeviceRepository` takes the `TimeProvider`.
- **The watcher could loop full scans forever** once inotify ran out of watches. Restarts back off from a minute to 30, and one log line names `fs.inotify.max_user_watches`.
- **Smaller:** a retired metadata or thumbnail half is no longer re-probed when the other half is claimed; `FFmpegProvisioner` reads its flag through `Volatile`; a fatal database initialisation exits 1; `SettleAsync` skips its forced collection while an eviction's is running; `UpnpDeviceRegistry.Resolve` snapshots once; the SSDP listener no longer disposes a semaphore an in-flight reply still releases; `DatabaseReadyMiddleware` passes straight through once ready; thumbnails may hold at most 24 of the fill backlog's 32 slots, so a film asked for after a Browse page is still queued; the admin HEAD now agrees with its GET for a deleted-but-cached file; SVG responses carry `Content-Security-Policy: sandbox`; `/manage/directory/{id}` pages; the Dashboard and Library refresh loops survive a database error.
- **Shape, behaviour-neutral:** one thumbnail ladder (`IMediaContentResolver.ResolveThumbnailAsync`), one frame-thumbnail helper in `MediaProcessor`, `PathSegments.HasDotSegment`, one `LibraryIndexLock` registered as both the index lock and the admin gate, `AddDlnaUpnp`, `ApplyDlnaHeaders`, `GetFavicon` delegating, `PersistenceTestData`.
- **Docs and CI:** `CLAUDE.md` named the wrong port filter; `.env` is kept out of the build context; the remote overlay's process-wide `AllowedHosts` now takes `LAN_HOSTS`, or a television reaching the server by its local address got a 400; `release.yml` builds with read-only permissions and publishes in a separate job; a new architecture test checks the wire-contract docs, and caught `DidlResource.Url`.
- **A test that proved nothing:** `ClearAllThumbnailsAsync_RemovesTheRowAndTheStamp` looked the thumbnail up by the media file's id, so it passed whatever the code did.

### Not applied, and why

- **The single pruned scanner walk** was raised again by two reviewers; section 6i already declined it until it is measured. Still declined.
- **Tighter Kestrel header limits:** the defaults are already the bound, and a dev box's `localhost` cookie jar arriving at this port makes a tighter one a 431 risk.
- **Gating Library's *Recently added* refresh on the change generation:** processing does not mark changes, so a new preview would wait up to ten minutes instead of thirty seconds.
- **`FindByContentStampsAsync` through the `FullPath` index:** an interface change for a bounded cost.
- **The `…Abstractions 10.0.12` pins** came from an unreviewed Dependabot merge (PR #7) with no reason recorded; left for the maintainer.
- **The ffmpeg process possibly outliving its timeout** (Xabe cancels by writing `q`) needs a `ps` check on the NAS, not a code read; it joins the owed soak in 7b.

### The pre-commit review, and what it changed

A second `/review-all --full` over the whole uncommitted change - 18 agents, 5 skills, the suite and a drive of the running server with a film and two linked subtitles - found no blocker. What it raised, all fixed before the commit:

- **Subtitle types accepted any extension that was not media.** `.ttml` renders as a document in a browser, and in the source-folder fallback `dlna.sqlite`, `config.json` and the logs sit inside the library. The validator now accepts only extensions the catalog knows as subtitles, never TTML, and `GetSubtitle` sandboxes a scriptable type as the media controllers already did for SVG.
- **The subtitle zip was built in memory.** It goes to a temporary file, entries that vanish are skipped, duplicates collapse, and a vanished single file is a 404.
- **An upload over the part cap, or with an oversized field after its files, answered 400 although files had landed.** It now reports what arrived, requests the scan and remembers the device; only a post that wrote nothing is refused.
- **A watch rebuild that threw bypassed the backoff this batch added.** It counts as a fault now, and any successful rebuild clears a pending one.
- **Smaller:** subtitle types are read once per Browse; the stale-partial sweep runs once per upload and matches only this server's own partial names; the search page treats an undefined subtitle filter as "any"; *Recently added*'s refresh no longer wipes another message; the log escapes `\` and invisible format characters, and upload names refuse them and Windows device names; GENA counts an IPv6 device by its /64; `FileExtension`, `SubtitleFileCheckerExtensions.Usable`, `SubtitleMatcher.IsLinkablePath` and `SubtitleContentType` each replace two or more copies; `SubtitleFileExtensions` is a `Dictionary`; `/manage/directory` pages its two lists separately; the unpaged `GetChildrenAsync` / `GetByDirectoryAsync` lost their last caller and were removed; the workflows pin actions by commit SHA and `.dockerignore` excludes every `.env` variant.
- **Removing a subtitle type** keeps the documented behaviour (the next scan drops its links, hand-added ones included); Settings now names the removed types in its save message.
- **Not changed:** a Dashboard notice for a halted reconcile or for settings running on last-good values needs a new Core seam, since Admin cannot see the Host; the two HEAD ladders stay separate, as sharing them needs a resolver member. The skeptic's "Stop refused forever" and "stalled upload loses its partial" were checked and are not reachable.

## 6v. The CI workflows split, and a flaky lock test (2026-09-27, product still `1.1.0926`)

Asked for as four workflows: build and test, dependency review, a container build, and a release on a tag. Two of them already existed and one was a job inside another.

- **Dependency review** is new, and **blind to NuGet versions**: `.github/workflows/dependency-review.yml` runs `actions/dependency-review-action` on every pull request, but GitHub's dependency graph does not read `Directory.Packages.props` - the repository's SBOM lists all 28 NuGet packages as `>= 0` - so a version bump is invisible to it and passes. It still lists packages and GitHub Actions entering or leaving. Kept on the maintainer's decision, with the limit written into its header; NuGetAudit (`moderate`, `-warnaserror`) remains the gate that fails a vulnerable package.
- **The container build moved out of `dotnet.yml`** into `docker.yml`, with a path filter over everything the image build reads - including `tests/**`, since restoring the solution needs the test projects, `release-notes.md`, which the Host copies into its output, and `Directory.Build.*` / `NuGet.Config`, which change how it restores. A documentation-only change no longer builds the image; a weekly run and a manual trigger keep a floating base image or Debian ffmpeg from breaking unseen.
- **Build and test** (`dotnet.yml`) and **release** (`release.yml`) were already what was asked for and are unchanged apart from a comment.
- **Stale version wording:** `release.yml`, `.github/SECURITY.md` and the pull-request template still named one `<Version>` in `Directory.Build.props`; each project has carried its own since 2026-09-23.
- **`LibraryIndexLockTest.RunAsync_WithASecondCallerWaiting_DoesNotOverlap` failed once on a GitHub runner** and never locally, not in 5,000 repetitions, pinned to one CPU or under full load. The lock releases its permit a moment before `RunAsync`'s task completes and the waiting caller resumes on the pool, so reading `first.IsCompleted` could catch that gap; the test now flags the end of the first operation itself. `DlnaServer.UnitTests` is at `1.1.0927`.
- **The NAS state** in `CLAUDE.md`, section 8 of [decisions.md](decisions.md) and "Where things stand" above now reads `1.1.0926` at `192.168.1.200`, instead of the `1.0.0` reading of 2026-09-15.
## 6w. Saving settings in Docker, the phone menu, and release tags (2026-09-28, `1.1.0928`)

- **The Settings page could not save inside the container.** `SettingsWriter` writes `config.json.saving` beside `config.json` and renames it over the file, and in the image both sat in `/app`, which belongs to root while the server runs as `PUID`. Outside Docker the binaries' folder belongs to the user running the server, which is why it only failed there. The file's path can now come from `DLNA_CONFIG_FILE`, and the image sets it to `/data/config.json` on the data volume, where a missing file is written with defaults on the first start. The commented `./config.json:/app/config.json` bind mount the compose file suggested was removed: a rename onto a single-file mount fails with `EBUSY`, so it could never have fixed a save. Verified by running the image as uid 1000 and pressing *Save* - the value reached `/data/config.json` and the backup `/data/backup`.
- **`Docker.usage.md` said a mounted `config.json` overrides every `Dlna__` variable. It is the other way round**: `Program` re-adds the environment provider after the file, so a setting both files name follows `docker-compose.yml`, and a value saved on Settings for it does not take effect. The guide and the compose file now say so.
- **The phone menu pushed the page down at the top and overlaid it once scrolled.** The open menu grew the sticky bar in the flow: unscrolled, that moved everything below; stuck, it moved nothing and covered the page. It is now positioned against the bar and always drops over the page. Measured at 390 px wide, scrolled to 0 and to 600: the content moved 0 px in both.
- **Release tags.** A version is tagged when it is left behind, on its last commit - `v1.1.0926` was set on `245ffba` before this batch. Recorded in `docs/development.md`.
- `DlnaServer.Host` and `DlnaServer.Admin` are at `1.1.0928`.

## 6x. Publishing the image, smoke tests, and the security and coverage workflows (2026-09-30, product still `1.1.0928`)

- **The container image is published on a release tag.** `.github/workflows/docker-publish.yml` fires on the same `v*` tag as `release.yml`, pushes `ghcr.io/kopcot/dlnaserver` as the tag and `latest`, and signs the digest keyless with cosign. It started as GitHub's template, which also published on every push, pull request and a daily schedule - that would have rebuilt a version tag over time. `type=semver` was replaced by `type=ref`, because `1.1.0928` carries a leading zero and semver would have produced no tag at all. A new GHCR package is private until it is made public in its settings.
- **A second template, for packaging a WPF or Windows Forms app, was dropped** - there is no desktop project, and its build-and-test half is already `dotnet.yml`.
- **Smoke tests after every build and every publish.** `.github/scripts/smoke-test.sh` is shared by three jobs: `docker.yml` starts the image it just built, `docker-publish.yml` pulls the pushed image by digest, and `release.yml` downloads the archive back from the release and runs it on the bare runtime. Each asks for `/health/ready`, `description.xml`, the admin page, and a 404 for the admin page on the media port. A runner has no television on its network, so SSDP discovery is not tested. `docker.yml` also gained a Buildx layer cache.
- **The container build now scans the image** with Trivy for CRITICAL and HIGH findings that have a fix - the Debian packages and ffmpeg that NuGetAudit cannot see. The database comes from GHCR because the default `mirror.gcr.io` copy answered 404 on the day this was written, and Trivy failed without falling back. The first scan was clean.
- **CodeQL** (`codeql.yml`) analyses the C# buildless with the `security-extended` queries; **`vulnerability-audit.yml`** lists vulnerable NuGet packages daily, because NuGetAudit only runs on a push and a new advisory against an unchanged package went unseen until the next change.
- **Build and test also runs on Windows**, since the development box is Windows and path handling is where the two differ. Formatting and the coverage summary run on Linux only; **coverage is published as the run's job summary** through ReportGenerator, with no third-party account. Unit-test line coverage read 82.6% when it was added.
- **actionlint and zizmor** (`workflow-lint.yml`) lint the workflow files whenever one changes, and **OpenSSF Scorecard** (`scorecard.yml`) scores the repository weekly.

## 6y. A nightly full suite, and tagging and releasing on a version bump (2026-09-30, product still `1.1.0928`)

- **`full-suite.yml` runs everything nightly and on demand** - build and test on both runners with coverage, the container build with its smoke test and Trivy scan, and the NuGet advisory audit - by calling `dotnet.yml`, `docker.yml` and `vulnerability-audit.yml` rather than copying them. Those three gained `workflow_call`, and the weekly schedule of `docker.yml` and the daily one of the audit were folded into it. Their concurrency groups gained a literal, because a called workflow's `github.workflow` is the caller's name and the three would otherwise have cancelled one another.
- **`tag-release.yml` tags a version when it is left behind**, which had been done by hand: on a push to `main` that changes the host `<Version>`, it walks the push's first-parent history, tags the commit before each version change `v<old version>` through the API, and calls `release.yml` and `docker-publish.yml` with the tag. A tag pushed with the workflow token starts no other workflow, so both gained a `tag` input and read `TAG` instead of the triggering ref; pushing a tag by hand still works. Dry-run against the history, it put `v1.1.0926` on `245ffba`, the commit that had been tagged by hand - and caught that a project from before 2026-09-23, carrying no `<Version>` of its own, would have produced a tag named `v`.
- **The image tag is now `type=raw` from `TAG`**, since `type=ref` would read `main` when called.
- **zizmor's `self-repository` finding is suppressed on the five reusable-workflow calls.** It asks for the `$/...` form GitHub added in July 2026, but actionlint 1.7.12 rejects that form, and the risk it guards against - a `./` action loaded from files an earlier step wrote - does not reach a job with no steps. Recorded in the workflows README.
- **`.github/workflows/README.md`** explains every workflow, the release flow, the smoke test, local linting and the one-off settings.
- **`codeql.yml` was removed again.** The pull-request checks showed `Analyze (csharp)` and `Analyze (actions)` from GitHub's CodeQL default setup, which was already on, and GitHub rejects a CodeQL workflow's results while it is. Default setup was switched to the *Extended* query suite instead, which is what the workflow had added. The same check found that branch protection still requires `Build and test` and `Container builds`, neither of which a job reports any more; the workflows README carries the replacement.

## 6z. Admin UI tests in a browser (2026-11-10, product still `1.3.1110`)

- **`tests/DlnaServer.UiTests` drives the admin pages in headless Chrome** with Selenium.WebDriver 4.52.0, against the real Host started as its own process from its build output - two free ports, a temporary `config.json`, database and media tree; when the run ends the Host is stopped through `/manage/stop` - killed only if that fails - and the folder deleted. 23 tests: every parameter-free page renders its heading without the error notice, the stylesheet loads, the navigation links every page and not the switched-off upload page, the library walks from a source folder to a file's page and on to its photo, both searches find only what they asked for, a saved setting survives a reload and shows on About, the temporary folder switch toggles back, a restart is armed and cancelled, and the upload page is off. Nothing destructive is ever confirmed. Decided in [ADR 0038](ADR/0038-admin-ui-tests-drive-the-real-host.md), which also says why it runs on Linux only in CI.
- **Selectors are tags, ids, link addresses and visible text, never a CSS class**, so the admin reskin that follows cannot break a test the pages still pass.
- **Five mutations were run** in a throwaway worktree, one at a time - the Search folders link removed from the navigation, Save made a no-op, Maintenance's interactive render mode dropped, the media-file URL broken, About made to throw - and each turned its test red. The search, folder-listing, hidden-folder and upload tests were not mutated. The two traps they cost are in [decisions.md](decisions.md) section 7, "Test traps found the hard way".
- **1,189 tests pass** (496 unit, 648 integration, 22 architecture, 23 admin UI). The 1,111 this file carried had gone stale: the integration project had grown from 593 to 648.
- `DlnaServer.UiTests` starts at `1.1.1110`. No other project changed.
- **The review that followed, the same day, tightened what the tests prove.** The heading check only saw the prerendered page, so a page that throws once its circuit runs passed it: every fixture now reads the browser console and fails on an error, and the interactive pages wait for their circuit to connect first - proved by making the Dashboard, then the Preview page, throw after their first render. Links and buttons are asserted *displayed*, not merely present, and the navigation test follows a link - proved by hiding one menu entry with CSS. Every click runs through `ActUntil`, asserts that a wait already enforced were folded into the wait's own message, and the hidden-folder switch is put back in a tear-down. The Host is started and stopped exception-safely, without the caller's `Dlna__*` or URL settings, on two ports that cannot coincide, and is found through the Host project's own `TargetPath`. A unit test case whose name held an escape character was skipped by every filtered run, so the Windows leg ran 495 unit tests; it now has a `TestName`. Both build jobs got a 30-minute timeout, and ADR 0038 records that `release.yml` runs the UI tests on purpose. `DlnaServer.UnitTests` moves to `1.1.1110`.

## 6za. The admin UI restyled from the server's own icon (2026-11-10, `2.0.1110`)

- **The admin stylesheet was restyled in the direction the maintainer chose** - "clean modern": neutral greys, one accent colour, soft cards with a subtle shadow, generous spacing, the system font, light and dark - **with every colour and shape taken from the server's own icons**, so the pages and the icon a television shows read as one product. The device icon (`large.png`) now sits beside the name in the sidebar, and the current menu item is one of its light-blue bands. Which token comes from which icon, the contrast of each pair and the rule that a new colour comes from the icons are [ADR 0039](ADR/0039-admin-colours-and-shape-come-from-the-device-icon.md).
- **Accessibility, measured:** every text pair passes WCAG AA in both themes (lowest, light theme: the failure notice on its tint, 4.75; warning text on the page ground, 4.89; secondary text on the page ground, 4.93). Control borders moved from the hairline colour (about 1.2:1) to an `--edge` token at 3.3-3.7:1 for WCAG 1.4.11. Links in running text take the accent instead of the browser's blue and visited purple. One `:focus-visible` ring everywhere, drawn inside a scrolling box so its edges are not clipped, placeholders in the muted colour (the browser's grey was about 4:1), hover transitions only under `prefers-reduced-motion: no-preference`, and stat labels and table headings no longer upper-cased. The phone menu was driven by keyboard at 390 px: Tab reaches the hidden checkbox and rings the menu button, Space opens it, Tab walks the links with the ring, Enter navigates and the menu closes.
- **Markup:** one `img` in `MainLayout`'s brand bar. Inputs in editable table rows and the minute and hour boxes on Temporary settings and Maintenance got the field treatment; they had been the browser's own.
- **Virtualize row heights were measured after the change and are unchanged** - 41.5 Library folder, 59.5 folder search. The Recently-served path rows measure 33 (31 on a phone) against an `ItemSize` of 32.5, and did so on the base stylesheet too: pre-existing, left alone.
- **The README screenshots were retaken** on a generated demo library at `C:\DemoMedia`, the same neutral path as before, with `FriendlyName` set and About left out.
- Major bump on the maintainer's decision ("reskinning application mean a new major version 2.0"): `DlnaServer.Host` and `DlnaServer.Admin` to `2.0.1110`, release notes `## 2.0`, `.github/SECURITY.md` supports `2.0.x` only. No other project changed. UI tests 23/23 three times; nothing in them had to change.

## 6zb. Fixes on the 2.0 restyle, from its review and a click-through in Chrome (2026-11-10, `2.0.1110`)

The restyle's `/review-all` raised no blocker; the maintainer took every suggestion, and a click-through of every page in Chrome at desktop and phone width, light and dark, found what reading the code had not. All of it landed under the same version.

- **The Recently-served path row is exactly its `ItemSize` at every width** - 33px, pinned in CSS. It drew 33 on a desktop and 31 on a phone against an `ItemSize` of 32.5, and collapsed table borders made the first row half a pixel shorter than the rest (section 7, *Virtualization*).
- **Review polish:** `button.danger` gained a resting style; the filled buttons darken with `filter: brightness(.9)` on hover instead of the `opacity` that lightened them (light `--go` had fallen to 4.42:1); a `--navy` token; the phone menu is a `details` disclosure rather than a hidden checkbox; the lightbox stage draws a keyboard focus ring; the number inputs that had no name have one. Contrast of the new pairs is in ADR 0039.
- **Click-through findings:** provenance tooltips are anchored to their value with CSS anchor positioning - `position: fixed` with no offsets had kept them where the value was when the page was laid out, so they vanished on scrolling; the reconnect banner is supplied by `App.razor` and drawn in the page's colours; a `.tagdump` table stacks on a phone; `dl.meta` breaks only over-long tokens; the collapse chevron is larger.
- **Television traffic moved from Maintenance to Temporary settings**, on the maintainer's call ("it will block traffic only temporary for set of time"): it lapses after 1 to 72 hours and is never written to `config.json`, the same class of setting as the two already there - the move section 6l anticipated. The menu is unchanged. The page logs each block and unblock, a UI test drives *Block* and *Unblock now* with a tear-down that unblocks, Help names the button correctly (*Block*, not *Pause televisions*) and says the server keeps announcing itself over SSDP while televisions get 503, and the Dashboard's paused notice links to the page.
- **An action's result is shown beside the button that caused it** (maintainer's choice, of three offered). Maintenance, Temporary settings and Recently served draw each message in the panel whose buttons produced it, and Settings under its Save bar - including a refused save. The top of a page keeps only a failure while it loads. Every message had been at the top, off the screen for any panel below the first.
- **An upload's report is above the form**, so the page the browser comes back to shows it without scrolling; on a phone it had been below the fold. **A refused upload goes back to the upload page** with the reason, through the same 303 and report as a finished one - `UploadReport.Refusal` - and is logged; it had been a bare 400 whose text the browser showed on a blank page at `/admin/upload/files`.
- **The photo viewer keeps the keyboard inside it** (the maintainer chose trapping focus for modals). Tab used to walk out of the overlay into the sidebar behind it, unseen. Any overlay carrying `.modal` now hides the rest of the layout with `visibility`, which an element can turn back on for itself, so the overlay alone stays focusable and readable; the viewer is a `dialog` with `aria-modal`. Pure CSS, built at the layout level so the delete confirmation planned next reuses it - with the limit that it blanks the page behind, so that overlay has to be opaque too.
- **Smaller click-through findings:** *Change file type* clears a compatibility profile that the old type offered and the new one does not, instead of saving it with the new type (a name typed by hand that no type offers is kept); *Search files* makes its size and width boxes plain text boxes and refuses a value that is not a whole number with a message on the field - `1.5` used to fail to parse silently, and the search ran with no size filter at all; an unknown `/admin` address or a malformed identifier renders the admin *Not found* page with a 404 (`UnknownAddress`, a catch-all, and the shared `PageNotFound`) instead of an empty 404 - the router's own `NotFound` never renders under a static router - and an unknown folder says *Folder not found* with a 404 rather than showing an empty library; *Rebuild all metadata* counts the files that will be read again, where it had counted only the rows its update changed and said "0 file(s)" straight after an earlier rebuild. A POST to an unknown admin address now meets the catch-all's antiforgery check and gets a 400 rather than a 404 - nothing there reads a body.
- **A second click-through, after the fixes, found three more and they are fixed too:** the new Settings Save bar covered a field the keyboard had just moved to (`scroll-padding-bottom` now keeps it clear); a provenance tooltip near a phone's right edge ran off the screen, because neither starting at the value nor ending at it fitted (a last `@position-try` spans the screen under the value); and a long folder path in a panel heading or on its own line ran out of its card on a phone (`overflow-wrap: anywhere`). The sweep then reported nothing on any page in either width or theme beyond the photo viewer's deliberate full-screen button over its own link.
- **The devil's-advocate pass over the fixes** found the profile rule too eager (it also cleared a name typed by hand), that a `type=number` box hands over an empty value for input it cannot parse itself - so the size filter could still vanish silently - the rebuild count including files under `ExcludeFolders` that the queue never reads, a refused-save message without a height cap in the sticky bar, and an operator-facing claim ("stays in their list of sources") the code does not support, since `description.xml` is blocked too. All fixed in the same batch.

## 6zc. The deployment files audited, and a fresh container that finds its media (2026-11-14, `2.0.1114`)

All fifteen findings of the deployment audit of 2026-11-10, plus review finding M-2 of 2026-10-26, in one batch.

- **The image's `HEALTHCHECK` asks `/health/ready` instead of `/manage/database`** (maintainer's choice). Readiness is 200 only once the database has migrated and `config.json` validates, so a container whose settings were refused now reports *unhealthy* - verified in a throwaway container: healthy on a fresh volume, the probe failing with 503 once `AdminPort` was edited to equal `Port`, 200 again once it was put back. **`/health/ready` is not exempt from the television-traffic block** (`ApiBlockingMiddleware` exempts `/manage` and the admin surface only, and `/manage/database` had been exempt by that accident), so a container also reports *unhealthy* for as long as a block from Temporary settings lasts. `restart: unless-stopped` does not act on health, so nothing restarts. The operator docs did not in fact say so, and section 6zd exempts `/health*` from the block instead.
- **M-2: a new QNAP volume served `/app`.** `config.json` lives at `/data/config.json` (`DLNA_CONFIG_FILE`), and a missing one is written from code defaults, which name no source folder - so with `Dlna__Library__SourceFolders__0` commented out (6421157, 2026-09-30, "take the source folder from config.json") a fresh install served the application folder. The line is back, so on the QNAP the media folder is set in `docker-compose.yml` again and the Settings page cannot change it. The image's `COPY` of the repository's `config.json` to `/app/config.json` is gone: nothing read it, and the comments in all three deployments that said "index 0 overwrites the shipped config.json" described that file.
- **The application-folder fallback also excludes `logs`**, through `Program.LogFolderName`, which the Serilog sinks now use too. The log folder sits inside the application folder on the NAS and as the `/app/logs` volume in the image, so the watch reported every log line as a change. Verified in the container: `excludeFolders` reads `.@__thumb, @Recycle, thumbnails, Resources, logs`. The database was left unexcluded because it is a file, not a folder - right about the file, wrong about the consequence: in the application folder its `-wal`/`-shm` writes still scheduled scans. Section 6zd ignores changes to file types the library does not index.
- **MikroTik:** `remote-image=ghcr.io/kopcot/dlnaserver:latest` and no router-wide `registry-url` (maintainer's choice); `*.rsc` is pinned to LF in `.gitattributes`. **Caddy:** `pull_policy: always`, since `caddy:2-alpine` is a tag and was never refreshed (maintainer's choice). **admin-remote** pins the two database memory settings folder 1 uses, gained an *Update* section, and its ADR 0036 wording now matches `Docker.usage.md`; the Caddyfile names the socket peer alongside the local port as what confinement keys on.
- **Wording:** `Docker.usage.md` names the QNAP admin port (25003), a bcrypt cost of 12 in its example hash, how ffmpeg is actually updated (a rebuild on a newer base image re-runs the `apt-get` layer; a cached layer does not), the remote-admin stack rather than an "overlay", and a troubleshooting row for an *unhealthy* container. The QNAP README updates with `docker compose up --build -d`, and the QNAP compose no longer claims its `FileCache` switches match the tree. `NasBuild.usage.txt` no longer says startup fails when `ExcludeFolders` lacks the thumbnail folder - `DlnaOptionsDefaults` adds it.
- **1,204 tests pass** (498 unit, 660 integration, 22 architecture, 24 admin UI). `DlnaServer.Host` to `2.0.1114`, `DlnaServer.IntegrationTests` to `1.1.1114`; no other project changed.

## 6zd. The deployment batch reviewed: a seeded media folder, a health check a block cannot fail (2026-11-14, `2.0.1114`)

Review fixes for section 6zc, on the same day, so the product version stays `2.0.1114`.

- **The image seeds `/media` instead of the QNAP compose overriding it** (maintainer's choice). `DLNA_INITIAL_SOURCE_FOLDER=/media` in the Dockerfile is read only on the path that writes a missing `config.json`, so a new volume serves its media mount and the Settings page owns the folder from then on, as 6421157 intended; an existing file is never touched, and a file replaced because it was unusable is not seeded either - its folders are in the backup. The QNAP compose no longer sets `Dlna__Library__SourceFolders__0`. The remote-admin compose and the MikroTik script still do, with comments saying what the operator sees: the Settings page shows `/media` again after every save until the line is removed. Outside the image the variable is unset and the application-folder fallback is unchanged.
- **`/health` and `/health/ready` are exempt from the television-traffic block** (maintainer's choice), so a block no longer marks the container *unhealthy*; `/admin/health` already was. `Docker.usage.md` now says nothing restarts an unhealthy container and that a restart-on-unhealthy tool is not supported - a restart would lift the block, which lives only in memory.
- **The fallback's exclusions are full paths under the application folder.** The Settings page saves the post-configured list back into `config.json`, so a bare `logs` or `Resources` saved while the fallback was in force then hid every folder of that name in the library named next. A file saved that way earlier keeps its bare entries; the release note says so. It named only `logs` and `Resources` at first - the earlier fallback saved a bare `thumbnails` too, which section 6ze adds.
- **The watcher ignores changes to file types the library does not index**, in `FileWatcherHostedService.Drain` rather than in `FileSystemChangeWatcher.Publish`: the host already reads the options there, so no package or interface change was needed. The types are the scanner's own - the configured map, the built-in catalog and the subtitle types. Deletes are always kept, because a deleted folder cannot be told from a file and folder names carry dots, and a rename is kept when either end is an indexed type. This fixed the logs, and writes to the database's `-wal`/`-shm` and to `config.json`, scheduling scans when the application folder is the library - but not their deletes, and it dropped a VobSub `.idx` the scanner reads. Section 6ze closes both.
- **Wording:** the release note no longer claims the remote-admin stack pins the QNAP's memory settings (it pins the two database ones) or that Caddy is fetched on every start (it is fetched on `docker compose up`); the remote-admin README names `--pull missing` for a Docker Hub outage; the MikroTik README gains *Upgrading from the earlier script*; the Caddyfile, the compose memory comments, `.dockerignore`, `docs/architecture.md` (three health endpoints) and `CLAUDE.md` (the NAS was last seen on `1.1.0926`) are corrected.
- **1,225 tests pass** (498 unit, 681 integration, 22 architecture, 24 admin UI). No project version changed: `DlnaServer.Host` and `DlnaServer.IntegrationTests` were already at their `.1114`.

## 6ze. The watcher's filter, finished: the server's own files, `.idx`, and folders (2026-11-14, `2.0.1114`)

Fixes from the re-review of section 6zd, on the same day, so the product version stays `2.0.1114` - which is already tagged and released, so these commits wait for a later day's bump before they are pushed (`tag-release.yml` skips an existing tag).

- **Every event on the server's own files is dropped, deletes included.** SQLite deletes its `-wal` and `-shm` whenever the last connection closes - after `ClearAllPools` and when the pool prunes - and 6zd kept every delete, so with the application folder as the library each close scheduled a full pass that reopened the database and recreated them. `ServerOwnedFiles` resolves, once, the database file from the connection string the server opens plus its `-wal`/`-shm`/`-journal`, `config.json` from the path the server reads (so `DLNA_CONFIG_FILE` is followed) plus its `.saving` temporary, and the `backup/<name>.` backups of both; `FileWatcherHostedService.Drain` drops those before the delete rule and logs `LogIgnoredServerFileChange` (EventId 8, Trace). A rename is dropped only when both ends are the server's own. Not done through `ExcludeFolders`, which holds folders and is written back by the Settings page.
- **A VobSub `.idx` reaches the scan again.** The watcher asked the configured subtitle map, which has no `.idx`; the scanner asks `SubtitleMatcher.IsScanned`, which adds it. The watcher now calls the same predicate. Its media test is still its own - the configured map plus the whole catalog, a superset of what the scanner indexes - because sharing the scanner's would mean building a `LibraryScanRequest` on every drain, and a superset can only cost a pass, never miss one.
- **A content change reported for a folder is dropped**, in `FileSystemChangeWatcher.PublishChanged` (`LogFolderChangeIgnored`, EventId 6, Trace). Windows raises `Changed` on a folder for every entry created inside it, beside the entry's own event, so a junk file dropped into a media folder cost a pass on a Windows box. A folder's create, rename and delete still go through.
- **A replaced `config.json` stays unseeded** (decision kept), and the startup warning now says `DLNA_INITIAL_SOURCE_FOLDER` was not applied and that the folders are restored from the backup by hand; `Docker.usage.md` section 3 and the QNAP README say the same.
- **Wording:** the release note and 6zd name all three bare entries the old fallback could save - `thumbnails`, `Resources`, `logs` - and no longer claim more than was fixed; `docs/configuration.md` says a full-path exclusion also matches the same segment run deeper in another path (kept as documented); the `_defaultExclusions`, readiness-probe and `IsCurrentValid` remarks are corrected (reading `CurrentValue` does not validate again - the options cache validates once per change of the file); the four log sinks share one size constant; the NAS line here and in `decisions.md` says it was last seen on `1.1.0926`.
- **1,240 tests pass** (500 unit, 694 integration, 22 architecture, 24 admin UI). `DlnaServer.Media` and `DlnaServer.UnitTests` to `1.1.1114`; `DlnaServer.Host` and `DlnaServer.IntegrationTests` were already at their `.1114`.

## 6zf. Review findings W-1 to W-26, first group (2026-11-14, `2.0.1114`)

The warnings from the 2026-10-26 review, re-verified at `38a54fb` and fixed one batch at a time, on the same day as 6ze - so the product version stays `2.0.1114`, and these commits wait for a later day's Host bump before they are pushed.

- **W-1: a preview is never made or adopted through a link.** The `.@__thumb` folder sits inside a source folder anyone with write access to the share can fill. `File.WriteAllBytes` followed a link planted under a preview's name and overwrote its target as the server's user, and adoption read the target and served it as a preview. `MediaProcessor.GenerateThumbnailAsync` now refuses, before adoption and before ffmpeg writes its frame, a target that is a link or sits in a linked folder (`ImageThumbnailGenerator.IsLinked`, logged as `LogLinkedThumbnailRefused`, EventId 10, Warning), and `Generate` writes a `CreateNew` temporary beside the target and renames it over, which replaces a link rather than following it and never leaves a truncated preview to adopt. A link swapped in between the frame's delete and ffmpeg's write is not covered; that window is ffmpeg's own. Serving a preview already on disc - `MediaContentResolver` and `FileServerController` - still opens its path with no link check, so a preview swapped for a link after it was made is served; that is [ADR 0028](ADR/0028-check-then-open-gap-accepted.md)'s accepted check-then-open limit (corrected in 6zg - this bullet first said a preview is never *read* through a link).
- **W-6: ffmpeg is never pointed at a playlist, and reads only local files.** `.m3u` (`audio/x-mpequrl`) is a list of addresses that ffprobe would open, and Xabe's `GetMediaInfo` builds its own arguments, so nothing could be added to them. `MediaProcessor` now returns an empty metadata result for a playlist - recorded like an image's, so it is not probed again - and no thumbnail (`LogPlaylistNotProbed`, EventId 11, Debug). The arguments that are ours - the container-tag probe and both frame conversions - carry `-protocol_whitelist file` before the input (maintainer's choice D7: replacing `GetMediaInfo` with our own probe was out of proportion). Checked by hand against the bundled ffmpeg 6.1 that the probe still returns its tags and the conversion still writes its frame; the exploit itself was not reproduced.
- **W-3: a late or empty source folder is picked up once it is ready.** The unattached-folder retry rebuilt the watch but asked for no pass, so files already in a share that mounted late raised no event and stayed unindexed until a restart; and an empty mountpoint attached, so it was never retried at all, and its watch stayed on the directory the share then mounted over. `FileWatcherHostedService` now keeps the folders that attached and passed `ISourceFolderChecker` as present and non-empty; while any configured folder is not among them it checks again every minute, rebuilds only when one has become ready (a folder that is meant to be empty is not torn down each minute) or is still unattached, and requests a full pass when a retry made one ready (`LogSourceFoldersRecovered`, EventId 9, Information; `LogSourceFoldersStillNotReady`, EventId 10, Debug). A configuration change or a fault still asks for its own pass. Run on Windows with a folder created 20 seconds after start-up: its file was indexed a minute later. The inotify side of the mountpoint case is BELIEVED, not reproduced.
- **W-7, containment half: a root source folder covers what is on it.** `Path.TrimEndingDirectorySeparator` keeps the separator of `/` and `D:\`, so every `folder + separator` test built `//` or `D:\` and matched nothing: the directory reconcile removed every folder under such a root on each pass (a cascade, and new `PublicId`s on the next), the nesting check kept a folder on the root as a second root, a first fill under it was dated from the clock, and the Library page's recursive scope seeked an empty range. `StoredPath.IsUnder` (Core) is the one boundary test - the folder itself, or a separator after it, or a folder that already ends in one, ordinal, either separator - and `LibraryIndexer.IsUnderFirstFillRoot`, `NormaliseSourceFolders`, `IsInsideAnySourceFolder` and `UploadDestination.TryResolve` call it; `MediaFileRepository`'s subtree range trims the separator first, as `AnyUnderPathAsync` already did. On Linux a folder name holding a literal `\` now counts as two segments there too, as it already did in `PathExclusion`. The breaker half (B6b) is separate.
- **W-11 was already fixed** by 6zd/6ze (`FileWatcherHostedService.Drain` drops events for file types the library does not index), so its batch had nothing left to do.
- **1,263 tests pass** after this group (519 unit, 698 integration, 22 architecture, 24 admin UI). `DlnaServer.Core` and `DlnaServer.Persistence` to `1.1.1114`; `DlnaServer.Host`, `DlnaServer.Media`, `DlnaServer.UnitTests` and `DlnaServer.IntegrationTests` were already at their `.1114`. Next: the W-7 breaker (B6b), then W-10, W-9 and the rest.

## 6zg. The first group's review: W-7 carried to the three places it missed (2026-11-15, `2.0.1115`)

A simplified review of 6zf (`71f4ba7..20287a7`) found that `StoredPath.IsUnder` changed which roots are accepted while three companions still assumed a root never ends in a separator. Fixed with a test written first for each, all three seen failing before the fix.

- **The upload link check covers the first folder under a root.** `UploadDestination.HasLinkedSegment` walked the path from `root.Length + 1`, so under `D:\` or `/` it probed `D:\edia` for `D:\Media`, found nothing and checked no link - a regression of 6zf, which first let a sub-folder under a root through, and never released. It now walks `Path.GetRelativePath(root, resolved)`. The tests use the link each system already ships on its root - `C:\Documents and Settings` on Windows, the merged-`/usr` links on Linux - and ignore themselves where there is none.
- **A root source folder is listed.** `MediaDirectoryRepository.ExcludeWithoutVisibleMedia` appended a separator to the folder's path untrimmed, so `/` built the range `//`..`/0` and the root vanished from the source-root listing - the whole library, for a television and for the admin UI. The three copies of the subtree range (that one, `MediaFileRepository.AnyUnderPathAsync` and the recursive scope in `ResolveScopeAsync`) are now one, `SubtreeRange` in Persistence: `Of` for a path known as a value, `WithAnyFileBeneath` for the correlated query where the folder's path is a column, trimmed in SQL with `rtrim`. Non-root paths carry no trailing separator, so for them the range is unchanged.
- **The validator accepts an upload folder under a root source folder.** `DlnaOptionsValidator` still tested `StartsWith(sourceRoot + separator)` and refused to boot over a destination the upload page accepts; it calls `StoredPath.IsUnder`. The thumbnail-cache check further down keeps its `StartsWith` - `Thumbnails.CacheDirectory` is unused while `SubFolderName` is required, and converting it could newly refuse to boot over the default cache folder under a root source folder - and its comment no longer claims the two checks are identical.
- **Wording:** the release note and 6zf no longer say a preview is never *read* through a link: one is never made or adopted through one, and serving a preview already on disc falls under [ADR 0028](ADR/0028-check-then-open-gap-accepted.md). `decisions.md` section 7b records that the preview link check looks at the file and its own folder once.
- Deferred from that review: S1 (the probe Xabe builds, the maintainer's decision D7), S3, S4, S5 and the personal-rule notes.
- **1,272 tests pass** (525 unit, 701 integration, 22 architecture, 24 admin UI). `DlnaServer.Host` to `2.0.1115`; `DlnaServer.Core`, `DlnaServer.Persistence`, `DlnaServer.UnitTests` and `DlnaServer.IntegrationTests` to `1.1.1115`.

## 6zh. W-7's removal breaker (2026-11-28, `2.1.1128`)

B6b of the W batch plan, on the maintainer's decision D1 and his answers of 2026-11-28: files and folders count together, the override's Maintenance button is a commit of its own, and rows outside every configured source folder are covered by the limit rather than exempt from it.

- **A pass that would empty part of a source folder holds its removals back.** When one pass would remove more than 25 % of a group's indexed rows and at least 200 of them, it removes nothing in that group - no file or folder row, no pruned leaf, no dropped subtitle link - and logs an Error (`LibraryIndexer` EventId 16). A group is a configured source folder with everything beneath it. The unusable-folder gate never saw this case: a nested mount that fails leaves an empty folder behind while the source folder itself stays readable, and every row under it reads as definitely absent. Inserts, moves and content updates go ahead.
- **Collect, decide, then delete.** Both walks used to delete page by page, so neither knew the total before its first delete. `ReconcileFilesAsync` and `ReconcileDirectoriesAsync` now collect identifiers and row counts per group (`RemovalTally`, nested in `LibraryIndexer`), `HoldBackMassRemovals` decides once per pass, and `RemoveCollectedAsync` deletes in 500-row chunks with the unusable-folder re-check before each chunk. A moved row visited again under its new path is not counted twice. The cost is a longer window between "seen absent" and "deleted" - recorded in `decisions.md` section 7b.
- **Rows outside every source folder are one more group** (EventId 20). A source folder taken out of the configuration, or narrowed, takes everything under it by cascade, so the file rows still on disc under an uncovered folder count toward that group's removals; such a group is usually 100 % removed and trips at 200 rows. On the application-folder fallback the coverage rule is suspended as before, and only rows genuinely gone count.
- **`POST /manage/allowNextDeletions` lets the next pass through, once, and requests it** (`ManageController` EventId 9, Warning with the caller's address). The override is `IDeletionBreakerOverride` in `Core.Hosting`, in memory, registered inside the container so a restart disarms it. The next pass that reaches the check consumes it even when nothing would trip (EventId 18), so it cannot wait for a later incident; a group it let through logs EventId 17, one within the limit EventId 19 (Debug).
- [ADR 0040](ADR/0040-removal-limit-is-two-constants.md): the limit is two constants, not settings, and covers rows outside every source folder. `docs/architecture.md` gains the override node and its three edges; `operations.md` and `troubleshooting.md` describe the endpoint and the Error line.
- Tests: the indexer's breaker against real trees and SQLite - a vanished nested mount held back with its subtitle link, the boundaries of `IsMassDeletion`, under 200 rows and under a quarter still removed, folders counted, the override once, consumed when idle, one root tripping while another reconciles, inserts and updates while tripped, a source folder leaving the configuration (held back, let through, small), the fallback, a root turning unusable before the delete phase, two passes racing for one override - plus the override's own race and the endpoint. The unreadable-folder test pins that a folder below the root which will not answer is never "absent"; it runs on Linux only, because NTFS bypasses traverse checking.
- **The Maintenance button, a commit of its own.** A *Removals held back* panel on Maintenance arms the same override and requests the same scan behind a confirming click (`Maintenance` EventId 1, Warning - a circuit has no caller address), and EventIds 16 and 20 name it. `ConfirmActionPair`'s second action is optional now, so the panel reuses it rather than a one-button copy; `IDeletionBreakerOverride` joins the seams table in `decisions.md` section 7, the architecture picture gains the admin UI's edge, Help and `operations.md` describe the panel, and `admin-components.md` is refreshed. A UI test arms and confirms it; the page has no read-back of the override, so a handler that skipped `Arm()` would pass it - the `/manage` endpoint's test covers the same two calls. The same commit adds the one breaker test the first commit's falsifier asked for: a folder renamed during a mass removal counts its rows once.
- **1,301 tests pass** (529 unit, 725 integration, 22 architecture, 25 admin UI); the unreadable-folder test is skipped on Windows and ran on Linux. `DlnaServer.Host` to `2.1.1128` - the Minor bump due since 2026-11-24 - with `## 2.1` in the release notes and `.github/SECURITY.md` supporting `2.1.x` only; `DlnaServer.Core`, `DlnaServer.UnitTests`, `DlnaServer.IntegrationTests` and `DlnaServer.UiTests` to `1.1.1128`; `DlnaServer.Admin` to `2.0.1128`.

## 6zi. The removal breaker's review fixes (2026-11-28, `2.1.1128`)

A simplified review of 6zh (`7c19ce3..cf099ba`) raised two Warnings and ten Suggestions; the maintainer had all of them fixed, with his decisions of the same day on the override, the listings and the basis. A devil's-advocate pass over the fixes added the cut-short log and the window below.

- **The override is taken at the start of the next pass** (`IndexUnderGateAsync`, under the index lock), not by the pass that reaches the removal check. Before, an override armed during an outage survived every pass the unusable-folder gate stopped and waved through whatever the first ungated pass found - a nested mount still down, say - and a pass already walking when it was armed could take it from the one requested. A pass that stops before the check now spends it unused and says why (EventId 22, Warning); one that takes it says so (EventId 21); and one whose removal it let through but a halt then cut short says the override is spent and the removal unfinished (EventId 24, Warning) - it is still not re-armed. EventId 17 no longer claims the removal happened: it is logged before the deletes, which a halt can still stop.
- **A held-back source folder taken out of the settings is no longer listed as one.** Before, it stayed at the top of Browse and the Library page until someone found EventId 20, because the source-root listing reads `IsSourceRoot`. The breaker clears that flag for the uncovered group's roots when it holds the group back (EventId 23), keeping every row; `IndexedDirectoryDto` carries the flag for that. Lookup by identifier is unchanged, so a renderer mid-stream is not cut off - the same exemption `ExcludeFolders` has - and configuring the folder again sets the flag back. On the application-folder fallback nothing changes. Its files still show in the flat listings, and a pass stopped before the removal check - another source folder unusable - does not hide it: both are open work in `decisions.md` section 7b.
- **Rows whose absence cannot be told count in the uncovered group.** Such a row hit `continue` uncounted while the cascade still took it, so a source folder taken out of the configuration while part of it was unreadable could tally 13 rows and remove 263. Every row the group would lose that is not collected as gone counts as cascaded; the redundant `info.Exists` went with it.
- **The basis stays the whole source folder**, on the maintainer's decision. The release note, the troubleshooting page and the panel no longer promise nested-mount protection unconditionally, a test pins that a vanish of about a tenth of the root is removed, and detecting a failed sub-folder on its own is open work in section 7b.
- Smaller: `ConfirmActionPair` throws when `SecondLabel` is set without `SecondConfirmLabel`; each group's removals are deleted in chunks straight from its tally rather than copied into one more list; a gone row's group is resolved once; prune and the subtitle predicate skip the group lookup when nothing is held back; `IsInsideAnySourceFolder` is gone - the tally already answered coverage - and ADR 0017 and the validator comment point at `FindRemovalGroup`; `/manage/allowNextDeletions` answers JSON like its sibling state changes; a comment records that the denominator runs slightly high, toward not tripping.
- Readability: one name for the concept, the removal limit (`IsOverRemovalLimit`, `HoldBackRemovalsOverTheLimit`, `RemovalLimitMinimumRows`/`MaximumPercent`; "safety limit" and "mass-removal limit" gone), `FilesToDelete`/`DirectoriesToDelete`, a named `MayUnlink`, stale comments after the collect/delete split, the button label quoted in EventIds 16 and 20; the tests take the override and the log recorder from the fixture one way and assert EventIds by name.
- `docs/architecture.md` gains the admin UI's `requests a scan` edge to `ScanSignal`, missing since before 6zh, and the picture is re-rendered.
- Tests: a gated pass spends the override; a halt cutting short a removal it let through says so; a held-back source folder leaves the listing and comes back when configured; a partly unreadable folder taken out of the configuration counts every row it would take; a tenth of the root vanishing is removed; an emptied folder in a held-back root is not pruned; `ConfirmActionPair`'s pairing; the endpoint's JSON. The duplicate boundary case went.
- **1,309 tests pass** (529 unit, 733 integration, 22 architecture, 25 admin UI). `DlnaServer.Persistence` to `1.1.1128`; every other project touched was already at its 2026-11-28 version.

## 6zj. A source folder taken out of the settings leaves the listing at once (2026-11-28, `2.1.1128`)

The devil's advocate of 6zi found the stored flag behind "a held-back source folder is no longer listed" worked only for a pass that reached the removal check, and left the folder's files in the flat listings. The maintainer chose, the same day, "Filter root listing only": the source-folder listing shows only folders under a configured source folder, with no stored flag; on the application-folder fallback the folders kept from before are hidden too; the flat listings stay as recorded open work.

- **`MediaDirectoryRepository.GetSourceRootsAsync` keeps only the rows under a source folder configured when it is read.** Browse's root and the Library page both read it, so a folder taken out of the settings leaves both as soon as the settings change and comes back as soon as they name it again - no scan, held back or not, whatever stopped the last pass. Configured folders are resolved the way the indexer stores them (`GetFullPath`, trailing separator trimmed, so the fallback's `AppContext.BaseDirectory` matches its row) and compared with `StoredPath.IsUnder`, so a root such as `/` or `D:\` covers everything on it and `/media` does not cover `/media2`. Filtered after the query, one row per source folder. A listing that leaves something out logs it once, at Debug, with the paths (the repository's EventId 1); lookup by identifier and path is unfiltered as before.
- **The stored-flag mechanism is gone**: `LibraryIndexer.HideHeldBackSourceRootsAsync`, `RemovalTally.StaleSourceRoots`, `IndexedDirectoryDto.IsSourceRoot` and its two projections, and EventId 23, which is retired rather than reused. A flag already cleared by 6zi's build is set back by the next scan if the folder is configured (`RerootKnownDirectoriesAsync`), and is irrelevant otherwise.
- **On the application-folder fallback the folders kept from before are no longer listed**, as the decision accepted; their rows are kept as before. `configuration.md` and the release note say so.
- The flat listings - recently added, both searches, the language filters - still show the files under such a folder until the override removes them: `decisions.md` section 7b. The subtree basis for the removal limit is queued right after B7 there.
- Tests: the repository leaves a folder no longer configured out and lists it again when configured, still looks it up by identifier, lists the fallback root and not the roots kept from before it, lists a root below a configured folder but not a prefix sibling, and lists a root source folder (`/` where it is a root, `D:\` where it is one; the children half of both cases runs everywhere); the indexer's held-back test now checks the listing before any scan, while held back and once configured again; a fallback pass keeps the old root's rows without listing it; a television's Browse root drops and regains the container with the settings alone. A source folder written with a trailing separator - and forward slashes on Windows - is listed as the root the indexer stored, which pins the listing and the indexer to one resolution. The debug line names the configured folders as compared beside the ones left out. Moving that resolution into Core, shared by the indexer, the watcher and the listing, was raised by the devil's advocate and left for the maintainer.
- **1,315 tests pass** (532 unit, 736 integration, 22 architecture, 25 admin UI); the unreadable-folder test is skipped on Windows. Every project touched was already at its 2026-11-28 version.

## 6zk. The admin UI tests on Chrome 158, and the Dependabot follow-up (2026-11-28, product still `2.1.1128`)

- **Every admin UI test failed from the 2026-11-28 nightly on**, on CI and locally: Chrome 158 logs `blazor.web.js`'s `unload` listener as a console error, and the tests fail on any console error. `AdminBrowser` starts Chrome with `--disable-features=DeprecateUnload`; [ADR 0035](ADR/0035-ci-cd-failures-and-their-fixes.md) entry 22, the trap in `decisions.md` section 7, a line in ADR 0038. `release.yml` failed on the same tests, so `v2.1.1128` is tagged and not released; these commits are the same day's, so they wait for a later day's Host bump before they are pushed. `DlnaServer.UiTests` was already at `1.1.1128`.
- **The patch half of Dependabot's PR #55, by hand**: EF Core Design and Sqlite 9.0.23, Microsoft.NET.Test.Sdk 18.12.0. The PR also moved `Microsoft.Extensions.DependencyInjection.Abstractions` and `Logging.Abstractions` to 11.0.0, which do not support `net8.0` and fail the `-warnaserror` build, as do #52 and #56; those stay at 10.0.14, and the three PRs are left for the maintainer to close. Every lock file regenerated with `--force-evaluate`; `THIRD-PARTY-NOTICES.md` follows `Directory.Packages.props`, `coverlet.collector` 10.1.1 included, which PR #57 left at 10.1.0. No project version or release note: a dependency bump, as the earlier Dependabot merges.
- **Dependabot proposes no major of `Microsoft.Extensions.*`, `System.*` or EF Core any more** (`version-update:semver-major` ignores beside the `System.Security.Cryptography.Xml` one): each follows a .NET major and needs net10, while the solution stays on `net8.0`. [ADR 0035](ADR/0035-ci-cd-failures-and-their-fixes.md) entry 23 and its rule table.
- **The ignore rules did not hold, and `main` went red on NU1004**: Dependabot's PR #66, opened after them, moved `Serilog.AspNetCore` to 11.0.0 - no rule covered it - and pinned both abstractions at 11.0.0 as its peers; on `net8.0` Serilog.AspNetCore 11 resolves its `netstandard2.0` group, which brings ASP.NET Core 2.3 abstractions and the 11.x `Microsoft.Extensions.*` line. #66 and #65 refreshed only the directly-referencing projects' lock files, and #64-#66 were all merged with a red build. `.github/dependabot.yml` now ignores `Serilog.AspNetCore` majors too. The three are back at 10.0.14 and 10.0.0; #64's `Selenium.WebDriver` 4.53.0 and #65's SkiaSharp pair at 4.157.0 stay. Every lock file regenerated with `--force-evaluate`, and `THIRD-PARTY-NOTICES.md` follows. [ADR 0035](ADR/0035-ci-cd-failures-and-their-fixes.md) entry 23. No project version or release note: a dependency pin.

## 6zl. Every database query tagged with the method that sends it (2026-11-29, `2.1.1129`)

The maintainer asked for `.TagWith()` on every database query "so it will be easier to handle debugging", and approved the plan's recommendations the same day: inline `nameof` tags, the untaggable commands excluded by an ADR rather than rewritten by an interceptor, a test-only guard, the slow-query gap fixed first, no new setting.

- **A slow `ExecuteUpdate`, `ExecuteDelete` or raw statement is logged now.** They finish on EF Core's async non-query path, which `SlowQueryInterceptor` left to its base class, so none of them could ever reach `logs/slowQuery.log`; `NonQueryExecutedAsync` now reports like the other three overrides. A test builds the executed event with an 80 ms duration against the 50 ms threshold rather than timing a statement.
- **Every LINQ query, `ExecuteUpdate` and `ExecuteDelete` carries `.TagWith(nameof(Class) + "." + nameof(Method))`** right before its terminal call - 87 sites in `DlnaServer.Persistence`, all of the inventory taken at `ee28e4c`. EF writes it as the first line of the command, `-- MediaFileRepository.GetByPathAsync`, so a slow-query entry and a failed-command error name the method. The three `ExecuteSqlRawAsync` statements in `IndexMaintenance` carry the same text as a comment line inside the SQL. The shared query builders are not tagged, their callers are. `SaveChanges` (15 sites), `BeginTransactionAsync` (5), the two migration calls and the raw-connection PRAGMAs (3) cannot carry a tag and are excluded: [ADR 0041](ADR/0041-database-commands-tagged-with-class-and-method.md).
- **`UntaggedCommandGuard`** (unit tests only) sits on every `SqliteTestDatabase` context and on `DatabaseInitializerTest`'s, and throws on any command that does not start with `-- ` unless it is `SaveChanges` or `Migrations`. Turning it on failed 34 tests, every one on a read the test code sends itself; those reads, 32 with the one in `DatabaseInitializerTest`, are tagged `test`. `QueryTagTest` pins the exact first line for a read, an `ExecuteUpdate`, a raw PRAGMA and an `ExecuteDelete`.
- **`FailingUpdateInterceptor` matches `CommandSource.ExecuteUpdate`**, not text starting with `UPDATE`, which a tagged command no longer does. `BulkUpdate`, the name the plan used, is the same value and obsolete in EF Core 9 - the trap is in `decisions.md` section 7.
- **Coverage, checked once and not committed:** with the guard and the slow-query interceptor recording every command's first line, the unit and integration suites between them ran a tagged command from every one of the 71 methods that hold the 90 tagged sites, and the integration suite sent no untagged command outside `SaveChanges` and migrations. The integration tests do not carry the guard, so a query only they run would not be caught by it.
- **Seeing every command is the existing logging override**, not a new setting: `Microsoft.EntityFrameworkCore.Database.Command` at `Debug` under `Logging:LogLevel`, now in `troubleshooting.md`. Checked on a throwaway host with a temporary database, configuration and media folder: with the server's own level at Information, `logs/app.log` carried every command - 81 `Executed DbCommand` entries in the first minute - each with its tag and its parameters shown as `?`.
- **1,317 tests pass** (534 unit, 736 integration, 22 architecture, 25 admin UI); the unreadable-folder test is skipped on Windows. `DlnaServer.Persistence` and `DlnaServer.UnitTests` to `1.1.1129`; `DlnaServer.Host` to `2.1.1129`, which has no source change of its own and ships the changed `DlnaServer.Persistence` - the bump that releases the 29 commits since `v2.1.1128`, which was tagged and never released (section 6zk).

## 6zm. Review fixes for 6zj and 6zl (2026-11-29, `2.1.1129`)

The re-review of the B6b fixes and the review of the query tags raised findings the maintainer approved in full on 2026-11-29 ("fix all"), together with a resync when the configuration moves the watch, dropping the unused `Microsoft.AspNetCore.Mvc.Testing` pin and applying Dependabot's PR #68 by hand.

- **`UntaggedCommandGuard` runs in the integration tests too.** The fixtures that build a real database register it through `AddGuardedDlnaPersistence`, which calls `AddDlnaPersistence` and appends the guard with `ConfigureDbContext<DlnaDbContext>`; `GuardedPersistenceTest` pins that the guard joins the two production interceptors instead of replacing them. No production signature changed - only an `InternalsVisibleTo` for `DlnaServer.IntegrationTests`, which the internal `DlnaDbContext` needs - and the guard is compiled in as a linked file. The integration tests send no query of their own, so nothing needed a `test` tag. The `decisions.md` section 7b entry that said this needed a production signature is closed.
- **The guard throws its own exception type.** It threw `InvalidOperationException`, which three repository tests expect from a failed write - so an untagged query on one of those paths turned the test's failure into a pass. Its message now names the fix for each case: `TagWith` for LINQ, a `-- Class.Method` line for raw SQL, `.TagWith("test")` for test code. Its six execute overrides are one `CommandInitialized` override, which EF raises for every kind of execution once the text is set, keeping the `SaveChanges`/`Migrations` allow-list.
- **The slow-query line reads `(threshold 50 ms): -- Class.Method ...`**; the dash before the command made a tagged one render as `- -- Class.Method`. `troubleshooting.md` now says the Debug override logs an `Executing` and an `Executed` entry per command, and `decisions.md` section 3c no longer claims the reference logged slow bulk statements - its `PerformanceInterceptor` overrides only the reader events.
- The six tags that sat on their terminal call's line in `MediaFileRepository` are on their own line like the rest, and `QueryTagTest` says why its read assertion is `StartWith`.
- **Changing the source folders or exclusions now starts a scan** (re-review R1, a regression from 6zj). Since the source-folder listing filters on read, narrowing `/media` to `/media/Films` - or splitting it - left Browse's root and the Library page empty until something re-rooted `/media/Films`, which only a pass does, and nothing asked for one: `FileWatcherHostedService.RefreshWatch` rebuilt the watch and requested a pass only after a late folder's retry, while its own comment said a configuration change asked for its own. It now requests one whenever the rebuild is for a configuration change, before the rebuild so a `Restart` that throws keeps the request, and logs it (`FileWatcherHostedService` EventId 11, Information). The rebuild tests asserted the old silence and assert the request now; `Browse_TheRootAfterASourceFolderIsNarrowed_ListsTheNarrowedFolderWithoutAManualScan` runs the watcher's real loop over a fake watch and waits for `Films` at a television's root. `DlnaServer.Host` was already `2.1.1129`. No new caller: the watcher asks its own watch for the pass, as the retry already did, so `architecture.md` is unchanged.
- **A failure or cancellation that stops a removal the override let through is logged** (R2): it spends the override as a halt does, and is not re-armed, but only a halt said so (EventId 24). The removal is wrapped so such a failure logs `LibraryIndexer` EventId 25 (Warning, with the exception) on its way out; `IndexAsync_WhenAFailureStopsARemovalTheOverrideLetThrough_SaysItIsSpent` throws from the source-folder re-check before the first delete chunk.
- Smaller items from the same re-review: `isOverrideArmed` and `isOverrideDecided` are `isOverrideTaken` and `isOverrideChecked`, and a comment says `overrideStopReason` completes EventId 22's template (R3); the local `filesToDelete`, which counted cascaded rows and shadowed the tally's list, is `fileRowsToDelete`, and the integer `group` loops are `groupIndex`; the "breaker" wording is gone from `LibraryIndexerTest` (R4); `CreateProvider` registers the fixture's own override, so arming it reaches every pass the fixture runs (R5); the `IDeletionBreakerOverride` remarks name the group outside every source folder (R6); twelve test calls pass their `CancellationToken` by name. **R7 was not applied**: pre-sizing `RemovalTally.FilesToDelete` to `BatchSize` (500) grows it 500, 1,000, 2,000, 4,000, 8,000, so the list reaches the Large Object Heap above 4,000 ids instead of above 4,096 - any list of more than about 5,300 `Guid`s is on it whatever its growth path - and every tally would allocate 8 KB up front with nothing to remove. The devil's advocate of this batch showed it; the finding was arithmetic, not a measurement.
- **The unused `Microsoft.AspNetCore.Mvc.Testing` pin is gone from `Directory.Packages.props`.** No project referenced it and no lock file resolved it; its one cost was a security-review question about whether Dependabot ignores its majors. `THIRD-PARTY-NOTICES.md` loses the paragraph explaining it, and `decisions.md` section 7 says the first host test puts it back. `--force-evaluate` rewrote five lock files, all for the project versions bumped to `1.1.1129` since `ee28e4c` - a locked restore does not check those, so nothing failed. No project version or release note: a dependency pin.
- **`Microsoft.Extensions.Caching.Memory`, `DependencyInjection.Abstractions` and `Logging.Abstractions` to 10.0.15**, by hand, superseding Dependabot's PR #68: it moved only the two abstractions and refreshed only `DlnaServer.Media`'s lock file, so its build failed on NU1004 ([ADR 0035](ADR/0035-ci-cd-failures-and-their-fixes.md) entry 15, which now lists its two runs), and it left `Caching.Memory` on 10.0.14. All three stay on the 10.0 line, and each 10.0.15 package carries a `net8.0` group and `lib/net8.0` asset (read from the nuspecs). Every lock file regenerated with `--force-evaluate` - seven rewritten, with `Caching.Abstractions`, `Options`, `Primitives` and `System.Diagnostics.DiagnosticSource` following to 10.0.15 - and `THIRD-PARTY-NOTICES.md` follows `Directory.Packages.props`, MIT as before. No project version or release note: a dependency bump.
- **1,323 tests pass** (534 unit, 742 integration, 22 architecture, 25 admin UI); the unreadable-folder test is skipped on Windows. `DlnaServer.Core` and `DlnaServer.IntegrationTests` to `1.1.1129`; `DlnaServer.Host`, `DlnaServer.Persistence` and `DlnaServer.UnitTests` were already there.

## 6zn. The settings scan waits for the saves to stop (2026-11-29, `2.1.1129`)

The devil's-advocate review of 6zm found that its settings scan ran straight after every save. The maintainer approved its fix on 2026-11-29: "Coalesce 10 s + folders only".

- **A settings change schedules its scan through the watcher's coalesce window.** 6zm requested a pass at once for every rebuild a configuration change caused. A narrowing done over several saves could then run a pass between two of them, delete a group of fewer than 200 rows (under the removal limit) and index it again with new `PublicId`s. `FileWatcherHostedService.RefreshWatch` now stamps the same two timestamps a settled file change does, so the pass runs once the changes have been quiet for 10 seconds. A save restarts the 2-minute cap as well, or a long import waiting in the window would run the pass between two saves; at worst that holds the import's pass back by one more cap. No new timer: it is `ScanIfDueAsync`'s existing window, and still decided before the rebuild, so a `Restart` that throws keeps the pass. Saves more than 10 seconds apart still get a pass each, which is what the 10-second window buys and no more.
- **A resync the watch asks for while a pass is waiting in the window is left to that pass.** A settings change during a fault backoff satisfies the fault, and the dead watch's resync request then ran a full pass on the next tick - between saves - and the waiting pass 10 seconds later. The waiting pass is a full pass too, so the request is answered by it. A pass only a settings change scheduled no longer logs EventId 1 as `0 watched path(s) have settled`.
- **Only a changed set of source folders or a removed exclusion schedules one.** An added exclusion hides on read and needs no pass, and a reordered list changes nothing indexed; the watch is still rebuilt for both. Exclusions compare ordinally, so an entry rewritten with the other separator or another case counts as removed and costs one harmless pass.
- **Each decision is logged:** `FileWatcherHostedService` EventId 11 says a scan was scheduled and why, EventId 12 that none was because the change was a reorder or only added exclusions, and EventId 13 that a change was folded into a scan already waiting. All three are Information; 6zm's EventId 11 was never released, so the number is reused.
- `FileWatcherHostedServiceTest`: two saves six seconds apart run one pass, 10 seconds after the second; an added exclusion moves the watch and runs no pass, and neither does a reorder of either list; a removed exclusion and a narrowed or split source folder run one; a save late in a waiting import restarts the cap; a rebuild that throws still runs the pass. The deferred resync sits in `ExecuteAsync`'s loop, which the fixture cannot fast-forward, and has no test. `Browse_TheRootAfterASourceFolderIsNarrowed_ListsTheNarrowedFolderWithoutAManualScan` waits up to 40 seconds for the pass, which now comes about 12 seconds after the change. The two late-folder retry tests count resyncs from zero again, since the first build no longer requests one.
- Two test leftovers from the same review: `QueryTagTest.CommandCapture` is one `CommandInitialized` override like `UntaggedCommandGuard`, and the narrowed-root Browse test records the watcher's log - `RecordingLoggerProvider` entries now carry their exception - so a pass that fails, the untagged-command guard throwing inside it say, ends the wait as a named Error instead of a 40-second timeout over an empty root.
- **1,328 tests pass** (534 unit, 747 integration, 22 architecture, 25 admin UI); the unreadable-folder test is skipped on Windows. `DlnaServer.Host` and `DlnaServer.IntegrationTests` were already `2.1.1129` and `1.1.1129`. No new caller, so `architecture.md` is unchanged.

## 6zo. The MikroTik deployment: folders, root, recovery, a re-import-safe script, and `Europe/Bratislava` (2026-11-29, product still `2.1.1129`)

An outside review of `deploy/docker-compose/3-MikroTik-hAP-be3-Media/`, checked against the repository. The maintainer chose three items on 2026-11-29: "README: folders, root, recovery", "Re-import-safe script", "TZ to Europe/Bratislava". Nothing in it has run on a router; the README's banner stays.

- **The README creates and checks `usb1/tmp`, `usb1/dlna`, `usb1/dlna/data` and `usb1/dlna/logs` before the import**, with `/file/add type=directory` from the RouterOS manual's *Files* page, one level per line because the page does not say a missing parent is created. The manual's *Container* page says a missing mount source is filled from the image on first use, and the image's `/data` and `/app/logs` are empty, so this changes nothing the server sees; it says nothing about a missing `tmpdir`. It gains *Running as root* - what `user=0:0` costs, and that the RouterOS container properties have no equivalent of the `cap_drop: ALL` and `no-new-privileges:true` folder 1 sets - and *After a crash or a router reboot*: the status flags, the RouterOS log and the server's own log files, and what the USB disk keeps.
- **`dlna-server.rsc` is safe to import twice.** Every `add` - the veth, its bridge port, the three mounts, the nine environment entries and the container - runs only when `:if ([:len [<menu>/find <key>=<value>]] = 0)` finds no entry: by name for the veth and the container, by `interface` for the bridge port, by `list` with `dst` or `key` for the mounts and environment entries. `:if`, `:len` and `find`, which takes the same arguments as `set`, are from the manual's *Scripting* page; the combined pattern is the forum's, not the manual's. `/container/config/set` was already repeatable, and the script adds no address or firewall entry. An existing entry is left as it is - except the container, which the update removes and the import adds again from the script, and `tmpdir` and `memory-high`, set on every import - so the README's *Updating* is now stop, wait for `stopped`, remove, re-import - with `set` for a value changed since the first import - and *Upgrading from the earlier script* re-imports instead of repeating the `/container/add` line.
- **`TZ` defaults to `Europe/Bratislava` in all three deployments** - both `.env.example` files, both compose defaults and the MikroTik script; `Europe/Prague` is named nowhere else in the repository. In the published image (tzdata `2026f-0+deb12u1`) `/usr/share/zoneinfo/Europe/Bratislava` is a link to `Prague` and `date` prints the same time under both, so the server's clock does not move and `release-notes.md` gains nothing. A router that already imported the script keeps `Europe/Prague`, which a re-import leaves alone; it is the same zone. `docker compose config` resolves `TZ: Europe/Bratislava` for both compose files.

## 6zp. Removal tallies in batch-sized chunks, off the Large Object Heap (2026-11-29, `2.1.1129`)

6zm left R7 unapplied. The maintainer asked for a real fix on 2026-11-29 ("Find a real fix (keep large removal tallies off the LOH another way)") and approved option (d) of its plan: "Approve (d) as planned".

- **`LibraryIndexer.RemovalTally` collects its ids in chunks of `BatchSize` (500).** `FilesToDelete` and `DirectoriesToDelete` are `FileChunks` and `DirectoryChunks`, each a `List<List<Guid>>` whose chunks are created at capacity 500 - 8,000 bytes, far below the 85,000 of the Large Object Heap - plus the two counts the removal limit and its log lines read. `AddFile` and `AddDirectory` go through one `Append`, which starts a new chunk when the last one is full. `RemoveCollectedAsync` passes each chunk straight to the repository instead of copying a `GetRange` of a flat list, so each chunk is one delete batch: the same ids, in the same order, in the same batches, with the source-folder re-check before each one, and the totals ADR 0040 needs still known before the first delete. No log line changed. `RemovalTally` is `internal` for the capacity test.
- **Why it was worth doing: a held-back group is collected again on every pass.** ADR 0040 holds back a nested folder whose mount fails when it is more than a quarter of its source folder - 6,375 or more ids on a 25,500-file root - and that is the normal state until the operator arms the override. At 6,375 ids the flat list put one 131 KB array on the Large Object Heap on every pass, about 38 MB a day at a pass every 5 minutes, and a group the size of a whole 25,500-file root put three there, about 917 KB a pass; all of it counts against the gen2 budget. The chunked tally allocates about 412 KB for 25,500 ids and nothing on the Large Object Heap. A source folder taken out of the configuration is not such a case: its files are still on disc and count as `CascadedRows`, an integer, so only its folders become ids. Measured with a throwaway console in Release on .NET 8, reading each list's backing array after every `Add`.
- **On the threshold**, 6zm's R7 text left as written: a flat `List<Guid>` with default doubling reaches the Large Object Heap at its **4,097th** id, when it grows from 4,096 to 8,192 (131 KB), as 6zm says. The "about 5,300" its handoff carried is the bound for an exactly sized array (85,000 / 16), not the point a growing list gets there.
- `LibraryIndexerTest`: `RemovalTally_WhenItHoldsALibrarysWorthOfIds_KeepsEveryChunkOffTheLargeObjectHeap` adds 25,500 file and 25,500 folder ids and asserts every chunk's `Capacity * 16` is under 85,000, that every chunk holds exactly one batch of 500, the counts, and the order; `IndexAsync_WhenTheOverrideLetsMoreThanOneBatchGo_RemovesEveryFile` removes 1,201 files - three chunks, 500, 500 and 201 - through the override. No test had removed more than 250 rows, so the delete loop had never run past its first chunk. It keeps one file, because an emptied root removes nothing.
- Two leftovers from 6zn, in their own commit: `configuration.md`'s *What each setting costs to change* says which settings changes start a scan - an added or removed source folder or a removed exclusion, once settings saves and file changes have been quiet for 10 seconds and at most 2 minutes after the last save, with a large removal still held back by the removal limit - and that an added exclusion or a reorder starts none; and the narrowed-root Browse test's fake watch is `SilentWatch` instead of `ResyncRecordingWatch`, a rename only.
- **1,330 tests pass** (534 unit, 749 integration, 22 architecture, 25 admin UI); the unreadable-folder test is skipped on Windows. `DlnaServer.Host` and `DlnaServer.IntegrationTests` were already `2.1.1129` and `1.1.1129`. No new caller, so `architecture.md` is unchanged; no release note, because an operator would not notice it.

## 6zq. The two `Language` indexes dropped, `HasSubtitleTracks` as one `EXISTS`, and the default audio track pinned (2026-11-29, product still `2.1.1129`)

An external audit raised two findings on the listing projections, and W9 had waited since 2026-09-08 for a query plan. A planner measured all of it on a throwaway database before anything changed; the maintainer approved its plan on 2026-11-29 ("Approve all 3 commits"), the subtitle change on the condition "Yes, with a measurement", and a Host bump only if the work landed on a later day ("Yes, bump Host"). It landed the same day, so the product version stays `2.1.1129` - which means it is in no release yet: `v2.1.1129` is already tagged, and the push that ships these commits needs the next day's Host bump first.

- **The measurement database.** Built by `Database.Migrate()` from the repository's migrations, so every index was the production one, and filled with synthetic data: 25,000 files in 100 folders, 60 % video with 1-3 audio tracks and 0-3 subtitle tracks, 30 % music, 10 % pictures, 37,891 `AudioStreams` and 18,570 `SubtitleStreams` rows, `.@__thumb` and `@Recycle` hidden. Timings are medians through EF with materialisation, without statistics and after `ANALYZE`. Created and deleted under the session's scratch folder; no real `dlna.sqlite` was opened.
- **W9 closed: `IX_AudioStreams_Language` and `IX_SubtitleStreams_Language` are gone**, through `20261129153432_DropLanguageIndexes`, the fourth migration on top of `InitialSchema`. SQLite named them in one production query only, `GetLanguagesAsync`, and that query ran slower with them: audio 110.7 against 27.3 ms, subtitles 55.1 against 32.6 ms, and still slower with 90 % of the languages NULL. Both language filters in `SearchAsync` correlate on `MediaFileId` and had the same plan either way. The plans were read on the synthetic database rather than the real one W9 asked for, which the maintainer accepted; the full table is in [performance.md](performance.md) under "Database queries". The `(IsExcludedFromCache, FullPath)` partial-index question that decisions.md 7b had attached to W9 is not decided by this and stays open there.
- **The migration was proved three ways.** `dotnet ef migrations has-pending-model-changes` reports no changes after it. Every repository test builds its database from the migrations, the new one included. And a throwaway file migrated to `AddSubtitleFiles`, given a file with one audio and one subtitle track, then opened through `DatabaseInitializer.InitializeAsync` came back `Opened` with one migration applied, no backup file, the two indexes gone, and the row with its `PublicId` and both tracks intact - so a deployment upgrades in place, with no rescan.
- **`HasSubtitleTracks` is `f.Subtitles.Any()` in all three projections.** `Count != 0` compiled to `(SELECT COUNT(*) ...) <> 0 OR (SELECT COUNT(*) ...) IS NULL`, so a file without subtitles paid for both counts; `Any()` is one `EXISTS`. Timed interleaved with a `Count`-to-`Count` control as the noise floor, in two runs, it was faster in all ten listing scenarios, by 2-4 %: Browse 50 rows 3.08 to 2.99 ms, the 1,000-row search 23.8 to 22.9 ms and 20.9 to 20.1 ms after `ANALYZE`, against a control spread of 0.01-0.4 ms. Results were identical row for row. CA1860 flags `Any()` there - the reason section 6t kept `Count != 0` - and is disabled on those three lines only, since it is an in-memory rule and EF never calls `Count`. The search page's *Has subtitles* filter still uses `Count` and was not measured.
- **The default audio track is pinned in every copy of the projection.** `MediaFileRepositoryTest.ListingProjections_DescribeTheDefaultAudioTrack` stores two tracks on a video with no duration of its own and reads the file through `ProjectFiles` (`GetByPathAsync`), `SearchAsync` and `GetWithDetailsAsync`: with the second track flagged, all four values - `AudioCodec`, `AudioChannels`, `AudioSampleRate` and the fallback `Duration` - come from it; with no flag, from the lowest stream index. `ListingProjections_ReportWhetherTheFileHasSubtitleTracks` does the same for `HasSubtitleTracks` with and without an embedded track; nothing asserted that field before.
- **The audit's other finding was measured and declined, as [ADR 0042](ADR/0042-default-audio-track-resolved-per-column.md).** The four default-track subqueries stay: rewritten with a `let`-style anonymous type EF 9 emits byte-identical SQL, whose timing spread (up to 0.57 ms on a 50-row Browse) is larger than the 0.1-0.3 ms a real single-lookup join saves, and the `(MediaFileId, IsDefault DESC, StreamIndex)` index only removes a three-row sort while costing about 30 % more on audio inserts.
- **1,334 tests pass** (538 unit, 749 integration, 22 architecture, 25 admin UI); the unreadable-folder test is skipped on Windows. `DlnaServer.Persistence` and `DlnaServer.UnitTests` were already `1.1.1129`. No new component or caller, so `architecture.md` is unchanged; no release note, because an operator would not notice two dropped indexes beyond the search page's language lists loading a few tens of milliseconds sooner.

## 6zr. The re-check before a later delete chunk tested, tally counts read from the chunks, and the MikroTik script on the 7.26 manual (2026-11-29, product still `2.1.1129`)

The open questions 6zo and 6zp left, answered by the maintainer on 2026-11-29: "Re-check test", "Counts from the chunks", "envlist= -> envlists=", "Banner link update", "Offer /container/repull", "restart-policy=on-failure". It landed the same day, so no version moves and, like 6zq, it is in no release until the next day's Host bump: `v2.1.1129` is already tagged.

- **The source-folder re-check before a later delete chunk is pinned.** Every test that halted the delete phase had a single chunk, so skipping the re-check before the second and later chunks went unnoticed. `IndexAsync_WhenTheRootTurnsUnusableAfterTheFirstDeleteChunk_RemovesOnlyThatChunk` removes a 1,201-file folder through the override with a checker that answers usable six times - the gate, three file pages, one folder page and the first chunk - and expects 500 files and no folder removed. With the re-check skipped after the first chunk it removes all 1,201.
- **`RemovalTally`'s counts are read from its chunks.** `FilesToDeleteCount` and `DirectoriesToDeleteCount` sum the chunk sizes on every read instead of being separate counters beside them, so a count can no longer disagree with the ids that are deleted; a pass reads them a few times over at most a few dozen chunks. `FileChunks` and `DirectoryChunks` are `IReadOnlyList<List<Guid>>` over private lists, so only `AddFile` and `AddDirectory` add chunks; the chunks themselves stay `List<Guid>` for the capacity test, and a count can no longer drift whatever is added to one. Same ids, same order, same batches; no log line changed. The XML-doc `cref`s the handoff named as stale already pointed at the two count properties, and no `cref` anywhere names `FilesToDelete` or `DirectoriesToDelete`.
- **`dlna-server.rsc` names the env list `envlists=dlna`**, the spelling of the RouterOS 7.26 container reference and of the current *Container* page's examples; the frozen help.mikrotik.com page the script was written against spells it `envlist`. No guard looks the property up - the container is found by `name` - so nothing else changes with it. The README banner links the current [Container](https://manual.mikrotik.com/docs/containers/) page instead of the frozen one, and says which properties were checked against 7.26.
- **The container is added with `restart-policy=on-failure`**, one of `no`, `on-failure` and `always` in the 7.26 reference, which names no RouterOS version that brings it - so an older router may reject it. *Install* says what to do if the import stops on it or on `envlists`: delete the property, or spell it `envlist`, and import again, which skips everything already added. *After a crash or a router reboot* no longer says no restart policy is set: it describes the policy, `restart-count`, and that a container added by the earlier script has none until a re-import or a `/container/set`, which restarts a running container - a repull keeps the entry without one. The defaults `restart-max-count` `0` and `restart-interval` `0s` are not explained by the reference, so the README asks the operator to confirm `restart-count` rises after a crash.
- **_Updating_ offers `/container/repull dlna-server` first**, as the update that keeps the container entry and, by inference rather than from the manual, every property changed on it by hand: stop, wait for `stopped`, repull, start. The manual lists it as "download and extract the image again" and gives no RouterOS version for it, and its own reference page has no description; the container is stopped first because the manual does not say whether it must be. Re-importing stays, for taking the script's own changes.
- Nothing in the MikroTik folder has run on a router: RouterOS behaviour stays believed and the README's *Not yet run on the device* banner stays. No release note, since that deployment is untested and an operator of the other two notices nothing.
- **1,335 tests pass** (538 unit, 750 integration, 22 architecture, 25 admin UI); the unreadable-folder test is skipped on Windows. `DlnaServer.Host` and `DlnaServer.IntegrationTests` were already `2.1.1129` and `1.1.1129`. No new caller, so `architecture.md` is unchanged; no release note, because an operator would not notice it.

## 6zs. A Settings save returns once the saved values are served (2026-11-29, product still `2.1.1129`)

Release run 46267899555 for `v2.1.1129` failed on the admin UI test `Save_ChangedModelName_PersistsAndShowsOnAbout`: after a successful save, a freshly opened Settings page showed `1.0.0.0` where `UiTest model` had been saved. The maintainer's decision: "Product fix -> v2.1.1130: Fix SaveAsync to return only once the new values are served, plus an integration test." It landed on 2026-11-29, so no Host version moves: like 6zq and 6zr it reaches a release only with the next day's Host bump to `2.1.1130`, since `v2.1.1129` is already tagged.

- **The cause was in the product.** `SettingsWriter.SaveAsync` moved the new `config.json` into place and returned; the options changed only when the JSON provider's file watcher fired, a `FileSystemWatcher` event plus 250 ms later on another thread. The Settings page meanwhile said "reloaded straight away", and a page opened next read `CurrentValue` from before the save. Reproduced in an integration test: `SaveAsync` followed by `CurrentValue` returned the old value in 50 runs out of 50.
- **`SaveAsync` now calls the `config.json` provider's `Load()` after the move**, inside the same lock, and then reads `LastGoodDlnaOptionsMonitor.CurrentValue` and `IsCurrentValid`. That is the last-good provider's overridden load, so a failed read keeps the previous values; its reload token raises the root's, which evicts the options cache. Only that provider is reloaded - `IConfigurationRoot.Reload()`, the first version, also reloaded `appsettings.json` and the environment, so a fault in either reported the save as not applied, and a provider failing after `config.json` had loaded gave a false "not applied" (the devil's advocate's finding). `Program` finds the provider once, with `Providers.OfType<LastGoodJsonConfigurationProvider>().Single()`. It returns `true` when the file reloaded and validated; `false` when the reload threw (EventId 5, Error, with the exception) or the reloaded settings did not validate (EventId 6, Error; the monitor keeps serving the last good values). A confirmed reload logs EventId 4. A failed reload never fails the save: the file and its backup are written either way, and the watcher and the next start read it again. Waiting on `OnChange` was not taken: the load is synchronous, so there is no timeout to choose and no timed-out case to log.
- **`ISettingsWriter.SaveAsync` returns `Task<bool>`**, and the Settings page shows *Saved.* only for `true`; for `false` it says the file was saved but not applied, in a bad `Notice`. An environment variable still wins over the file, so `true` does not promise the served value of a key the environment overrides.
- **The second notification is harmless.** The watcher still reloads the same file after the save, so `OnChange` fires again for one save, as it already did whenever a `FileSystemWatcher` raised two events for one write. Its only subscriber assigns the Serilog level; `FileWatcherHostedService` does not subscribe at all - it re-reads `CurrentValue` each tick and compares the source and exclude folders against what it watches, so the second read finds nothing new and neither schedules a second pass nor logs EventId 11 to 13 again. `RefreshWatch_ForASourceFolderChange_SchedulesOnePass` already calls `RefreshWatch` twice for one change and expects one pass, so no test was added for it.
- **The UI test had a race of its own.** With the save fixed it still failed 2 times in 40 on Windows, each in a run that retried: an attempt made while the circuit attached saved the old value and left *Saved.* on the page, and the retry counted itself done before its own save ran. It now waits for the circuit first (`AssertCircuitWithoutError`), the way `AdminPagesTest` and `LibraryPagesTest` do. On Windows a build without the reload also failed only 2 in 20, so the local UI test does not tell the product defect from the test race; the integration test does. The CI failure took 1 s, too short for a retry, which points at the product race there. The same race as an operator sees it - Save pressed on the prerendered page - is recorded as open in decisions.md section 7b.
- **Found on the way and NOT fixed: the last-good provider does not protect the file watcher's reload.** The watcher calls the base class's private `Load(reload: true)`, not the overridden `Load()`; measured, a hand edit to `{ this is not json` still blanks every `Dlna` key. Recorded as Blocker-class open work in decisions.md section 7b and in `CLAUDE.md`, for the maintainer's decision. A Settings save is not exposed.
- Tests: four in `SettingsWriterTest` - the saved value served as soon as `SaveAsync` returns, two overlapping saves serving what the file holds, a throwing reload still saving, serving the old value and reporting not applied, and saved settings that fail validation reported not applied. Falsified in a throwaway worktree: without the reload all four fail; with a load that always throws, the save still writes the file and logs EventId 5 while the three that need the reload fail; with the catch no longer catching, the two failure tests fail; without the validity check, the validation test fails. On Windows, with the circuit wait: the UI test passed 40 times in 40 on the first version of the fix and 20 in 20 on the final one, and the whole UI project passed three times in a row on each (25 of 25).
- **1,339 tests pass** (538 unit, 754 integration, 22 architecture, 25 admin UI); the unreadable-folder test is skipped on Windows. `DlnaServer.Admin` to `2.0.1129` and `DlnaServer.UiTests` to `1.1.1129`; `DlnaServer.Host`, `DlnaServer.Core` and `DlnaServer.IntegrationTests` were already `2.1.1129`, `1.1.1129` and `1.1.1129`. No new caller between components, so `architecture.md` is unchanged. One release-note sentence under 2.1, since an operator could notice a page that showed the previous values right after saving.

## 6zt. A hand edit that breaks `config.json` keeps the last good values again (2026-11-29, product still `2.1.1129`)

Found during 6zs and recorded there as Blocker-class open work. The maintainer's decision: "Fix next, before the push" - "the provider owns its own change watch (base ReloadOnChange off, its own ChangeToken.OnChange calling the protected Load), plus a test driven by the real file watcher and a check of what a blanked config does to the next scan." It landed on 2026-11-29, so no Host version moves: like 6zq to 6zs it reaches a release only with the next day's Host bump to `2.1.1130`, since `v2.1.1129` is already tagged.

- **The cause.** The 2026-09-08 fix (section 6i) put the last-good restore in `LastGoodJsonConfigurationProvider.Load()`, the public override. `IConfigurationRoot.Reload()` and, since 6zs, `SettingsWriter` call it. The watcher `ReloadOnChange` registers in `FileConfigurationProvider`'s constructor does not: it calls the base class's private `Load(reload: true)`, which empties `Data` on a parse failure and treats a missing file as optional. Every `DlnaConfigurationFileTest` drove `Reload()`, so all of them passed. Reproduced first, with two new tests that wait for the real watcher and never call `Reload()`: `{ this is not json` and a deleted file each left `Dlna:Server:Port` null.
- **The fix.** `DlnaConfigurationFile` sets `ReloadOnChange = false`, and the provider's constructor registers `ChangeToken.OnChange(() => FileProvider.Watch(Path), OnFileChanged)` - the token the base class watches, so a write in place, a delete and a rename over the file are noticed as before. `OnFileChanged` sleeps `ReloadDelay` (250 ms), the base class's debounce, and calls the overridden `Load()`. `Dispose(bool)` disposes the registration, as the base class does its own. `LastGoodJsonConfigurationSource.Build` throws if `ReloadOnChange` is on, before the base constructor can register its watch: with both watches an edit is read twice, and when the base class's read lands last it blanks every key - a falsifier showed a test waiting for the first reload passes either way.
- **What changes for a hand edit.** The override calls `base.Load()`, which is `Load(reload: false)`: a parse failure no longer empties `Data` at all, and a missing file is reported as a load exception. So a deleted file now logs the reload-failure error as well as the values-retained warning, where the base class's watcher logged nothing. `FindLostDataReason` asks about the missing file before `LoadFailed`, or a deleted file would have been reported as "could not be parsed".
- **Nothing escapes the watch callback.** A value that fails validation or binding is applied by the provider and thrown back out of `Load()` as an `AggregateException` by `OptionsMonitor`'s change listener (the 6zs trap); the callback logs EventId 3 (Warning, with the exception, since any listener can throw it; for a validation failure `LastGoodDlnaOptionsMonitor` logs the failures themselves on the next read) and returns - but only when the file was applied: a file that did not parse while the served options were already invalid also throws there, and its load-exception handler has already said why. Any other exception - opening the file is outside the base class's error handling, so a sharing violation or a permission change - logs EventId 4 (Error, with the exception); `Data` is untouched. Either way `ChangeToken.OnChange` registers again, so the next edit is read. Before, those exceptions were lost on the watcher's callback.
- **`Load()` is serialised with a lock.** The watcher and a Settings save can re-read at once, and both clear and set `LoadFailed` on the source. No `OnReload` listener takes `SettingsWriter`'s save lock, so holding the provider's lock inside it cannot invert. A save still reads the file twice - its own `Load()` inside the save lock, then the watcher's 250 ms later - exactly as before, and the second read of a file that parses logs only EventIds 1 and 2.
- **Logging.** New `LastGoodJsonConfigurationProvider.Log.cs`: EventId 1 a change noticed and re-read, 2 applied, 3 rejected by a listener, 4 could not be read. Retained-with-reason and the parse failure keep their existing `Serilog.Log` callbacks from `Program`, not duplicated. The provider is built before logging exists, so its `Logger` property starts as `NullLogger` and `Program` sets it from the container once the host is built.
- **What a blanked section did next - milder than recorded.** `DlnaOptionsDefaults` falls `SourceFolders` back to `AppContext.BaseDirectory`, validation passes, and `FileWatcherHostedService` schedules a pass about ten seconds later. That pass runs with `DlnaOptionsDefaults.IsSourceFolderFallback` true, so `LibraryIndexer.ReconcileDirectoriesAsync` keeps every directory still on disc outside every source folder and `ReconcileFilesAsync` does not cascade their files; only rows really gone from disc are removed, and those under the removal limit. So no index loss, at any size - `IndexAsync_WhenTheSourceFoldersFallBackToTheApplicationFolder_KeepsTheIndexedLibrary` and three sibling tests already cover it, and no test was added. What the operator did lose: the library left the televisions' top level and the Library page until the file was fixed and saved, and every other setting fell to its default. Decisions.md 7b had said the removal limit was the only protection; it was not.
- **Proved live** on a throwaway Host on 27852/27853 with its own `config.json`: rewritten as `{ this is not json`, the Settings page and About still showed the saved model name, `/health/ready` stayed 200, and `app.log` had EventId 1, the parse error and the retained warning - twice, one per `FileSystemWatcher` event. A valid edit then logged EventId 2 and the page showed the new value; deleting the file logged "was missing when the change was noticed" and kept it.
- Tests: five new in `DlnaConfigurationFileTest`. `Build_WithReloadOnChangeOn_Throws` pins the refusal; the other four each wait on the configuration's reload token with a 15 s bound - an unparseable edit and a deleted file keep the values and raise the retained path with the right reason; a file moved into place is applied and logs EventIds 1 and 2; an edit that fails validation is served as the last good options and logs EventId 3, and the next valid edit is still read. The wait re-checks on a 50 ms tick too, because a log line is written after the reload token it follows. Falsified in a throwaway worktree: the base watch back and the own watch dropped turns all four red on their assertions; the callback calling `base.Load()` instead of the override turns the two retention tests red (no retained signal); both watches on fails every fixture test on the refusal (it then sat in the constructor; the devil's advocate moved it into `Build`, before the base class registers anything, and asked for its own test). Without the debounce the four still pass, but one write is read up to three times - the existing `Reload()` test saw three retained reads for one edit - so each edit is logged several times and a read can catch a half-written file.
- **1,344 tests pass** (538 unit, 759 integration, 22 architecture, 25 admin UI); the unreadable-folder test is skipped on Windows. `DlnaServer.Host` and `DlnaServer.IntegrationTests` were already `2.1.1129` and `1.1.1129`. No new component, caller or store between components, so `architecture.md` is unchanged. One release-note sentence under 2.1, since an operator editing `config.json` by hand would have lost every setting.

## 6zu. MikroTik restart limits, a removal count across chunks end to end, and moves into a first fill pinned (2026-11-30, `2.1.1130`)

The small batch the maintainer approved on 2026-11-29: "SET restart-max-count=5 restart-interval=10m in the rsc (+README)", "ADD e2e wrong-count test (~3,000 files, 900 gone)", and for P2 "fix the wrong comment + 2 probe regression tests", with the empty-database trim dropped on 2026-11-30. The first commit of 2026-11-30, so `DlnaServer.Host` moves to `2.1.1130`, and the push that carries it releases everything since `v2.0.1115`, the last release - `v2.1.1128` and `v2.1.1129` were tagged and never released.

- **`dlna-server.rsc` adds the container with `restart-max-count=5 restart-interval=10m`** beside `restart-policy=on-failure`. The 7.26 [container reference](https://manual.mikrotik.com/docs/cli-reference/container/) describes the first as the "maximum number of restart attempts within `restart-interval`" and the second as its "time frame"; it says neither what the defaults `0` and `0s` mean nor whether a container that used up its attempts is tried again after the window, so the README says so and still asks the operator to confirm `restart-count` after a crash. *Install* names the three restart properties as the ones to delete if the import rejects them, and the `/container/set` for a container from the earlier script carries all three. The `:if` re-import guard is unchanged, so a router that already has the container keeps it as it is until a re-import or that `set`. Not run on a router; the README's banner stays. One release-note line under 2.1.
- **The removal limit is pinned end to end at a size that spans pages and chunks.** No test had a tally of more than one chunk reach the limit check. `IndexAsync_WhenAThirdOfALargeRootVanishes_HoldsItBackThenTheOverrideRemovesEveryChunk` indexes 3,000 files and deletes a folder of 900 - 901 of 3,003 rows. Files are read in pages of 500 in ordinal path order and `gone` sorts before `keep`, so the 900 span two file pages and the tally holds them in two chunks of 500 and 400. The first scan must remove nothing, files or folder, and log EventId 16 naming `901 of its 3003 indexed row(s) - 900 file(s) and 1 folder(s)`; the override is then armed and the next scan must remove the 900 files and the folder, leave 2,100, log EventId 17 naming `up to 901 of 3003`, and log none of EventIds 18, 24 and 25. The override is the existing one-time `POST /manage/allowNextDeletions` path (`IDeletionBreakerOverride`, ADR 0040), so no new path was needed. Held back and let through are one test, over one 3,000-file tree, rather than two that each build it. Falsified on a scratch copy: a count summing only the last chunk, and one summing only the first, each turn it red - the held-back scan removes all 900; deleting only the first chunk turns it red with 500 removed, and `IndexAsync_WhenTheOverrideLetsMoreThanOneBatchGo_RemovesEveryFile` with it.
- **`IndexFilesAsync`'s remark on `insertedPaths` is corrected.** It said a first fill is the case where nothing can be missing, so nothing reads the set; `MoveOrRenameFilesAsync` reads it for every pass, and a source folder's first fill is exactly where a file moved from another source folder, or across a replaced one, arrives. The trim the P2 plan also proposed - leave the set empty when the database held no file row before the pass - was dropped by the maintainer: nothing is changed in the code.
- **Two regression tests pin the moves that a first fill receives.** `IndexAsync_WhenAFileMovesIntoANewlyAddedSourceFolder_KeepsTheSameRow` moves a file from the first source folder into a second one added in the same change, and `IndexAsync_WhenTheOnlySourceFolderIsReplacedAndTheFileMovesAcross_KeepsTheSameRow` replaces the only source folder and moves its file across; both expect the original `PublicId` at the new path and nothing at the old one, and the second also expects the folder the file left, no longer under any source folder, to be gone. The extra source folders these tests and `IndexAsync_WhenASourceFolderIsAddedLater_TreatsOnlyThatFolderAsAFirstFill` create are deleted in the fixture's tear-down rather than in a `finally`, so a failed delete is reported beside a failed assertion instead of replacing it. Falsified: with `insertedPaths` left unfilled for a first-fill root - the audit's literal fix - both fail on the `PublicId`, while `IndexAsync_WhenAFileMoves_KeepsTheSameRowRatherThanAddingAnother` still passes, since its move stays inside an indexed folder.
- **The NAS, read 2026-11-30 09:49-09:51 local, runs `2.1.1129+c6e1e05`** - About and the `DlnaServer.Host.dll` product version in `T:\apps\Dlna-server` agree - on .NET 8.0.20, QTS 5.2.9. It is a full native redeploy with `NasBuild.sh` on 2026-11-29 21:48, every assembly dated 21:47-21:48. At startup `20261129153432_DropLanguageIndexes` applied in about 33 ms and the database migrated in place, not moved aside and not rebuilt; the server was listening 0.5 s after the banner and the database ready at 3.6 s. Which build ran before it is not known: no earlier banner survives the log retention of about six days.
    - **Memory after about 12 h:** *Total in use* (working set) 202.3 MB at 09:49 and 202.8 MB at 09:51; managed heap 14.1 MB, large objects 0.9 MB, served-files cache 0.1 MB of its 5,120 MB limit, collections 1385 / 162 / 20 at 09:49 and 1388 / 162 / 20 at 09:51. The previous build's *Previews finished; memory settled* lines from 2026-11-24 to 2026-11-29 read 212-222 MB, with one 615 MB outlier on 2026-11-25 16:42. The workload over the 12 h is not recorded, so this is a 12-hour reading and not the steady-state measurement section 7b of [decisions.md](decisions.md) still owes; it is a row in section 3 there.
    - **Library:** 24,531 visible files (6,930 video, 136 music, 17,465 photos) in 1,118 folders, with 162 subtitles; the scan indexes 25,947 files.
    - **ffmpeg 6.1 is installed** (`ffmpeg/version.json` beside the binaries) and the dashboard shows no capability warning, so item A of the 2026-09 list in section 8 of decisions.md is closed.
    - **`logs/slowQuery.log`:** the nightly `GetPendingProcessingAsync` still takes about 550-575 ms over the nights of 2026-11-28 to 2026-11-30, unchanged, and since `2.1.1129` each slow-query line carries its `-- Class.Method` tag ([ADR 0041](ADR/0041-database-commands-tagged-with-class-and-method.md)).
- **1,347 tests pass** (538 unit, 762 integration, 22 architecture, 25 admin UI); the unreadable-folder test is skipped on Windows. `DlnaServer.Host` to `2.1.1130` and `DlnaServer.IntegrationTests` to `1.1.1130`. No new component or caller, so `architecture.md` is unchanged.

## 6zv. Browse reads a slimmer file record (2026-11-30, product still `2.1.1130`)

The P3 item of the 2026-11-29 performance audit, which the maintainer chose to build ("P3 BUILD the slim MediaFileBrowseDto", option (a) of the plan) rather than record as declined. Browse read every column of `MediaFileDto` and used 21 of its 33: the processing stamps, suppression flags, failure counts, `FileModifiedUtc`, `CreatedUtc`, `IsExcludedFromCache` and the `HasSubtitleTracks` `EXISTS` reach no DIDL-Lite item.

- **`MediaFileBrowseDto`** (`Core.Contracts`) carries those 21 columns, each documented with what it becomes on the wire. `IMediaFileRepository` gains `GetBrowseByDirectoryPageAsync`, `GetBrowseRecentlyAddedAsync` and `GetBrowseByPublicIdAsync`, the Browse twins of `GetByDirectoryPageAsync`, `GetRecentlyAddedAsync` and `GetByPublicIdAsync`: the same filter, hiding rule, order and slice, with a narrower projection. `ContentDirectoryService` and `DidlMapper` use only them; `ThumbnailPath.Resolve` takes the identifier, path and file name instead of a record, so the processing worker and Browse still share the rule.
- **The full record stays everywhere else.** `GET manage/directory/{id}` and `GET manage/fileLast` serialise `MediaFileDto` as JSON, and `Library.razor`, delivery and the processing worker read its other columns, so the three existing methods are unchanged and no JSON response changes shape.
- **The projection is the fourth hand-kept copy** (`MediaFileRepository._browseProjection`), with its own four default-audio-track subqueries, as [ADR 0042](ADR/0042-default-audio-track-resolved-per-column.md) keeps them; why it is kept is [ADR 0043](ADR/0043-browse-reads-a-slimmer-file-record.md). The filter before it is now one private `FilterFiles`, shared with `ProjectFiles`, so the two shapes cannot disagree about which rows exist. `ListingProjections_DescribeTheDefaultAudioTrack` reads the track through all three Browse methods as well, and new tests compare each Browse method with its full twin over a folder whose title, date and indexing orders differ - every shared column equal, rows in the same order, for all four page sorts - and pin the hiding rule of each.
- **The DIDL-Lite on the wire is unchanged.** A scratch probe indexed one folder (two films with metadata, a preview and a linked subtitle, an MP3, a JPEG, a film with nothing), and wrote eleven Browse replies - the root in two sorts, the folder in four sorts, one of them paged, the folder with a filter, and four `BrowseMetadata` - with identifiers, dates and the temporary folder name normalised. The output at `c2c9d38` and with this change was byte-identical, 31,748 bytes each, and identical across two runs at `c2c9d38`. Dropping `ThumbnailPublicId` from the projection, or ordering the codec's subquery the wrong way, changed it.
- **Measured** through the repository with materialisation, interleaved with a `Full`-to-`Full` control, medians of 300 calls after 10 warm-ups, on a throwaway database built by the migrations: 25,000 files in 100 folders, zero to two audio tracks each, a 250-file folder paged by title, Windows dev box, two runs:

| Page | Full | Browse | Full A/A | Allocation, full / Browse |
| --- | --- | --- | --- | --- |
| 32 rows | 0.841 / 0.835 ms | 0.636 / 0.626 ms | 0.840 / 0.828 ms | 164 / 95 KB |
| 50 rows | 0.938 / 0.934 ms | 0.706 / 0.707 ms | 0.933 / 0.938 ms | 195 / 118 KB |
| 200 rows | 2.294 / 2.153 ms | 1.747 / 1.627 ms | 2.286 / 2.143 ms | 451 / 304 KB |

  About 24 % faster per page against an A/A spread under 1 %, and 42, 39 and 33 % less allocated at 32, 50 and 200 rows. In absolute terms a quarter of a millisecond per television page on this box, against the NAS's measured Browse p50 of 7.6 ms; a NAS reading was not taken.
- **Falsified on a scratch copy**, one mutation at a time: dropping `ThumbnailPublicId` from the projection turns four agreement tests red; ordering the codec subquery ascending turns three agreement tests and `ListingProjections_WithAFlaggedTrack_DescribeTheFlaggedTrack` red; hiding the metadata lookup by the listing rule, ordering recently added by the file date, leaving the page unhidden, and sorting the page by title for a date sort each turn their own test red.
- **The full review of the change, and its fixes.** A `/review-all --full` pass found no defect on the wire and raised the gaps below; the maintainer's decision was "Fix everything".
    - **The decision is an ADR**, [0043](ADR/0043-browse-reads-a-slimmer-file-record.md), naming its scope, its drift guards and the two answers a review should not re-raise ("merge the projections", "put the twelve columns back"). The bullet that had been appended to ADR 0042 moved there; ADR 0042 keeps only a word made unambiguous ("the four subqueries"), and ADR 0041 and `CLAUDE.md` name `FilterFiles` and `OrderFolderFiles` among the shared builders that are never tagged.
    - **The agreement tests' folder now reaches every arm of the projection a television sees.** Its first film has a video duration of 100 minutes against a 95-minute default audio track, so the video arm of `Duration` is taken; its third file is an MP4 of another size with a subtitle link that was removed. The lookup by identifier is compared with `GetByPublicIdAsync`, its own twin, rather than with a page. Breaking the video arm in `_browseProjection` alone turns four agreement tests and the recorded-DIDL test red; dropping the removed-link filter turns four agreement tests red.
    - **A member renamed or retyped on one record is caught.** The agreement tests compare only the members both records have, so `MediaFileBrowseDto_EveryProperty_IsOnTheFullRecordWithTheSameType` checks every Browse member has a full-record member of the same name and type. Renaming `VideoCodec` on the Browse record turns it red and leaves every agreement test green, which is the gap it closes.
    - **The wire bytes are pinned permanently.** `ContentDirectoryBrowseTest.Browse_AFolderAFileAndTheRoot_SendTheRecordedDidl` indexes the probe's library, sends a folder listing, a `BrowseMetadata` and the root, masks identifiers, dates and the temporary folder name by order of appearance, and compares the result with DIDL-Lite recorded by the same test at `c2c9d38`; it passes there and here. It is not under `GoldenFiles/`, which holds the reference server's captures. A `size` one byte off in the projection, or a `bitrate` divided by 4 instead of 8 in `DidlMapper`, turns it red.
    - **A folder page's order is one helper, `OrderFolderFiles`, and it is total.** Both page methods filter with `FilterFiles`, order with it and then project, so the tiebreak the review asked for landed once: a tie on title or date is broken by the row key in the sort's own direction. The review's premise did not hold on SQLite. Without the tiebreak, 2, 50 and 500 files of one title paged one at a time each appeared exactly once - with the indexes, with both composite indexes dropped and with `PRAGMA reverse_unordered_selects` on - because SQLite returns tied rows in rowid order. So the tiebreak moves nothing: a scratch probe of the same library plus two pairs of files tied on title and date, paged one item at a time in all four sorts, was byte-identical at `c2c9d38` and with this change, 78,890 bytes each, and the query plans differ only in the added `ORDER BY` term, still served by the `(DirectoryId, Title)` and `(DirectoryId, FileCreatedUtc)` indexes. It makes the order a guarantee rather than a property of the plan. The new tie test - two files tied on both keys, paged one at a time in every sort, each shown once and in the same order by both records - passes with the tiebreak removed, for the same reason, and that is recorded rather than worked around. Folders were left alone: their names cannot tie under one parent, and breaking a date tie by `PublicId` would reorder folders indexed in one batch, which are shown in rowid order today.
    - **Re-measured with the tiebreak**, the same bench twice: Full / Browse 0.824 / 0.626 and 0.821 / 0.619 ms at 32 rows, 0.915 / 0.697 and 0.933 / 0.701 ms at 50, 2.121 / 1.636 and 2.158 / 1.635 ms at 200, A/A within 0.01 ms; allocation 166 / 97, 197 / 120 and 453 / 307 KB. The gain is unchanged.
    - **Smaller fixes.** `ThumbnailPath.Resolve` has a summary, both call sites name the path and file-name arguments, which a swap would otherwise send silently into the central-cache branch, and `ThumbnailPathTest` pins both branches it can reach. `ProjectFiles`'s summary says it is the projection of every listing that returns `MediaFileDto` and that the compiler checks the Browse copy's `required` members only. The record's remarks lost their out-of-repository figures and point here and at ADR 0043. The Browse page and recently added are also tested against a temporarily hidden folder, not only an excluded one; reading recently added hidden by `ExcludeFolders` alone turns that test red.
- **1,367 tests pass** (555 unit, 765 integration, 22 architecture, 25 admin UI), the unreadable-folder test skipped on Windows - 1,357 before the review fixes above. `DlnaServer.Core`, `DlnaServer.Persistence` and `DlnaServer.UnitTests` to `1.1.1130`; `DlnaServer.Host` (`2.1.1130`) and `DlnaServer.IntegrationTests` (`1.1.1130`) already carry today's date and stay there, per the once-a-day `MonthDate` rule in [decisions.md](decisions.md) section 7 - `v2.1.1130` was released earlier the same day, so this change reaches a release only with the next Host bump. A new method on an existing repository and a new contract are no architecture change under CLAUDE.md's definition, so `architecture.md` is unchanged. Nothing an operator would notice, so `release-notes.md` is unchanged.

## 6zw. Six ASP.NET Core checklist items checked and recorded as ADRs, and `app.log` carries the trace id (2026-11-30, product still `2.1.1130`)

The maintainer pasted a checklist - "check and add if missing (add them into ADR): - AddDbContextCheck() - AddProblemDetails() - Use structured logging with correlation IDs - Use Lazy-load feature modules - Use Compress responses - Use IHttpClientFactory for outgoing HTTP calls" - accepted every verdict of the check, asked for six separate ADRs, and decided that the `[ApiController]` ProblemDetails bodies televisions receive for a 4xx stay as they are. Every claim in the ADRs was checked against the code at `9f0e559`, and the framework behaviour they lean on was measured in scratch apps on ASP.NET Core 8.0.34 rather than taken from documentation.

- **[ADR 0044](ADR/0044-readiness-is-the-schema-signal-not-a-dbcontext-check.md): no `AddDbContextCheck`.** `CanConnectAsync`, what the check runs, answered `true` for a zero-byte SQLite file with no table and `false` for a missing one (EF Core Sqlite 9.0.23), so it would call a server healthy that `/health/ready` and `DatabaseReadyMiddleware` still refuse. The draft also claimed an endpoint filter does not run on a `MapHealthChecks` endpoint, so a move to the framework would silently drop `RequirePortEndpointFilter`; measured, the filter ran and refused the request, and the ADR says that instead.
- **[ADR 0045](ADR/0045-no-problemdetails-registration.md): no `AddProblemDetails()`.** With this server's exception-handler delegate, a throwing endpoint answered 500 with an empty body and no `Content-Type` with the registration and without it. A 404 from `FileServerController` on the media port is `application/problem+json` with a `traceId` through `[ApiController]` alone, seen on a scratch run of the server. Only a bare 4xx gets that body: a `/manage` answer that carries a message, such as `NotFound("...")` or `Conflict("...")`, sends it as text.
- **[ADR 0046](ADR/0046-correlation-is-the-activity-trace-id.md): the correlation id is the `Activity` trace id, and `logs/app.log` now prints it.** The line format moved into `Program.AppLogOutputTemplate` and gained `[{TraceId}]` between the source and the message; a line logged outside a request renders `[]`. On a scratch run of the server, the 404's `traceId` `00-4a6fc5b48089922301897607595b7292-...` appeared on its `app.log` line as `4a6fc5b48089922301897607595b7292`, unbracketed, and the startup and scan lines around it carried nothing there and no literal placeholder; the brackets were added afterwards and are pinned by `AppLogOutputTemplateTest`. The `app.log` sink's filters and file options moved out of the `ConfigureLogging` chain into `Program.ConfigureAppLog`, unchanged and in the same place in the chain, so that the test logs through the server's own sink configuration rather than a copy of the template: a sink reverted to an inline template now turns the test red. The test renders through that method behind `ILogger`, inside and outside an `Activity`, and reads the file the sink rolls to, `app<date>.log`, as the server's own does. Falsified in a scratch copy after the move: the old inline template in `ConfigureAppLog` turns both tests red, a literal `[TraceId]` turns both red, and a misspelt `{TraceID}`, which Serilog renders empty, turns the first red. The second test's separate `NotContain("TraceId")` was dropped, since its `Contain("[Probe] [] Scan finished")` already fails on a literal token. A scratch run of the server after the move printed the 404's trace id as `[2c5c56c5ddfda6138a0a029b1a6ccbb3]` and `[]` on the scan's lines around it. The ADR also records that a client's own `traceparent` is adopted, so the id correlates lines and proves nothing about who sent them, and declines a JSON log file until something would read it. Section 3c of [decisions.md](decisions.md) has the row; `docs/operations.md` describes no log line format, so it is unchanged. One release-note line under 2.1, because the field is visible to anyone reading `app.log` or parsing it by column.
- **[ADR 0047](ADR/0047-no-lazy-loaded-feature-modules.md): no lazy-loaded feature modules.** Blazor Server has nothing to download lazily, and what can be deferred already is: uploading, ffmpeg, database work, admin listings and the byte cache's reads.
- **[ADR 0048](ADR/0048-no-response-compression.md): no response compression, and the reason recorded for it corrected.** `FileServerController` and `troubleshooting.md` said compressing a `206` breaks `Content-Range`; with the reference's registration the built-in middleware left a `206` with `Content-Range`, `video/mp4` and `text/srt` uncompressed with their `Content-Length`, and gzipped `text/xml`, `text/plain` and `application/json`, sending them chunked without `Content-Length`. The real reason is the SOAP, XML and other text televisions receive; `troubleshooting.md` now says so, and `FileServerController` only says that none is registered and points at the ADR. Subtitles go out under `text/srt`, `text/vtt` and their kin, which the default list does not hold. `dlna-compatibility.md` gains the divergence: the reference gzips SOAP, DIDL-Lite and `description.xml` and sends them chunked, this server does not. Section M6 above keeps the old wording, since history describes the moment it was written.
- **[ADR 0049](ADR/0049-no-ihttpclientfactory.md): no `IHttpClientFactory`.** Nothing under `src/` makes an HTTP call of its own; the only one in the process is inside the ffmpeg downloader, off by default.
- **1,369 tests pass** (555 unit, 767 integration, 22 architecture, 25 admin UI), the unreadable-folder test skipped on Windows. `DlnaServer.Host` (`2.1.1130`) and `DlnaServer.IntegrationTests` (`1.1.1130`) already carry today's date and stay there, per the once-a-day `MonthDate` rule in section 7 of [decisions.md](decisions.md); `v2.1.1130` was released earlier the same day, so this change reaches a release with the next Host bump. No new component or caller, so `architecture.md` is unchanged.

## 6zx. A restart no longer keeps the previous host in memory (2026-12-01, `2.1.1201`)

Item M-106 of the 2026-11-30 performance review, whose fix the maintainer approved that day: "`Program.ReleaseHotReloadSubscription()` after each await-using block in the restart loop", a regression test `RestartReleasesHostTest`, and as defence in depth `ServedFileCache.Dispose` clearing its entries before disposing. The first commit of 2026-12-01, so `DlnaServer.Host` moves to `2.1.1201`; the Minor is not due, since `2.1` began on 2026-11-28.

- **The cause.** Every in-process restart - *Restart server*, *Recreate database*, `POST /manage/restart` - kept the whole previous host alive. A heap dump of a local repro on ASP.NET Core 8.0.34 had a single root for the stopped host: a strong handle on the static `HotReloadService.ClearCacheEvent`, holding `RazorComponentEndpointDataSource<App>`, its change token, the `CompositeEndpointDataSource`, `ControllerActionEndpointDataSource`, `ActionEndpointFactory`, and the host's root `ServiceProviderEngineScope` - and with it `ServedFileCache` and everything else the container had resolved. The data source subscribes in its constructor, unconditionally, and has no unsubscribe and no `Dispose`; the subscription is the same in release/9.0 and gone in release/10.0, read from the `dotnet/aspnetcore` sources on those branches. It does not depend on `MetadataUpdater.IsSupported` or `DOTNET_MODIFIABLE_ASSEMBLIES`, so a deployed server leaks exactly as a debugger-attached one does.
- **The fix.** `Program.ReleaseHotReloadSubscription` sets the event's backing field to `null` by reflection; nothing public can remove the handler, and no switch prevents the subscription. Clearing the field, rather than removing each handler, is safe because the event is internal to `Microsoft.AspNetCore.Components.Endpoints`, whose only subscriber is that data source, and it runs when one host has stopped and before the next is built. It logs every outcome as `DlnaServer.Host`: EventId 2 (Information) with the number of handlers released - 1 per restart in practice - EventId 3 (Information) when the event is already empty, which is what a framework that no longer subscribes looks like, and EventId 4 (Warning) when the type or field is not found, naming both and the assembly's informational version (`8.0.34+...` rather than the `8.0.0.0` every 8.0 servicing release carries as its assembly version); that case leaves the leak in place rather than failing the restart.
- **Where it runs differs from the approved diff, for a reason found by running it.** After `await app.RunAsync()`, as proposed, the line reached the console but never `logs/app.log`: `IHost.RunAsync` disposes the host, and the Serilog file sink with it, before it returns, and the console sink keeps writing after a dispose while the file sink does not. The release is therefore registered on the host's own `ApplicationStopped`, which fires once the host has stopped and while its logger still writes; it now reaches `app.log` on every restart. The registration is `Program.RegisterHotReloadRelease`, called from `BuildApplication` right after the host is built rather than from `Main`, so a test that builds the real Host exercises it; it must stay on the stopping host's lifetime, never after `RunAsync` and never in the next host's build ([ADR 0050](ADR/0050-restart-releases-the-hot-reload-subscription-by-reflection.md)). The `await using` around `RunAsync` is a second dispose, harmless and left alone. The trap is in section 7b of [decisions.md](decisions.md).
- **`ServedFileCache.Dispose` clears the cache before disposing it**, and logs the entry count at Debug (EventId 7): a disposed `MemoryCache` keeps its entries, so a store that something still roots - as each previous host's was - held every payload. A second `Dispose` returns at once, since `Clear()` on a disposed `MemoryCache` throws. The `Clear()` evicts every cached film through `OnMediaEvicted`, which schedules the forced compacting large-object-heap collection about a second after a restart or a shutdown; that is wanted, because it returns the films' memory, and the callback is deliberately not guarded.
- **Tests.** `RestartReleasesHostTest` has two. The first builds a `WebApplication` with the admin's Razor components mapped, disposes it, registers the release on a lifetime of its own, checks the container is still held, reports the lifetime stopped and expects a singleton of that container to be collected. The second builds the real Host through `BuildApplication`, with its own `config.json`, database and empty library under a temporary folder and two free ports, starts it, waits for the schema, stops and disposes it, and expects its `IServedFileCache` to be collected, without calling the release by hand. Both collect repeatedly for up to 10 seconds rather than a fixed number of passes. The second briefly advertises over SSDP on the local network, as the UI tests' Host does. `ServedFileCacheTest.Dispose_WhileTheStoreIsStillReachable_ReleasesItsPayloads` stores a thumbnail, disposes the store while still holding it, and expects the payload to be collected; `Dispose_CalledTwice_DoesNotThrow` covers the second `Dispose`. Falsified one mutation at a time on a scratch clone: without the `SetValue`, both restart tests are red; with the field name misspelt, as a servicing rename would leave it, they are red too; without the `BuildApplication` call to `RegisterHotReloadRelease`, the real-Host test is red; without the `Clear()`, the first cache test is red; without the early return, the second is.
- **Measured live** on the Windows dev box, a throwaway Release Host on ports 36852/36853 with its own `config.json`, database and a one-file library, restarted eight times through `POST /manage/restart`; before each reading `POST /manage/filecache/clear` forced a compacting collection, then `GET /manage/memory` was read. Managed heap at starts 1 to 9: unfixed (`6b199b2`) 8.79, 10.09, 12.54, 13.58, 15.87, 16.89, 19.15, 20.18, 22.46 MB - about 1.7 MB more per restart with nothing cached; fixed 8.78, 8.60, 9.40, 7.81, 9.44, 8.06, 9.44, 7.82, 8.80 MB - flat. Working set rose from about 147 MB to 174 MB on the fixed build and to 188 MB unfixed; that part is native and not explained here, and is open work in section 7b of [decisions.md](decisions.md). On the NAS a restart also took the previous host's cached thumbnails with it, so its per-restart cost there was larger; not measured.
- **The review's fixes, the same day.** The release note says only what was measured, that a restart no longer keeps the previous copy and its cache in memory. EventId 2 no longer claims the memory is reclaimed "before the next start", since it fires on the final stop too. [ADR 0050](ADR/0050-restart-releases-the-hot-reload-subscription-by-reflection.md) records the workaround and its removal on .NET 10. Section 8 of [decisions.md](decisions.md) asks for an `app.log` check on the NAS after the next deploy, since the NAS runs .NET 8.0.20.
- **1,373 tests pass** (555 unit, 771 integration, 22 architecture, 25 admin UI - the admin UI tests ran on the Windows dev box too, against a local Chrome), the unreadable-folder test skipped on Windows. `DlnaServer.Host` to `2.1.1201` and `DlnaServer.IntegrationTests` to `1.1.1201`. No component, caller or store added, so `architecture.md` is unchanged. One release-note line under 2.1.

## 6zy. The pending claim reads a partial index, and seven smaller database items from the review (2026-12-01, product still `2.1.1201`)

Batch B1 of the 2026-11-30 performance review: M-01, M-20, M-14, M-39, M-84, M-85, M-86, M-22, M-90 and M-94. The maintainer chose "Partial index + migration" for M-01 and asked for every finding to be fixed except the false positives and wrong fixes. Same day as 6zx, so `DlnaServer.Host` stays `2.1.1201`; `v2.1.1201` was tagged on `16727c9`, so B1 ships with the next Host bump.

- **M-01: `IX_Files_PendingProcessing`.** The claim's predicate compares two columns of the same row, so SQLite served `ORDER BY CreatedUtc LIMIT 25` by walking `IX_Files_CreatedUtc` and fetching every row - in random order against the table after a first fill (ADR 0007). That is the nightly 0.5-0.64 s entry section 6t left alone. The migration `20261201110857_AddPendingProcessingIndex` adds a partial index on `CreatedUtc` whose filter is the stamp test with the suppression flags and the failure cap, and the claim's predicate is that filter word for word, because SQLite uses a partial index only when a WHERE term matches its filter. The filter is EF's own SQL for the predicate, copied from the command the repository sends rather than written by hand. (The first version kept the cap out of the filter and repeated the filter as a first conjunct; the review fixes below put the cap in.) Why the `AnyAsync` probe, the `+CreatedUtc` order and a generation gate were not taken is [ADR 0051](ADR/0051-pending-claim-reads-a-partial-index.md). Measured with that first version on a throwaway 25,000-file database at the live NAS settings, cache 2 MB and mmap 8 MB ([ADR 0014](ADR/0014-nas-database-memory-settings-by-choice.md), revised today: the live `config.json` carries 8 and 2, not the 64 and 8 it named), a fresh connection per run, medians of 41: settled 76.3 to 0.85 ms (82.6 to 1.00 after `ANALYZE`), a first fill half done 41.1 to 1.30 ms, 90 % done 65.8 to 1.15 ms, the conjunct alone without the index 59-86 ms as the control. Inserts of a 25,000-row first fill cost 17-21 % more with the index (1,634 / 2,702 ms against 1,346 / 2,304 ms, two interleaved builds).
- **The migration was proved three ways.** `dotnet ef migrations has-pending-model-changes` reports none (tool 8.0.28 against EF 9.0.23, as in 6zq; the snapshot's `ProductVersion` stays 9.0.23). `DatabaseInitializerTest.InitializeAsync_ADatabaseBeforeThePendingIndex_UpgradesInPlaceAndKeepsItsRows` migrates a file to `DropLanguageIndexes`, stores a file, and opens it through `DatabaseInitializer`: `Opened`, one migration applied, no backup, the row and its `PublicId` kept, the index present. And live: a throwaway `16727c9` Host on ports 36852/36853 built a four-file database, then this change's Host opened the same file, logged `Applying migration '20261201110857_AddPendingProcessingIndex'` and "Applied 1 pending database migration(s)", and kept all four `PublicId`s.
- **`PendingClaimIndexTest` pins the plan.** It captures the command the repository really sends and reads its `EXPLAIN QUERY PLAN` without statistics, after `ANALYZE`, and with `ExcludeFolders` set as on the NAS; the plan must name `IX_Files_PendingProcessing`. An EF upgrade that writes the null compensation differently would otherwise drop the claim back to the full walk silently.
- **M-20: the idle poll's ceiling is 30 seconds**, down from 4 minutes, whose only reason was the full walk. `ResolveIdleDelay_HoldsThenStepsToTheCap` (named `..._HoldsThenDoublesToTheCap` until the review fixes) changed on purpose: 15 s for four empty passes, then 30 s. Each idle pass logs `No media pending; empty pass N, next look in S s` at Debug (EventId 10). Live, a file copied into the idle library was indexed when the watcher settled and had its preview 18 s later.
- **M-14: the pragma script runs once per SQLite handle and options instance.** EF opens the connection around every command and the pool returns the same `sqlite3` handle, which keeps its pragmas, so `SqlitePragmaInterceptor` remembers in a `ConditionalWeakTable` which `DatabaseOptions` instance each handle last ran with and skips the script while it is current. A settings change reaches every handle on its next open; a handle the pool drops leaves the table with it. 500 point lookups through EF, interleaved over ten rounds: 56.2 ms against 42.6 ms, about 27 microseconds a query. It logs EventId 1 (Debug) when it applies the script, 2 (Trace) when it skips, 3 (Warning) for a connection with no handle; the live Host applied it twice and skipped it 36 times in a short run.
- **M-39: a slow read is logged as a read.** `SlowQueryInterceptor` times `ReaderExecuted`, the first row only, so a query whose cost was in its rows never reached `logs/slowQuery.log` - weak evidence for several "never in the slow log" claims in the review. `DataReaderDisposing` now writes `Slow database read: N ms reading, R read call(s) after the command ran` (EventId 2) when the reading took longer than the threshold; the time is from the first row to the dispose, so it never repeats what EventId 1 reported. The test runs a real query through a SQLite function that sleeps 30 ms a row.
- **M-84, M-85, M-86: one statement each.** `MarkThumbnailNotApplicableAsync` and `MarkExcludedFromCacheAsync` are an `ExecuteUpdate` instead of a tracked load and a save, and `RecordProcessingFailureAsync` moves both failure counts in one `UPDATE`, adding 0 to a half that did not fail. Tests pin the statement counts, that nothing is read first, and that eight concurrent failures add up to eight.
- **M-22: the scan-finished totals come from the reconcile walks.** The file walk reads every row and the folder walk every folder, so the totals are those counts less the files the pass removed - unless the walks cannot know: reconcile skipped or halted, a move (its new row is walked and then merged away), or a folder delete, whose cascade `ExecuteDelete` does not count. Those still run the two `COUNT(*)`. EventIds 26 and 27 (Debug) say which, and why. `IndexAsync_EveryKindOfPass_ReportsTheTotalsTheDatabaseHolds` compares the result with a real count after a first fill, an arrival, a deletion, a rename and a folder deletion. Section 6q's note that `LibraryIndexer` reconciles against `CountAsync` is historical; it no longer calls it on an ordinary pass.
- **M-90: the Preview page's neighbours take the folder page's order** from `OrderFolderFiles`, title then the row key, rather than title alone. Nothing moved - SQLite already returned tied titles in row order (ADR 0043) - so the test pins the emitted `ORDER BY` as well as the walk.
- **M-94: `UploadDevices` keeps the 1,000 devices that uploaded most recently.** An insert past that deletes the least recently seen, one tagged `ExecuteDelete`, and logs EventId 1 (Information). Nothing removed a row before.
- **Falsified one mutation at a time on a scratch clone, 15 of 15 red:** the claim without its conjunct, the index filter without the suppression flags, a migration that adds nothing, the 4-minute ceiling, a pragma interceptor that never skips and one that ignores a settings change, no reader timing, the old tracked writes for M-84 and M-86 and two statements for M-85, totals without the removals, without the cascade fallback and always counted, neighbours by title alone, and no eviction.
- **Plan deviations.** The ADR is 0051, since 0050 went to 6zx. Section 7b had no open item for the pending claim to close; its `(IsExcludedFromCache, FullPath)` partial-index question is a different index and stays open.
- **The review's fixes, the same day.** The index filter now carries the failure cap, `"MetadataFailureCount" < 3` and `"ThumbnailFailureCount" < 3` in their halves, and the claim emits the cap as that literal through `EF.Constant`, so its predicate is the filter and the separate first conjunct went (the uncommitted migration was rewritten in place, Designer and snapshot with it). The first version kept a retired row in the index, and on a box without ffmpeg every audio and video file retires: on the same 25,000-file bench after `ANALYZE`, the idle claim read 23.2 ms with 40 % of the rows retired and 52.6 ms with all of them, against 0.44 and 0.41 ms now, the index empty. `MaxFailureCount_IsTheCapInThePendingIndexFilter` ties the filter's 3 to `MediaProcessingHostedService.MaxFailureCount`, `Model_HasNoChangesTheMigrationsDoNotCarry` fails a model the migrations do not carry, and `PendingClaimIndexTest` gained the idle shape, no recently failed files to skip. Turning a database setting off now reaches a pooled connection: the script writes SQLite's defaults (`busy_timeout=0`, `mmap_size=0`, `cache_size=-2000`, `temp_store=DEFAULT`) instead of leaving the pragma out. `MarkThumbnailNotApplicableAsync` stamps only while the row still holds the content stamp that was claimed, as `SaveThumbnailAsync` does. A failed eviction of old upload devices is logged as its own Warning (EventId 2) instead of reaching the upload page as "device not remembered", and the device just saved is never the one evicted, even under a clock set back. The slow-read test sleeps on the later rows only, 100 ms each, and a second test proves a slow first row is reported once, as a command. The idle wait is a single step from 15 to 30 s, since one doubling already reached the ceiling. Falsified one mutation at a time on a scratch clone, 13 of 14 red. The survivor is the cap turned back into a parameter: the plan still names the index, because SQLite compares a bound value against a partial index's filter and re-prepares when the binding changes, so the literal is a choice for a textual match rather than the only way to reach the index (ADR 0051 says so).
- **1,394 tests pass** (576 unit, 771 integration, 22 architecture, 25 admin UI - the admin UI tests ran on the Windows dev box, against a local Chrome), the unreadable-folder test skipped on Windows. `DlnaServer.Persistence` and `DlnaServer.UnitTests` to `1.1.1201`; `DlnaServer.Host` and `DlnaServer.IntegrationTests` already carry it. No component, caller or store added, so `architecture.md` is unchanged. One release-note line under 2.1.

## 6zz. Perf batch B2: the upload copy, the delivery record, the hidden-folder lists, the pipeline nits (2026-12-01, product still `2.1.1201`)

Batch B2 of the 2026-11-30 performance review, done in two parts on the same day. Same day as 6zy, so `DlnaServer.Host` stays `2.1.1201` and ships with the next Host bump.

- **M-04, the upload copy.** `MultipartReader` now gets the 64 KB `CopyBufferSize` instead of its 4 KB default, and the copy, moved into `UploadController.CopyCappedAsync`, fills the 64 KB rental with `ReadAtLeastAsync` before each write. `CreateNew`, the size check after every read and the pooled-buffer return in `finally` are kept. The remark that claimed 64 KB reads is now true. Measured in a scratch console over one 256 MB multipart part to a real temp file, seven interleaved rounds on the Windows dev box: median 2,773 ms with 65,537 writes of at most 4,096 B before, 345 ms with 4,096 writes of 65,536 B after.
- **M-65.** `ConnectionLoggingMiddleware.InvokeAsync` returns the next delegate's task itself when Debug is off, so an asynchronously completing request no longer carries this middleware's state machine; the logging path moved to a private `InvokeLoggedAsync`.
- **M-76.** `StoredPath.SeparatorOf` uses the span `LastIndexOfAny('/', '\\')`, which needs no `char[]` per call.
- **M-31.** `ServedFileCache.ListPaths` fills a list presized to the entry count and sorts it in place, instead of a LINQ chain that grew its buffers by doubling.
- **M-78.** The `Program.cs` comment that said `TemporaryFolderVisibility` caches off the change token is corrected: it reads the options monitor on every access.
- **Tests.** `UploadControllerTest` gains three (64 KB writes from 4 KB reads, the limit stops before the crossing block is written, a several-block file arrives byte for byte through the real reader); `ConnectionLoggingMiddlewareTest` is new (Debug on logs both lines; Debug off hands back the next delegate's own task). Falsified on the clone: the old read shape turns both copy tests red, an `async` wrapper around `next` turns the Debug-off test red. The byte-for-byte test does not target either mutation, by design; dropping only the reader's buffer argument is caught by no test, since it changes cost, not behaviour.
- **First part: 1,399 tests passed** (576 unit, 776 integration, 22 architecture, 25 admin UI). The second part follows. All of its numbers are from a scratch console on the Windows dev box, built against the clone before and after the change; the database ones on a throwaway 25,000-file database at the live NAS settings (`cache_size` 2 MB, `mmap_size` 8 MB) and the NAS's live hiding - `.@__thumb` and `@Recycle` excluded, two folders temporarily hidden.
- **M-13, the delivery record (ADR 0052).** `/fileserver/file` and `/admin/media/file`, GET and HEAD, read `MediaFileDeliveryDto` through `GetDeliveryByPublicIdAsync`: eight columns and the subtitle-link `EXISTS`, hidden by `HiddenFromDelivery` through the same `FilterFiles`, compiled with `EF.CompileAsyncQuery` while nothing is hidden from delivery. `IMediaContentResolver.Resolve` takes the slim record. Medians of seven rounds of 2,000 random lookups, interleaved with a full-to-full control: with two delivery entries 438 against 110 microseconds and 105.2 against 35.4 KB a request, with none 379 against 37 microseconds and 91.1 against 9.1 KB. Both plans are one `SEARCH f USING INDEX IX_Files_PublicId` plus the correlated `SubtitleFiles` seek; the compiled query carries its tag.
- **M-32, corrected premise.** The subtitle route asks `ExistsDeliverableAsync` (one `EXISTS`, hidden the same way) instead of reading the full record and discarding it: 83 microseconds and 30.8 KB with two entries, 36 microseconds with none. `ITemporaryFolderVisibility` hands out `IReadOnlyList<string>`, which removes the copies in `FileServerController.GetSubtitle` and `SubtitleFileChecker.TryCheck` - the review had named `UploadDestination` and the validator, but those spread the options list, not this one, and are unchanged. The two places that hand a configured list to `HiddenPathQuery` go through `HiddenPathQuery.AsEntries`.
- **M-105, composed once.** `TemporaryFolderVisibility` keeps the lists it composed until `CurrentValue` hands out different lists - keyed on the two list instances rather than the options object, with their counts as a cheap guard against a list grown in place, which only the test pinning the guard does - so `HiddenFromListings` went from 37.7 ns and 88 B to 4.8 ns and 0 B. It still follows `CurrentValue`, never `OnChange`, as 6l requires, and logs each new composition at Debug.
- **M-77, measured and dropped.** Memoising `HiddenPathQuery.BuildPattern` per entry text took the NAS's four-entry listing predicate from 7.2-8.5 to 6.7-7.2 microseconds and 9,760 to 9,248 B, three interleaved runs; on a delivery read, with its two entries, that is about 0.5 microseconds and 256 B out of 110 microseconds - below the bar M-67 was dropped at, for a static cache with a cap and a sentinel. It was applied in the second part and reverted in the review fixes below; `BuildPattern` is the old builder again, now `internal` so `HiddenPathQueryTest` can pin its patterns. Recorded in decisions.md 7b.
- **M-70.** The shared read in `ServedFileCache` retires its own marker in a `finally`, attached once when the `Lazy` is created, instead of each joining caller adding a `ContinueWith`: 387 to 158 bytes a joining caller, 16 callers on one 64 MB read, medians of 12 rounds.
- **M-71.** `LoadAsync` returns `ServedFileLoad`, whose `IsMissing` is set when the cache itself found no file, so `MediaContentResolver` answers a missing preview without stat'ing it again: 22.7 against 15.6 microseconds a request. Every other empty answer still leaves the caller to check.
- **M-69.** `StaticResourceController` asks the cache before the disc and resolves each resource folder once per content root: 16.9 microseconds and 1,016 B against 0.6 microseconds and 680 B for a held icon. A held resource deleted from `Resources` is therefore still served until its entry expires, as media already is. A name that resolves outside the folder now logs a Warning of its own.
- **M-74.** The temporary subtitle zip is opened without `FileOptions.Asynchronous`, since `ZipArchive.Dispose` writes the central directory synchronously into it.
- **M-73, measured and applied.** `app.log` is buffered with a one-second flush (`Program.AppLogFlushInterval`), inside `Program.ConfigureAppLog`: 5.2-9.9 microseconds a range line unbuffered against 1.6-1.9 buffered, three interleaved runs of 20,000. The other three files stay unbuffered. Lines logged on `ApplicationStopped` still reach the file, because disposing the logger flushes it.
- **M-67, measured and dropped.** One pass-through endpoint filter costs 10.0 ns and three cost 37.6 ns, 0 B either way, so merging the three would save under 30 ns a request and re-test three security behaviours. Recorded in decisions.md 7b.
- **M-40, declined.** A combined metadata-and-content thumbnail read with the cache checked first cannot exist, because the cache key comes from the metadata read: it would read the blob on every cache hit or need an identifier-to-path cache, which section 3 rules out. Recorded in decisions.md 7b; the maintainer may reopen it for `ManageController.GetThumbnailDataAsync` alone, which always needs the content.
- **Tests, second part.** `MediaFileRepositoryTest` gains the delivery record's agreement with the full one on both branches, its hiding (temporarily hidden: gone; excluded: still served), its cache flag, the property-on-full-record pin with its count of eight, and `ExistsDeliverableAsync` against the full lookup. `HiddenPathQueryTest` is new (literal patterns and blank entries; its memo tests went with M-77). `TemporaryFolderVisibilityTest` gains the same list on a second read, delivery handing out the configured list itself, a list grown in place on either half, a concurrent read during a configuration change, and its change test now reads before it changes. `ServedFileCacheTest` gains missing against merely uncached, the marker retired after a shared read and after every waiter gave up; `MediaContentResolverTest` the cache's missing answer trusted; `StaticResourceControllerTest` is new; `AppLogOutputTemplateTest` gains a line reaching the open file within the flush interval. Falsified one mutation at a time on the clone, 16 of 16 red on the expected test (each cache key, the memo - since dropped, M-77 above - the delivery hiding rule and branch, the removed-link filter, the cache flag, the existence check's hiding, the marker's retirement, both halves of M-71, the stat before the cache and the stat on an unknown answer, the flush interval). M-74 changes no behaviour a test can see. A throwaway Host on ports 36852/36853 served a file whole, as a 206 range and to a HEAD on both ports, answered 404 for a temporarily hidden one on both, served the icon twice from the cache and 404 for a missing one, wrote `app.log` lines while running and its `ApplicationStopped` line on shutdown.
- **Review fixes (B2-1 to B2-11).** The delivery projection and its compiled query moved below the Browse projection's documentation, and `AppLogFlushInterval` above `AppLogOutputTemplate`'s, so each member carries its own. `Main` wraps the restart loop in `try`/`finally` and closes the static logger there: a throw before `Build()` - a missing connection string - otherwise left buffered `app.log` unflushed and lost the configuration warnings already written; for a host that did build it is a second dispose, which Serilog ignores. ADR 0043 is revised to name the two file actions ADR 0052 narrows. The `Program.cs` remark on `TemporaryFolderVisibility`, corrected in the first part, said it cached nothing; it now says what it keeps and when it lets go. Its own remark no longer claims a list "grown in place" is a supported case: the configured lists are treated as immutable once published, and the count is a guard for the tests that do. A static resource name refused for leaving its folder logs the refusal only, not also *does not exist*, for SCPD, icon and favicon alike; a blank name still logs that it does not exist. `ExistsVisibleAsync` is renamed `ExistsDeliverableAsync`, `UploadController.CopyToAsync` `CopyCappedAsync`, and M-77 is reverted, above. Tests: `StaticResourceControllerTest` gains the refusal logging once on both routes and the blank name's line; `HiddenPathQueryTest` loses its three memo tests. Falsified on the clone: logging not-found beside the refusal turns all three red, dropping the blank name's line turns its test red; removing the `finally` leaves a host that dies on a missing connection string with an empty `app.log`, where the fix writes both warnings. A throwaway Host on 36852/36853 answered 404 for a temporarily hidden file on all seven delivery routes - file GET and HEAD on both ports, the subtitle GET and HEAD, the admin subtitle list - and 200 for them before it was hidden; logged one Warning for a refused SCPD or icon name; and after an in-process restart and a stop logged each host's `ApplicationStopped` line, exiting 0.
- **1,438 tests pass after the review fixes** (593 unit, 798 integration, 22 architecture, 25 admin UI - the admin UI tests ran on the Windows dev box), the unreadable-folder test skipped on Windows. `DlnaServer.Core` goes from `1.1.1130` to `1.1.1201` in the first part, for the `IServedFileCache`, `ServedFileLoad` and `ITemporaryFolderVisibility` contract changes; Persistence, Host, UnitTests and IntegrationTests already carried `1201`. A new repository method, a new contract and per-configuration memos inside existing components add no component, caller or store, so `architecture.md` is unchanged. One more release-note line under 2.1, for `app.log`. ADR 0052 is new - the plan named 0051, which went to 6zy, so the ADR the plan gives B6 becomes 0053.

## 6zza. Perf batch B3: Browse outside SoapCore, the DIDL mapper, SSDP and description.xml (2026-12-01, product still `2.1.1201`)

Batch B3 of the 2026-11-30 performance review, all 22 findings. Same day as 6zz, so `DlnaServer.Host` stays `2.1.1201` and ships with the next Host bump, together with B1 and B2. Section number: the letters ran out at 6zz, so this is 6zza, following 6z -> 6za. Every number below is from a scratch console or a throwaway in-process Host on the Windows dev box, before against after, interleaved, unless it says otherwise. Every wire byte a television receives is pinned and unchanged; no television check is needed while the pins hold.

- **Wire pins first.** Before any production change, new pins were recorded from `6c71193`: `ContentDirectoryWireCaptureTest` starts the real Host and compares the whole HTTP response to twenty SOAP requests - status line, every header in order, body - against captures under `tests/DlnaServer.IntegrationTests/WireCaptures/ContentDirectory`, and asserts which side answered each (fifteen by the new middleware, five by SoapCore: a missing argument, two faults from bad input, an unknown action and `GetSystemUpdateID`). `ContentDirectoryBrowseTest` gains a 32-film page with four subtitles each (`WireCaptures/Didl`) and a narrow LG-like filter; `MediaControllerTest` pins `description.xml`; `SsdpMessageBuilderTest` pins every NOTIFY (alive and byebye, multicast and broadcast, all seven targets) and every M-SEARCH reply for a fixed clock, as literal strings. The captures were re-recorded once from `6c71193`, on Windows and in a Linux `sdk:8.0` container with identical results, after the first Linux run showed two fixture faults: a narrow-filter page sorted on dates that tie on Linux, and a 32-film page 540 bytes short of 65,536 there (decisions.md 7b).
- **M-03, M-16, M-29, M-61: Browse is answered outside SoapCore (ADR 0053).** `BrowseSoapMiddleware`, in front of the ContentDirectory endpoint, answers a Browse it reads strictly with SoapCore's own bytes - the same indented envelope, the request's `Content-Type` echoed, `Content-Length` framing, no `SOAPAction` header, because SoapCore sends none - from an `ArrayPoolBufferWriter<byte>`, and passes everything else, every fault and any Browse that throws to SoapCore unchanged. Assigning `BrowseResponse.Didl` still serialises at once, so a failure stays a fault, but into a pooled character buffer (`PooledStringWriter`, never presized) that the response returns when disposed. Through the real Host, 300 raw-socket requests a round: a 32-film page with four subtitles each (body 65.9 KB) went from 1.54-1.56 MB to 1.01-1.03 MB allocated per request and from 211 KB on the large object heap every request to none in steady state, gen2 from 7-9 to 0-2 per 300; a plain 32-item page from 756-773 KB to 463-466 KB. The `CompatibilityOptions.MaxBrowseRequestedCount` remark, which said the cap kept both strings in gen0, is corrected (R-3). The middleware's path test is ordinal, so a spelling of the control URL SoapCore might not route is never answered by it.
- **M-15.** `DlnaProtocolInfo` serves `protocolInfo` and `contentFeatures` from frozen tables for every catalogue MIME, listed profile and thumbnail arm, built by the same `BuildResource`/`BuildThumbnail` a miss calls; an operator's own profile goes in a cache capped at 256, built per call past the cap and logged at Debug. The media and thumbnail headers come from the same entry, so ADR 0015's pairing holds. Both strings for 32 items: 11.6 us and 30,976 B to 4.0 us and 0 B; the header pair 1.5 us and 432 B to 0.8 us and 0 B.
- **M-51, M-52, M-54, M-63: the mapper.** Subtitle resources go into a presized list with the eight-resource cap kept; `ThumbnailReference` is a `readonly record struct`; each subtitle's extension and URL are computed once and `CaptionInfoEx` reuses the resource's URL; `MapItem` and `MapContainer` take `DidlOptionalProperties`, so what a `Filter` drops is never built (`ApplyFilter` is gone; `BrowseMetadata` stays unfiltered, as before). Mapping a 32-film page with four subtitles each: 54.6 us and 145.3 KB to 41.4 us and 88.5 KB with `*`, to 38.4 us and 82.9 KB with the LG filter.
- **M-23: counts from the page.** A folder Browse reads its containers' and files' pages first and runs a `COUNT` only where a short page cannot tell it (`n < take` and, past the first page, at least one row back); a short page now sends two statements instead of four. Logged at Debug, per count, whether it was derived or run.
- **M-55, M-56, M-57.** `DidlDocument` shares one `XmlSerializerNamespaces` (0.73 us and 656 B to 0.36 us and 40 B per document) and `BrowseResponse` creates no throwaway document; a `*` filter gets an empty frozen set and a named one a presized set (232 B less per parse pair, about 0.15 us more - kept for the bytes); `ContentDirectoryService` maps the repository's lists into presized arrays without copying them.
- **M-58.** Preview warming stops at the first refusal for room - `IMediaCacheBacklog.Enqueue` now says why it refused (`MediaCacheEnqueueResult`) - and carries on past a preview already queued: 32 files with the slots full, 8.2 us and 8,224 B to 0.69 us and 256 B. Logged at Debug.
- **M-59, M-27.** `GetProtocolInfo` builds its source list once per options instance (27.6 us and 22.8 KB to 0.43 us and 32 B); `description.xml` is built once per device identity and description value by `DeviceDescriptionCache`, the `XmlDocument` round trip still inside the build (73.0 us and 61.2 KB to 1.9 us and 640 B a fetch).
- **M-28, M-12, M-60: the SSDP listener.** `SsdpSearchRequest.Parse` recognises an M-SEARCH on the raw bytes before a reply slot is taken, and reads ST and MX in one pass, so a foreign NOTIFY costs 0 B instead of 680 B and takes no slot, and a search parse 80 B instead of 1,568 B; a two-million-datagram differential fuzz against the old parser found no difference. The first dropped search is logged as before, the rest are counted into one Warning a minute and a quiet minute ends the flood at Information; log arguments are endpoints, not strings. An M-SEARCH without an ST no longer holds a slot through its MX wait - it was never answered either.
- **M-17, M-62, M-18: the SSDP notifier.** The 28 NOTIFY datagrams per identity are encoded once and sent through one socket per identity, reopened after a failed send with one Warning per fault; M-SEARCH replies are built from cached head and tail bytes with only DATE formatted (2,608 B to 0 B a reply). The network interfaces are re-read on an address-change event, every five minutes, or every interval while none is usable - the late-DHCP recovery unchanged - instead of every 30 s: 2,880 re-reads a day at 23-26 KB and 12-21 ms each on Windows down to 288. A missed event delays re-advertising by at most five minutes.
- **Tests and falsifiers.** New fixtures `ContentDirectoryWireCaptureTest`, `BrowseSoapMiddlewareTest`, `BrowseSoapRequestTest`, `BrowseSoapEnvelopeTest`, `BrowseRequestTest`, `ConnectionManagerServiceTest`, `MediaControllerTest`, `SsdpSearchRequestTest`, `SsdpListenerHostedServiceTest`, `SsdpNotifierHostedServiceTest`; additions to `DidlSerializerTest`, `BrowseResponseTest`, `DidlMapperTest`, `DlnaProtocolInfoTest`, `ContentDirectoryPaginationTest`, `ContentDirectoryPreviewWarmingTest`, `FileServerControllerTest`, `MediaCacheBacklogTest` and `SsdpMessageBuilderTest`. Falsified one mutation at a time on scratch clones: 24 of 24 (mapper, counts, caches), 25 of 25 (SSDP), 16 of 18 (Browse; the two survivors change `PooledStringWriter.Encoding`, which XmlWriter does not consult, so they are equivalent mutants), and 1 of 1 for the ordinal path test. The SSDP and ContentDirectory tests also pass in a throwaway Linux `sdk:8.0` container (236 integration tests, 114 Upnp unit tests).
- **1,628 tests pass** (638 unit, 943 integration, 22 architecture, 25 admin UI - the admin UI tests ran on the Windows dev box), the unreadable-folder test skipped on Windows. `DlnaServer.Upnp` goes from `1.1.1017` to `1.1.1201`; Core, Host, UnitTests and IntegrationTests already carried `1201`. The new middleware is a new caller of the ContentDirectory service, so `architecture.md`'s picture gains `BrowseSoapMiddleware` and `architecture.png` is re-rendered; the old "Browse, Search" edge is now "Browse" and "other ContentDirectory actions", since the service has no Search. `DeviceDescriptionCache` and the protocol and source-list memos are memos of a pure build inside existing components, as 6zz's were, and are not drawn. Nothing an operator would notice, so `release-notes.md` is unchanged. ADR 0053 is new, so the ADR the plan gave B6 becomes 0054.

## 6zzb. The B3 review's fixes, a switch back to SoapCore, and the leak fix seen working on the NAS (2026-12-01, product still `2.1.1201`)

The `/review-all --simple` pass over 6zza raised no Blocker or Major, and proved the wire unchanged: 35 raw-socket requests to a throwaway Host on `56e7e08` and one on B3 were byte-identical with only `Date` masked, and the M-SEARCH replies identical too. Everything it raised was applied in the same change, with the maintainer's go-ahead to continue on the recommended defaults. Same day, so `DlnaServer.Host` stays `2.1.1201`; `DlnaServer.Admin` goes from `2.0.1129` to `2.0.1201` for the Settings page.

- **`Dlna.Compatibility.AnswerBrowseOutsideSoapCore`, on by default.** `BrowseSoapMiddleware` reads it per request through `IOptionsMonitor`, so a Settings save applies to the next Browse; off, every ContentDirectory request goes to SoapCore, logged at Debug (EventId 9). It is on the Settings page's *Compatibility* panel as *Answer folder listings with less memory*, in the shipped `config.json`, and in `release-notes.md`. `ContentDirectoryWireCaptureTest` now runs as two fixtures, the switch on and off, against the same captures; with it off every case is answered by SoapCore and the bytes are the same.
- **A renderer's Filter no longer sizes anything.** `BrowseRequest.ParseProperties` presized its set from the comma count, so a Filter made only of commas allocated buckets on the large object heap on both paths; and it kept a string per distinct name, so a long list of made-up names did the same. The set now starts empty and keeps only the four properties a filter can leave out (`DidlOptionalProperties`), as their own constants. Tests pin a 200,000-comma Filter and 30,000 distinct names at under 4 KB allocated each.
- **The captures now see what their rendering hides.** The DIDL inside `Result` must hold no CR or LF, every envelope line break must be the platform's newline - a bare LF on Windows used to render identically - and the actual `Content-Length` must equal the capture's body once this run's values replace the masks.
- **An abandoned Browse is not handed to SoapCore**, which would only have run it again for a connection that was gone; logged at Debug (EventId 8), whether the abort surfaced as a cancellation or as the reader's own exception, which used to log a Warning claiming SoapCore answered. A header refusal the logging switch does not know falls back to the generic Debug line rather than throwing, which would have turned a hand-over into a 500. A request with a `Transfer-Encoding` is left to SoapCore, since its `Content-Length` does not frame it (EventId 6). The header refusals are an enum, each logged by its own message (EventIds 4-7), so a non-Browse POST formats nothing while Debug is off.
- **A failed SSDP socket re-reads the interfaces on the next pass**, whether it would not open or a send failed, rather than waiting up to five minutes for the safety check when the address-change event was missed. A failing send asks once per streak of failures, so a network that always refuses the broadcast copy is not re-enumerated every announcement; an address that cannot be bound asks every pass, no more often than before events were used, and its `UdpClient` is now disposed rather than left to the finalizer. The Debug reason reads *an address changed, or a socket on one failed*.
- **`DlnaProtocolInfo.GetResource(..., out bool wasCached)`** replaces `TryGetResource`, whose `false` meant "valid but not cached" while both callers used the value anyway; `ForResource` and `ContentFeaturesFor`, which had lost their production callers in 6zza, are gone and their tests use `GetResource`. One private `Pair` builds both strings.
- **Smaller ones.** `PooledStringWriter` is rented at a size taken from the page's object count (2,048 characters an object, capped at 1,048,576), so a full page no longer grows through every size, and its summary says it is a `TextWriter`. The mapper builds the folder icon URL once and lowers an extension in one helper; it logs under its own category, `DlnaServer.Host.Upnp.Control.DidlMapper`. Preview warming reports a one-based position. `description.xml`'s build and rebuild are two Debug messages. The two SSDP test registries are one, `ScriptedDeviceRegistry`, and the three Browse request bodies one helper, `BrowseSoapBodies`. Three log methods are renamed where their names had drifted from their messages; no EventId moved. CLAUDE.md now says that a memo inside an existing component is not drawn, and the wire captures are pinned to LF in `.gitattributes`.
- **Falsified one mutation at a time on a throwaway copy:** 23 of 23, the last three for the devil's advocate's fixes, after two survivors of the first pass were closed - the *two actions* case never reached the check, its second action having an undeclared prefix, and no test asked for a container's icon without its album art. The length check above was not killed on its own: its values come from the same run, so what it alone could catch is a line break the newline check now refuses first. One gap found and left open: a date that loses its trailing `Z` passes every capture, because the date mask `\d{4}-\d{2}-\d{2}T[\d:.]+Z?` swallows it; closing it changes the masked text, so the captures would have to be re-recorded from the code before a change. The devil's advocate held the approach and every finding; its three incomplete fixes (the filter, the abort's Warning, the re-read on every pass) and two misses (the throwing default, the leaked socket) are in the bullets above.
- **1,663 tests pass** (638 unit, 978 integration, 22 architecture, 25 admin UI - the admin UI tests ran on the Windows dev box), the unreadable-folder test skipped on Windows; the Release build is at 0 warnings.
- **The leak fix seen working on the NAS.** `2.1.1201+56e7e08` on .NET 8.0.20, deployed with `NasBuild.sh` at 20:04 and watched 20:33-20:48: three in-process restarts with the served-bytes cache at 397 MB brought the managed heap back to 12.6-17.7 MB ten seconds after each, each refill climbed to the same plateau of about 410 MB managed and about 608 MB working set, *Released 1 hot-reload subscription(s)* was logged at every shutdown and EventId 4 never. `AddPendingProcessingIndex` applied cleanly and no `PublicId` was regenerated across 25,947 files. The Maintenance *Restart* workaround is lifted.

## 6zzc. Perf batch B4, part one: a two-phase scan, one probe per new video, ffmpeg-scaled previews, large photos previewed (2026-12-01, product still `2.1.1201`)

Batch B4 of the 2026-11-30 performance review, nine of its fourteen findings; the other five (M-36, M-37, M-80, M-81, M-92) were not started when the session was wrapped up for a context clear, and are section 6zzd. Same day as 6zz-6zzb, so `DlnaServer.Host` stays `2.1.1201` and ships with the next Host bump, together with B1-B3. Numbers are from scratch consoles on the Windows dev box and a throwaway Linux `sdk:8.0` container, base (`3157441`) against the change, unless they say otherwise.

- **M-24: an excluded folder is not entered.** Both walks run through one `FileSystemEnumerable` whose `ShouldRecursePredicate` refuses an excluded folder (Trace, `LibraryScanner` EventId 3), instead of reading every `.@__thumb` and `@Recycle` file and filtering it afterwards; the per-file test still runs for an entry naming a file. Scratch tree of 1,000 media folders x 20 files, each with a 20-preview `.@__thumb`, plus a 2,000-file `@Recycle`: the file walk 434 ms / 14.2 MB to 55 ms / 9.5-10.4 MB, the folder walk 84 ms / 8.5 MB to 45-53 ms / 7.9 MB on Windows; on Linux half the `newfstatat` calls (4,064 to 2,059 per run, the excluded folders no longer opened).
- **M-25: the scan is two-phase.** `ILibraryScanner` gains `EnumerateFilePaths` (paths of media and subtitle candidates, nothing read about them) and `Describe`; `LibraryIndexer` batches the paths, asks the index which it holds, and describes only the rest (Debug, `LibraryIndexer` EventId 28). `EnumerateFiles` is the two composed. Taking size and dates from `FileSystemEntry` instead was measured and dropped: on Linux it still costs one `lstat` per file (20,000 per walk, base and entry-based alike), so only skipping known paths removes the scan's status read on the NAS.
- **M-82: an unchanged file allocates no stamp.** `ContentStamp.Matches` formats into the stack and compares; `From` uses the same formatter, so the text of every stored stamp is unchanged (pinned). The scanner's own `From` call now runs only for new files, through M-25.
- **M-41: a folder is listed once per reconcile page** for every absence question asked of it, and once per subtitle sync (Trace EventId 29, Debug 30 when it cannot be listed); a gone folder still means absent and an unreadable one still means unknown. Five deletions in one folder: one listing, where there were five pattern searches.
- **M-08 (option 1): the preview reuses the visit's probe.** `MediaProcessor` remembers the metadata half's `IMediaInfo` in a four-slot `ProbeMemo`, keyed on path, size and write time and handed out once (Debug EventIds 12, 13). Real ffmpeg 9.0.2 over five samples: stream probes per file 2 to 1. The container-tag probe (`ReadContainerTags`, on on the NAS) cannot be fed from Xabe's object model and stays, so a new video goes from three ffprobe runs to two.
- **M-09: ffmpeg scales the frame** with `scale='min(W,iw)':'min(H,ih)':force_original_aspect_ratio=decrease` before Skia resizes and encodes it - video frames and song covers. Same five samples, base against change: 1080p 480x270 and 480x270, a 90-degree portrait 202x360 and 203x360, anamorphic 720x576 450x360 both, 4K 480x270 both, a 3000x3000 cover 360x360 both; wall time per file (probe, frame, preview) 547-909 ms to 318-560 ms.
- **M-26: the decode budget is tested against the decode size - for layouts that decode a row at a time.** The plan's version, testing every JPEG and WebP by its scaled size, would have let a hostile progressive JPEG past the 24 MP cap: a 48 MP progressive photo decoded at 1/8 peaked at 173 MB, the baseline one at 35 MB, a lossy WebP at 61 MB. `ScaledDecode` reads the header and answers yes only for a single-scan sequential JPEG and a simple lossy WebP (Debug `ImageThumbnailGenerator` EventId 11 when it admits one); everything else is still judged by its full size.
- **M-42: an adopted preview is read once** when its content is kept, the header taken from those bytes. **M-79: the preview is encoded straight from the resized bitmap**, without an `SKImage` copy of its pixels.
- **Tests and falsifiers.** New `ContentStampTest`, `ScaledDecodeTest`, `ProbeMemoTest`; three `LibraryScannerTest` and two `LibraryIndexerTest` cases. Falsifiers: see the B4 implementation report.
- **1,690 tests pass** (663 unit, 980 integration, 22 architecture, 25 admin UI - the admin UI tests ran on the Windows dev box), the unreadable-folder test skipped on Windows; the Release build is at 0 warnings. `DlnaServer.Media` goes from `1.1.1114` to `1.1.1201`; Core, Host, UnitTests and IntegrationTests already carried `1201`. `ILibraryScanner` gains two members on an existing caller, so no arrow changes and `architecture.md` is unchanged. One release-note line under 2.1.

## 6zzd. Perf batch B4, part two: one queued change per copied file, the watch targets read once, the walk measured and left alone (2026-12-02, `2.1.1202`)

The other five findings of batch B4 (6zzc). A new day, so `DlnaServer.Host` goes to `2.1.1202`, and B1-B4 ship together with it. Numbers are from the Windows dev box unless they say otherwise.

- **M-36, measured and dropped.** The plan said to measure Browse p99 during a first fill before moving the walk onto a `LongRunning` thread. A scratch Host (ports 36852/36853) filled a fresh database from a 20,000-file tree (200 folders of 10 baseline 3000x2000 JPEGs, 45 `.mp3` and 45 `.mkv`, no ffmpeg) under `DOTNET_PROCESSOR_COUNT=4`, while SOAP Browse requests on the root and two folders ran at 20 a second per stream. During the walk (about 7-8 s): p99 19.3 ms, max 30.0 ms with one stream (131 requests); 20.8 ms, max 21.4 ms with three (464); 17.6 ms, max 36.2 ms with three under `DOTNET_PROCESSOR_COUNT=2` (447). After the walk, while previews were made: 19.0, 64.9 and 10.4 ms. The walk does not move Browse latency, so there is nothing for a dedicated thread to fix - and one would hold its thread only until `IndexAsync`'s first real yield. Recorded in decisions.md 7b; reopen only with a NAS measurement.
- **M-37: a copied file is one queued change.** `FileSystemChangeWatcher` keeps, per path, the content change still waiting in the channel and the newest write; a further write to that path only moves the write forward, lock-free, and the reader behind `Events` (`CoalescingReader`) hands the event out carrying it, so the settle window still restarts on every write (Trace EventId 7 per folded write). A delete or rename forgets the entry, so a write after it queues behind it; only the event that owns an entry takes it; a fold never moves the newest write back, since two writers can fold out of order; and a change the full queue refused removes its entry rather than leave the file folding into an event nobody reads. 10,050 writes to one file now queue one event and request no rescan. The out-of-order fold was found by the race test itself once it checked every one of 2,000 short rounds rather than only the end of one long run: without the guard 55 rounds lost their newest write. A single watcher raises its events on one thread, and nested source folders are collapsed by `NormaliseSourceFolders` before a watch is attached, so production can meet it only while a `Restart` overlaps the old watch's last callbacks with the new watch's first (corrected in 6zze). The channel and its 10,000-slot bound are unchanged - the plan's dictionary swapped by `Drain` would have lost the order of a change, a delete and a new change on one path.
- **M-80: the watch targets are read once per configuration.** `ReadWatchTargets` compares the configured lists against what it last read and reuses the normalised targets while they match (Debug EventId 14 on a re-read). Compared by content, not by `ReferenceEquals` on the options instance as the plan put it: several watcher tests, and any in-place edit, change the lists on the same `DlnaOptions` object, which a reference check would have missed.
- **M-81: an excluded content change is dropped before the folder test** (`FileSystemChangeWatcher` Trace EventId 8), so each preview the server writes into `.@__thumb` no longer costs a `Directory.Exists`. Behaviour-neutral: `Publish` dropped the same events.
- **M-92: the pending set gives its room back** once it empties with a capacity above 1,024 (Debug EventId 15); everyday changes stay below that and never pay for a regrow.
- **Tests and falsifiers.** Five `FileSystemChangeWatcherTest` cases (one write per copy, the next write queued after a read, writes around a delete, the refused change, the race) plus the excluded-change case; `FileWatcherHostedServiceTest` gains the re-read and the trim (two cases). Falsifier 12/12 in a throwaway copy: no newest write handed out, no folding (it spins, so the hang guard ended the run - red by hang), a delete that does not forget, no owner check, a fold dropped on a lost race, a refused entry kept, the exclusion test removed, no target cache, a cache keyed on the options instance, no trim, a trim at any size, and the guard against moving the newest write back. The race test first let the lost-race mutant survive; it was rebuilt as 2,000 short rounds, which is what caught the out-of-order fold.
- **1,699 tests pass** (669 unit, 983 integration, 22 architecture, 25 admin UI - the admin UI tests ran on the Windows dev box), the unreadable-folder test skipped on Windows. The Release build is at 0 warnings. `DlnaServer.Media`, UnitTests and IntegrationTests go to `1.1.1202`, `DlnaServer.Host` to `2.1.1202`. No new component and no new caller - the watcher already fed the indexer - so `architecture.md` is unchanged. One release-note line under 2.1.

## 6zze. The B4 review's fixes (2026-12-02, `2.1.1202`)

The `/review-all --simple` pass over 6zzc and 6zzd raised no Blocker or Major: two Warnings, sixteen Suggestions and a nit (B4-1 to B4-19). The maintainer took four decisions up front - keep the owner/timestamp fold, keep `EnumerateFiles`, add a source ceiling, and reset no failure counter - and the rest were fixed where the review rated them valid. Same day as 6zzd, so `DlnaServer.Host` stays `2.1.1202`; `DlnaServer.Core` goes from `1.1.1201` to `1.1.1202` because `ContentStamp` changed in B4 and the batch is committed today.

- **B4-1: the release note no longer promises what a deploy cannot do.** A photo skipped as too large counted as a preview failure, and after `MaxFailureCount` the pending query stops asking for it; B4 resets no counter. The 2.1 note now says such a photo gets its preview once its previews are rebuilt, and the decisions.md 7b bullet says to read the NAS log after that rebuild, not after the deploy.
- **B4-2 and B4-3: a refused change is cleaned up by its owner, and owners compare by identity.** A writer folding a later write in while the full queue refused the change replaced the entry, so the cleanup's value-matching `TryRemove` missed it and the path folded every later write into an event nobody read. The cleanup and the reader now share `TakeOwnedEntry`, which removes the entry only while the given event owns it, and the entry is a class (`QueuedChange`), so `TryUpdate` and `TryRemove` compare by reference rather than by `FileChangeEvent`'s record equality. The new test forces the fold from inside the refused write (the resync log line is written there) and checks the next write is delivered; reverting the fix turns it red.
- **B4-4: the race guard's justification is corrected** in 6zzd: nested source folders are collapsed before a watch is attached, so the real window is a `Restart` overlap.
- **B4-5: the layout is read from the open stream, before the codec, with a ceiling.** `ScaledDecode.ReadBoundedLayout` reads the header from the stream `SKCodec.Create` is then given, and rewinds it first, so no second open of the file can see other bytes; the format it found must equal `codec.EncodedFormat`; and nothing over 200 MP (`MaxSourcePixels`) is admitted whatever its layout (Warning, `ImageThumbnailGenerator` EventId 12). The header is now read for every image, where it was read only for one over 24 MP - a few KB the codec reads anyway.
- **B4-6: a gone folder and an unreadable one log apart** - `LibraryIndexer` EventId 30 (gone, its files count as absent) and 31 (unreadable, none of them do).
- **B4-7:** performance.md separates the walk's own `newfstatat` halving from the per-file `lstat` the two-phase scan removed. **B4-8:** three comments left stale by B4 are corrected (`Describe`, the `FlushFilesAsync` summary, the out-of-memory paragraph moved to the budget check). **B4-9:** a `Changed` for a path already queued folds before the exclusion and folder tests, so a copy costs a dictionary lookup per write instead of a stat. **B4-10:** the walk builds a candidate's full path once; the extension test moved into the include predicate. **B4-11:** the fill-byte loop in `ReadMarker` stops at the 1 MB header limit.
- **B4-12: no change.** `EnumerateFiles` stays on the interface, as recorded in decisions.md 7b. **B4-13:** a test pins that a walked path is spelled as `Describe` spells it for a root with a trailing separator. **B4-14: skipped and recorded as open work** in decisions.md 7b - a per-file fallback is a second code path for a folder size no library has.
- **B4-15 to B4-17, B4-19:** the JPEG markers are named constants with the frame and scan fields commented; one `IsContentChange` helper; `TakeNewestWrite` sits by the reader; the asymmetric target comparison has its line; `IsSameEntries` became `SequenceEqual` with the ordinal comparer; the restating comment is gone; one shared `EventIdLogger<T>` replaces the two test clones; the scale-filter test moved to `MediaProcessorTest`; the bare EventIds and the queue capacity are named in the tests; the new multi-parameter signatures are one parameter a line, and the cap comment is three lines. Not applied, as Notes on committed code: the `capacity: 4` back-pointer, inlining `EnumerateFolder`, `knownDuration`. **B4-18: no change** - the coalescing dictionary is bounded by the queue.
- **Tests and falsifiers.** One new `FileSystemChangeWatcherTest` case for B4-2 and one for B4-9, three `ScaledDecodeTest` cases, two `ImageThumbnailGeneratorTest` cases (admitted under the ceiling, refused over it) and one `LibraryScannerTest` case. Falsifier 4/4 in a throwaway copy: the value-matching cleanup, the ceiling disabled, the fill-byte cap removed, the queued-path fast path removed.
- **1,707 tests pass** (677 unit, 983 integration, 22 architecture, 25 admin UI - the admin UI tests ran on the Windows dev box), the unreadable-folder test skipped on Windows. The Release build is at 0 warnings. No new component and no new caller, so `architecture.md` is unchanged.

## 6zzf. Perf batch B5: the admin pages (2026-12-02, `2.1.1202`)

Batch B5 of the 2026-11-30 performance review, all 17 findings: fourteen applied, M-48 measured and dropped, M-06 measured and left to M-05, and M-103 a comment. Same day as 6zzd, so `DlnaServer.Host` stays `2.1.1202`. Database numbers are from a scratch console on the Windows dev box, pinned to its performance cores, over a throwaway database of 25,000 files in 2,000 folders built through the real migrations, at the NAS's `cache_size` 2 MB and `mmap_size` 8 MB; medians of nine interleaved rounds after two warm-ups. The page behaviour was checked by driving a scratch Host on ports 36852/36853 in Chrome.

- **M-05: the Dashboard's counts last a day.** `LibraryCountsCache.MaxAge` goes from ten minutes to 24 hours. The ten minutes was the only recount a quiet library ever saw - the NAS slow log's 10:00-10:05 cadence, 39 of November's 101 entries - and it defeated the spin-down the cache was built for. It is safe only because every count-changing writer marks the library, and **`LibraryWriterMarksTest`** (ArchitectureTests, new) is what keeps that true: every non-read method on the four library writers is listed as count-changing or count-neutral, so a new one fails until someone decides, and every source file under `src/` that calls a count-changing write must call `MarkChanged()`. `SubtitleEditor` was already a marker; decisions.md section 7 named only three.
- **M-101: one recount at a time.** `LibraryCountsCache.GetOrCountAsync` holds a `SemaphoreSlim` around the count and re-checks the snapshot after the wait, so a second Dashboard missing at the same moment takes the first one's counts. A lock rather than the plan's shared `Lazy<Task>`: each Dashboard still counts on its own circuit's `DbContext` and token, so one circuit closing cannot cancel another's count. Logged as EventIds 1 (Trace, counts reused), 2 (Debug, recounting and why) and 3 (Debug, taken from another Dashboard).
- **M-35: a pass that changed nothing does not mark.** `LibraryIndexer.IndexAsync` marks when the pass added, updated or removed a file or folder, or threw; a completed no-op pass logs EventId 32 (Debug). Subtitle links are not in `LibraryIndexResult`, so the subtitle sync marks for itself when it linked or unlinked one - found while writing the test, since a pass that only picks up a new `.srt` reports no changed file and the Dashboard counts linked subtitles.
- **M-34: the Dashboard renders only what changed.** The five-second tick formats its figures, compares them as a record with the last drawn set, and skips `StateHasChanged` when they match (EventId 1, Trace); the process start time is read once, statically; the hidden-folder list is compared by reference through the new `HiddenFolderKey` and joined only when replaced. The plan's idle cut-off stays out, as decided.
- **M-06: re-measured and left to M-05.** One Dashboard recount costs 36.5-38.9 ms with the NAS's four hidden entries, 23.3 ms with the default two, 6.8 ms with none; `GetLanguagesAsync` 47.9 against 13.7 ms. The predicate is about 8 ms per entry per pass - 82% of the count with four. With the count now running on change rather than every ten minutes, ADR 0019 stands.
- **M-10: *Recently added* is re-read only when it can have changed.** The Library root's thirty-second tick now reads the list when the change generation, the hidden folders or *how many to show* moved, when a file it shows still waits for its details or preview, or after ten minutes (`Library.RecentRefreshReason`; EventIds 1, Trace, and 2, Debug). The waiting-file arm is a deviation from the plan's wording and the reason this is not the gate section 6u turned down: processing does not mark the library, and without it a new preview would have waited up to ten minutes again.
- **M-11: tiles draw only when they change, and the search boxes bind on change.** `MediaTile.ShouldRender` skips a draw when the file record is equal, the link reads the same and the tooltip switch has not moved (`MediaTile.IsUnchanged`). Both search pages drop `@bind:event="oninput"` (part 2, approved in plan section 6): Enter still runs the search with the text just typed - checked in the browser - and the summary changes on Enter, *Search* or leaving the box. One release-note line.
- **M-95:** `MediaTile` looks the media kind up once per parameter set instead of up to five times per draw. **M-96:** both search pages build their filter summary again only when a filter changed. **M-45:** the three file-type dropdowns draw from `MimeOptions`, value/label pairs built once, instead of boxing and formatting about 140 enum values per row per render; the option values are the member names `@bind` parses, as before. **M-102:** a tag's stream index is formatted with the invariant culture. **M-103:** `App.razor`'s comment no longer says the Dashboard has no buttons and costs only a render.
- **M-33: one read where the prerender and the circuit both read.** Search files hands its languages to the circuit through `PersistentComponentState` (EventId 2, Debug); on a full page load the log showed *taken from the prerender* and no second read. An enhanced navigation into a running circuit gets nothing handed over on .NET 8 and reads them, as before. Preview's prerender reads `GetWithDetailsAsync` only (EventId 1, Debug); tags, the subtitle download and *N of M* appear when the circuit attaches.
- **M-46: a subtitle edit re-reads only what it can change.** `SubtitleEditor`'s `OnCompleted` now calls Preview's `OnSubtitlesChangedAsync`, which reads the details and the usable-subtitle count again and leaves the tags and the neighbours (EventId 2, Debug). The file-type editor and the processing actions still reload the page, since a new type can change the neighbours.
- **M-47: folder and subtitle checks off the circuit's thread.** The Settings *Check* buttons and the subtitle editor's *Check*, *Add* and missing-link checks run on the thread pool with their buttons disabled; Settings refuses a second check while one runs (EventId 1, Debug).
- **M-48, measured and dropped.** The breadcrumb's one lookup per ancestor costs 282, 507 and 683 microseconds for 2, 4 and 6 ancestors; a recursive CTE for the ids plus one projection, a flat 328-347; the same CTE composed through `FromSql` into one command, a flat 1.4 ms, because SQLite scans every folder for it. A third of a millisecond at depth 6 is not worth raw SQL and a second hiding rule that would treat a hidden ancestor differently. Recorded in decisions.md 7b.
- **Not logged:** `MediaTile`'s skip, which runs up to two hundred times per keystroke; a logger per tile would cost more than the decision. Everything else B5 decides is logged, listed in decisions.md 7b.
- **Tests.** `LibraryCountsCacheTest` gains five (a day's age, the single flight under a held count, a failed count releasing the lock, reuse and store through `GetOrCountAsync`); `LibraryIndexerTest` three (a no-op pass leaves the signal, a pass that only links a subtitle marks it, a cancelled pass marks it); `LibraryPageTest` seven for `RecentRefreshReason`; `MediaTileTest`, `MimeOptionsTest` and `HiddenFolderKeyTest` are new; `LibraryWriterMarksTest` adds two architecture tests. bUnit was approved but not added: the solution's pattern - `internal static` decisions on the component, tested from IntegrationTests - covered every rule without a new package. Falsifier 12/12 in a throwaway copy: the ten-minute age, the re-check after the wait, the lock released only on success, the indexer marking every pass, the subtitle sync not marking, the waiting-file and count arms of RecentRefreshReason, the tile ignoring the tooltips or the link, the key ignoring a grown list, FileTypeEditor not marking, and the servable options reordered.
- **1,735 tests pass** (677 unit, 1,009 integration, 24 architecture, 25 admin UI - the admin UI tests ran on the Windows dev box), the unreadable-folder test skipped on Windows. The Release build is at 0 warnings. `DlnaServer.Admin` goes from `2.0.1201` to `2.0.1202` and `DlnaServer.ArchitectureTests` from `1.1.1017` to `1.1.1202`; Host, IntegrationTests already carried `1202`, and Persistence is untouched now that M-48 is dropped. No new component and no new caller - `LibraryCountsCache` and the change signal were already wired, and `HiddenFolderKey` and `MimeOptions` are per-page memos and constants - so `architecture.md` is unchanged. One release-note line under 2.1.

## 6zzg. The B5 review's fixes (2026-12-02, `2.1.1202`)

The `/review-all --simple` pass over 6zzf raised no Blocker or Major: three Warnings, twelve Suggestions and three nits (B5-1 to B5-15). The maintainer took the decisions on the three Warnings and on B5-4, B5-5, B5-9 and B5-11 up front, and the rest were fixed where the review rated them valid. Same day, so `DlnaServer.Host` stays `2.1.1202`; every project touched - Core, Host, Admin, IntegrationTests - already carried `1202`.

- **B5-1: a subtitle is linked to the file it was checked for.** Since M-47 the subtitle check is a thread-pool hop, and Preview keeps Next and Previous live while it runs and hands the same editor the next file, so *Add* read the new file after the await: a path checked against one film's folder was linked to its neighbour, which shares the folder, and a television was served the wrong subtitles. `SubtitleEditor.CheckPathAsync` now takes the file before the hop, holds the busy flag itself (B5-12: one bracket instead of two), returns the file with the path, and shows a verdict only while that file is still shown - otherwise it logs it (EventId 1, Debug). `SubtitleEditorTest` drives the component without a renderer, holds the check open, steps the page, and checks which file got the link; `FakeSubtitleRepository` records hand-added links for it.
- **B5-2 and B5-7: the indexer marks in one place, and a pass that only adds folders marks.** Configuring the parent of an indexed source folder inserts the parent's row and nothing else, and `LibraryIndexResult` had no field for it, so since M-35 that pass marked nothing and the Dashboard's *Folders* stayed one short for up to a day. The result now carries `DirectoriesAdded`, `SubtitlesLinked` and `SubtitlesUnlinked`; `IndexAsync` decides from them alone (`HasChangedTheLibrary`, was `HasChangedFiles`), the subtitle sync's own `MarkChanged` is gone, and EventId 32 - "changed nothing, signal left as it is" - is true again. The scan-finished line (EventId 2) names the folders added. A new `LibraryIndexerTest` case runs a folder-only pass; the subtitle case also checks the link count.
- **B5-3: a file whose processing was given up no longer holds *Recently added* open.** The gate's waiting test was the one `MediaFileFacts` prints *no preview* on, so a file retired by `MaxFailureCount` - missing ffmpeg, an unprobeable file - kept the list re-reading every thirty seconds, as the review's scratch Host showed. `MediaProcessingProgress` (Core, new) holds `MaxFailureCount` and the one rule the processing service claims work by - not suppressed, stamp not the content stamp, under the cap - and both `MediaProcessingHostedService.ProcessOneAsync` and the Library gate use it; the host's `MaxFailureCount` is now Core's, so the ADR 0051 index test still ties it. `MediaFileFacts` keeps its own test, since its note is what is missing, not what is coming. The waiting arm stays.
- **B5-4: a waiter takes newer counts instead of counting an older library.** `LibraryCountsCache` treats a snapshot of a newer generation as fresh. **B5-15:** EventId 3 now says the counts were already stored when the lock was taken, with both generations, instead of claiming another Dashboard counted. **B5-9: the cache is no longer `IDisposable`**: the semaphore never creates its wait handle, and disposing it at shutdown could throw at a waiting Dashboard; CA1001 is suppressed on the class with that reason.
- **B5-5 and B5-14: Preview's prerender leaves the subtitle editor out**, so the three documents that said it reads the details only are now right; the check is named `IsPrerendering`, with the line that .NET 8 has no `RendererInfo`.
- **B5-6: the Dashboard and *Recently added* follow the tooltip period.** It ends on a clock and marks nothing, so the switch is in the Dashboard's figures and in the Library key. **B5-11: the Dashboard compares only what it draws** - the cache report's four tiles as text - and leaves out the working set, the managed heap and the collection counts, which moved on nearly every tick; they are drawn with whatever else changes, at least once a minute when the uptime moves. One release-note sentence each for that and for the subtitle panel appearing with the circuit.
- **B5-10: the file search's summary memo compares a copy of the whole form.** `Criteria` is a `sealed record` and the memo holds `_criteria with { }`, replacing the hand-copied fifteen-field key; Search folders' memo is gone.
- **B5-8: no change** - the per-file tripwire stays, and the indexer now marks in one place. **B5-12:** folded into B5-1. **B5-13: skipped and recorded as open work** in decisions.md 7b - a form submit changes markup the UI tests hold, for a page diff that is cheap now. **Nits:** `RecentRefreshReason`'s first parameter is `shownUnder`; `MediaTile`'s fields are `_last*`; the Library's refresh-interval comment no longer claims the Dashboard's interval; the double blank line was not present in the tree.
- **Approved by the maintainer on 2026-12-02**, and recorded in decisions.md 7b: the four B4 deviations (M-09 on song covers, M-26 narrowed to row-at-a-time layouts, M-37 keeping the bounded channel, M-80 by content) and leaving the three B4 review notes on committed code as they are.
- **Tests and falsifiers.** New `SubtitleEditorTest`; `LibraryIndexerTest` one case, `LibraryCountsCacheTest` one, `LibraryPageTest` three (a retired file, a half-retired one, the tooltip switch). Falsifier 7/7 in a throwaway copy: *Add* linking the file shown now, folders and subtitle links each dropped from the marking test, the failure cap dropped from the shared rule, the Library back on the old test, the older generation recounting, and the tooltip arm removed.
- **1,741 tests pass** (677 unit, 1,015 integration, 24 architecture, 25 admin UI - the admin UI tests ran on the Windows dev box), the unreadable-folder test skipped on Windows. The Release build is at 0 warnings. `MediaProcessingProgress` is a static rule in Core, not a component, and nothing gained a caller, so `architecture.md` is unchanged.

## 6zzh. Perf batch B6: forced collections, the configuration watcher and the GC setting (2026-12-02, `2.1.1202`)

The last batch of the 2026-11-30 performance plan, ten findings plus M-106. Same day as B5, so `DlnaServer.Host` stays `2.1.1202` - already tagged `v2.1.1202` on `0f10143`, so this ships with the next day's Host bump; every project touched - Host and IntegrationTests - already carried `1202`. The decision is [ADR 0054](ADR/0054-forced-collections-do-not-compact-and-wait-for-a-payload.md), the section 3 rule in decisions.md is rewritten to describe the collections that exist, and the open work and deviations are in the decisions.md 7b B6 block. Measured in a disposable local Linux container (`DOTNET_GCHeapHardLimit=0x80000000`, `--memory 3g`, 4 CPUs, `MALLOC_ARENA_MAX=2`, scratch SQLite, ports 36852/36853), removed after each run.

- **M-02: neither automatic collection compacts.** `ServedFileCache.CollectEvictedMediaAsync` and `MediaProcessingHostedService.SettleAsync` call `GC.Collect(..., compacting: false)` and no longer set `CompactOnce`; the one-second deferral and the coalescing stay, and *Empty the memory* still compacts. Replaying the 264.9 MB scenario - a film cached, then expired - the base and the change released it alike: managed heap 276 -> 8.7 MB, committed back to 19.7 / 20.3 MB. With three films live (777 MB on the large object heap) and one expiring, both went to 512 MB and about 532 MB committed. The pause: 10.8 ms compacting against 10.7 ms not with one film, 21.3 against 6.1 ms with 512 MB still live. Working set did not fall within ten seconds in either build (436 / 947 MB). One run each; the gap is believed to grow with the live large object heap, as the review's 266 ms for 1.75 GB on a dev box suggests.
- **M-104: an eviction forces a collection only once 32 MB of evicted media has piled up** since the last gen2 (`IsCollectionDue`, `EvictedBytesPerCollection`); a smaller one logs EventId 9 (Debug). The tally is cumulative and resets on any gen2 - a deviation from the plan's wording, whose own example test contradicted it; awaiting confirmation, see 7b. The eviction callback takes the logger as its state rather than the store, so a pending collection cannot root a disposed store. Each forced collection logs its pause and `Compacted` (EventId 10).
- **M-21: a processing run settles only once it is worth it** - 50 files since the last settle, or 64 MB of working-set growth since the first unsettled file; otherwise EventId 12 says why and the count carries over. Measured by copying JPEGs in batches of 1, 1, 1, 10, 10, 50 and 200 with a Browse every 50 ms: the base settled seven times, each giving back 3-13 MB, 16 gen2 collections in all; the change deferred five runs (the working set at most 26 MB up), settled after the 50 and the 200, 6 gen2 in all, and sat at 200.0 MB after five idle minutes against the base's 197.1. Browse p50/p99 7.6/17.4 ms on the base, 7.0/15.4 on the change. The thresholds stand; the growth arm never fired on photos and is unmeasured on video (no ffmpeg in the container).
- **M-38: dropped, measured.** At the 256 MB budget a 25,000-preview browse at fifty times a television's pace re-read at 99.34%; `CompactionPercentage` stays.
- **M-43: concurrent GC stays on, measured.** The same processing-and-Browse run on the change with `DOTNET_gcConcurrent=0`: 6 gen2 collections, as with it on; working set 188.0 MB straight after the batches against 199.0, but 219.9 MB after five idle minutes against 200.0; Browse p50/p99 7.4/15.3 ms against 7.0/15.4. The plan's bar was a better working set and fewer gen2 with Browse p99 unchanged, and neither improved, so `ConcurrentGarbageCollection` stays `true` - read back from the published `runtimeconfig.json` (`System.GC.Concurrent: true`). One run each; a day's gen2 count was not measured.
- **M-07 and M-50: an invalid `config.json` is logged once per bad edit**, with EventId 3 (Information) once it validates again; the monitor's volatile fields are written only on a change. One release-note line under 2.1.
- **M-83: a save is read once.** The watcher compares the file with the bytes the last `Load()` read and skips an identical one (EventId 5, Debug); the debounce is `await Task.Delay`. Compared by content rather than write time and length - a deviation awaiting confirmation, see 7b.
- **M-93: the default `appsettings*.json` sources are no longer watched**, and **the `config.json` watch no longer outlives its host.** `Program.WithoutDefaultSourceWatches` puts `--hostBuilder:reloadConfigOnChange=false` first in the arguments, in code. Counting inotify instances and watches in the container across three in-process restarts (`POST /manage/restart`) then found a leak the base hid: `FileConfigurationProvider` never disposes its file provider in .NET 8, so the `PhysicalFileProvider` that `ResolveFileProvider()` creates for `config.json` - a recursive watch on the publish folder, ten directories there - stayed running after each host was disposed until a gen2 happened to collect it. The base's startup settle forced two gen2 at every start, which collected them; with M-21 deferring a two-photo run, nothing did, and the change grew by one instance and ten watches per restart. `LastGoodJsonConfigurationSource.OwnsFileProvider`, set by `DlnaConfigurationFile` when it resolved the provider itself, now makes the provider dispose it. Measured with `DOTNET_USE_POLLING_FILE_WATCHER=false` - the SDK image sets it to `true`, under which every config watch polls and the first count read 1 instance and 4-5 watches in both builds:

  | After | Base `0f10143` | B6 before the fix | B6 |
  | --- | --- | --- | --- |
  | Start | 3 instances, 22 watches | 2, 13 | 2, 13 |
  | Restart 1 | 4, 35 | 3, 25 | 2, 15 |
  | Restart 2 | 4, 35 | 4, 35 | 2, 15 |
  | Restart 3 | 4, 35 | 5, 45 | 2, 15 |

  After three restarts the base held three recursive watches on the publish folder besides the media tree's, and B6 one - `config.json`'s, with `appsettings`'s gone. A config.json edit still reloads - `DlnaConfigurationFileTest`'s watcher tests wait for the real watcher - and a new test disposes the configuration and checks the file provider went with it.
- **M-44: the section 3 "kernel `sendfile`" line is corrected.** Kestrel's `IHttpResponseBodyFeature.SendFileAsync` is `SendFileFallback.SendFileAsync` (read in the `dotnet/aspnetcore` release/8.0 source): a `FileStream` and one `ArrayPool` buffer of 16 KB per response. An `strace -f` of the running Host streaming a 20 MB file from disc (file cache off) showed no `sendfile` call, 16,384-byte `pread64` reads totalling 21.7 MB and `sendmsg` writes totalling 20.97 MB. Nothing is buffered whole, which is what the rule needs; only the mechanism was wrong.
- **M-106: already closed** by ADR 0050 and section 6zx before this batch.
- **Fixed on the way:** "Where things stand" said the NAS was last seen on `2.1.1129`; it was `2.1.1201+56e7e08`, read on 2026-12-01. `performance.md` still described the 1 GB / 512 MB cache defaults of September and called *Empty the memory* the only forced collection; `configuration.md` said a refused value is logged on every read and did not say `appsettings.json` needs a restart; `troubleshooting.md` gained the once-per-edit and identical-save behaviour.
- **Tests and falsifiers.** New in `ServedFileCacheTest`: the threshold (10 x 1 MB -> no collection, 32 MB -> exactly one), the tally forgetting what a gen2 freed, a concurrent tally, and a forced collection logging `compacted False`; the WeakReference test now uses a 32 MB film. `MediaProcessingHostedServiceTest`: a one-file run defers, and the threshold cases. `LastGoodDlnaOptionsMonitorTest`: 100 reads log once, 8 x 500 concurrent reads log once, a second bad edit logs again, a recovery logs once and flips `IsCurrentValid`. `DlnaConfigurationFileTest`: a save's bytes are not re-read, a same-length edit is, and disposing the configuration disposes the file provider. `RestartReleasesHostTest`: the built Host watches `config.json` and no `appsettings` source, and a trailing value-less switch cannot swallow the argument. Falsifier 8/8 in a throwaway worktree: compacting restored, the 32 MB threshold dropped, the gen2 reset dropped, the settle gate always open, the content skip off, logging on every read, the argument dropped, the file provider left undisposed - each turned its tests red.
- **1,763 tests pass** (677 unit, 1,037 integration, 24 architecture, 25 admin UI - the admin UI tests ran on the Windows dev box), the unreadable-folder test skipped on Windows. The Release build is at 0 warnings. No component, caller or store was added, so `architecture.md` is unchanged. One release-note line under 2.1.

## 6zzi. The B6 review's fixes (2026-12-02, `2.1.1202`)

The `/review-all --simple` pass over 6zzh raised no Blocker or Major: three Warnings, fourteen Suggestions and six personal nits (B6-1 to B6-17). The maintainer took the decisions on the three Warnings and on B6-17 up front; the rest were fixed where the review rated them valid, or skipped with a reason in decisions.md 7b. Same day, so `DlnaServer.Host` stays `2.1.1202`; the two projects touched - Host and IntegrationTests - already carried `1202`. B6 is local only: `v2.1.1202` is on `0f10143`, so it ships with the next day's Host bump.

- **B6-1: one throw in the eviction collection no longer disables every forced collection.** `CollectEvictedMediaAsync` set the static in-progress flag, ran the B6 diagnostics, and cleared the flag at the end with no `try`/`finally`. A throw there - most likely a log call through a logger an in-process restart had disposed - left it set for the life of the process, so no eviction collected again and every settle skipped its collections. The flag is now cleared in a `finally`.
- **B6-3: a sweep that evicts two films forces one collection, not two.** The request flag was cleared before the one-second wait, so a film evicted during it asked again and the loop ran a second, empty full blocking collection. It is now cleared just before `GC.Collect`.
- **B6-2: ADR 0054 is narrowed to what was measured, and EventId 10 logs committed memory.** No new measurement was run. "A dead large object's region is returned either way" now reads as measured for films that own their region, under a heap hard limit. Small payloads sharing a region, and a heap with no limit - the NAS's `NasBuild.sh` shape, which M-104 now feeds photos and songs into - are open work in 7b: a replay at 256 MB / 32 MB without a limit. EventId 10 adds `TotalCommittedBytes` as of the previous collection and after this one, so a NAS log can answer it. The `CollectEvictedMediaAsync` remark and `performance.md` say the same.
- **B6-4: the release note names what became restart-only.** An edit to `appsettings.json` - `AllowedHosts` and the logging levels among them - now takes effect at the next restart. It used to say the logging levels "already did", which was true of Serilog's overrides but not of the `Logging` filters or `AllowedHosts`. The `WithoutDefaultSourceWatches` remark is corrected with it.
- **B6-5: one save is read once, even when several change events wake together.** Each event of a save starts its own debounce, and the change check ran outside `_loadGate`, so two waits waking together both found the file changed and both read it - the review's scratch Host showed it on a restore after a delete. The disposal check, the change check and `Load()` now run as one step under the lock, which `Load()` takes again re-entrantly. `ReloadAfterChangeAsync` is `internal` so a test can start eight at once.
- **B6-6: the dead *Stopped watching* line is gone.** `Dispose` runs after the host has disposed the logging pipeline, so EventId 6 was never written. The call, its method and the 6zzh mention are deleted, and a comment says why the disposal is not logged.
- **B6-7: the settle logs both of its pauses** (EventId 11), where it read only the cheap second one. Attributing a pause by `GCMemoryInfo.Index` was skipped, see 7b.
- **B6-8: the 64 MB settle arm counts only what processing grew.** The growth is summed over the passes that processed files, rather than measured from a baseline that could be days old against a working set that includes the served-bytes cache. The age cap was skipped, see 7b.
- **B6-9 and B6-10: comments and section 3 match the code.** The class summary and the `SettleAsync` remark no longer say section 3 forbids the collection; `IsCollectingEvictedMedia` and the settle comment say "evicted media"; section 3 counts three triggers, names both entry points of *Empty the memory* and notes that two triggers collect twice.
- **B6-11:** a comment at `OwnsFileProvider`'s assignment says why "not null" means "created here" and names the rebuild hazard. **B6-12:** the content check opens `config.json` with `FileShare.ReadWrite | FileShare.Delete`. **B6-13:** a failing read writes `_isCurrentValid` only when it changes; the duplicate *valid again* line at a race is accepted. **B6-14:** the operator log lines say "garbage collection", "releasing memory" and "the working set changed by". **B6-15:** no change. **B6-16:** the `ServedFileCacheTest` precondition is one helper, `CreateCache` has one optional logger parameter, and the recording logger provider is disposed; the `RestartReleasesHostTest` scaffolding is left. **B6-17:** not renamed, awaiting the maintainer (7b).
- **Personal nits:** the ternary split over three lines, blank lines before `return`, `<see cref>` for real symbols in the new remarks, named arguments in the new tests. The `CancellationToken` on `ReloadAfterChangeAsync` is skipped (7b); `using System.Runtime;` stays for the remark's cref.
- **Still awaiting the maintainer**, recorded in 7b and recommended for acceptance by the review: the M-104 and M-83 deviations and the `OwnsFileProvider` extra.
- **Tests and falsifiers.** New: `ServedFileCacheTest` - two films evicted 300 ms apart force one collection, and a logger that throws on EventId 10 still ends the collection; `DlnaConfigurationFileTest` - five edits, each followed by eight concurrent change waits, are read five times. Falsifier 3/3 in a throwaway copy: clearing the flag at the end instead of in a `finally` left the throw test red; clearing the request flag before the wait gave 2 collections against 1, in three runs out of three; the change check outside the lock read 30, 46 and 38 times against 5.
- **Smoke run** on a Release publish at ports 36852/36853 with a scratch library: it started with no warning or error, `/health` and `/admin/health` answered, the admin pages loaded, a SOAP Browse of the root returned DIDL, a Settings save (Recently added 30 -> 31) applied live and survived a reload, Maintenance *Restart server* came back, a hand edit after the restart was read once and applied, and *Stop server* exited 0.
- **1,766 tests pass** (677 unit, 1,040 integration, 24 architecture, 25 admin UI - the admin UI tests ran on the Windows dev box), the unreadable-folder test skipped on Windows. The Release build is at 0 warnings, `dotnet format` is clean and no package is vulnerable. No component, caller or store was added, so `architecture.md` is unchanged.

## 6zzj. Two System.Text.Json advisories, and the Dependabot pull requests applied by hand (2026-12-19, `2.2.1219`)

Every CI run was red from 2026-12-10: the nightly *Full test suite* - its NuGet audit, both `Build and test` legs and the container's Trivy scan - and every pull request Dependabot opened on 2026-12-15. [ADR 0035](ADR/0035-ci-cd-failures-and-their-fixes.md) entry 24 has the runs.

- **`System.Text.Json` is pinned at 10.0.16.** Two High advisories, GHSA-jhxf-6qff-p2jg and GHSA-mr7c-36pq-2g89, were published against 10.0.0 to 10.0.15, and the Host resolved 10.0.0 through `Serilog.AspNetCore` -> `Serilog.Settings.Configuration` -> `Microsoft.Extensions.DependencyModel`. It is pinned in `Directory.Packages.props` the way `System.Security.Cryptography.Xml` is, and every lock file was regenerated with `--force-evaluate`. The Architecture and Integration test projects, which reference the Host, resolved 10.0.0 as well; Persistence, Admin and the unit tests resolved 9.0.23 through EF Core and moved to 10.0.16 too, with `System.IO.Pipelines` and `System.Text.Encodings.Web`; the package has a `net8.0` asset, and the build and every test pass on it. The same restore corrected the Host's, Admin's and the three test projects' recorded `DlnaServer.Core` version from 1.1.1201 to 1.1.1202 - a locked restore does not check project versions, so nothing had failed on it.
- **`DlnaServer.Host` is `2.2.1219`**, so `tag-release.yml` releases the fixed image and archive. The Minor bump was due by the schedule - the previous one was 2026-11-28 and more than five code commits have landed since. `release-notes.md` opens 2.2 with the security fix, and `.github/SECURITY.md` supports `2.2.x`. No other project version moves: their lock files changed, their code did not, as in `6cb31be`.
- **The NuGet half of Dependabot's #76-#79 is applied by hand**, every lock file regenerated with `--force-evaluate`: `Microsoft.NET.Test.Sdk` 18.12.1 (#76), `NUnit3TestAdapter` 6.4.0 (#77), `SkiaSharp` and its native Linux package 4.159.0 together (#78), and `Serilog.Sinks.File` 8.0.0 (#79), which brings `Serilog` 4.3.0 -> 4.4.2 and ships a `net8.0` asset. #78 and #79 refreshed only Media's and Host's lock file, entry 15's NU1004 again; #76 and #77 failed only on entry 24. The file sink is configured in code, so the compiler checks its arguments, and the admin UI tests' Host wrote its `logs/app*.log` through it. `THIRD-PARTY-NOTICES.md` follows, licences read from the nuspecs, and its `Selenium.WebDriver` row is corrected from 4.53.0 to the 4.54.0 that `Directory.Packages.props` already named. No project version or release note: a dependency bump, as `6cb31be`.
- **The two action bumps, #74 and #75, are applied by hand**: `danielpalme/ReportGenerator-GitHub-Action` 5.6.1 -> 5.6.3 in `dotnet.yml` and `raven-actions/actionlint` v2.2.0 -> v2.3.0 in `workflow-lint.yml`, each the only use of its action, pinned to Dependabot's SHA with its exact version comment (entry 18) - both SHAs were checked against the tags. Both pull requests failed only on entry 24. `actionlint -shellcheck` and `zizmor .` with a token are clean.

## 6zzk. The forced collection's test asserts what the code asks for, not whether the runtime compacted (2026-12-19, `2.2.1219`)

The nightly *Full test suite* failed on 2026-12-04 and 2026-12-07 on `4343718` in one test, `ServedFileCacheTest.Evict_ForcingACollection_DoesNotCompact`, which read `compacted True` in the eviction collection's EventId 10 where it expected `compacted False`. [ADR 0035](ADR/0035-ci-cd-failures-and-their-fixes.md) entry 25 has the runs.

- **The production code was right; the test asserted the runtime's choice.** The `GC.Collect` documentation gives `compacting` as "`true` to compact the small object heap; `false` to sweep only", and promises only the `true` side: "Specifying `true` for the `compacting` argument guarantees a compacting, full blocking garbage collection." The runtime's source (`gc.cpp` at `v8.0.0`) says what `false` means: the collection starts with reason `reason_induced` rather than `reason_induced_compacting`, and `decide_on_compacting` then judges it like any other full collection - compacting it when the heap is fragmented (`compact_high_frag`). `GCMemoryInfo.Compacted` reports that outcome. Rebuilding the old test's setup with a fragmented heap on purpose (400,000 small arrays, seven in eight dropped after promotion) made the same eviction collection log `compacted True` three times in three, with reason `Induced` and mechanism `compact_high_frag`.
- **Reproduced before the change.** The `ServedFileCacheTest` fixture alone, in a loop: 8 failures in 40 runs in a Linux `mcr.microsoft.com/dotnet/sdk:8.0` container as a non-root user, and 5 in 30 on the Windows dev box, every failure this test and every one `compacted True`.
- **The test now reads the runtime's own GC events** through an `EventListener` on `Microsoft-Windows-DotNETRuntime`: the eviction's forced full collection must start with reason `Induced` - never `InducedCompacting` or `InducedAggressive` - and no heap may report `compact_loh_forced`, with `LargeObjectHeapCompactionMode` checked to be `Default` before the eviction so a compaction pending from earlier code is not charged to it. Whether the runtime then compacted is no longer asserted. The test keeps its name. After the change: 0 in 40 in the same container loop and this test 0 in 30 - one of those 30 runs failed in a different test the change does not touch, `LoadAsync_WhenEveryWaiterHasGivenUp_StillRetiresTheReadOnceItFinishes`, recorded as open work in decisions.md 7b on Windows. Falsifier 2/2 in a throwaway clone: `compacting: true` failed it on the reason (`{10u}`), and `CompactOnce` set before the call failed it on the mechanism (`0x80000008`).
- **The documents say "asks to compact".** ADR 0054's decision, the section 3 rule and the B6 entry in decisions.md and `performance.md` said the two automatic collections do not compact; they now say the code never requests compaction and the runtime may still choose to. decisions.md 7b carries the trap, and ADR 0035 the entry and its rule. The `compacted` value EventId 10 and EventId 11 log is unchanged and now described as the runtime's choice.
- **Only `DlnaServer.IntegrationTests` moves, to `1.1.1219`.** No production code changed, so no other project version and no release note.
- **The second flaky test, `LoadAsync_WhenEveryWaiterHasGivenUp_StillRetiresTheReadOnceItFinishes`, was the test's assumption, not the cache.** `Task.WaitAsync` returns a task that has already completed before it looks at the token, so when the shared read finished before `LoadAsync` reached `WaitAsync`, the already-cancelled caller got the 4 MB payload instead of an `OperationCanceledException`. Reproduced in a throwaway test: 43 of 3,000 calls under CPU load returned the payload, 0 of 200 with a 16-byte file and no load. Nothing promises the exception - a cache hit, or caching switched off, already answers without looking at the token, and every caller can use bytes that are ready - so the cache keeps that behaviour. `ServedFileCache` gains an internal constructor taking the file reader, the public one passes the real reader, and the test's reader waits on a gate it releases only after the waiter has thrown; the test now also asserts that the read is still registered at that point. After the change, the fixture alone: this test 0 in 30 on the Windows dev box and 0 in 30 in a Linux `mcr.microsoft.com/dotnet/sdk:8.0` container as a non-root user. Falsifier 3/3 in a throwaway clone: dropping the read's own retirement left `ReadsInFlight` at 1, retiring in the waiter instead made it 0 while the read still ran, and a reader that completes at once - the original ordering, forced - failed with the original message, "no exception was thrown".
- **Another test failed in the same loops: `IsCollectionDue_CalledConcurrently_IsDueOncePerThresholdReached`**, once in the 30 Windows runs and twice in the 30 Linux runs, both Linux failures `found 9` against a bound of 8. This change does not touch it; recorded as open work in decisions.md 7b.
- **Follow-up from the review of this batch.** The two B6 paragraphs in `release-notes.md` - a `config.json` that fails validation reported once per edit, and `appsettings.json` edits needing a restart - moved from 2.1 to 2.2: `4343718` came after the `v2.1.1202` tag, so they first ship in 2.2, and 2.2 now states that upgrading costs nothing. The `System.Text.Json` pin's comment in `Directory.Packages.props` says it also lifts EF Core's 9.0.23, which neither advisory covers. The compaction remarks on `ServedFileCache.CollectEvictedMediaAsync` and in `MediaProcessingHostedService` say the code does not ask the runtime to compact, and the runtime may still choose to, as ADR 0054 does. No project version moves: the Host is already `2.2.1219` and `DlnaServer.IntegrationTests` `1.1.1219`, and no release note, since an operator sees none of it.
- **`IsCollectionDue_CalledConcurrently_IsDueOncePerThresholdReached` found a real race in the cache.** `ServedFileCache.IsCollectionDue` added the evicted bytes with `Interlocked.Add` and reset the tally with a separate `Exchange(0)`, so a thread whose add landed between the two also saw 32 MB crossed and also answered due: one extra forced full blocking collection per lost race in production. The test's body repeated 5,000 times in one process on the Windows dev box lost the race in 4,754 rounds (9 to 15 due against a bound of 8); after the change 0 in 5,000. The add, the check and the reset are now one compare-and-swap loop, so each crossing is claimed exactly once; the restart on any gen2 is unchanged, and the only race left there loses one payload's bytes from the tally, never adds a collection. *(Not so: the second review below found it can also add one.)* The test now runs 200 rounds, each on its own gen2 count, so one run is decisive. After the change: the fixture 3 in 3 on Windows and 10 in 10 in a Linux `mcr.microsoft.com/dotnet/sdk:8.0` container as a non-root user (2,000 rounds), container removed. Falsifier: the old `IsCollectionDue` with the new test failed 3 in 3 on Windows and 3 in 3 in the container. No project version moves - the Host is already `2.2.1219` and `DlnaServer.IntegrationTests` `1.1.1219` - and no release note: an operator would not notice one collection fewer.
- **The NAS's slow-query log, read on 2026-12-19, named the subtitle sync as its only recurring cost.** `slowQuery202612.log` held 72 entries from 2026-12-01 to 12-19; `SubtitleRepository.SyncAutomaticAsync` was 35 of them, 437 ms p50 and 480 ms at most, once per scan pass. Its read of the media in the listed folders and their parents went from `Files` to an optional `Directory`, and EF wrote the null-safe comparison as a scan of every file testing the folder list's `json_each` per file. It now starts from `Directories` (`Where(d => directories.Contains(d.FullPath)).SelectMany(d => d.Files, ...)`): one `IX_Directories_FullPath` seek per listed folder, then `IX_Files_DirectoryId_Title`. Same rows, no schema change. Measured on a synthetic database of the NAS's shape, built from the migrations, numbers in `performance.md`: 207 listed folders 682-1,231 ms -> 22-33 ms, the same 4,573 rows. A new test, `SyncAutomaticAsync_OverSeveralFolders_MatchesOnlyTheMediaOfTheReportedFoldersAndTheirParents`, passed on the old query before the change and on the new one after: a folder only reported as a subtitle folder's parent, a reported folder, one whose name only starts like a reported one (`Films2`) and one not reported. Falsifier: the new query keyed by the folder's name instead of its path fails it and two older tests (3/3). Removing the folder filter is not caught, and cannot be: a folder nobody asked about only adds rows the matcher never looks up. The order of the media inside a folder may differ from before, which decides only the order new links are inserted in. `DlnaServer.Persistence` and `DlnaServer.UnitTests` are `1.1.1219`; no release note, since a scan pass only gets shorter.
- **The Dashboard's count by type and *Search files* judge hiding per folder, with the same files hidden - [ADR 0055](ADR/0055-scan-wide-reads-judge-hiding-per-folder.md), which supersedes ADR 0019.** The same log held 19 `CountByKindAsync` entries (75.6 ms p50, up to 1,084 ms) and 7 `SearchAsync` reads (74 ms p50); both test every file's path against every hidden entry. `HiddenPathQuery.ExcludeHiddenFilesByDirectory` tests each folder's path once, in a `NOT IN` subquery per entry, and runs the full path test only on a file whose name equals the entry's last segment, whose name holds a backslash, or that has no folder row - the only files where a match can end inside the name. The orchestrator's constraint was an identical hidden set, so the tests came first: `SearchAndCountByKind_ForAnEntry_HideExactlyWhatThePathTestHides`, 25 entry-and-file cases each with and without a folder row (50 runs, both methods), passed on the old query before the query changed and passes on the new one; `HiddenPathQueryTest` pins the name pattern. Falsifier 4/4 mutations: dropping the name arm (5 red), the backslash arm (2, and again after it became a `LIKE`, since EF Core 9 cannot translate `string.Contains(char)` for SQLite and CA1847 refuses the string form), the folder arm (11) or the no-folder-row arm (11). The first version used an `IN` of the visible folders and was slower than the old query (`MULTI-INDEX OR`, a seek per folder); the `NOT IN` plan is `SCAN f` with four Bloom-filtered list subqueries. Synthetic NAS-shaped database, interleaved medians: count 112-156 -> 46-66 ms, a search for a term matching nothing 241-286 -> 159-204 ms ordered by path as `SearchAsync` is, a term matching every file 11.3 -> 15.2 ms (the folder subqueries cost more than a page that fills early saves). **The index on `Files(DirectoryId, Mime)` was measured and not added**: the count still reads `FileName`, so SQLite kept `SCAN f`, while a first fill of 24,563 files took 15.1 s with it against 8.9 s without (one build each) - so no migration, and 2.2's "Upgrading costs nothing" stays true. Every other caller of the hiding helpers keeps `ExcludeHiddenFiles`, and so does the subtitle count inside `CountByKindAsync`, which starts from the links (0.8 against 3.0-5.4 ms the other way). `release-notes.md` 2.2 gains one line for this and the subtitle sync.
- **The slow-query log says which build wrote it, keeps the whole command and counts a change's rows.** The NAS log could not tell the 16 entries written before the 2026-12-02 deploy from the 56 after it, and `SearchAsync`'s lines ended inside the column list, so its filters were never visible. Every host start now writes `ZEN DLNA Server <informational version> started, process started <UTC> UTC; database commands taking <threshold> ms or longer are logged below` into `slowQuery.log` through the interceptor's category (`Program` EventId 5; EventId 6 when the threshold is 0 and nothing is logged), so an in-process restart writes it again with the same process start. The cut moved from 400 to 8,000 characters: the longest command measured, `SearchAsync` with every filter and the NAS's four hidden entries, is about 6,300 characters (4,469 with a name alone); 72 entries a month at 8 KB at most stay under 600 KB against the file's 32 MB roll, and only a `SaveChanges` insert batch can still reach the cut. A slow `ExecuteUpdate`, `ExecuteDelete` or raw statement now logs the rows SQLite reported, as `SlowQueryInterceptor` EventId 3, `... (threshold 50 ms), 7 row(s) affected: ...`; a reader's line (EventId 1) keeps its old shape, since its rows are not known at its first row, and EventId 2 already counts the read calls. Tests: three in `SlowQueryInterceptorTest` (the rows, a 6,300-character command whole, a 9,000-character one cut at 8,000 plus `...`) and two in `SlowQueryLogHeaderTest` (the exact header and category, and the switched-off line). Falsifier 3/3: the cut back at 400 fails the two length tests, logging a non-query as EventId 1 fails the rows test. `troubleshooting.md`, decisions.md section 3c and ADR 0041's note on the cut follow; `release-notes.md` 2.2 names the three changes. *(The header and the row count for every non-query were replaced by the second review below.)* No project version moves: Persistence, the Host and both test projects are already at today's version.
- **Verified for 6zzk as a whole.** 1,826 tests pass (735 unit, 1,042 integration with the unreadable-folder test skipped on Windows, 24 architecture, 25 admin UI on the Windows dev box, `Search_FileByName_FindsOnlyThatFileThenResetClearsIt` among them), the Release build is at 0 warnings and `dotnet format` is clean. Smoke run on a Release publish at ports 36852/36853 with a scratch library of seven pictures, `Private` and `secret.png` hidden: `slowQuery.log` opened with the header naming `2.2.1219+9cf1c93` and the process start, the Dashboard counted 3 files, 3 photos and 3 folders - the folder and the file named by an entry both left out - and `POST /manage/stop` stopped it with no warning other than the shutdown's own. No component, caller or store was added, so `architecture.md` is unchanged.
- **The second review's fixes, shipping in `2.3.1219`.** The slow-query log change was never released - `v2.2.1219` is on `9cf1c93`, the commit before it - so it ships with the restyle's Host bump (6zzl), and `release-notes.md` describes it once, in 2.3.
    - **The build is on every line of `slowQuery.log`, not in a header.** The sink rolls monthly and at 32 MB, so a file opened mid-run had no header, and an operator setting `Logging:LogLevel:Default` to `Warning` lost the Information header while the Warning entries stayed. `Program.ConfigureSlowQueryLog` adds the informational version as a `Version` property and prints `[{Version}]` after the timestamp. The header's `Program` EventIds 5 and 6 are retired, and with them `Main`'s read of `IOptionsMonitor<DlnaOptions>.CurrentValue`, which threw `OptionsValidationException` out of `Main` on a first boot with a `config.json` that fails validation. **Removing it does not get that refusal into the logs**, contrary to what the review believed: on a scratch Host with a blank `Thumbnails.SubFolderName`, `9cf1c93`, `f4ee67e` and this change all wrote the refusal to standard error only, as an unhandled exception, with nothing in `app.log` or `error.log` - on `9cf1c93` and after this change it escapes from `ServedFileCache`'s constructor while the host resolves its hosted services. Recorded as open work in decisions.md 7b.
    - **Rows affected only where SQLite's count belongs to the statement.** Run on a throwaway database through EF Core 9.0.23: after an `ExecuteDelete` of 3 rows, `VACUUM` and `ANALYZE` on the same connection reported 3 and `PRAGMA optimize` -1, and every `SaveChanges` insert, update and delete went through the reader path with a `RETURNING` clause, never reaching the non-query override. EventId 3 is now logged for `ExecuteUpdate` and `ExecuteDelete` with a count of 0 or more; every other slow command keeps EventId 1.
    - **The invariant ADR 0055 rests on is pinned**: `LibraryIndexerTest.IndexAsync_AfterAMoveAndARename_StoresEveryFileAsItsFolderPathAndItsName` indexes a tree, moves one file into a new folder and renames another, and checks every row's `FullPath` is its folder's `FullPath`, the separator and its `FileName`. decisions.md 7b and ADR 0055 add that a folder row's `FullPath` is never rewritten in place. The equivalence test now also runs `ExcludeHiddenFiles` and `ExcludeHiddenFilesByDirectory` over the same rows and requires the same paths.
    - **The eviction tally's remark was wrong in one direction.** A thread holding the gen2 count from before a gen2 can add onto the old tally after another thread swapped the count in and before it zeroed the tally, cross 32 MB and ask for one extra collection. Rare and costing one collection, so the remark and decisions.md 7b say so and the code is unchanged.
    - Also: `HiddenPathQuery.ExcludeHiddenFilesByDirectory`'s predicate is two `Where` calls (the emitted SQL compared byte for byte, identical), `CountByKindAsync` builds the subtitle count's query where it runs it, and `performance.md` points at ADR 0055.
    - Falsifier 5/5 in a throwaway worktree: the version out of the template failed `SlowQueryLogTemplateTest`, dropping `result >= 0` failed the negative-count test, counting every non-query failed the `VACUUM` test, a move that kept the old folder failed the invariant test, and a path test without its trailing separator failed the new path-test assertions. 1,828 tests pass (737 unit, 1,042 integration with the unreadable-folder test skipped on Windows, 24 architecture, 25 admin UI on the Windows dev box), the Release build is at 0 warnings and `dotnet format` is clean. Smoke run at ports 36852/36853 with a scratch library of 40 songs and the threshold at 1 ms: all six `slowQuery.log` lines carried `[2.3.1219+<commit>]`, and `POST /manage/stop` stopped it cleanly. No project version moves: the Host is `2.3.1219` from 6zzl, and Persistence and both test projects are `1.1.1219`.

## 6zzl. The admin pages restyled: a violet-plum dark theme, and keycap buttons and gradient cards in both themes (2026-12-19, `2.3.1219`)

Asked for on 2026-12-19, scoped by the maintainer as "that restyle should be as used dark more / in the light mode, there should be still colours of actual , but style of that". His answers: the dark theme keeps the device icon's sky-blue accent, the theme still follows the device's setting, the font is the system Trebuchet MS stack, the body stays 15px, the sidebar layout stays, uppercase labels only on statistic labels, table headers and `dt`, the server's name at the top of the sidebar kept uppercase and letter-spaced, and no Major version - a Minor one, `2.3.1219`, since `2.2.1219` was released that morning without the restyle. [ADR 0056](ADR/0056-admin-dark-theme-and-shapes-follow-a-plum-keycap-style.md) is the decision, its token table and both themes' contrast; it amends [ADR 0039](ADR/0039-admin-colours-and-shape-come-from-the-device-icon.md).

- **`admin.css` only.** No markup, no test, no C#. The colour tokens split per theme and every shape token is shared: the light colours are ADR 0039's, untouched apart from `--panel-bottom` `#f7fafb` for the foot of a card's gradient; the dark ones are new surfaces (`#0d0b16` ground with a radial gradient, `#2b2240` -> `#1b172b` cards, `#696080` card edges, `#1d182c` fields, `#eee7ff` text) with `--sky` as heading, link, focus and primary colour and `--amber` as the warning. `--on-accent` is gone, replaced by `--primary` / `--on-primary` / `--primary-edge`.
- **Every dark value is a token in the one `prefers-color-scheme` block**, rules read tokens only, and the body's gradient is a `--ground-image` token - so an explicit theme switch later repeats one block rather than rules.
- **The first `--edge` candidate, `#5f4a7f`, reached only 2.00:1** on a card against the 3:1 WCAG 1.4.11 asks, and was fixed in hue: `--edge` is `#8a74ad`, 3.69 on a card top and 4.81 on the ground. Every other pair clears AA in both themes - ADR 0056 has the table, computed with the WCAG relative-luminance formula over both ends of every gradient.
- **The labels are uppercase on `.stat .label`, `th` and `dl.meta dt` only, and so is the server's name at the top of the sidebar** (`.brand`, `letter-spacing: .06em`), which the maintainer chose to keep; no UI test reads it. Selenium's `.Text` returns rendered text, so uppercasing `h1` would break `AdminPagesTest` and `LibraryPagesTest`, and any uppercase text in the Upload page's `main` the `UploadPageTest` substring; `dt` is selected by XPath on the DOM, which uppercasing does not change.
- **The row heights are unchanged**, measured in the running Host at 1440 and 390 in both themes: `.folders a` 41.5 (Library folder) and 59.5 (folder search), the FileCache served-paths row 33. The unitless 1.5 line height on a 15px body keeps the 22.5px line box whatever the font.
- **The Host moves from `2.2.1219` to `2.3.1219` and `DlnaServer.Admin` to `2.0.1219`**; `release-notes.md` opens a 2.3 section that says the pages have a new look, and takes the slow-query log paragraph from 2.2, since 6zzk's log change landed after `v2.2.1219` was released. `.github/SECURITY.md` supports 2.3.x.
- **The review's fixes, folded into the same change:** the reduced-motion comment says only the animation is gated, a tile-action pill no longer sinks when pressed, the file input's own button takes the button gradient, keycap and weight, the dark block sets `color-scheme: dark` so a later theme switch carries native controls with it, and a duplicate `dl.meta dt` colour and the phone's duplicate size and case on it are gone (the phone keeps `.04em`).
- Checked by the full build at `-warnaserror`, the whole suite with the admin UI tests run locally against Chrome, and a click pass over every admin page at 1440 and 390 in light and dark on a scratch Host.

## 6zzm. A System / Light / Dark switch for the admin theme, kept per browser (2026-12-19, `2.3.1219`)

Asked for on 2026-12-02 as "dark-mode for admin pages", planned and approved on 2026-12-19, and built on top of 6zzl's restyle. The pages already had a dark theme, but only the device's setting chose it. [ADR 0057](ADR/0057-admin-theme-chosen-per-browser-by-cookie.md) is the decision; it amends [ADR 0056](ADR/0056-admin-dark-theme-and-shapes-follow-a-plum-keycap-style.md).

- **Three buttons, System / Light / Dark, are the menu's last item**, in the desktop sidebar and the phone menu, a plain form posting to the new `AdminThemeController` at `POST /admin/theme`. System is the default and is no cookie, so a browser that never touches it sees exactly what it saw before.
- **The choice is the `dlna.admin.theme` cookie**, `light` or `dark`, `Path=/admin`, `SameSite=Lax`, a year's `Max-Age`, `HttpOnly` from the cookie policy. System deletes it. The answer is a 303 back to the page, only if that is a path under `/admin` in printable ASCII without a backslash or `..`; anything else goes to the Dashboard, so the endpoint is no open redirect. A value other than the three is a 400 and stores nothing. The existing controller filters give the 404 on the media port and the 403 for a cross-site post.
- **`App.razor` writes the choice into `<html data-theme>` and `<meta name="color-scheme">`**, so the server's HTML is already in the chosen theme and nothing flashes; checked by reading the HTML the server sends for no cookie, `light`, `dark` and an unknown value.
- **The dark tokens are held twice in `admin.css`**, `:root:not([data-theme=light])` under the media query and `:root[data-theme=dark]`, and `AdminCssDarkThemeTest` fails when they differ; `:root[data-theme=light]` sets `color-scheme: light`. The switch adds no colour: the button in force wears the current menu item's band and the pressed keycap.
- **Logging:** `AdminThemeController` EventIds 1-3 (`ThemeChosen` Information, `ThemeRefused` and `ThemeReturnUrlRejected` Warning), `App` EventId 1 (`ThemeCookieIgnored`, Debug).
- **Tests:** `AdminThemeControllerTest` (27 cases: the cookie's name, value, path, SameSite and age, the delete for System, the 400s, and the return address with fifteen hostile or foreign values), `AdminCssDarkThemeTest`, and `ThemeSwitchTest` against the real Host - Dark on a light device, kept across a menu navigation, then Light, then System; Light on an emulated dark device and System back to dark; the `HttpOnly` cookie and the 303, the cross-site 403, and the media port's 404. Falsifiers 4/4: one dark copy edited, an absolute return address let through, the cookie read dropped from `App.razor`, and the media block no longer yielding to a chosen Light each turn their tests red.
- **One flaky run was found and fixed before commit:** the first full-suite run failed `ThemeSwitchTest` once, in 1 s, on a page that had already reached Settings in System - the click's new page had its root element parsed before the stylesheet loaded, so a colour read then was the browser's default. The test now waits for `document.readyState` to be `complete` as well.
- **A Help paragraph, under *Where things are kept*, and a 2.3 release note** say where the switch is and that each browser keeps its own. No version moves for the Host (`2.3.1219`) or Admin (`2.0.1219`), already bumped today; ArchitectureTests and UiTests take `1.1.1219`.
- Checked by the full build at `-warnaserror`, 1,862 tests after rebasing onto `be7ac07` (737 unit, 1,070 integration with one skipped, 25 architecture, 30 admin UI run locally against Chrome), and a click pass on a scratch Host over every menu page at 1440 and 390 in all four combinations - System on a light and a dark device, Light forced on a dark one, Dark forced on a light one - each choice verified after a full reload, the switch visible, uncovered and reachable by Tab with its focus ring, and no console error.
- **Review fixes, the same day.** The `/review-all --simple` pass over this section raised no Blocker; three of its findings are fixed, two rejected with their reasons in decisions.md 7b. (1) A theme or return address the form sent, a GENA route or header value, and a static resource's route name are now logged through the new `LogText.Untrusted` in `Host/Diagnostics` - cut at 200 characters with a `...(truncated)` marker, never inside a surrogate pair, then escaped by `UploadSecurityLog.Escape`, which the upload log already used - so a `%0D%0A` cannot forge a line in `app.log`; only the logged copy changes, the check sees the value as sent. (2) `IsAdminPath` also refuses any `%`, because a browser decodes `/admin/%2e%2e/manage` into `/manage`; it was a same-origin GET either way, so no open redirect, but the XML doc and ADR 0057 promised more than the code checked. (3) `AdminCssDarkThemeTest` also fails when `prefers-color-scheme` appears in `admin.css` more than once. Tests: `LogTextTest` (5), four more hostile return addresses (`/admin/%2e%2e/manage`, `/admin/%2E%2E/x`, `/admin%2F..`, a `%20` query) and three more cases in `AdminThemeControllerTest` (a CR/LF return address logged on one line, a long theme logged cut, a long return address followed whole), a CR/LF icon name in `StaticResourceControllerTest`. Falsifiers: the controllers logging the raw value turns three tests red, the `%` check removed turns three of the four new cases red (`/admin%2F..` is also caught by the `..` check), validating the cut copy turns the long-address test red, and a second `prefers-color-scheme` rule turns the CSS test red. No version moves: `v2.3.1219` is tagged on `3718b18`, so these fixes ship with the next later-day Host bump, and every project touched - Host, IntegrationTests and ArchitectureTests - already carries `1219`. The release note is owed to that next version (decisions.md 7b).

## 6zzn. The README screenshots retaken in both themes (2026-12-19, docs only)

Asked for on 2026-12-19 as "add screenshots from light and dark mode into documentation". The seven pictures in `docs/screenshots/` still showed the 2.0 look, light only, so they were retaken rather than added to: the maintainer chose all seven pages in both themes, fourteen pictures.

- **Names:** `<page>-light.png` and `<page>-dark.png` for `dashboard`, `library`, `preview`, `preview-subtitles`, `search`, `settings` and `phone-menu`. The seven old names are deleted, and the README was their only reader.
- **README:** *What it looks like* is a two-column table, light on the left and dark on the right, one row per page with its caption under the light picture, each picture linking to the full file. The phone menu, a bare link before, is the last row.
- **The library is generated again** and served from `C:\DemoMedia`: four painted landscapes (Pillow), two tagged sine-tone MP3s with a lyrics file beside one, and four short colour-bar videos (`mandelbrot`, `cellauto`, `smptehdbars`, `testsrc`) with two mono audio tracks, `eng` and `ces`, one of them with an English and a Czech subtitle file and one with an English one. ffprobe and ffmpeg sat in the scratch Host's `ffmpeg` folder, so videos have previews and the Dashboard shows no ffmpeg warning.
- **The scratch Host** ran from a Release publish with `Dlna.Server.FriendlyName` set to `ZEN DLNA Server`, its own `config.json` and a fresh database, on ports 37852/37853, which is why Settings shows them. Each theme was chosen with the menu's own Light and Dark buttons, so the pair comes from the cookie and not from the device's setting; every page was captured after `document.readyState` was `complete` and the network went quiet, with the browser's scrollbar hidden.
- **Frame:** 1400x1180 for the desktop pages, the same frame as before; the phone menu at 390x844 and twice the pixel density, 780x1688. Settings is the top of the page only, down to the sticky Save bar.
- **Size:** each picture quantised to a 256-colour palette with Floyd-Steinberg dithering (Pillow, fast octree), which keeps the colour bars' colours and the dark ground's gradient without banding; median cut shifted the bars' colours and was dropped. 1,777 KB for the fourteen, against 1,192 KB for the seven before; the file pages are the largest, at 216 KB and 264 KB, because the video frame does not compress.
- **Checked by eye, every picture**, for the machine name, a Windows user name, a scratch path, a LAN address or a real file: none appears. The only path on screen is `C:\DemoMedia`; About is still not among the shots, since it names the machine.
- No version moves and no release note: `docs/` is in neither the image (`.dockerignore` excludes it) nor the release archive (`publish/` only). `docs/development.md` says how to retake a pair, and `docs/admin-components.md` points to the gallery.

## 6zzo. The search page's language lists judge hiding per folder too, with the same languages offered (2026-12-19, ships with the next Host bump)

The open item from 6zzk's slow-query fixes: `GetLanguagesAsync` still tested every file's path against every hidden entry, with one 66 ms entry in the NAS's December log. The maintainer approved applying ADR 0055's folder form to it, on the same condition as before: exactly the same files hidden, and so exactly the same languages offered.

- **Tests first, on the old query.** `MediaFileRepositoryTest.GetLanguagesAsync_ForAnEntry_HidesExactlyWhatThePathTestHides` runs `HiddenFileCases`, the 25 entry-and-file cases of `SearchAndCountByKind_ForAnEntry_HideExactlyWhatThePathTestHides`, each with and without a folder row, through all three sources of a language: an audio track, an embedded subtitle track and a linked subtitle file. All 50 passed on the per-file query before the change.
- **Then measured, on a throwaway database built from the migrations in the NAS's shape**: 24,563 files in 1,118 folders, 33,201 audio and 17,345 subtitle tracks, 162 subtitle links, the four hidden entries (`.@__thumb`, `@Recycle` and two folders) hiding 138 files whose languages appear nowhere else. 2 MB cache and 8 MB map through `SqlitePragmaInterceptor`, the shapes interleaved, medians of 30 rounds through EF after five warm-ups, on a Windows dev box - synthetic, not NAS numbers. Both shapes returned the same twenty languages.

  | Read | nothing hidden | per-file test | per folder |
  | --- | --- | --- | --- |
  | Audio, two runs | 13.8-14.1 ms | 60.4-62.6 ms | 35.3-35.6 ms |
  | Subtitles, two runs | 13.3-13.4 ms | 42.6-42.7 ms | 29.1-30.0 ms |
  | Audio, after `ANALYZE` | 14.7 ms | 83.3 ms | 40.4 ms |
  | Subtitles, after `ANALYZE` | 13.7 ms | 45.1 ms | 31.6 ms |

- **Why the folder form wins here, unlike the subtitle count inside `CountByKindAsync`.** Without statistics SQLite scans the track table and looks up each track's file by rowid, so the per-file test ran once per track, not once per file; the folder form builds each entry's `NOT IN` list once (`LIST SUBQUERY`, `CREATE BLOOM FILTER`) and leaves only the name test per row. After `ANALYZE` the audio list scans `Files` first and still wins. The subtitle count reads 162 links, few enough that four folder subqueries cost more than they save.
- **The change is one line**: `GetLanguagesAsync` builds its visible files through `ExcludeHiddenByDirectory`. The track subqueries and the union with the linked files are unchanged, and both reads keep their `TagWith`.
- **Falsifier 4/4**, each mutation of `ExcludeHiddenFilesByDirectory` run alone against the new test: the name arm 5 red, the backslash arm 2, the folder arm 11, the no-folder-row arm 11 - the same counts 6zzk's test gave.
- ADR 0055 names the third read and drops its reopen condition for it; decisions.md 7b closes the item and owes the next version a release note, since `v2.3.1219` was tagged before this. No project version moves: `DlnaServer.Persistence` and `DlnaServer.UnitTests` are already `1.1.1219`.
- Checked by the Release build at `-warnaserror` (0 warnings), `dotnet format --verify-no-changes`, and the whole suite on the Windows dev box: 1,925 tests pass (787 unit, 1,082 integration with the unreadable-folder test skipped, 26 architecture, 30 admin UI against local Chrome).

## 6zzp. Startup failures reach the log files, two middlewares log request values on one line, and the theme form returns to the page in the `Referer` (2026-12-19, ships with the next Host bump)

Four of the open items from 6zzk and 6zzm, answered by the maintainer on 2026-12-19: (1) a server that refuses to start says why in its log files, (2) the two middlewares log request values through `LogText.Untrusted`, (5) the theme form returns to the page the browser is on now, (7) the dead tile-action CSS goes.

- **A failure that stops the server is written to `app.log` and `error.log` at Fatal** (`Program.LogStopped`, source `DlnaServer.Host.Program`), then rethrown, so the exit code and the runtime's report on standard error are what they were. Before, a `config.json` refused on a first boot left only the start line in both files. The catch could not sit around `app.RunAsync()`: `RunAsync` disposes the host in its own `finally`, and with it the Serilog sinks, so the first attempt reached the unbuffered `error.log` but not the buffered `app.log`. `Main` now calls `StartAsync` and `WaitForShutdownAsync`, which is `RunAsync` without that disposal, inside the `await using` that disposes the host after the catch. A failure while the host is still being built is caught around the restart loop; when it comes before `ConfigureLogging` - a `config.json` value that does not convert to its setting's type, say - the static logger is still `Logger.None`, reset at the top of every pass, and `CreateFallbackLogger` writes the same two files through `ConfigureAppLog` and the new `ConfigureErrorLog`, which `ConfigureLogging` now uses too. `docs/troubleshooting.md` gains *The server stops as soon as it starts*.
- **`ConnectionLoggingMiddleware` logs the path on both of its lines and the user agent, and `ApiBlockingMiddleware` the refused path, through `LogText.Untrusted`**, so a `%0D%0A` in a URL - the path arrives decoded - cannot end the line. Both are Debug; the value the request is answered with is unchanged.
- **The theme form returns to the `Referer`'s path and query when it names this origin**, the request's scheme and `Host` compared as text so nothing is resolved before the check, and passes `IsAdminPath`; otherwise to the hidden field, otherwise the Dashboard. A `Referer` with a `%` in it is refused like the field, and the field is used. New Debug EventIds 4 (`ThemeReturnToReferer`) and 5 (`ThemeReturnToFormField`, naming the refused or missing `Referer`); EventId 3 names the `Referer` too. [ADR 0057](ADR/0057-admin-theme-chosen-per-browser-by-cookie.md)'s return-address paragraph, its logging line and the consequence that an interactive page came back to the address it was opened on are updated, the same day the ADR was written.
- **The `.tileactions` rules are deleted from `admin.css`**, with `--radius-pill`, which only they used: no page, component or test has carried the class since the initial commit. [ADR 0056](ADR/0056-admin-dark-theme-and-shapes-follow-a-plum-keycap-style.md)'s shape table still names the tile actions and `--radius-pill`; it is an accepted decision record and is not rewritten (`docs/ADR/README.md`). `.tilecell`, whose comment speaks of "a tile and its actions", is unused as well and was left, since it was not asked for.
- **Tests:** `StartupFailureLogTest` runs the Host from this project's output with a thumbnail folder name the validator refuses and a marker in it, waits for it to exit, and reads both log files for the marker and `OptionsValidationException`; one CR/LF case each in `ConnectionLoggingMiddlewareTest` and `ApiBlockingMiddlewareTest`; sixteen cases in `AdminThemeControllerTest` - the `Referer` followed over the field, six foreign origins, seven hostile same-origin paths, no `Referer`, and both refused, logged on one line. Falsifiers: removing both `LogStopped` calls turns the startup test red (1/1), as did the first version that caught around `RunAsync`; logging the raw values turns both middleware tests red (2/2); ignoring the `Referer` turns its test red (1/1). Proved by hand as well: with `Dlna__Server__Port=notaport` the fallback logger wrote the conversion failure to both files, and a `2.3.1219` build and this one exit with the same code on the refused thumbnail folder name, the old one with nothing in its logs.
- **No version moves.** `v2.3.1219` is tagged, so the Host stays at `2.3.1219` and this ships with the next later-day Host bump; Admin (`2.0.1219`) and IntegrationTests (`1.1.1219`) already carry today's date. The release note - the server now says why it would not start in its log files - is added to the owed list in decisions.md 7b.
- Checked by the Release build at `-warnaserror` (0 warnings), `dotnet restore --locked-mode`, `dotnet format --verify-no-changes`, and the whole suite on the Windows dev box after rebasing onto `f8f1563`: 1,944 tests pass (787 unit, 1,101 integration with the usual one skipped, 26 architecture, 30 admin UI against local Chrome).
- **Review fixes, the same day.** The remote-admin stack's `Caddyfile` sent `Referrer-Policy: no-referrer`, overriding the server's `same-origin` (6n): a browser without `Sec-Fetch-Site`, Safari before 16.4, then posted `Origin: null`, which `RejectCrossSiteEndpointFilter` refuses, and the theme form lost the `Referer` it returns to. It now sends `same-origin`, validated with `caddy validate` in a throwaway `caddy:2-alpine` container, and `Docker.usage.md` names the failure among the ones an improvised proxy hits; the release note is owed in decisions.md 7b. `Main` disposes the host in a `finally` of its own instead of `await using`: a `DisposeAsync` that throws is written through the fallback logger as its own Fatal entry, *Disposing the server's services failed after it stopped* (`Program.LogDisposeFailed`), after the host's logger is closed, since the host may already have disposed it. After a clean stop it is rethrown, so the process still ends on an unhandled exception; after a failure already logged, that one propagates and both are in the log, where `await using` let the second replace the first unlogged. `docs/troubleshooting.md` says a refused setting writes one `FTL` entry, that a background service failing to start can be preceded by the framework's *Hosting failed to start*, and names the disposal entry. Section 6zzo is relabelled: it too ships with the next Host bump, `v2.3.1219` having been tagged before it.
- **Review-fix tests:** `StartupFailureLogTest` gains a run with `Dlna__Server__Port` set to a marker that is not a number, which fails before `ConfigureLogging`, and reads the marker from both log files - the fallback logger's first test; the two runs share `RunToExitAsync`. `AdminThemeControllerTest` gains four `Referer` cases against the request's `Host`: an IPv6 `[::1]:26853` host followed, a scheme and host in capitals followed, and an explicit default port on either side only, which does not match as text and falls back to the form's address. Falsifiers: dropping the fallback logger turns the port run red (1/1); a case-sensitive origin comparison turns the capitals case red (1/1), after its first version, whose expected path equalled the form's address, survived and was changed. The disposal path has no test: nothing in the shipped host throws on disposal to drive it.
