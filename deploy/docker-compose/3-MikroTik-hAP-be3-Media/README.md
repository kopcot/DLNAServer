# 3 - MikroTik hAP be3 Media

The server on the [hAP be3 Media](https://mikrotik.com/product/hap_be3_media) router, with the media on a
USB disk: an IPQ-5322 (ARM64, 4 cores), 2 GB of RAM, 512 MB of NAND and 3 USB 3.0 ports, running
RouterOS 7 with the `container` package.

> **Not yet run on the device.** `dlna-server.rsc` is written against MikroTik's Container documentation as
> of 2026-10-01, then on help.mikrotik.com and now the [Container](https://manual.mikrotik.com/docs/containers/)
> page of the RouterOS manual, against which `envlists`, `restart-policy` and the existence of `repull` were
> checked for RouterOS 7.26 on 2026-11-29, and `restart-max-count` and `restart-interval` on 2026-11-30. The
> image itself is verified on ARM64; the RouterOS side is not. Expect to adjust names and addresses.

**There is no docker-compose here.** RouterOS runs containers but not compose, and it cannot build an
image. It pulls the published multi-arch `ghcr.io/kopcot/dlnaserver` image, which releases build from
this repository for `linux/amd64` and `linux/arm64`.

## One-time preparation

1. **Enable containers.** This needs physical access: run the command, then press the router's button
   when asked.
   ```
   /system/device-mode/update container=yes
   ```
2. **Install the `container` package** for your RouterOS version and reboot, if it is not already there.
3. **Prepare the USB disk.** Find its name with `/disk print`; it may be `usb1` or `usb1-part1`. Format it
   ext4 from RouterOS, then copy your media into a `media` folder on it. The script assumes `usb1`, so
   replace that everywhere if yours differs.
   ```
   /disk/format-drive usb1 file-system=ext4
   ```
   Formatting erases the disk. The image, its extraction space, the database and the previews all live on
   this disk, because the 512 MB of internal NAND cannot hold them. MikroTik recommends a disk with at
   least 100 MB/s sequential throughput.
4. **Create the folders the script names**, then check they are there. `tmpdir` extracts the image through `usb1/tmp`, and the database and the logs are mounted from `usb1/dlna/data` and `usb1/dlna/logs`:
   ```
   /file/add name=usb1/tmp type=directory
   /file/add name=usb1/dlna type=directory
   /file/add name=usb1/dlna/data type=directory
   /file/add name=usb1/dlna/logs type=directory
   /file/print where name~"^usb1/(tmp|dlna)"
   ```
   The print should list all four. `/file/add` with `type=directory` is on the RouterOS manual's [Files](https://manual.mikrotik.com/docs/system-information-and-utilities/files/) page, which does not say whether a missing parent folder is created - hence `usb1/dlna` on a line of its own. The [Container](https://manual.mikrotik.com/docs/containers/) page says a mount source that does not exist is filled from the image on first use; the image's `/data` and `/app/logs` are empty, so creating the two mount folders first changes nothing the server sees, and a wrong disk name shows up here instead of after the import. The manual says nothing about a missing `tmpdir`. The container's own `root-dir`, `usb1/containers/dlna`, is not created beforehand in the manual's examples either, so it is left to RouterOS.
5. **Check the image is public.** The script pulls `ghcr.io/kopcot/dlnaserver:latest` anonymously. A GHCR
   package is private until made public; for a private one, set `username` and `password` (a personal
   access token with `read:packages`) under `/container/config`.

## Install

Edit the addresses at the top of `dlna-server.rsc` to match your LAN (`/ip address print`), upload it to
the router, then:

```
/import dlna-server.rsc
/container/print
```

Wait until the container's status is `stopped` (pulled and extracted), then start it:

```
/container/start dlna-server
```

Admin pages: `http://192.168.88.2:26853`. Televisions find the server on their own. The first scan of a
large library takes a while on this CPU.

**If the import stops at the `/container/add` line**, the likely cause is a property your RouterOS does not know. The script uses properties from the RouterOS 7.26 [container reference](https://manual.mikrotik.com/docs/cli-reference/container/), which names no version for any of them: `restart-policy=on-failure` with `restart-max-count=5 restart-interval=10m`, and `envlists=dlna` for the env list, which the [earlier Container page](https://help.mikrotik.com/docs/display/ROS/Container) this script was first written against spells `envlist`. Delete the three restart properties from that line, change `envlists` to `envlist`, or both - an older router may need both - and import again; everything added before the error is skipped. Without `restart-policy` the container is not started again after a crash - see the next section. That earlier page names an `auto-restart-interval` property for restarting a failed container instead; the script does not use it, and like the rest of this folder it has not been tried on the device.

## After a crash or a router reboot

`start-on-boot=yes` starts the container again when the router starts. `restart-policy=on-failure` starts it again when it exits with a non-zero code while the router keeps running - the [container reference](https://manual.mikrotik.com/docs/cli-reference/container/) for RouterOS 7.26 lists `no` (the default), `on-failure` and `always`, and names no RouterOS version that brings the property. The script sets `restart-max-count=5` and `restart-interval=10m`, which the reference describes as the "maximum number of restart attempts within `restart-interval`" and its "time frame": the script limits the router to 5 restarts within 10 minutes, for a server that fails on every start - a settings file it refuses, a disk that is not there; MikroTik does not document what happens after that, and in particular whether a container that used up its 5 is tried again once the 10 minutes have passed. The script names them rather than leave the defaults, `0` and `0s`, because the reference does not say what `0` means - no restart at all, or no limit. So after the first crash, check that `/container/print` shows `restart-count` above 0 and the container running again; if it stays stopped, read the log below for why, then start it by hand. A container that exits cleanly, or one on a router whose import had to drop `restart-policy`, stays stopped until you start it. A container added by an earlier version of the script has no restart policy either, and a re-import skips it. The re-import under *Updating* adds it back with one - a repull keeps the entry as it is, without one - or `/container/set dlna-server restart-policy=on-failure restart-max-count=5 restart-interval=10m` sets it now, which restarts a running container, as any `set` on one does.

```
/container/print
/log print where topics~"container"
/container/start dlna-server
```

`/container/print` shows the status: `S` stopped, `R` running, `F` the image download or extraction failed ([status flags](https://manual.mikrotik.com/docs/cli-reference/container/)). With `logging=yes`, what the server writes to its console is in the RouterOS log under the `container` topic. RouterOS keeps its log in memory unless logging is pointed at a disk, so after a router reboot that log starts empty, and the server's own log files on the disk are the record - one `app<date>.log` and one `error<date>.log` per day:

```
/file/print where name~"^usb1/dlna/logs/"
/file/tail usb1/dlna/logs/app20261129.log n=50
```

Everything the server keeps lives on the USB disk and survives both: the database, `config.json` and the admin pages' data-protection keys in `usb1/dlna/data`, the logs in `usb1/dlna/logs`, the media and its previews in `usb1/media`, and the extracted image in `usb1/containers/dlna`. A restart therefore neither indexes the library from scratch nor regenerates previews. What does not survive is held in memory: the settings on *Temporary*, a television block included. A database the server finds corrupt at startup is moved aside as `dlna.sqlite.corrupt-<date>_<time>` and rebuilt empty, and the next scan fills it again.

## What the script does, and why

| Setting | Why |
| --- | --- |
| veth on the LAN bridge, own address | SSDP is multicast. A container on a separate subnet behind NAT would be invisible to every television. On the LAN bridge, the server is a LAN host like any other |
| `remote-image=ghcr.io/kopcot/dlnaserver:latest`, no `registry-url` | The published image lives on GHCR, not Docker Hub. Naming the registry in the image keeps the router-wide `registry-url` free for any other container |
| `tmpdir` and `root-dir` on USB | The image does not fit in 512 MB of NAND |
| `memory-high` 768 MiB | Leaves the router its own memory; below ~512 MiB, thumbnailing a large photo fails |
| `user=0:0` | A disk RouterOS formats is root-owned and RouterOS has no chown, and previews are written beside the media |
| Periodic rescan every 15 min | Files copied over SMB or by moving the disk are not reliably seen by the file watcher |

## Running as root

`user=0:0` makes the server root inside the container, for the reason in the table above. What that costs: anything that takes over the server process - a flaw in the server itself, or in ffmpeg or SkiaSharp reading a crafted media file - is root inside the container, with root's capabilities and its right to ignore file permissions. Changing or deleting the media is possible on the QNAP too, since that mount is read-write for the media's owner; what root adds is a wider starting point for an attack on the router itself, which is the LAN's gateway.

The QNAP stack in folder 1 runs as `PUID`/`PGID` and adds `cap_drop: ALL` and `no-new-privileges:true`. The RouterOS [container properties](https://manual.mikrotik.com/docs/cli-reference/container/) have neither a capability setting nor a no-new-privileges one, so nothing here takes their place; the script leaves `privileged` at its default. MikroTik's own warning applies: "your RouterOS device is as secure as anything you run in a container".

Keep the admin port on the LAN - the server has no login - and keep uploads off. They ship off, but *Accept uploads* on the Settings page turns them on from any device that reaches the admin port, from the next restart - and a router reboot is one. After an unexpected reboot, check that box is still clear.

## Updating

**To pull a new `latest` and keep the container as it is** - every property changed by hand on the router included - repull it:

```
/container/stop dlna-server
/container/print
/container/repull dlna-server
/container/print
```

Start it once `/container/print` shows `stopped` again. The [Container](https://manual.mikrotik.com/docs/containers/) page lists `repull` as "download and extract the image again", and its [CLI reference](https://manual.mikrotik.com/docs/cli-reference/container/repull/) adds no description; the manual names no RouterOS version that brings it - the earlier Container page lists it too, as "Re-pulls/extracts the container image" - and does not say whether the container must be stopped first, so it is stopped above to be safe. That repull keeps the container's properties is inferred, not documented: it re-downloads the image and does not remove the entry. The reference lists no item argument for it either; the name is passed as it is to `start` and `stop`. A router that rejects the command, or a container that comes back without its settings, needs the re-import below.

**To take the script's changes as well**, re-import it. The script is safe to import again: each entry it adds is looked for first and skipped when it exists, so a re-import adds only what is missing - which also means an import that stopped halfway, on a wrong bridge or disk name say, can be corrected and run again. `/container/config/set` is the exception: it sets `tmpdir` and `memory-high` to the script's values on every import. That makes a re-import the way to take them. Stop the container, wait until `/container/print` shows `stopped` - the stop can return before the container has stopped - then remove it and import the script again, which adds the container back with a new pull of whatever `latest` is now and skips everything else:

```
/container/stop dlna-server
/container/print
/container/remove dlna-server
/import dlna-server.rsc
/container/print
```

Start it once it is `stopped` again (pulled and extracted). Mounts and env lists are kept, and so are the database and previews, which live on the USB disk. The container itself is added again from the script's `/container/add` line, so a container property changed by hand on the router is lost, and one changed in the script arrives.

A re-import does not change an entry that already exists - the veth, its bridge port, a mount or an env entry -, so a value changed there in the script after the first import does not reach the router that way. Set it by hand:

```
/container/envs/set [find list=dlna key=Dlna__Library__RescanIntervalMinutes] value=30
```

## Upgrading from the earlier script

The script before 2.0.1114 set the router-wide `registry-url` to GHCR and named the image without its registry. Importing the new script on such a router is not enough: the old container keeps its old image name, and `registry-url` stays set for every container. Once, in this order:

```
/container/config/set registry-url=""
/container/stop dlna-server
/container/print
```

Wait until `/container/print` shows `stopped` - the stop can return before the container has stopped - then remove it and import the script again, which adds the container back with the image's full name:

```
/container/remove dlna-server
/import dlna-server.rsc
/container/print
```

Wait until it is `stopped` again (pulled and extracted), then `/container/start dlna-server`. Mounts, env lists, the database and the previews are kept. `registry-url=""` is RouterOS's usual way to clear a value, but like the rest of this folder it has not been run on the device.

## If televisions do not see it

- **IGMP snooping** on `bridge` is the most likely cause: it can drop the SSDP multicast the server sends
  to `239.255.255.250`. Check with `/interface/bridge print`, and try turning snooping off.
- Check that the server advertises the veth address (`192.168.88.2`) and nothing else:
  `/log print where topics~"container"`.
- [`Docker.usage.md`](../../../Docker.usage.md) and [troubleshooting](../../../docs/troubleshooting.md)
  cover the server side.
