using System.Net;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using DlnaServer.Core.Configuration;
using DlnaServer.Core.Contracts;
using DlnaServer.Core.Contracts.Processing;
using DlnaServer.Core.Contracts.Watching;
using DlnaServer.Core.Delivery;
using DlnaServer.Core.Diagnostics;
using DlnaServer.Core.Dlna;
using DlnaServer.Core.Hosting;
using DlnaServer.Host.Configuration;
using DlnaServer.Host.Delivery.Prefetch;
using DlnaServer.Host.Diagnostics;
using DlnaServer.Host.Indexing;
using DlnaServer.Host.Upnp.Control;
using DlnaServer.Media;
using DlnaServer.Media.Watching;
using DlnaServer.Persistence;
using DlnaServer.Persistence.Repositories;
using DlnaServer.Upnp.Constants;
using DlnaServer.Upnp.Soap.ContentDirectory;
using DlnaServer.Upnp.Ssdp;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace DlnaServer.IntegrationTests
{
    /// <summary>
    /// Covers a whole Browse over a real index, for what only shows across a page of items.
    /// </summary>
    [TestFixture]
    internal sealed class ContentDirectoryBrowseTest
    {
        private const string RecordedDidl = """
            folder 5/5
            <DIDL-Lite xmlns:dc="http://purl.org/dc/elements/1.1/" xmlns:dlna="urn:schemas-dlna-org:metadata-1-0/" xmlns:upnp="urn:schemas-upnp-org:metadata-1-0/upnp/" xmlns:sec="http://www.sec.co.kr/" xmlns="urn:schemas-upnp-org:metadata-1-0/DIDL-Lite/">
            <item id="{id-1}" parentID="{id-2}" restricted="1">
            <res protocolInfo="http-get:*:video/x-matroska:DLNA.ORG_PN=MATROSKA;DLNA.ORG_OP=01;DLNA.ORG_CI=0;DLNA.ORG_FLAGS=21F00000000000000000000000000000" size="16" duration="1:35:00.000" resolution="1920x1080" bitrate="1000000" nrAudioChannels="6" sampleFrequency="48000">http://127.0.0.1:26851/fileserver/file/{id-1}</res>
            <res protocolInfo="http-get:*:text/srt:*">http://127.0.0.1:26851/fileserver/subtitle/{id-3}.srt</res>
            <upnp:class>object.item.videoItem</upnp:class>
            <dc:title>Alpha</dc:title>
            <dc:date>{date-1}</dc:date>
            <upnp:videoCodec>h264</upnp:videoCodec>
            <upnp:audioCodec>ac3</upnp:audioCodec>
            <res protocolInfo="http-get:*:image/jpeg:DLNA.ORG_PN=JPEG_TN;DLNA.ORG_OP=00;DLNA.ORG_CI=1;DLNA.ORG_FLAGS=20F00000000000000000000000000000">http://127.0.0.1:26851/fileserver/thumbnail/{id-4}</res>
            <upnp:albumArtURI>http://127.0.0.1:26851/fileserver/thumbnail/{id-4}</upnp:albumArtURI>
            <upnp:icon>http://127.0.0.1:26851/fileserver/thumbnail/{id-4}</upnp:icon>
            <sec:CaptionInfoEx sec:type="srt">http://127.0.0.1:26851/fileserver/subtitle/{id-3}.srt</sec:CaptionInfoEx>
            </item>
            <item id="{id-5}" parentID="{id-2}" restricted="1">
            <res protocolInfo="http-get:*:video/x-matroska:DLNA.ORG_PN=MATROSKA;DLNA.ORG_OP=01;DLNA.ORG_CI=0;DLNA.ORG_FLAGS=21F00000000000000000000000000000" size="18" duration="1:02:05.500">http://127.0.0.1:26851/fileserver/file/{id-5}</res>
            <upnp:class>object.item.videoItem</upnp:class>
            <dc:title>Bravo &amp; Co's</dc:title>
            <dc:date>{date-2}</dc:date>
            <upnp:videoCodec>hevc</upnp:videoCodec>
            <upnp:audioCodec>opus</upnp:audioCodec>
            <res protocolInfo="http-get:*:image/jpeg:DLNA.ORG_PN=JPEG_TN;DLNA.ORG_OP=00;DLNA.ORG_CI=1;DLNA.ORG_FLAGS=20F00000000000000000000000000000">http://127.0.0.1:26851/icon/fileMovie.jpg</res>
            <upnp:albumArtURI>http://127.0.0.1:26851/icon/fileMovie.jpg</upnp:albumArtURI>
            <upnp:icon>http://127.0.0.1:26851/icon/fileMovie.jpg</upnp:icon>
            </item>
            <item id="{id-6}" parentID="{id-2}" restricted="1">
            <res protocolInfo="http-get:*:audio/mpeg:DLNA.ORG_PN=MPEG;DLNA.ORG_OP=01;DLNA.ORG_CI=0;DLNA.ORG_FLAGS=21F00000000000000000000000000000" size="19" duration="0:03:05.000" nrAudioChannels="2" sampleFrequency="44100">http://127.0.0.1:26851/fileserver/file/{id-6}</res>
            <upnp:class>object.item.audioItem</upnp:class>
            <dc:title>Charlie</dc:title>
            <dc:date>{date-3}</dc:date>
            <upnp:audioCodec>mp3</upnp:audioCodec>
            <res protocolInfo="http-get:*:image/jpeg:DLNA.ORG_PN=JPEG_TN;DLNA.ORG_OP=00;DLNA.ORG_CI=1;DLNA.ORG_FLAGS=20F00000000000000000000000000000">http://127.0.0.1:26851/icon/fileAudio.jpg</res>
            <upnp:albumArtURI>http://127.0.0.1:26851/icon/fileAudio.jpg</upnp:albumArtURI>
            <upnp:icon>http://127.0.0.1:26851/icon/fileAudio.jpg</upnp:icon>
            </item>
            <item id="{id-7}" parentID="{id-2}" restricted="1">
            <res protocolInfo="http-get:*:image/jpeg:DLNA.ORG_PN=JPEG;DLNA.ORG_OP=01;DLNA.ORG_CI=0;DLNA.ORG_FLAGS=20F00000000000000000000000000000" size="20">http://127.0.0.1:26851/fileserver/file/{id-7}</res>
            <upnp:class>object.item.imageItem</upnp:class>
            <dc:title>Delta</dc:title>
            <dc:date>{date-4}</dc:date>
            <res protocolInfo="http-get:*:image/jpeg:DLNA.ORG_PN=JPEG;DLNA.ORG_OP=00;DLNA.ORG_CI=1;DLNA.ORG_FLAGS=20F00000000000000000000000000000">http://127.0.0.1:26851/fileserver/file/{id-7}</res>
            <upnp:albumArtURI>http://127.0.0.1:26851/fileserver/file/{id-7}</upnp:albumArtURI>
            <upnp:icon>http://127.0.0.1:26851/fileserver/file/{id-7}</upnp:icon>
            </item>
            <item id="{id-8}" parentID="{id-2}" restricted="1">
            <res protocolInfo="http-get:*:video/x-matroska:DLNA.ORG_PN=MATROSKA;DLNA.ORG_OP=01;DLNA.ORG_CI=0;DLNA.ORG_FLAGS=21F00000000000000000000000000000" size="21">http://127.0.0.1:26851/fileserver/file/{id-8}</res>
            <upnp:class>object.item.videoItem</upnp:class>
            <dc:title>Echo</dc:title>
            <dc:date>{date-5}</dc:date>
            <res protocolInfo="http-get:*:image/jpeg:DLNA.ORG_PN=JPEG_TN;DLNA.ORG_OP=00;DLNA.ORG_CI=1;DLNA.ORG_FLAGS=20F00000000000000000000000000000">http://127.0.0.1:26851/icon/fileMovie.jpg</res>
            <upnp:albumArtURI>http://127.0.0.1:26851/icon/fileMovie.jpg</upnp:albumArtURI>
            <upnp:icon>http://127.0.0.1:26851/icon/fileMovie.jpg</upnp:icon>
            </item>
            </DIDL-Lite>
            file 1/1
            <DIDL-Lite xmlns:dc="http://purl.org/dc/elements/1.1/" xmlns:dlna="urn:schemas-dlna-org:metadata-1-0/" xmlns:upnp="urn:schemas-upnp-org:metadata-1-0/upnp/" xmlns:sec="http://www.sec.co.kr/" xmlns="urn:schemas-upnp-org:metadata-1-0/DIDL-Lite/">
            <item id="{id-1}" parentID="{id-2}" restricted="1">
            <res protocolInfo="http-get:*:video/x-matroska:DLNA.ORG_PN=MATROSKA;DLNA.ORG_OP=01;DLNA.ORG_CI=0;DLNA.ORG_FLAGS=21F00000000000000000000000000000" size="16" duration="1:35:00.000" resolution="1920x1080" bitrate="1000000" nrAudioChannels="6" sampleFrequency="48000">http://127.0.0.1:26851/fileserver/file/{id-1}</res>
            <res protocolInfo="http-get:*:text/srt:*">http://127.0.0.1:26851/fileserver/subtitle/{id-3}.srt</res>
            <upnp:class>object.item.videoItem</upnp:class>
            <dc:title>Alpha</dc:title>
            <dc:date>{date-1}</dc:date>
            <upnp:videoCodec>h264</upnp:videoCodec>
            <upnp:audioCodec>ac3</upnp:audioCodec>
            <res protocolInfo="http-get:*:image/jpeg:DLNA.ORG_PN=JPEG_TN;DLNA.ORG_OP=00;DLNA.ORG_CI=1;DLNA.ORG_FLAGS=20F00000000000000000000000000000">http://127.0.0.1:26851/fileserver/thumbnail/{id-4}</res>
            <upnp:albumArtURI>http://127.0.0.1:26851/fileserver/thumbnail/{id-4}</upnp:albumArtURI>
            <upnp:icon>http://127.0.0.1:26851/fileserver/thumbnail/{id-4}</upnp:icon>
            <sec:CaptionInfoEx sec:type="srt">http://127.0.0.1:26851/fileserver/subtitle/{id-3}.srt</sec:CaptionInfoEx>
            </item>
            </DIDL-Lite>
            root 6/6
            <DIDL-Lite xmlns:dc="http://purl.org/dc/elements/1.1/" xmlns:dlna="urn:schemas-dlna-org:metadata-1-0/" xmlns:upnp="urn:schemas-upnp-org:metadata-1-0/upnp/" xmlns:sec="http://www.sec.co.kr/" xmlns="urn:schemas-upnp-org:metadata-1-0/DIDL-Lite/">
            <container id="{id-2}" parentID="0" restricted="1" searchable="1">
            <upnp:class>object.container</upnp:class>
            <dc:title>{folder}</dc:title>
            <upnp:albumArtURI>http://127.0.0.1:26851/icon/folder.jpg</upnp:albumArtURI>
            <upnp:icon>http://127.0.0.1:26851/icon/folder.jpg</upnp:icon>
            </container>
            <item id="{id-8}" parentID="0" restricted="1">
            <res protocolInfo="http-get:*:video/x-matroska:DLNA.ORG_PN=MATROSKA;DLNA.ORG_OP=01;DLNA.ORG_CI=0;DLNA.ORG_FLAGS=21F00000000000000000000000000000" size="21">http://127.0.0.1:26851/fileserver/file/{id-8}</res>
            <upnp:class>object.item.videoItem</upnp:class>
            <dc:title>Echo</dc:title>
            <dc:date>{date-5}</dc:date>
            <res protocolInfo="http-get:*:image/jpeg:DLNA.ORG_PN=JPEG_TN;DLNA.ORG_OP=00;DLNA.ORG_CI=1;DLNA.ORG_FLAGS=20F00000000000000000000000000000">http://127.0.0.1:26851/icon/fileMovie.jpg</res>
            <upnp:albumArtURI>http://127.0.0.1:26851/icon/fileMovie.jpg</upnp:albumArtURI>
            <upnp:icon>http://127.0.0.1:26851/icon/fileMovie.jpg</upnp:icon>
            </item>
            <item id="{id-7}" parentID="0" restricted="1">
            <res protocolInfo="http-get:*:image/jpeg:DLNA.ORG_PN=JPEG;DLNA.ORG_OP=01;DLNA.ORG_CI=0;DLNA.ORG_FLAGS=20F00000000000000000000000000000" size="20">http://127.0.0.1:26851/fileserver/file/{id-7}</res>
            <upnp:class>object.item.imageItem</upnp:class>
            <dc:title>Delta</dc:title>
            <dc:date>{date-4}</dc:date>
            <res protocolInfo="http-get:*:image/jpeg:DLNA.ORG_PN=JPEG;DLNA.ORG_OP=00;DLNA.ORG_CI=1;DLNA.ORG_FLAGS=20F00000000000000000000000000000">http://127.0.0.1:26851/fileserver/file/{id-7}</res>
            <upnp:albumArtURI>http://127.0.0.1:26851/fileserver/file/{id-7}</upnp:albumArtURI>
            <upnp:icon>http://127.0.0.1:26851/fileserver/file/{id-7}</upnp:icon>
            </item>
            <item id="{id-6}" parentID="0" restricted="1">
            <res protocolInfo="http-get:*:audio/mpeg:DLNA.ORG_PN=MPEG;DLNA.ORG_OP=01;DLNA.ORG_CI=0;DLNA.ORG_FLAGS=21F00000000000000000000000000000" size="19" duration="0:03:05.000" nrAudioChannels="2" sampleFrequency="44100">http://127.0.0.1:26851/fileserver/file/{id-6}</res>
            <upnp:class>object.item.audioItem</upnp:class>
            <dc:title>Charlie</dc:title>
            <dc:date>{date-3}</dc:date>
            <upnp:audioCodec>mp3</upnp:audioCodec>
            <res protocolInfo="http-get:*:image/jpeg:DLNA.ORG_PN=JPEG_TN;DLNA.ORG_OP=00;DLNA.ORG_CI=1;DLNA.ORG_FLAGS=20F00000000000000000000000000000">http://127.0.0.1:26851/icon/fileAudio.jpg</res>
            <upnp:albumArtURI>http://127.0.0.1:26851/icon/fileAudio.jpg</upnp:albumArtURI>
            <upnp:icon>http://127.0.0.1:26851/icon/fileAudio.jpg</upnp:icon>
            </item>
            <item id="{id-5}" parentID="0" restricted="1">
            <res protocolInfo="http-get:*:video/x-matroska:DLNA.ORG_PN=MATROSKA;DLNA.ORG_OP=01;DLNA.ORG_CI=0;DLNA.ORG_FLAGS=21F00000000000000000000000000000" size="18" duration="1:02:05.500">http://127.0.0.1:26851/fileserver/file/{id-5}</res>
            <upnp:class>object.item.videoItem</upnp:class>
            <dc:title>Bravo &amp; Co's</dc:title>
            <dc:date>{date-2}</dc:date>
            <upnp:videoCodec>hevc</upnp:videoCodec>
            <upnp:audioCodec>opus</upnp:audioCodec>
            <res protocolInfo="http-get:*:image/jpeg:DLNA.ORG_PN=JPEG_TN;DLNA.ORG_OP=00;DLNA.ORG_CI=1;DLNA.ORG_FLAGS=20F00000000000000000000000000000">http://127.0.0.1:26851/icon/fileMovie.jpg</res>
            <upnp:albumArtURI>http://127.0.0.1:26851/icon/fileMovie.jpg</upnp:albumArtURI>
            <upnp:icon>http://127.0.0.1:26851/icon/fileMovie.jpg</upnp:icon>
            </item>
            <item id="{id-1}" parentID="0" restricted="1">
            <res protocolInfo="http-get:*:video/x-matroska:DLNA.ORG_PN=MATROSKA;DLNA.ORG_OP=01;DLNA.ORG_CI=0;DLNA.ORG_FLAGS=21F00000000000000000000000000000" size="16" duration="1:35:00.000" resolution="1920x1080" bitrate="1000000" nrAudioChannels="6" sampleFrequency="48000">http://127.0.0.1:26851/fileserver/file/{id-1}</res>
            <res protocolInfo="http-get:*:text/srt:*">http://127.0.0.1:26851/fileserver/subtitle/{id-3}.srt</res>
            <upnp:class>object.item.videoItem</upnp:class>
            <dc:title>Alpha</dc:title>
            <dc:date>{date-1}</dc:date>
            <upnp:videoCodec>h264</upnp:videoCodec>
            <upnp:audioCodec>ac3</upnp:audioCodec>
            <res protocolInfo="http-get:*:image/jpeg:DLNA.ORG_PN=JPEG_TN;DLNA.ORG_OP=00;DLNA.ORG_CI=1;DLNA.ORG_FLAGS=20F00000000000000000000000000000">http://127.0.0.1:26851/fileserver/thumbnail/{id-4}</res>
            <upnp:albumArtURI>http://127.0.0.1:26851/fileserver/thumbnail/{id-4}</upnp:albumArtURI>
            <upnp:icon>http://127.0.0.1:26851/fileserver/thumbnail/{id-4}</upnp:icon>
            <sec:CaptionInfoEx sec:type="srt">http://127.0.0.1:26851/fileserver/subtitle/{id-3}.srt</sec:CaptionInfoEx>
            </item>
            </DIDL-Lite>
            """;

        private const string RecordedNarrowFilterDidl = """
            folder 4/4
            <DIDL-Lite xmlns:dc="http://purl.org/dc/elements/1.1/" xmlns:dlna="urn:schemas-dlna-org:metadata-1-0/" xmlns:upnp="urn:schemas-upnp-org:metadata-1-0/upnp/" xmlns:sec="http://www.sec.co.kr/" xmlns="urn:schemas-upnp-org:metadata-1-0/DIDL-Lite/">
            <container id="{id-1}" parentID="{id-2}" restricted="1" searchable="1">
            <upnp:class>object.container</upnp:class>
            <dc:title>Zulu</dc:title>
            <upnp:albumArtURI>http://127.0.0.1:26851/icon/folder.jpg</upnp:albumArtURI>
            </container>
            <item id="{id-3}" parentID="{id-2}" restricted="1">
            <res protocolInfo="http-get:*:video/x-matroska:DLNA.ORG_PN=MATROSKA;DLNA.ORG_OP=01;DLNA.ORG_CI=0;DLNA.ORG_FLAGS=21F00000000000000000000000000000" size="16">http://127.0.0.1:26851/fileserver/file/{id-3}</res>
            <res protocolInfo="http-get:*:text/srt:*">http://127.0.0.1:26851/fileserver/subtitle/{id-4}.srt</res>
            <upnp:class>object.item.videoItem</upnp:class>
            <dc:title>Alpha</dc:title>
            <res protocolInfo="http-get:*:image/jpeg:DLNA.ORG_PN=JPEG_TN;DLNA.ORG_OP=00;DLNA.ORG_CI=1;DLNA.ORG_FLAGS=20F00000000000000000000000000000">http://127.0.0.1:26851/fileserver/thumbnail/{id-5}</res>
            <upnp:albumArtURI>http://127.0.0.1:26851/fileserver/thumbnail/{id-5}</upnp:albumArtURI>
            </item>
            <item id="{id-6}" parentID="{id-2}" restricted="1">
            <res protocolInfo="http-get:*:image/jpeg:DLNA.ORG_PN=JPEG;DLNA.ORG_OP=01;DLNA.ORG_CI=0;DLNA.ORG_FLAGS=20F00000000000000000000000000000" size="18">http://127.0.0.1:26851/fileserver/file/{id-6}</res>
            <upnp:class>object.item.imageItem</upnp:class>
            <dc:title>Delta</dc:title>
            <res protocolInfo="http-get:*:image/jpeg:DLNA.ORG_PN=JPEG;DLNA.ORG_OP=00;DLNA.ORG_CI=1;DLNA.ORG_FLAGS=20F00000000000000000000000000000">http://127.0.0.1:26851/fileserver/file/{id-6}</res>
            <upnp:albumArtURI>http://127.0.0.1:26851/fileserver/file/{id-6}</upnp:albumArtURI>
            </item>
            <item id="{id-7}" parentID="{id-2}" restricted="1">
            <res protocolInfo="http-get:*:video/x-matroska:DLNA.ORG_PN=MATROSKA;DLNA.ORG_OP=01;DLNA.ORG_CI=0;DLNA.ORG_FLAGS=21F00000000000000000000000000000" size="19">http://127.0.0.1:26851/fileserver/file/{id-7}</res>
            <upnp:class>object.item.videoItem</upnp:class>
            <dc:title>Echo</dc:title>
            <res protocolInfo="http-get:*:image/jpeg:DLNA.ORG_PN=JPEG_TN;DLNA.ORG_OP=00;DLNA.ORG_CI=1;DLNA.ORG_FLAGS=20F00000000000000000000000000000">http://127.0.0.1:26851/icon/fileMovie.jpg</res>
            <upnp:albumArtURI>http://127.0.0.1:26851/icon/fileMovie.jpg</upnp:albumArtURI>
            </item>
            </DIDL-Lite>
            file 1/1
            <DIDL-Lite xmlns:dc="http://purl.org/dc/elements/1.1/" xmlns:dlna="urn:schemas-dlna-org:metadata-1-0/" xmlns:upnp="urn:schemas-upnp-org:metadata-1-0/upnp/" xmlns:sec="http://www.sec.co.kr/" xmlns="urn:schemas-upnp-org:metadata-1-0/DIDL-Lite/">
            <item id="{id-3}" parentID="{id-2}" restricted="1">
            <res protocolInfo="http-get:*:video/x-matroska:DLNA.ORG_PN=MATROSKA;DLNA.ORG_OP=01;DLNA.ORG_CI=0;DLNA.ORG_FLAGS=21F00000000000000000000000000000" size="16">http://127.0.0.1:26851/fileserver/file/{id-3}</res>
            <res protocolInfo="http-get:*:text/srt:*">http://127.0.0.1:26851/fileserver/subtitle/{id-4}.srt</res>
            <upnp:class>object.item.videoItem</upnp:class>
            <dc:title>Alpha</dc:title>
            <dc:date>{date-1}</dc:date>
            <res protocolInfo="http-get:*:image/jpeg:DLNA.ORG_PN=JPEG_TN;DLNA.ORG_OP=00;DLNA.ORG_CI=1;DLNA.ORG_FLAGS=20F00000000000000000000000000000">http://127.0.0.1:26851/fileserver/thumbnail/{id-5}</res>
            <upnp:albumArtURI>http://127.0.0.1:26851/fileserver/thumbnail/{id-5}</upnp:albumArtURI>
            <upnp:icon>http://127.0.0.1:26851/fileserver/thumbnail/{id-5}</upnp:icon>
            <sec:CaptionInfoEx sec:type="srt">http://127.0.0.1:26851/fileserver/subtitle/{id-4}.srt</sec:CaptionInfoEx>
            </item>
            </DIDL-Lite>
            root 5/5
            <DIDL-Lite xmlns:dc="http://purl.org/dc/elements/1.1/" xmlns:dlna="urn:schemas-dlna-org:metadata-1-0/" xmlns:upnp="urn:schemas-upnp-org:metadata-1-0/upnp/" xmlns:sec="http://www.sec.co.kr/" xmlns="urn:schemas-upnp-org:metadata-1-0/DIDL-Lite/">
            <container id="{id-2}" parentID="0" restricted="1" searchable="1">
            <upnp:class>object.container</upnp:class>
            <dc:title>{folder}</dc:title>
            <upnp:albumArtURI>http://127.0.0.1:26851/icon/folder.jpg</upnp:albumArtURI>
            </container>
            <item id="{id-8}" parentID="0" restricted="1">
            <res protocolInfo="http-get:*:video/x-matroska:DLNA.ORG_PN=MATROSKA;DLNA.ORG_OP=01;DLNA.ORG_CI=0;DLNA.ORG_FLAGS=21F00000000000000000000000000000" size="20">http://127.0.0.1:26851/fileserver/file/{id-8}</res>
            <upnp:class>object.item.videoItem</upnp:class>
            <dc:title>Inner</dc:title>
            <res protocolInfo="http-get:*:image/jpeg:DLNA.ORG_PN=JPEG_TN;DLNA.ORG_OP=00;DLNA.ORG_CI=1;DLNA.ORG_FLAGS=20F00000000000000000000000000000">http://127.0.0.1:26851/icon/fileMovie.jpg</res>
            <upnp:albumArtURI>http://127.0.0.1:26851/icon/fileMovie.jpg</upnp:albumArtURI>
            </item>
            <item id="{id-7}" parentID="0" restricted="1">
            <res protocolInfo="http-get:*:video/x-matroska:DLNA.ORG_PN=MATROSKA;DLNA.ORG_OP=01;DLNA.ORG_CI=0;DLNA.ORG_FLAGS=21F00000000000000000000000000000" size="19">http://127.0.0.1:26851/fileserver/file/{id-7}</res>
            <upnp:class>object.item.videoItem</upnp:class>
            <dc:title>Echo</dc:title>
            <res protocolInfo="http-get:*:image/jpeg:DLNA.ORG_PN=JPEG_TN;DLNA.ORG_OP=00;DLNA.ORG_CI=1;DLNA.ORG_FLAGS=20F00000000000000000000000000000">http://127.0.0.1:26851/icon/fileMovie.jpg</res>
            <upnp:albumArtURI>http://127.0.0.1:26851/icon/fileMovie.jpg</upnp:albumArtURI>
            </item>
            <item id="{id-6}" parentID="0" restricted="1">
            <res protocolInfo="http-get:*:image/jpeg:DLNA.ORG_PN=JPEG;DLNA.ORG_OP=01;DLNA.ORG_CI=0;DLNA.ORG_FLAGS=20F00000000000000000000000000000" size="18">http://127.0.0.1:26851/fileserver/file/{id-6}</res>
            <upnp:class>object.item.imageItem</upnp:class>
            <dc:title>Delta</dc:title>
            <res protocolInfo="http-get:*:image/jpeg:DLNA.ORG_PN=JPEG;DLNA.ORG_OP=00;DLNA.ORG_CI=1;DLNA.ORG_FLAGS=20F00000000000000000000000000000">http://127.0.0.1:26851/fileserver/file/{id-6}</res>
            <upnp:albumArtURI>http://127.0.0.1:26851/fileserver/file/{id-6}</upnp:albumArtURI>
            </item>
            <item id="{id-3}" parentID="0" restricted="1">
            <res protocolInfo="http-get:*:video/x-matroska:DLNA.ORG_PN=MATROSKA;DLNA.ORG_OP=01;DLNA.ORG_CI=0;DLNA.ORG_FLAGS=21F00000000000000000000000000000" size="16">http://127.0.0.1:26851/fileserver/file/{id-3}</res>
            <res protocolInfo="http-get:*:text/srt:*">http://127.0.0.1:26851/fileserver/subtitle/{id-4}.srt</res>
            <upnp:class>object.item.videoItem</upnp:class>
            <dc:title>Alpha</dc:title>
            <res protocolInfo="http-get:*:image/jpeg:DLNA.ORG_PN=JPEG_TN;DLNA.ORG_OP=00;DLNA.ORG_CI=1;DLNA.ORG_FLAGS=20F00000000000000000000000000000">http://127.0.0.1:26851/fileserver/thumbnail/{id-5}</res>
            <upnp:albumArtURI>http://127.0.0.1:26851/fileserver/thumbnail/{id-5}</upnp:albumArtURI>
            </item>
            </DIDL-Lite>
            """;

        private string _mediaRoot = null!;
        private string _databasePath = null!;
        private DlnaOptions _options = null!;
        private ServiceProvider _provider = null!;

        [SetUp]
        public async Task SetUp()
        {
            _mediaRoot = Directory.CreateTempSubdirectory("dlna-browse-").FullName;
            _databasePath = Path.Combine(Path.GetTempPath(), $"dlna-browse-{Guid.NewGuid():N}.sqlite");

            _options = new DlnaOptions();
            _options.Library.SourceFolders = [_mediaRoot];
            _options.Library.ExcludeFolders = [_options.Thumbnails.SubFolderName];
            _options.Library.MediaFileExtensions[".mkv"] = new MediaExtensionOptions { Mime = "VideoXMatroska" };
            _options.Library.SubtitleFileExtensions[".srt"] = DlnaMedia.Video;
            _options.Compatibility.SendSubtitles = true;

            var services = new ServiceCollection();
            _ = services.AddLogging();
            _ = services.AddSingleton(TimeProvider.System);
            _ = services.AddSingleton<ITemporaryFolderVisibility, TemporaryFolderVisibility>();
            _ = services.AddGuardedDlnaPersistence($"Data Source={_databasePath}");
            _ = services.AddDlnaMedia();
            _ = services.AddScoped<ILibraryIndexer, LibraryIndexer>();
            _ = services.AddSingleton<ILibraryChangeSignal, LibraryChangeSignal>();
            _ = services.AddSingleton<ISourceFolderChecker, SourceFolderChecker>();
            _ = services.AddSingleton<IServedFileCache, NoOpServedFileCache>();
            _ = services.AddSingleton<ILibraryIndexLock, LibraryIndexLock>();
            _ = services.AddSingleton<IDeletionBreakerOverride, DeletionBreakerOverride>();
            _ = services.AddSingleton<IOptionsMonitor<DlnaOptions>>(new StaticOptionsMonitor<DlnaOptions>(_options));

            _provider = services.BuildServiceProvider();

            using var scope = _provider.CreateScope();
            _ = await scope.ServiceProvider.GetRequiredService<IDatabaseInitializer>()
                .InitializeAsync(CancellationToken.None);
        }

        [TearDown]
        public async Task TearDown()
        {
            await _provider.DisposeAsync();
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

            Directory.Delete(_mediaRoot, recursive: true);

            foreach (var file in Directory.EnumerateFiles(
                Path.GetDirectoryName(_databasePath)!,
                Path.GetFileName(_databasePath) + "*"))
            {
                File.Delete(file);
            }
        }

        /// <summary>
        /// The subtitle types used to be read from the options once per mapped item.
        /// </summary>
        /// <remarks>
        /// While configuration is invalid every read of the options logs an error, so a page of films with
        /// subtitles logged one error per film.
        /// </remarks>
        [Test]
        public async Task Browse_APageOfFilmsWithSubtitles_ReadsTheOptionsAsOftenAsAPageOfOne()
        {
            // Arrange
            foreach (var name in new[] { "a", "b", "c" })
            {
                CreateFile($"{name}.mkv");
                CreateFile($"{name}.en.srt");
            }

            using var scope = _provider.CreateScope();
            _ = await scope.ServiceProvider.GetRequiredService<ILibraryIndexer>().IndexAsync(cancellationToken: CancellationToken.None);

            var directories = scope.ServiceProvider.GetRequiredService<IMediaDirectoryRepository>();
            var root = (await directories.GetSourceRootsAsync(cancellationToken: CancellationToken.None)).Single();
            var counting = new CountingOptionsMonitor(_options);
            var service = new ContentDirectoryService(
                directories,
                scope.ServiceProvider.GetRequiredService<IMediaFileRepository>(),
                scope.ServiceProvider.GetRequiredService<ISubtitleRepository>(),
                new HttpContextAccessor(),
                new UpnpDeviceRegistry(new NoAddressProvider(), "test", 26852),
                new MediaCacheBacklog(),
                counting,
                NullLoggerFactory.Instance);

            // Act
            var single = await service.Browse(
                ObjectID: root.PublicId.ToString(),
                BrowseFlag: "BrowseDirectChildren",
                Filter: "*",
                StartingIndex: 0,
                RequestedCount: 1,
                SortCriteria: string.Empty);
            var readsForOne = counting.Reads;

            counting.Reads = 0;

            var page = await service.Browse(
                ObjectID: root.PublicId.ToString(),
                BrowseFlag: "BrowseDirectChildren",
                Filter: "*",
                StartingIndex: 0,
                RequestedCount: 3,
                SortCriteria: string.Empty);
            var readsForThree = counting.Reads;

            // Assert
            single.Didl.Items.Should().ContainSingle("because the first page holds one film")
                .Which.CaptionInfo.Should().NotBeNull(
                    "because the film's linked subtitle is offered with it, so the per-item path really ran");
            page.Didl.Items.Should().HaveCount(3, "because the second page holds all three films");
            readsForThree.Should().Be(readsForOne,
                "because one page is one decision about which subtitle types are offered, not one read per film");
        }

        /// <summary>
        /// A television's root lists configured source folders only: one taken out of the settings is gone
        /// from it before any scan has run, and back as soon as it is configured again.
        /// </summary>
        [Test]
        public async Task Browse_TheRootAfterASourceFolderLeavesTheSettings_ListsItOnlyWhileConfigured()
        {
            // Arrange
            CreateFile("a.mkv");

            using var scope = _provider.CreateScope();
            _ = await scope.ServiceProvider.GetRequiredService<ILibraryIndexer>().IndexAsync(cancellationToken: CancellationToken.None);

            var service = new ContentDirectoryService(
                scope.ServiceProvider.GetRequiredService<IMediaDirectoryRepository>(),
                scope.ServiceProvider.GetRequiredService<IMediaFileRepository>(),
                scope.ServiceProvider.GetRequiredService<ISubtitleRepository>(),
                new HttpContextAccessor(),
                new UpnpDeviceRegistry(new NoAddressProvider(), "test", 26852),
                new MediaCacheBacklog(),
                new StaticOptionsMonitor<DlnaOptions>(_options),
                NullLoggerFactory.Instance);
            var sourceFolder = Path.GetFileName(_mediaRoot);

            // Act
            _options.Library.SourceFolders = [Path.Combine(_mediaRoot, "elsewhere")];
            var whileNotConfigured = await BrowseRootAsync(service);

            _options.Library.SourceFolders = [_mediaRoot];
            var configuredAgain = await BrowseRootAsync(service);

            // Assert
            whileNotConfigured.Didl.Containers.Should().BeEmpty(
                "because a folder the settings no longer name is not offered, scan or no scan");
            configuredAgain.Didl.Containers.Select(static container => container.Title).Should().Equal([sourceFolder],
                "because naming the folder again offers it again");
        }

        /// <summary>
        /// Narrowing a source folder in the settings lists the narrowed folder at the root with no scan asked for
        /// by anyone: the watch rebuilt for the new configuration schedules the pass that re-roots it.
        /// </summary>
        /// <remarks>
        /// Runs the watcher's real loop, which ticks every two seconds, over a fake watch that raises nothing. The
        /// pass runs once the change has been quiet for ten seconds; without it nothing re-roots the folder, so
        /// the root stays empty.
        /// </remarks>
        [Test]
        public async Task Browse_TheRootAfterASourceFolderIsNarrowed_ListsTheNarrowedFolderWithoutAManualScan()
        {
            // Arrange
            var films = Path.Combine(_mediaRoot, "Films");
            _ = Directory.CreateDirectory(films);
            CreateFile(Path.Combine("Films", "a.mkv"));

            using (var scope = _provider.CreateScope())
            {
                _ = await scope.ServiceProvider.GetRequiredService<ILibraryIndexer>()
                    .IndexAsync(cancellationToken: CancellationToken.None);
            }

            // Recorded so a failed pass - the untagged-command guard throwing inside it, say - ends the wait as an
            // Error the assertion names, instead of a timeout over an empty root.
            using var logs = new RecordingLoggerProvider();
            using var loggerFactory = LoggerFactory.Create(builder => builder.AddProvider(logs).SetMinimumLevel(LogLevel.Trace));

            var watch = new SilentWatch();
            var readySignal = new DatabaseReadySignal();
            readySignal.MarkReady();

            using var watcher = new FileWatcherHostedService(
                watch,
                _provider.GetRequiredService<IServiceScopeFactory>(),
                new StaticOptionsMonitor<DlnaOptions>(_options),
                TimeProvider.System,
                readySignal,
                new ServerOwnedFiles(
                    configurationPath: Path.Combine(_mediaRoot, "config.json"),
                    databaseConnectionString: $"Data Source={_databasePath}"),
                _provider.GetRequiredService<ISourceFolderChecker>(),
                loggerFactory.CreateLogger<FileWatcherHostedService>());

            await watcher.StartAsync(cancellationToken: CancellationToken.None);
            await watch.Started.WaitAsync(TimeSpan.FromSeconds(10));

            // Act
            _options.Library.SourceFolders = [films];
            var titles = await WaitForRootTitlesAsync(expected: "Films", logs: logs, timeout: TimeSpan.FromSeconds(40));
            await watcher.StopAsync(cancellationToken: CancellationToken.None);

            // Assert
            logs.Entries
                .Where(static entry => entry.Level >= LogLevel.Error)
                .Select(static entry => $"{entry.Message} {entry.Exception}")
                .Should().BeEmpty("because the pass the settings change schedules has to complete");
            titles.Should().Equal(["Films"],
                "because the settings change alone has to re-root the narrowed folder, or a television lists nothing");
        }

        /// <summary>
        /// What a television is sent for a folder, for one file in it and for the root is the recorded DIDL-Lite,
        /// byte for byte once identifiers, dates and the temporary folder's name are masked.
        /// </summary>
        /// <remarks>
        /// <see cref="RecordedDidl"/> was written by this test at <c>c2c9d38</c>, while Browse still read the
        /// full <c>MediaFileDto</c>, so it pins the wire output from before Browse read its own record (ADR 0043).
        /// No two files tie on a sort key. Regenerate it only for a deliberate wire change, and say so in the
        /// change; the golden files beside these tests are the reference server's captures and are not this.
        /// </remarks>
        [Test]
        public async Task Browse_AFolderAFileAndTheRoot_SendTheRecordedDidl()
        {
            // Arrange
            _options.Library.MediaFileExtensions[".mp3"] = new MediaExtensionOptions { Mime = "AudioMpeg" };
            _options.Library.MediaFileExtensions[".jpg"] = new MediaExtensionOptions { Mime = "ImageJpeg" };
            _options.Library.RecentlyAddedCount = 10;
            string[] names = ["Alpha.mkv", "Alpha.en.srt", "Bravo & Co's.mkv", "Charlie.mp3", "Delta.jpg", "Echo.mkv"];

            for (var index = 0; index < names.Length; index++)
            {
                var path = Path.Combine(_mediaRoot, names[index]);
                var date = new DateTime(2026, 1, 1 + index, 10, 0, 0, DateTimeKind.Utc);

                File.WriteAllBytes(path, new byte[16 + index]);
                File.SetCreationTimeUtc(path, date);
                File.SetLastWriteTimeUtc(path, date);
            }

            using var scope = _provider.CreateScope();
            _ = await scope.ServiceProvider.GetRequiredService<ILibraryIndexer>().IndexAsync(cancellationToken: CancellationToken.None);

            var files = scope.ServiceProvider.GetRequiredService<IMediaFileRepository>();
            var root = (await scope.ServiceProvider.GetRequiredService<IMediaDirectoryRepository>()
                .GetSourceRootsAsync(cancellationToken: CancellationToken.None)).Single();
            var alpha = (await files.GetByPathAsync(
                fullPath: Path.Combine(_mediaRoot, "Alpha.mkv"),
                cancellationToken: CancellationToken.None))!;
            var bravo = (await files.GetByPathAsync(
                fullPath: Path.Combine(_mediaRoot, "Bravo & Co's.mkv"),
                cancellationToken: CancellationToken.None))!;
            var charlie = (await files.GetByPathAsync(
                fullPath: Path.Combine(_mediaRoot, "Charlie.mp3"),
                cancellationToken: CancellationToken.None))!;

            await files.SaveMetadataAsync(
                publicId: alpha.PublicId,
                metadata: new MediaMetadataResult(
                    [
                        new AudioStreamDto
                        {
                            StreamIndex = 1,
                            Codec = "aac",
                            Channels = 2,
                            SampleRate = 44_100,
                            Duration = TimeSpan.FromMinutes(90),
                        },
                        new AudioStreamDto
                        {
                            StreamIndex = 2,
                            Codec = "ac3",
                            Channels = 6,
                            SampleRate = 48_000,
                            IsDefault = true,
                            Duration = TimeSpan.FromMinutes(95),
                        },
                    ],
                    new VideoStreamDto { Width = 1920, Height = 1080, Bitrate = 8_000_000, Codec = "h264" },
                    [new SubtitleStreamDto { StreamIndex = 3, Language = "ces" }]),
                extractedFromContentStamp: alpha.ContentStamp,
                cancellationToken: CancellationToken.None);
            await files.SaveThumbnailAsync(
                publicId: alpha.PublicId,
                thumbnail: new GeneratedThumbnail(
                    "/x/Alpha.mkv.jpg",
                    DlnaMime.ImageJpeg,
                    Width: 160,
                    Height: 90,
                    SizeInBytes: 1234,
                    Content: [1, 2, 3],
                    WasAdopted: false),
                extractedFromContentStamp: alpha.ContentStamp,
                cancellationToken: CancellationToken.None);
            await files.SaveMetadataAsync(
                publicId: bravo.PublicId,
                metadata: new MediaMetadataResult(
                    [new AudioStreamDto { StreamIndex = 0, Codec = "opus", Channels = 0, SampleRate = 0 }],
                    new VideoStreamDto { Duration = TimeSpan.FromSeconds(3725.5), Width = 1280, Codec = "hevc" },
                    []),
                extractedFromContentStamp: bravo.ContentStamp,
                cancellationToken: CancellationToken.None);
            await files.SaveMetadataAsync(
                publicId: charlie.PublicId,
                metadata: new MediaMetadataResult(
                    [
                        new AudioStreamDto
                        {
                            StreamIndex = 0,
                            Codec = "mp3",
                            Channels = 2,
                            SampleRate = 44_100,
                            Duration = TimeSpan.FromSeconds(185),
                        },
                    ],
                    null,
                    []),
                extractedFromContentStamp: charlie.ContentStamp,
                cancellationToken: CancellationToken.None);

            var service = CreateService(scope);

            // Act
            var folder = await service.Browse(
                ObjectID: root.PublicId.ToString(),
                BrowseFlag: "BrowseDirectChildren",
                Filter: "*",
                StartingIndex: 0,
                RequestedCount: 0,
                SortCriteria: string.Empty);
            var file = await service.Browse(
                ObjectID: alpha.PublicId.ToString(),
                BrowseFlag: "BrowseMetadata",
                Filter: "*",
                StartingIndex: 0,
                RequestedCount: 0,
                SortCriteria: string.Empty);
            var top = await BrowseRootAsync(service);

            // Assert
            var actual = MaskVolatile(
                $"folder {folder.NumberReturned}/{folder.TotalMatches}\n{folder.Result}\n"
                + $"file {file.NumberReturned}/{file.TotalMatches}\n{file.Result}\n"
                + $"root {top.NumberReturned}/{top.TotalMatches}\n{top.Result}");

            actual.Should().Be(RecordedDidl,
                "because Browse must send a television exactly what it sent before it read a record of its own");
        }

        /// <summary>
        /// A full page of 32 films with four subtitles each, and the short page after it, are the recorded
        /// DIDL-Lite byte for byte once identifiers, dates and the temporary folder's name are masked.
        /// </summary>
        /// <remarks>
        /// <c>WireCaptures/Didl/browse-32-films-4-subtitles.txt</c> was written by this test at <c>6c71193</c>, before the
        /// mapper, the protocolInfo strings and the page counts were reworked (perf batch B3). Every fourth film has
        /// metadata and every third a preview; one subtitle of each film has an upper-case extension.
        /// </remarks>
        [Test]
        public async Task Browse_APageOf32FilmsWithFourSubtitlesEach_SendsTheRecordedDidl()
        {
            // Arrange
            _options.Library.SubtitleFileExtensions[".vtt"] = DlnaMedia.Video;

            for (var index = 1; index <= 32; index++)
            {
                var date = new DateTime(2026, 1, 1, 10, 0, 0, DateTimeKind.Utc).AddHours(index);
                string[] names =
                [
                    $"Film {index:D2}.mkv",
                    $"Film {index:D2}.en.srt",
                    $"Film {index:D2}.cs.srt",
                    $"Film {index:D2}.de.SRT",
                    $"Film {index:D2}.fr.vtt",
                ];

                foreach (var name in names)
                {
                    var path = Path.Combine(_mediaRoot, name);

                    File.WriteAllBytes(path, new byte[16 + index]);
                    File.SetCreationTimeUtc(path, date);
                    File.SetLastWriteTimeUtc(path, date);
                }
            }

            using var scope = _provider.CreateScope();
            _ = await scope.ServiceProvider.GetRequiredService<ILibraryIndexer>().IndexAsync(cancellationToken: CancellationToken.None);

            var files = scope.ServiceProvider.GetRequiredService<IMediaFileRepository>();
            var root = (await scope.ServiceProvider.GetRequiredService<IMediaDirectoryRepository>()
                .GetSourceRootsAsync(cancellationToken: CancellationToken.None)).Single();

            for (var index = 1; index <= 32; index++)
            {
                var film = (await files.GetByPathAsync(
                    fullPath: Path.Combine(_mediaRoot, $"Film {index:D2}.mkv"),
                    cancellationToken: CancellationToken.None))!;

                if (index % 4 == 0)
                {
                    await files.SaveMetadataAsync(
                        publicId: film.PublicId,
                        metadata: new MediaMetadataResult(
                            [
                                new AudioStreamDto
                                {
                                    StreamIndex = 1,
                                    Codec = "ac3",
                                    Channels = 6,
                                    SampleRate = 48_000,
                                    IsDefault = true,
                                    Duration = TimeSpan.FromMinutes(90 + index),
                                },
                            ],
                            new VideoStreamDto { Width = 1920, Height = 1080, Bitrate = 8_000_000, Codec = "h264" },
                            []),
                        extractedFromContentStamp: film.ContentStamp,
                        cancellationToken: CancellationToken.None);
                }

                if (index % 3 == 0)
                {
                    await files.SaveThumbnailAsync(
                        publicId: film.PublicId,
                        thumbnail: new GeneratedThumbnail(
                            $"/x/Film {index:D2}.mkv.jpg",
                            DlnaMime.ImageJpeg,
                            Width: 160,
                            Height: 90,
                            SizeInBytes: 1234,
                            Content: [1, 2, 3],
                            WasAdopted: false),
                        extractedFromContentStamp: film.ContentStamp,
                        cancellationToken: CancellationToken.None);
                }
            }

            var service = CreateService(scope);

            // Act
            var page = await service.Browse(
                ObjectID: root.PublicId.ToString(),
                BrowseFlag: "BrowseDirectChildren",
                Filter: "*",
                StartingIndex: 0,
                RequestedCount: 32,
                SortCriteria: "+dc:title");
            var tail = await service.Browse(
                ObjectID: root.PublicId.ToString(),
                BrowseFlag: "BrowseDirectChildren",
                Filter: "*",
                StartingIndex: 20,
                RequestedCount: 32,
                SortCriteria: "+dc:title");

            // Assert
            var actual = MaskVolatile(
                $"page {page.NumberReturned}/{page.TotalMatches}\n{page.Result}\n"
                + $"tail {tail.NumberReturned}/{tail.TotalMatches}\n{tail.Result}");

            actual.Should().Be(ReadRecordedWire("browse-32-films-4-subtitles.txt"),
                "because a full page of subtitled films must reach a television exactly as it did before the rework");
        }

        /// <summary>
        /// A narrow, LG-like <c>Filter</c> drops the date, the icon and the caption and keeps the album art, in a
        /// folder listing and at the root; <c>BrowseMetadata</c> ignores the filter. All as recorded.
        /// </summary>
        /// <remarks>
        /// <see cref="RecordedNarrowFilterDidl"/> was written by this test at <c>6c71193</c>, before the mapper
        /// stopped building the properties a filter drops (perf batch B3, M-63).
        /// </remarks>
        [Test]
        public async Task Browse_WithANarrowFilter_SendsTheRecordedDidl()
        {
            // Arrange
            _options.Library.MediaFileExtensions[".jpg"] = new MediaExtensionOptions { Mime = "ImageJpeg" };
            _options.Library.RecentlyAddedCount = 10;
            _ = Directory.CreateDirectory(Path.Combine(_mediaRoot, "Zulu"));
            string[] names = ["Alpha.mkv", "Alpha.en.srt", "Delta.jpg", "Echo.mkv", Path.Combine("Zulu", "Inner.mkv")];

            for (var index = 0; index < names.Length; index++)
            {
                var path = Path.Combine(_mediaRoot, names[index]);
                var date = new DateTime(2026, 1, 1 + index, 10, 0, 0, DateTimeKind.Utc);

                File.WriteAllBytes(path, new byte[16 + index]);
                File.SetCreationTimeUtc(path, date);
                File.SetLastWriteTimeUtc(path, date);
            }

            using var scope = _provider.CreateScope();
            _ = await scope.ServiceProvider.GetRequiredService<ILibraryIndexer>().IndexAsync(cancellationToken: CancellationToken.None);

            var files = scope.ServiceProvider.GetRequiredService<IMediaFileRepository>();
            var root = (await scope.ServiceProvider.GetRequiredService<IMediaDirectoryRepository>()
                .GetSourceRootsAsync(cancellationToken: CancellationToken.None)).Single();
            var alpha = (await files.GetByPathAsync(
                fullPath: Path.Combine(_mediaRoot, "Alpha.mkv"),
                cancellationToken: CancellationToken.None))!;

            await files.SaveThumbnailAsync(
                publicId: alpha.PublicId,
                thumbnail: new GeneratedThumbnail(
                    "/x/Alpha.mkv.jpg",
                    DlnaMime.ImageJpeg,
                    Width: 160,
                    Height: 90,
                    SizeInBytes: 1234,
                    Content: [1, 2, 3],
                    WasAdopted: false),
                extractedFromContentStamp: alpha.ContentStamp,
                cancellationToken: CancellationToken.None);

            var service = CreateService(scope);
            const string filter = "dc:title,upnp:class,res,res@duration,res@size,res@resolution,res@bitrate,"
                + "res@nrAudioChannels,res@sampleFrequency,upnp:album,upnp:artist,dc:creator,upnp:genre,upnp:albumArtURI";

            // Act
            var folder = await service.Browse(
                ObjectID: root.PublicId.ToString(),
                BrowseFlag: "BrowseDirectChildren",
                Filter: filter,
                StartingIndex: 0,
                RequestedCount: 0,
                SortCriteria: string.Empty);
            var file = await service.Browse(
                ObjectID: alpha.PublicId.ToString(),
                BrowseFlag: "BrowseMetadata",
                Filter: filter,
                StartingIndex: 0,
                RequestedCount: 0,
                SortCriteria: string.Empty);
            var top = await service.Browse(
                ObjectID: "0",
                BrowseFlag: "BrowseDirectChildren",
                Filter: filter,
                StartingIndex: 0,
                RequestedCount: 0,
                SortCriteria: string.Empty);

            // Assert
            var actual = MaskVolatile(
                $"folder {folder.NumberReturned}/{folder.TotalMatches}\n{folder.Result}\n"
                + $"file {file.NumberReturned}/{file.TotalMatches}\n{file.Result}\n"
                + $"root {top.NumberReturned}/{top.TotalMatches}\n{top.Result}");

            actual.Should().Be(RecordedNarrowFilterDidl,
                "because what a narrow filter leaves out, and what it keeps, must not change on the wire");
        }

        /// <summary>
        /// A folder page reports the folder's real size whether its counts were told by a short page or run,
        /// and runs a count only where the page cannot tell it.
        /// </summary>
        /// <remarks>
        /// Containers come first, so the window can stop in the containers, cross into the files, or start past
        /// both. Each case states the counts it has to run; a derived count that is wrong shows as the total.
        /// </remarks>
        [TestCase(3, 5, 0, 0, 8, false, false, TestName = "Browse_AFolder_EverythingOnOnePage_RunsNoCount")]
        [TestCase(3, 5, 0, 8, 8, false, true, TestName = "Browse_AFolder_AnExactFit_RunsTheFileCount")]
        [TestCase(3, 5, 6, 32, 2, true, false, TestName = "Browse_AFolder_TheLastPage_RunsTheContainerCount")]
        [TestCase(3, 5, 10, 4, 0, true, true, TestName = "Browse_AFolder_StartingPastTheEnd_RunsBothCounts")]
        [TestCase(3, 5, 2, 3, 3, false, true, TestName = "Browse_AFolder_APageAcrossTheBoundary_DerivesTheContainers")]
        [TestCase(3, 5, 0, 2, 2, true, true, TestName = "Browse_AFolder_APageOfContainersOnly_RunsBothCounts")]
        [TestCase(0, 5, 0, 10, 5, false, false, TestName = "Browse_AFolder_WithFilesOnly_RunsNoCount")]
        [TestCase(3, 0, 0, 10, 3, false, false, TestName = "Browse_AFolder_WithFoldersOnly_RunsNoCount")]
        public async Task Browse_AFolderPage_ReportsTheFolderSizeAndRunsOnlyTheCountsItCannotTell(
            int containerCount,
            int fileCount,
            int startingIndex,
            int requestedCount,
            int expectedReturned,
            bool isContainerCountRun,
            bool isFileCountRun)
        {
            // Arrange
            for (var index = 0; index < containerCount; index++)
            {
                _ = Directory.CreateDirectory(Path.Combine(_mediaRoot, $"Sub {index}"));
                CreateFile(Path.Combine($"Sub {index}", "inner.mkv"));
            }

            for (var index = 0; index < fileCount; index++)
            {
                CreateFile($"f {index}.mkv");
            }

            using var scope = _provider.CreateScope();
            _ = await scope.ServiceProvider.GetRequiredService<ILibraryIndexer>().IndexAsync(cancellationToken: CancellationToken.None);

            var root = (await scope.ServiceProvider.GetRequiredService<IMediaDirectoryRepository>()
                .GetSourceRootsAsync(cancellationToken: CancellationToken.None)).Single();
            using var logs = new RecordingLoggerProvider();
            using var loggerFactory = LoggerFactory.Create(builder => builder.AddProvider(logs).SetMinimumLevel(LogLevel.Trace));
            var service = new ContentDirectoryService(
                scope.ServiceProvider.GetRequiredService<IMediaDirectoryRepository>(),
                scope.ServiceProvider.GetRequiredService<IMediaFileRepository>(),
                scope.ServiceProvider.GetRequiredService<ISubtitleRepository>(),
                new HttpContextAccessor(),
                new UpnpDeviceRegistry(new NoAddressProvider(), "test", 26852),
                new MediaCacheBacklog(),
                new StaticOptionsMonitor<DlnaOptions>(_options),
                loggerFactory);

            // Act
            var page = await service.Browse(
                ObjectID: root.PublicId.ToString(),
                BrowseFlag: "BrowseDirectChildren",
                Filter: "*",
                StartingIndex: startingIndex,
                RequestedCount: requestedCount,
                SortCriteria: string.Empty);

            // Assert
            page.NumberReturned.Should().Be((uint)expectedReturned,
                "because the window holds what is left of the containers and then of the files");
            page.TotalMatches.Should().Be((uint)(containerCount + fileCount),
                "because TotalMatches is the folder's size whether the counts were told or run");
            logs.Entries.Select(static entry => entry.Message).Should().Contain(
                $"Browse of folder {root.PublicId} counted {containerCount} containers (count statement run: "
                + $"{isContainerCountRun}) and {fileCount} files (count statement run: {isFileCountRun})",
                "because a count is run only where the page that was read cannot tell it");
        }

        /// <summary>
        /// The mapper is static, so the service hands it a logger; its lines are filed under the mapper's own
        /// category, where an operator raising that one category to Debug finds them.
        /// </summary>
        [Test]
        public async Task Browse_AFileWhoseProtocolInfoIsNotCached_LogsItUnderTheMappersCategory()
        {
            // Arrange
            _options.Library.MediaFileExtensions[".mkv"] = new MediaExtensionOptions
            {
                Mime = "VideoXMatroska",
                ProfileName = $"OPERATOR_{Guid.NewGuid():N}",
            };
            CreateFile("a.mkv");

            // The cache for profiles outside the catalogue is process-wide; filling it leaves every later one uncached.
            var isFull = false;

            for (var index = 0; index <= DlnaProtocolInfo.MaxUncataloguedResources && !isFull; index++)
            {
                _ = DlnaProtocolInfo.GetResource(
                    mime: DlnaMime.VideoXMatroska,
                    dlnaProfileName: $"FILL_{Guid.NewGuid():N}",
                    fileExtension: ".mkv",
                    wasCached: out var wasCached);
                isFull = !wasCached;
            }

            using var scope = _provider.CreateScope();
            _ = await scope.ServiceProvider.GetRequiredService<ILibraryIndexer>().IndexAsync(cancellationToken: CancellationToken.None);
            var root = (await scope.ServiceProvider.GetRequiredService<IMediaDirectoryRepository>()
                .GetSourceRootsAsync(cancellationToken: CancellationToken.None)).Single();
            using var logs = new RecordingLoggerProvider();
            using var loggerFactory = LoggerFactory.Create(builder => builder.AddProvider(logs).SetMinimumLevel(LogLevel.Trace));
            var service = new ContentDirectoryService(
                scope.ServiceProvider.GetRequiredService<IMediaDirectoryRepository>(),
                scope.ServiceProvider.GetRequiredService<IMediaFileRepository>(),
                scope.ServiceProvider.GetRequiredService<ISubtitleRepository>(),
                new HttpContextAccessor(),
                new UpnpDeviceRegistry(new NoAddressProvider(), "test", 26852),
                new MediaCacheBacklog(),
                new StaticOptionsMonitor<DlnaOptions>(_options),
                loggerFactory);

            // Act
            using var page = await service.Browse(
                ObjectID: root.PublicId.ToString(),
                BrowseFlag: "BrowseDirectChildren",
                Filter: "*",
                StartingIndex: 0,
                RequestedCount: 0,
                SortCriteria: string.Empty);

            // Assert
            isFull.Should().BeTrue("because one more distinct profile than the cache holds cannot all be kept");
            logs.Entries.Should().Contain(
                static entry => entry.Category == "DlnaServer.Host.Upnp.Control.DidlMapper" && entry.EventId.Id == 1,
                "because the mapper's protocolInfo line belongs to the mapper, not to the service that called it");
        }

        private static string ReadRecordedWire(string name)
        {
            // Read with its line endings normalised: a Windows checkout turns a text file's LF into CRLF.
            return File.ReadAllText(Path.Combine(TestContext.CurrentContext.TestDirectory, "WireCaptures", "Didl", name))
                .ReplaceLineEndings("\n")
                .TrimEnd('\n');
        }

        private async Task<List<string>> WaitForRootTitlesAsync(
            string expected,
            RecordingLoggerProvider logs,
            TimeSpan timeout)
        {
            var deadline = DateTime.UtcNow + timeout;
            List<string> titles;

            do
            {
                await Task.Delay(TimeSpan.FromMilliseconds(250));

                using var scope = _provider.CreateScope();
                var response = await BrowseRootAsync(CreateService(scope));
                titles = [.. response.Didl.Containers.Select(static container => container.Title)];
            }
            while (!titles.Contains(expected, StringComparer.Ordinal)
                && !logs.Entries.Any(static entry => entry.Level >= LogLevel.Error)
                && DateTime.UtcNow < deadline);

            return titles;
        }

        private ContentDirectoryService CreateService(IServiceScope scope)
        {
            return new ContentDirectoryService(
                scope.ServiceProvider.GetRequiredService<IMediaDirectoryRepository>(),
                scope.ServiceProvider.GetRequiredService<IMediaFileRepository>(),
                scope.ServiceProvider.GetRequiredService<ISubtitleRepository>(),
                new HttpContextAccessor(),
                new UpnpDeviceRegistry(new NoAddressProvider(), "test", 26852),
                new MediaCacheBacklog(),
                new StaticOptionsMonitor<DlnaOptions>(_options),
                NullLoggerFactory.Instance);
        }

        private static Task<BrowseResponse> BrowseRootAsync(ContentDirectoryService service)
        {
            return service.Browse(
                ObjectID: "0",
                BrowseFlag: "BrowseDirectChildren",
                Filter: "*",
                StartingIndex: 0,
                RequestedCount: 0,
                SortCriteria: string.Empty);
        }

        private void CreateFile(string relativePath)
        {
            File.WriteAllBytes(Path.Combine(_mediaRoot, relativePath), new byte[16]);
        }

        /// <remarks>
        /// Each identifier and each date is replaced by a numbered token in the order it first appears, so a
        /// value that moved from one element to another still fails the comparison; the folder's own name is
        /// the temporary one the fixture created. One element per line, so a failure points at the line.
        /// </remarks>
        private string MaskVolatile(string replies)
        {
            var dates = new Dictionary<string, string>(StringComparer.Ordinal);
            var ids = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            var masked = replies.Replace(Path.GetFileName(_mediaRoot), "{folder}", StringComparison.Ordinal);
            masked = Regex.Replace(masked, @"\d{4}-\d{2}-\d{2}T[\d:.]+Z", match => Token(dates, match.Value, "date"));
            masked = Regex.Replace(
                masked,
                "[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}",
                match => Token(ids, match.Value, "id"));

            return masked.Replace("><", ">\n<", StringComparison.Ordinal);

            static string Token(Dictionary<string, string> seen, string value, string kind)
            {
                if (!seen.TryGetValue(value, out var token))
                {
                    token = $"{{{kind}-{seen.Count + 1}}}";
                    seen.Add(value, token);
                }

                return token;
            }
        }

        private sealed class CountingOptionsMonitor : IOptionsMonitor<DlnaOptions>
        {
            private readonly DlnaOptions _value;

            public CountingOptionsMonitor(DlnaOptions value)
            {
                _value = value;
            }

            public int Reads { get; set; }

            public DlnaOptions CurrentValue
            {
                get
                {
                    Reads++;

                    return _value;
                }
            }

            public DlnaOptions Get(string? name)
            {
                return CurrentValue;
            }

            public IDisposable? OnChange(Action<DlnaOptions, string?> listener)
            {
                return null;
            }
        }

        /// <summary>
        /// A watch that attaches whatever it is given, raises nothing, and keeps a resync request until consumed.
        /// </summary>
        private sealed class SilentWatch : IFileSystemChangeWatcher
        {
            private readonly Channel<FileChangeEvent> _events = Channel.CreateUnbounded<FileChangeEvent>();
            private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
            private int _isResyncRequested;

            public ChannelReader<FileChangeEvent> Events => _events.Reader;

            public Task Started => _started.Task;

            public IReadOnlyList<string> Start(
                IReadOnlyList<string> sourceFolders,
                IReadOnlyList<string> excludedFolderNames)
            {
                _ = _started.TrySetResult();

                return [.. sourceFolders];
            }

            public IReadOnlyList<string> Restart(
                IReadOnlyList<string> sourceFolders,
                IReadOnlyList<string> excludedFolderNames)
            {
                return [.. sourceFolders];
            }

            public bool ConsumeResyncRequest()
            {
                return Interlocked.Exchange(ref _isResyncRequested, 0) != 0;
            }

            public void RequestResync()
            {
                _ = Interlocked.Exchange(ref _isResyncRequested, 1);
            }

            public bool ConsumeRestartRequest()
            {
                return false;
            }
        }

        private sealed class NoAddressProvider : ILocalAddressProvider
        {
            public IReadOnlyList<IPAddress> GetBroadcastableAddresses()
            {
                return [];
            }
        }
    }
}
