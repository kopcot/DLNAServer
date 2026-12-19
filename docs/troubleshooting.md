# Troubleshooting

Symptoms an operator actually hits, and where each one has come from before. Every entry here happened;
this is not a list of what could theoretically go wrong.

## The television cannot see the server at all

**Check the network mode first if this is a container.** SSDP is UDP multicast and a bridge network does
not forward it, so on a bridge the admin pages work perfectly and no television ever sees the server -
which reads like a DLNA fault and is not one. Host networking is not optional. See `Docker.usage.md`.

Otherwise, in order: the media port is the one the television talks to, not the admin port; a firewall
between the two devices will drop the multicast before it drops anything else; and the server has to have
started cleanly, because a configuration it refuses to boot on never advertises.

## The television sees the server but cannot browse it

The device is talking to the right port and being refused or misunderstood. Look at `logs/app.log` for the
Browse request arriving. If nothing arrives, the renderer resolved an address the server is not listening
on. If it arrives and the response is rejected, that is a wire-format problem and belongs with
[DLNA compatibility](dlna-compatibility.md) - VLC tolerates malformed DIDL-Lite that televisions reject,
so a library that plays in VLC proves nothing here.

**A 404 for everything, from a device that is not on the local network, is by design** ([ADR 0036](ADR/0036-media-port-answers-local-network-only.md)). Both ports answer only loopback, the private and link-local ranges, IPv6 unique-local addresses, `100.64.0.0/10` (Tailscale) and a global IPv6 address inside the server's own /64. A renderer reaching the server over a routed VPN with public addresses, or over a public IPv6 address from another network, is refused, and nothing reaches `logs/app.log` unless `Server.DebugMode` is on - then each refusal is a `Refused a request on port ... from ...` line.

## Video plays but seeking does not work

Seeking is byte ranges. A renderer seeks by asking for a range, and anything that breaks the `Content-Range` contract breaks seeking specifically while leaving straight playback fine. No response compression is registered for this application, deliberately, but that is not what protects seeking: the built-in compression leaves a `206 Partial Content` and every media type alone. What it is declined for is the SOAP, XML and other text a television receives ([ADR 0048](ADR/0048-no-response-compression.md)).

`Dlna.Compatibility.SendDlnaResponseHeaders` is the escape hatch if a television regresses here.

## There are no previews

Images use SkiaSharp and are unaffected by anything external. **Video previews need ffmpeg, and its
absence is deliberately quiet** - indexing, browsing and streaming all work without it, so this can go
unnoticed for a long time. The dashboard warns when the answer is a definite no.

Put the binaries in an `ffmpeg` folder beside the server and use *Rebuild all file details* on
Maintenance. `Thumbnails.DownloadFFmpeg` ships off because that path executes an unverified third-party
binary.

## There are no durations, resolutions, codecs or language filters

The same cause as the previous entry, and worth its own line because the symptom looks like a metadata
bug rather than a missing program. Video and audio metadata come from ffprobe. Pictures use
MetadataExtractor and are unaffected.

## Memory is higher than expected

*Total in use* on the Dashboard is the working set. The usual cause is the served-bytes cache doing its
job: a cached film is one contiguous allocation on the large object heap, and cache churn is what takes
the figure up. [Performance](performance.md) explains the trade and what the limits do.

*Empty the memory* on the File cache page releases it and forces a compacting collection. That is an
operator action on purpose and is not something automatic eviction does.

## The drives keep waking up

That is the problem the byte cache exists to solve, so it means the cache is not holding what is being
played - the file is larger than `MaxFileSizeInMegabytes`, the total budget is too small for the library
being watched, or the file has been barred from the cache after a read failure. The File cache page
reports the resolved budget, what is held and the hit rate, and *Search files* can list files barred from
memory.

## The server stops as soon as it starts

Read the end of `logs/error.log`, or of `logs/app.log`: a server that stops on an exception writes it there as a
`FTL` entry, *The server stopped on an exception it did not handle*, followed by the exception, and a setting
`config.json` cannot keep is named in it with the reason. The same report still goes to the console. Builds
from before this change, `2.3.1219` among them, wrote it to the console only.

A refused setting writes that `FTL` entry alone. A background service that fails while starting can be preceded by
the framework's own `ERR` entry, *Hosting failed to start*, carrying the same exception: one failure, logged twice. A
failure while the server's services are disposed after it stopped is its own `FTL` entry, *Disposing the server's
services failed after it stopped*.

## A setting was changed and nothing happened

Most settings apply without a restart. The ones that do not say so on the Settings page - `Upload.Enabled`
is the clearest, because the endpoint is created at startup or not at all.

If **no** setting is taking effect, read `logs/app.log` from the top. The server reports what it did with
`config.json` on every start: read and well-formed, written from defaults, replaced after being unusable,
or parsed but carrying no `Dlna` section - that last one is what a file in the reference server's flat
layout produces, and it means every setting in the file is being ignored.

If **an edit** to `config.json` is not taking effect, look for what the server wrote when it noticed the
change: `changed on disc; reading it again`, then either `its values are applied`, or a warning that the
file was not re-read because it could not be parsed or was missing - the server keeps running on the last
good values - or that its values were rejected, followed by the validation errors. The validation errors are
logged once per bad edit, not on every read, and `passes validation again` marks the fix. A save that leaves
the file byte for byte as the server last read it is not read again, so it writes no `reading it again`
line. Fix the file and save it again; nothing needs a restart unless the setting itself does. An edit to
`appsettings.json` does need one: only `config.json` is watched.

## The watcher keeps faulting on a large library

Linux caps how many directories one user can watch with inotify at once (`fs.inotify.max_user_watches`,
often 8192 by default), and `FileSystemWatcher` needs one watch per directory it is told to cover. A
library with more directories than that budget makes the watcher fault repeatedly instead of quietly
missing events - look in `logs/app.log` for it naming the limit before assuming the library itself is the
problem. Raise the limit on the host (not inside the container, unless the container has its own PID/user
namespace for this):

```bash
sudo sysctl fs.inotify.max_user_watches=524288
# and to survive a reboot:
echo 'fs.inotify.max_user_watches=524288' | sudo tee /etc/sysctl.d/99-dlna-inotify.conf
```

If raising the limit is not an option, `Library.UsePeriodicRescan` is the fallback - see the Docker
notes on why a bind mount already needs it for a different reason.

## Files that are gone are still listed

Look in `logs/app.log` for an error starting *Removals held back*. A scan that would remove more than a
quarter of what is indexed under one media folder, and at least 200 entries - files and folders counted
together - removes none of it, because that is what a large share or disc that failed to mount inside a
media folder looks like ([ADR 0040](ADR/0040-removal-limit-is-two-constants.md)). A smaller one, under a
quarter of the whole media folder, is removed as before - only a Debug line records it. The line names the folder,
how many entries would have gone and how many it holds. *Removals held back outside every configured
source folder* is the same thing for a folder taken out of, or narrowed in, the settings: everything that
was indexed under it is due to go, so a folder of 200 entries or more always trips it. Such a folder is no
longer listed as a media folder meanwhile, though its files still show in recently added and searches.

If the mount failed, fix it; the next scan finds the files again and nothing was lost. If the files really
are gone, or the settings change was meant, send `curl -X POST http://<server>:<media port>/manage/allowNextDeletions`
from the local network, or press *Allow the next scan to remove them* under *Removals held back* on
Maintenance and confirm. Either starts a scan, and the next scan to start removes them past the limit
once - the log says *are let past the removal limit by the one-time override* - and the scan after it is
held to the limit again. A restart forgets the override, and a scan that stops before it can use it (a
media folder out of reach, say) spends it and says *used up by a scan that ... before its removal check*:
send it again once the folders are back.

## The index is empty or missing files

A folder is hidden by `Library.ExcludeFolders` matching on whole path segments, or the scan has not run
yet. `Library.ExcludeFolders` hides a folder from every listing without discarding its rows, so a hidden
folder looks identical to a missing one from the admin pages.

*Rebuild index* on Maintenance deletes every row and rescans without a restart. *Recreate database*
deletes the file and restarts, which costs a full rescan and regenerates every `PublicId`.

## A database command is slow or failing: which part of the server sent it

Every query the server sends starts with a comment line naming the class and method that sent it - `-- MediaFileRepository.GetByPathAsync` - and that line is kept wherever the command text is logged ([ADR 0041](ADR/0041-database-commands-tagged-with-class-and-method.md)). A command over `Database.SlowQueryThresholdInMilliseconds` (50 ms by default) is written to `logs/slowQuery.log` as one line naming the build that wrote it, `[2026-12-19 10:12:03.512] [2.3.1219+...] Slow database command: 61.2 ms (threshold 50 ms): -- MediaFileRepository.SearchAsync  SELECT ...`, cut at 8,000 characters - enough for the longest query measured, the file search with every filter - and, for an `ExecuteUpdate` or `ExecuteDelete`, with the count SQLite reported: `Slow database command: 812.0 ms (threshold 50 ms), 1204 row(s) affected: -- MediaFileRepository.ClearAllThumbnailsAsync  UPDATE ...`. A raw `VACUUM`, `ANALYZE` or PRAGMA carries no count, since SQLite reports the previous statement's or -1 for it, and neither does saving a change. That time runs to the first row; a read that spends longer than the threshold on its rows afterwards gets a line of its own, `Slow database read: 80.4 ms reading, 4 read call(s) after the command ran (threshold 50 ms): -- ...`, and a read slow in both halves gets both. A command that fails is logged in `logs/app.log` and `logs/error.log` as `Failed executing DbCommand` with its full text. Neither carries parameter values. Saving a change (an `INSERT`, `UPDATE` or `DELETE` naming its table), a transaction, a migration and the PRAGMAs run when a connection is first opened - once per pooled connection and settings change, not per query - carry no such line: the database library has no way to add one.

**To see every command as it runs**, set the logging level of `Microsoft.EntityFrameworkCore.Database.Command` to `Debug` and restart - the levels are read once, when the server starts. In `appsettings.json` beside the binaries that is the entry under `Logging:LogLevel`, which ships at `Warning`; in a container, the environment variable `Logging__LogLevel__Microsoft.EntityFrameworkCore.Database.Command=Debug`. It works with the server's own level left at Information. Each command then appears in `logs/app.log` twice - an `Executing DbCommand [Parameters=[...]]` entry as it starts and an `Executed DbCommand (n ms) [Parameters=[...]]` entry once it finishes - each followed by its full text, comment line first, with every parameter value shown as `?`. That is two entries of several lines for every command - a Browse alone sends a handful - and `app.log` rolls at 32 MB, so set it back to `Warning` once the question is answered.
