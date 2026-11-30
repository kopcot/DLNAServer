# DLNA server as a RouterOS container on the MikroTik hAP be3 Media. Read README.md in this folder first.
#
# Written against MikroTik's Container documentation as of 2026-10-01; envlists and restart-policy checked
# against the RouterOS 7.26 manual on 2026-11-29, restart-max-count and restart-interval checked 2026-11-30.
# NOT YET RUN ON THE DEVICE.
#
# Assumes the RouterOS defaults - LAN bridge named "bridge", LAN 192.168.88.0/24, router at .1 - plus
# container mode enabled and an ext4 USB disk named usb1 with your media in usb1/media. Change those
# below to match /disk print and /ip address print, then:
#
#   /import dlna-server.rsc
#
# Safe to import again, after a failed import too: every add skips an entry that exists, so existing entries
# keep their values - change one with set. /container/config/set below is not guarded and is applied again.

# The container gets its own address ON the LAN bridge, outside the default DHCP pool (.10-.254). That is
# what lets SSDP multicast reach televisions: no NAT, no port forwarding, and the server advertises an
# address a television can actually route to.
:if ([:len [/interface/veth/find name=veth-dlna]] = 0) do={ \
    /interface/veth/add name=veth-dlna address=192.168.88.2/24 gateway=192.168.88.1 }
:if ([:len [/interface/bridge/port/find interface=veth-dlna]] = 0) do={ \
    /interface/bridge/port/add bridge=bridge interface=veth-dlna }

# Extract on the USB disk - the 512 MB internal NAND cannot hold the image. No registry-url: that is router-wide,
# and the image below names its registry, ghcr.io, itself.
# memory-high caps containers at 768 MiB of the router's 2 GB; below ~512 MiB thumbnailing a large
# photo fails rather than being slow.
/container/config/set tmpdir=usb1/tmp memory-high=805306368

# Media read-write: previews are written beside the media, in .@__thumb folders.
:if ([:len [/container/mounts/find list=dlna dst=/media]] = 0) do={ \
    /container/mounts/add list=dlna src=usb1/media dst=/media }
:if ([:len [/container/mounts/find list=dlna dst=/data]] = 0) do={ \
    /container/mounts/add list=dlna src=usb1/dlna/data dst=/data }
:if ([:len [/container/mounts/find list=dlna dst=/app/logs]] = 0) do={ \
    /container/mounts/add list=dlna src=usb1/dlna/logs dst=/app/logs }

# The media mount. While this entry exists the Settings page shows /media again after every Save; to manage
# the folder there, Save once and remove the entry - a new usb1/dlna/data gets /media in its first config.json.
:if ([:len [/container/envs/find list=dlna key=Dlna__Library__SourceFolders__0]] = 0) do={ \
    /container/envs/add list=dlna key=Dlna__Library__SourceFolders__0 value=/media }
:if ([:len [/container/envs/find list=dlna key=Dlna__Server__FriendlyName]] = 0) do={ \
    /container/envs/add list=dlna key=Dlna__Server__FriendlyName value="ZEN DLNA Server (MikroTik)" }
# Files copied onto the disk over SMB or by unplugging it are not reliably seen by the file watcher.
:if ([:len [/container/envs/find list=dlna key=Dlna__Library__UsePeriodicRescan]] = 0) do={ \
    /container/envs/add list=dlna key=Dlna__Library__UsePeriodicRescan value=true }
:if ([:len [/container/envs/find list=dlna key=Dlna__Library__RescanIntervalMinutes]] = 0) do={ \
    /container/envs/add list=dlna key=Dlna__Library__RescanIntervalMinutes value=15 }
# ffmpeg is in the image; on would download and execute an unverified binary.
:if ([:len [/container/envs/find list=dlna key=Dlna__Thumbnails__DownloadFFmpeg]] = 0) do={ \
    /container/envs/add list=dlna key=Dlna__Thumbnails__DownloadFFmpeg value=false }
# The memory settings docker-compose.yml in folder 1 ships, for the same reason - they decide the footprint.
:if ([:len [/container/envs/find list=dlna key=Dlna__Database__MemoryMapLimitInMegabytes]] = 0) do={ \
    /container/envs/add list=dlna key=Dlna__Database__MemoryMapLimitInMegabytes value=0 }
:if ([:len [/container/envs/find list=dlna key=Dlna__Database__CacheSizeInMegabytes]] = 0) do={ \
    /container/envs/add list=dlna key=Dlna__Database__CacheSizeInMegabytes value=2 }
:if ([:len [/container/envs/find list=dlna key=Dlna__FileCache__Enabled]] = 0) do={ \
    /container/envs/add list=dlna key=Dlna__FileCache__Enabled value=false }
:if ([:len [/container/envs/find list=dlna key=TZ]] = 0) do={ \
    /container/envs/add list=dlna key=TZ value=Europe/Bratislava }

# user=0:0 because a disk RouterOS formats is owned by root and RouterOS has no chown, so the image's own
# non-root user could not write previews into usb1/media or the database into usb1/dlna/data.
# restart-policy=on-failure starts it again after it exits with an error. restart-max-count and
# restart-interval limit the router to 5 restarts within 10 minutes; MikroTik does not document what
# happens after that. The manual names no RouterOS version for these or for envlists; if the import
# rejects one, see README.md, Install.
:if ([:len [/container/find name=dlna-server]] = 0) do={ \
    /container/add name=dlna-server hostname=dlna-server remote-image=ghcr.io/kopcot/dlnaserver:latest \
    interface=veth-dlna root-dir=usb1/containers/dlna mountlists=dlna envlists=dlna \
    user=0:0 start-on-boot=yes logging=yes restart-policy=on-failure restart-max-count=5 restart-interval=10m }
