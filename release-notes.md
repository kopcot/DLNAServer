# What's new

What changed in each version, newest first, in plain terms.

A version is written `Major.Minor` here - `1.1`. The full number a build reports, on the About page,
carries the day it was built as well, but a day is not a release and gets no entry of its own: anything
worth telling you about is added to the version it belongs to.

---

## 2.3

**The admin pages have a new look.** In the dark theme they sit on a deep violet-plum background with the icon's light blue for headings and links; in both themes cards have a soft gradient, the labels above figures and over table columns are set in small spaced capital letters, and buttons look like keys that press down when clicked. The light theme keeps its familiar blue colours.

**You can now choose the theme yourself**: *System*, *Light* or *Dark*, at the end of the menu. The choice is kept by that browser only, so a phone and a computer can each have their own; *System* follows your device's setting, as before, and is where every browser starts.

**Every line of `logs/slowQuery.log` now names the server version that wrote it**, a slow command's text is kept in full rather than its first 400 characters, and a slow clean-up or bulk change says how many rows it touched.

Upgrading costs nothing: the index is kept and no rescan is needed.

## 2.2

**Security fix.** A library the server's logging depends on had two known high-severity security problems. It is updated, and the update ships inside the server itself, so pulling the image or installing the archive is all it takes - the .NET runtime on the NAS needs no change for it.

**A `config.json` that fails validation is reported once per edit**, where the same error used to be written to the log every time the server read its settings. The log now also says when the file passes validation again.

**An edit to `appsettings.json` now takes effect at the next restart** - `AllowedHosts` and the logging levels in it among them, where some of it used to apply while the server ran. `config.json`, which the Settings page writes, still applies without one.

**The Dashboard's counts and *Search files* answer faster on a large library**, and a scan spends less time matching subtitle files to their films. Folders and files you have hidden stay hidden exactly as before.

Upgrading costs nothing: the index is kept and no rescan is needed.

## 2.1

**Very large photographs now get a preview, and new video previews are made faster.** A JPEG or WebP photo of more than 24 megapixels - a panorama, a 48 MP phone shot - used to be skipped for good; an ordinary (baseline) JPEG or a lossy WebP of that size is now previewed, because it is read at the preview's size rather than in full. A progressive JPEG, a PNG and other formats of that size are still skipped, as before. A photo the server had already skipped gets its preview once you rebuild its previews: *Rebuild previews* on the photo's own page or its folder's, or *Rebuild all previews* on *Maintenance*. A new video's or song cover's preview is now shrunk by ffmpeg before it is saved, which makes it quicker and avoids writing a large temporary picture next to your media; previews made from now on may differ from older ones by a pixel. Existing previews are kept.

**The name boxes on the two search pages take what you type when you press Enter, click *Search* or leave the box**, not letter by letter, so the summary on the folded filter panel changes then. Searching works as before. A Dashboard left open on a library where nothing changes no longer counts the whole library every ten minutes either, and its memory figures now refresh at least once a minute rather than every five seconds. On a file's page, the *Subtitle files* panel appears a moment after the page itself, together with the tags.

**Copying a large file into a media folder no longer risks a full scan while it is still being copied.** Each write to the file used to queue a change of its own, and enough of them in a few seconds made the server give up on single changes, write *Change events were lost* to the log and scan everything. Writes to the same file now count as one change, which still waits until the copy has gone quiet.

**A scan no longer empties a large part of a media folder because it failed to mount.** When a scan would remove more than a quarter of what is listed under one of your media folders, and at least 200 entries - files and folders counted together - it now removes none of them, leaves everything under that folder listed as it was, and writes an error to the log naming the folder and the numbers. That is what a share or a disc inside a media folder that did not mount usually looks like; an ordinary clear-out, or anything smaller, is removed as before. The quarter is measured against the whole media folder, so a smaller part of it that fails to mount - a tenth of it, say - is still removed. New and changed files are still picked up while removals are held back.

If the files really are gone, send `POST /manage/allowNextDeletions` to the media port from your own network. It starts a scan, and the next scan to start removes them, once; the scan after it is held to the limit again. The permission is forgotten when the server restarts, and that next scan uses it up whatever it finds - nothing over the limit, or your folders out of reach, in which case the log says so and you send it again once they are back - so it cannot be left waiting for a later accident.

**Taking a media folder out of the settings follows the same rule.** Everything that was listed under a folder you remove from, or narrow in, the settings goes with it, so a folder holding 200 entries or more is now kept after such a change, and the log says why. It is no longer offered as a media folder from the moment you save the settings without it - your televisions and the Library page stop listing it, without waiting for a scan - but its files can still turn up under recently added and in searches until it goes. Send `POST /manage/allowNextDeletions` once to let it go, or put it back in the settings to list it again straight away. That holds while it is held back: a folder of fewer than 200 entries goes with the scan the settings change starts, and putting it back indexes it afresh. The same holds when the server falls back to its own program folder because no media folder is set: the folders it shared before are kept, but not listed until the settings name them again.

Both can also be done from the admin pages: *Allow the next scan to remove them*, under *Removals held back* on *Maintenance*, does the same after a confirming click.

**Changing your media folders in the settings now starts a scan by itself.** Narrow `/media` to `/media/Films`, or split it into two folders, and the new folders appear at the top of your televisions and the Library page as soon as that scan has run, where before they stayed missing until a file changed or you pressed *Look for changes*. Adding or removing a folder, or no longer excluding one, starts one the same way. The scan starts ten seconds after your last save, so saves less than ten seconds apart are answered by one scan once you stop; leave longer between saves and each gets its own. Excluding another folder starts none: it disappears from the listings at once without one.

**Slow and failed database commands now say where they came from.** Each entry in `logs/slowQuery.log`, and most database errors in the log, now name the part of the server that sent the command - `MediaFileRepository.SearchAsync`, say. Saving a change is the exception: its error names the table instead. A slow clean-up, bulk change or maintenance step is now written to `logs/slowQuery.log` too, where before it was missed.

**A page opened right after saving the settings now shows what you saved**, where it could briefly show the previous values, and if the server cannot apply a save the Settings page now says so instead of *Saved*.

**A mistake made editing `config.json` by hand no longer wipes your settings while the server runs.** If the file no longer reads as JSON, or is missing for a moment when the server notices the change, the server keeps the settings it had and says so in the log, instead of dropping back to its defaults - which took your media folders off your televisions until the file was fixed. The Settings page was not affected.

**MikroTik: the router's restarts of a crashed server are limited.** The script now limits the router to 5 restarts within 10 minutes, where before it left that limit to the router's undocumented defaults; MikroTik does not document what happens after that. A router set up with the earlier script takes it with a re-import, or with the `/container/set` line in `deploy/docker-compose/3-MikroTik-hAP-be3-Media/README.md`, under *After a crash or a router reboot*; like the rest of the MikroTik setup, it has not been tried on a router yet.

**Each line in `logs/app.log` that belongs to a request now carries that request's id**, a 32-character code in square brackets between the part of the server that wrote the line and the message - the same id `logs/error.log` prints as `TraceId`, so the lines of one request can be found together in both files. Lines from scans and other background work show empty brackets, `[]`. Anything that reads `app.log` by column sees the new field.

**A restart no longer keeps the previous copy of the server, and its cache of served files, in memory.**

**A file copied into an idle library gets its preview within half a minute of being picked up**, where it could wait up to four minutes. `logs/slowQuery.log` can now also show `Slow database read` lines, for a query that was quick to start but slow to read through; they are new, not a sign that anything got slower.

**Uploading a large file costs the server far less work**: each file is now written in 64 KB blocks rather than 4 KB ones.

**`logs/app.log` is now written once a second rather than line by line**, which takes that work off every request a television makes while it plays. A line can therefore reach the file up to a second after it happened, and if the server is killed outright the last second of `app.log` can be missing. `error.log`, `slowQuery.log` and `uploadSecurity.log` are still written at once.

**Folder listings are built with less memory**, and *Answer folder listings with less memory*, under *Compatibility* on Settings, turns that off again - `Dlna.Compatibility.AnswerBrowseOutsideSoapCore` in `config.json`. Your televisions receive exactly the same answer either way, so leave it on unless one stops listing folders after this update; the change applies to the next listing, without a restart.

Upgrading costs nothing: the index is kept and no rescan is needed.

## 2.0

**The admin pages have a new look.** They now share the colours and shapes of the server's own icon - the one your television shows in its list of sources and your browser shows on the tab - and that icon sits beside the server's name at the top of the menu, so the pages and the server are easy to recognise as the same thing. Sections are soft cards on a quiet grey page, the page you are on is marked in the icon's light blue, and the pages follow your device's light or dark setting. Text, links and buttons are easier to read in both, and a keyboard now shows clearly where it is on every page.

**Pausing televisions moved to Temporary.** *Television traffic* - *Block* televisions for 1 to 72 hours, and *Unblock now* - is now on the *Temporary* settings page instead of *Maintenance*, beside the other settings that lapse on their own and are forgotten when the server restarts. It works as before: televisions are refused, and the server keeps announcing itself on the network meanwhile. The Dashboard's notice that televisions are paused links to it.

Nothing else moved: every other page, button and setting is where it was, televisions see the same server, and upgrading costs nothing.

**Fixes on the same pages.** *Show where each value comes from* now puts its note right under the value and keeps it on the screen, where it used to vanish once the page was scrolled. The assembly list on About and the table of uploaded files fit a phone screen. What a button did is now shown right beside it - on Maintenance, Temporary, Recently served and under *Save* on Settings - instead of at the top of the page, out of sight. After an upload its report is at the top of the page, and an upload that is refused brings you back to the page with the reason instead of a blank page with a line of text. *Change file type* no longer keeps a compatibility profile that belongs to the old type. *Search files* tells you when a size or width is not a whole number, instead of quietly searching without it. An address that leads nowhere, or a folder that is no longer in the library, shows a *Not found* page with the menu still there. *Rebuild all metadata* reports how many files will really be read again. While the photo viewer is open, the keyboard stays inside it instead of wandering into the menu hidden behind it. A screen reader announces the phone menu button as a menu that opens and closes, and the message shown while a page reconnects to the server matches the rest of the pages.

**Docker: an honest health check, and fresh installs that find your media.** The image's health check now asks whether the server can actually serve - its database ready and its settings valid - rather than only whether it answers, so `docker ps` shows *unhealthy* while the settings file holds a value the server refused. Blocking television traffic on *Temporary* settings does not affect it. Nothing restarts an unhealthy container, and a tool that does is not supported: a restart would also end a television block. A new install now starts out sharing `/media`, the image's media folder, instead of the server's own program folder. That folder is written into the first settings file only, so it is changed on the Settings page as before, and an existing settings file is left exactly as it is. The remote-admin setup and the MikroTik script still name `/media` themselves, which wins over the Settings page until you remove it. A server that has no media folder set no longer mistakes its own log, database or settings files for changes to the library - whether they are written or deleted - and saving Settings in that state no longer stores exclusions that hide every folder called `thumbnails`, `Resources` or `logs` in the library you set next - a file saved that way earlier keeps them, so remove those bare names from the excluded folders on Settings. The MikroTik script pulls `ghcr.io/kopcot/dlnaserver:latest` by its full name and no longer sets a registry for the whole router; its README says how to move a router set up with the earlier script. The remote-admin setup fetches the current Caddy whenever you run `docker compose up`, and pins the same two database memory settings as the QNAP one.

A VobSub subtitle's `.idx` file added beside its `.sub` is noticed as soon as it lands again, rather than at the next scan. If the server has to replace a settings file it cannot read, its log now says that the replacement names no media folder - not even `/media` in the image - and that your folders and settings are in the backup it names, to put back by hand.

**Security fix: previews are no longer made through links.** Previews are kept in a `.@__thumb` folder inside your media folders, so anyone able to write to the share could put a link there under a preview's name, and the server would overwrite - or read and serve as a preview - whatever file the link pointed at, with the server's own permissions. A preview, or a preview folder, that is a link is now neither made nor taken over as a preview: it is left alone and the log says which one; remove the link to have the preview made. A preview that is swapped for a link after it was made can still be served, as can a media or subtitle file swapped the same way: like those, it needs write access to the share, which already means full control of the library.

**A share that mounts late is picked up by itself.** When a media folder was missing at start-up - or was the empty mount point of a share that had not mounted yet - the server watched it again once it appeared, but did not look at the files already in it, so they stayed out of the library until the next scan or a restart. It now checks such a folder every minute and scans the library as soon as it is there with something in it.

**A whole drive works as a media folder.** A media folder that is the root of a drive or disc - `D:\` on Windows, or `/` - covered nothing beneath it, so every scan removed all its folders and their files from the library and found them again as new, and *include every subfolder* on the Library page matched nothing. Such a folder now covers everything on it. It also shows on televisions and in the admin pages, where it was missing from the list of media folders. With uploads turned on, the upload folder can be on such a drive - the server used to refuse to start over that - and a sub-folder chosen on the upload page is checked for links on the way down, as under any other media folder.

If a page still shows the old look after the upgrade, reload it - the browser may be holding on to the previous version's styles.

## 1.3

**The library only answers your own network.** On a NAS with an internet-reachable IPv6 address, the part of the server televisions use - browsing, playing and downloading files - could be reached from outside if the router let it through, so anyone who found the address could list and download the whole library. It now answers only devices on the local network or a Tailscale address, like the admin pages already did. Televisions on your network are not affected. A device reaching the server from anywhere else - over a VPN that hands out public addresses, or over a public IPv6 address from another network - now gets *not found*.

**Security fix.** The published Docker image was built on a .NET runtime with a known high-severity vulnerability in how it unpacks compressed data. The image now carries the fixed runtime. If you run the image, pull this version. If you run the archive or `NasBuild.sh` on the NAS, which uses the .NET 8 runtime installed on the machine, update that runtime to 8.0.33 or later as well.

## 1.2

**A smaller image.** The published Docker image no longer carries files built for Windows, macOS, Android and other platforms it never runs on. It is about half the size on disc, and pulling an update downloads less.

**Security fixes.** A library the server uses to answer televisions had known security problems, and the published Docker image was built on a .NET runtime with known vulnerabilities of its own. Both are updated. If you run the image, pull this version. If you run the archive or `NasBuild.sh` on the NAS, which uses the .NET 8 runtime installed on the machine, update that runtime to 8.0.32 or later as well.

## 1.1

**Runs on ARM, including a MikroTik router.** The published image now comes for ARM64 as well as x86, so an ARM machine pulls it instead of building it. There is a ready setup for the MikroTik hAP be3 Media router with your media on a USB disk - see `deploy/docker-compose/3-MikroTik-hAP-be3-Media`. It is written from MikroTik's documentation and has not yet been tried on the router itself.

**The Docker setups moved.** `docker-compose.yml`, the admin-proxy setup and `.env.example` now live in their own folders under `deploy/docker-compose/`, one per machine, each with a README. If you start the server from a copy of the old files, move to the folder for your machine; the admin-proxy setup is now one complete file rather than an add-on to the other.

**Subtitles reach the television.** A subtitle file named like a video - `film.srt`, `film.en.srt`, `film.1.en.srt` next to `film.mkv`, or in a folder just below it such as `Subs` - is now offered with that video, and lyrics (`.lrc`) with a song, with nothing to set up. Copy one in a week after the video and it is picked up the next time the server looks over your folders. Whether your television shows it depends on the television, so if one starts misbehaving, *Offer subtitles to televisions* on Settings turns it all off.

**Choose them yourself on a file's page.** The file's page lists what is linked to it, with the language each one appears to be. You can add one by hand - it must be in the file's folder or one folder below, and not reached through a shortcut (a link) - which then replaces the automatic ones, remove one (it stays removed, whether it was found by name or added by you), or correct its language. A subtitle in a folder you later add to *Excluded folders* is let go of the next time the server looks over your folders, and so is one you added whose file has gone. Until then the page says why it cannot be used. Subtitles you add by hand are forgotten if you use *Rebuild index*; the ones found by name come back by themselves.

**Find them.** *Search files* has a *Subtitles* filter, its subtitle-language filter now includes the languages of linked files, and the Library tiles carry a small badge under the video or music one when a file has subtitles - a track inside it or a linked file. The filter can ask for either kind or for one of them: *yes (embedded in file)* lists files with a subtitle track inside them, *yes (linked file)* files with a subtitle file linked to them, and a film carrying both appears under either.

**Download them.** A file's page has a *Download subtitle* button beside *Download* when one subtitle file is linked to it, and *Download subtitles (zip)* when several are - all of them in one zip, each under its own name.

**Choose which files count as subtitles.** *Settings* has a *Subtitle types* list beside *File types*: which extensions are linked to videos as subtitles and which to music as lyrics. Only formats the server knows as subtitles can be added. *Restore the default subtitle types* puts the usual list back, and saving tells you if a type you removed will take its links with it at the next scan.

**The Dashboard counts them.** The Library panel shows *Video*, *Music*, *Photos* and *Subtitles* in one row, and *Other* below them when your library holds files of no media kind. Subtitles are the files linked to your media, so they are not part of the *Files* total; Video, Music, Photos and Other still add up to it.

**The admin pages only answer your own network.** On a NAS with an internet-reachable IPv6 address, the admin port - settings, *Recreate database*, uploads - could be reached from outside if the router let it through. It now answers only devices on the local network, a Tailscale address, or the optional admin proxy. The server also answers discovery requests only from the local network now, and one device can no longer take every event subscription.

**A mistyped setting no longer stops the server.** A value of the wrong kind in the settings file - `"yes"` where a true/false belongs - made every page fail until the file was fixed. The server now keeps running on the last settings that worked, as it already did for a value that was merely out of range, and says so.

**A share that drops out mid-scan no longer empties the library.** The server checked once, at the start of a scan, that your media folders were really there. If a share disappeared partway through, the rest of the scan took every file under it for deleted. It now checks again as it goes and stops removing anything the moment a folder goes missing.

**Settings save in Docker.** In the container, pressing *Save* on Settings failed every time, because the settings file sat in a folder the server was not allowed to write to. It now lives on the data volume beside the database, so saving works and your settings survive the container being recreated. A setting that `docker-compose.yml` also sets is still overridden by the compose file - remove it there once you want to manage it on Settings.

**The phone menu opens over the page.** On a phone, opening the menu at the top of a page pushed the page down, while opening it after scrolling laid it over the page. It now always opens over the page, and the page stays where it was.

**A slow file no longer loses its details.** When reading a file's details timed out - a disc spinning up is enough - the server stored the empty result as though it were the answer, wiping the duration, resolution and codecs it already had, and never tried again. A timeout is now a failed attempt that is retried like any other.

**Uploads are sturdier.** Two uploads of the same name at once no longer spoil each other, *keep existing files* is honoured even when a file of that name arrives mid-upload, an upload cut off halfway leaves nothing behind, an upload that goes over the limit still keeps and reports the files that arrived, and one oversized request can no longer run the server out of memory. *Settings* now refuses an upload folder inside one of your *Excluded folders*, instead of accepting it and refusing every upload later.

**Stop waits for Recreate database.** Pressing *Stop server* while *Recreate database* was restarting the server quietly cancelled the recreate. Stop is now refused until the restart has happened.

**Behind the admin proxy, televisions keep working.** The optional admin proxy's settings restricted which addresses the whole server answered to, so a television reaching it by its local address could be turned away. `LAN_HOSTS` in `.env` now lists the local names and addresses to keep answering; see `Docker.usage.md`.

**A very large library no longer keeps the discs spinning when the system runs out of file watches.** Watching folders for changes failed over and over on such a library, and every failure started a full scan. The server now waits longer after each failure and writes one log line saying what to raise (`fs.inotify.max_user_watches`).

**A server that cannot open its database now says so to whatever runs it.** It exits with an error code instead of the code a deliberate stop uses, so a supervisor can tell the two apart.

**Memory is handed back when nobody is watching.** Films and previews kept in memory are meant to be let go after a while, but the server only noticed they had expired the next time something asked it for a file - so a server left alone overnight kept everything it had served the evening before, over a gigabyte on one real library. It now checks every minute. A film let go of is also really freed now, rather than lingering until you pressed *Empty the memory*.

**The log says which version started.** Every start writes the server's version to the log, so after an upgrade you can tell which lines came from which build.

**A menu button on a phone.** On a narrow screen the pages were a sideways-scrolling strip across the top, and most of it was out of sight. There is now a menu button beside the server's name that opens the full list, and it closes again once you pick a page.

**Figures line up.** The figures on the Dashboard and on *Recently served* sit in four columns (two on a narrower screen), so each one sits under the one above it in every group, rather than each group spreading its own few across the page. *Tidy-ups so far* is now *Memory tidy-ups so far*, and *Memory / disc / database* is now *Times served from memory / disc / database*, with a line underneath explaining it.

**A file's page is named after the file**, and so is the photograph page a phone opens, in the browser tab and in your history, instead of every page being called *ZEN DLNA Server*.

**A missing settings file no longer empties your library.** If the server starts and cannot find its settings file, it writes a fresh one and shares its own folder until you set your media folders again. That used to be taken as you deciding to stop sharing your media, so the next scan forgot the whole library - and restoring the file meant indexing everything again from scratch, with every preview remade. Your library is now kept while the server runs on that fallback, and picks up where it left off once your folders are set again. The fresh file also lists the usual file types now; it used to list none, so nothing at all was found until you added them back on Settings.

**One damaged video can no longer fill the log.** When a preview could not be made from a broken video, the server wrote everything the video tool printed into the log - on one real library that was over 139,000 lines for a single file, and three of those filled a whole day's log file. It now writes the few lines that say what went wrong, and how much it left out.

**A file that cannot be read is no longer tried three times in a row.** The server gives each file three chances before leaving it alone, but all three used to happen within a few seconds - too quickly for anything to have changed, and three times the work and the log lines for a file that will never work. It now waits five minutes before the second try and half an hour before the third. Asking for a file to be redone from its page, or letting it back in, still happens straight away.

**Behind the optional admin proxy, the server now sees who is really calling.** If you put the admin
pages behind the TLS proxy, every request used to arrive looking as though it came from the proxy itself
- so the upload security log and the remembered-devices list recorded the same local address for
everyone, which made them useless for the one question they exist to answer. They now record the
device's own address, and cookies the admin pages set are marked as secure over that connection. Nothing
changes for a server reached directly on the local network.

**These notes and the licence now ship with the server.** This file and a `LICENSE` file are copied in
beside the program files, so whoever is running a deployment can read what changed and what the terms are
without going back to the source. The server is under the **MIT licence** - free to use, change and pass
on, with no warranty - and About says so.

**Put the file types back the way they shipped.** Settings, under *Advanced → File types*, has a
*Restore the default file types* button that refills the list with the one the server comes with. Nothing
changes until you press *Save*, so *Discard changes* still takes you back to what you had.

**Correct what one file says it is.** A file's own page can now change its *file type* and its
*compatibility profile*, in the *File* group beside the facts it corrects. It is the fix for a file a
television refuses while it plays perfectly on these pages, and it affects that one file - the list that
types files by their extension is still on Settings, and still applies to everything else. You are only
offered types this server actually advertises, and changing a file from a video to a picture (or the
other way) has its details and preview read again, so what it says about itself keeps matching what it is.

**Let a file back into memory.** When reading a file fails once - an unplugged disc, a folder the server
was not allowed to open - the server stops keeping that file in memory and the page says *Kept in memory:
no*. *Allow in memory again*, on the file or on a whole folder, is how you undo that once the cause is
fixed. *Search files* has a matching filter, so you can list the files it happened to.

**Deleting media now deletes its preview.** Previews sit beside your media in a hidden folder, and the
image used to stay behind forever when the file it belonged to was deleted. From this version on, a
deleted file takes its preview with it the next time the server looks over your folders. Images left
behind by deletions *before* this version are not swept up - the server no longer knows they exist - so
if you want that space back, delete the hidden preview folders yourself and let them be made again.

**Add files from a browser.** A new *Add files* page copies media from whatever you are reading this on -
a phone, a laptop - straight into one of your library folders. It is **off until you turn it on**: tick
*Accept uploads* on Settings and restart the server. You can restrict it to a single folder, cap how large
one file may be, choose whether a file already of that name is left alone or replaced, and you get a table
afterwards saying what happened to every file. Only the file types your library already holds are
accepted. The folder you last used is offered again next time, even after clearing your browser.

**Every upload is logged**, to a file of its own, with the address and browser it came from - so you can
see later how a file arrived.

**Settings can check a folder for you.** *Upload folder* has a *Check* button beside it, the same one
*Source folders* has: it says whether the folder is there and whether the server can read it, before you
save rather than after.

**Folders and files fold away** on the Library page. The heading keeps the count while a section is shut,
and it stays shut as you move from folder to folder.

**Hover a figure to see where it comes from.** *Total in use* says *Working Set (MB)*; a contact address
says which setting it came from. It is off by default and switched on for a while from *Settings →
Temporary*, because it underlines a large part of every page.

**About lists every program library this build uses**, with versions, in a group that starts shut.

**Help covers all of the above** - including what uploading does, how to turn it on, and where the upload
log is kept.

**The log says which file is being played.** Each media file the server sends now appears in `app.log` at
the normal level, with whether it came from memory or from the disc. Previews stay out of the way at the
debug level. Note that this fills the log faster - on a busy day it may not reach back the usual week.

**The log also says what happened to your settings file.** A clean read is now reported rather than
passed over in silence, and a file that parses but carries none of this server's settings - the older
flat layout, for instance - is called out and left untouched instead of being quietly ignored.

**The Dashboard says what your library is made of**, not just how many files it holds - video, music and
photos each get their own figure, on a row below the file and folder totals. They are counted the way the Library page lists, so
folders you have hidden are left out and the three add up to the total.

**The Dashboard keeps itself up to date.** Memory and the recently-served-files figures refresh every few
seconds, the library counts within seconds of a scan changing them, and *Recently added* on the Library page refreshes on its
own too - so a scan you started is visible without reloading the page. A Dashboard left open no longer reads the whole library every half minute while nothing is changing, so it no longer keeps the disks awake.

**Uploads no longer follow a shortcut out of your library.** If a folder inside your upload destination is
a link to somewhere else on the machine, *Add files* now refuses it and says so instead of writing there.
Nothing put behind such a link had ever shown up in the library anyway - the scanner skips them - so this
only closes the gap between what was refused and what was reachable.

Upgrading from 1.0 keeps your index. Nothing is rebuilt and no rescan is needed.

## 1.0

The first numbered version, and the point these notes start. It is the server as it had been running:
televisions find it by themselves and play from it, the admin pages browse and search the library, make
previews, read file details, and report what the server is doing with the machine it is on.
