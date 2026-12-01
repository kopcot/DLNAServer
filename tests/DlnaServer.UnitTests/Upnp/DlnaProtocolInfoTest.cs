using DlnaServer.Core.Dlna;
using DlnaServer.Upnp.Constants;

namespace DlnaServer.UnitTests.Upnp
{
    /// <summary>
    /// Pins <c>res@protocolInfo</c>. A renderer matches this string literally before it will play
    /// anything, so a wrong field is the difference between a file playing and a silent refusal.
    /// </summary>
    [TestFixture]
    internal sealed class DlnaProtocolInfoTest
    {
        [Test]
        public void GetResource_ForVideo_MatchesTheReferenceExactly()
        {
            // Arrange
            // Act
            var protocolInfo = DlnaProtocolInfo.GetResource(
                DlnaMime.VideoMp4,
                dlnaProfileName: "AVC_MP4_BL_CIF15_AAC_520",
                fileExtension: ".mp4", wasCached: out _).ProtocolInfo;

            // Assert
            protocolInfo.Should().Be(
                "http-get:*:video/mp4:DLNA.ORG_PN=AVC_MP4_BL_CIF15_AAC_520;DLNA.ORG_OP=01;DLNA.ORG_CI=0;"
                + "DLNA.ORG_FLAGS=21F00000000000000000000000000000",
                "because this is byte-for-byte what the reference advertises for an MP4");
        }

        /// <summary>
        /// Images use the interactive flag set, which is the streaming set minus the streaming-transfer bit.
        /// </summary>
        [Test]
        public void GetResource_ForImage_UsesTheInteractiveFlags()
        {
            // Arrange
            // Act
            var protocolInfo = DlnaProtocolInfo.GetResource(
                DlnaMime.ImageJpeg,
                dlnaProfileName: "JPEG",
                fileExtension: ".jpg", wasCached: out _).ProtocolInfo;

            // Assert
            protocolInfo.Should().Be(
                "http-get:*:image/jpeg:DLNA.ORG_PN=JPEG;DLNA.ORG_OP=01;DLNA.ORG_CI=0;"
                + "DLNA.ORG_FLAGS=20F00000000000000000000000000000",
                "because an image is fetched interactively rather than streamed");
        }

        /// <summary>
        /// The reference advertises time-seek only, even though its media endpoint serves byte ranges.
        /// Preserved deliberately - the devices in use were validated against this value.
        /// </summary>
        [Test]
        public void GetResource_AlwaysAdvertisesTimeSeekOnly()
        {
            // Arrange
            // Act
            var protocolInfo = DlnaProtocolInfo.GetResource(DlnaMime.VideoXMatroska, "MATROSKA", ".mkv", wasCached: out _).ProtocolInfo;

            // Assert
            protocolInfo.Should().Contain("DLNA.ORG_OP=01;",
                "because 01 is time-seek only; advertising byte-seek changes how a renderer scrubs");
        }

        [Test]
        public void GetResource_WithoutAConfiguredProfile_FallsBackToTheCatalogProfile()
        {
            // Arrange
            // Act
            var protocolInfo = DlnaProtocolInfo.GetResource(
                DlnaMime.VideoXMatroska,
                dlnaProfileName: null,
                fileExtension: ".mkv", wasCached: out _).ProtocolInfo;

            // Assert
            protocolInfo.Should().Contain("DLNA.ORG_PN=MATROSKA;",
                "because the catalog supplies the profile when configuration does not");
        }

        [Test]
        public void GetResource_ForAMimeWithNoProfile_FallsBackToTheUpperCasedExtension()
        {
            // Arrange
            // Act
            var protocolInfo = DlnaProtocolInfo.GetResource(
                DlnaMime.VideoOgg,
                dlnaProfileName: null,
                fileExtension: ".ogv", wasCached: out _).ProtocolInfo;

            // Assert
            protocolInfo.Should().Contain("DLNA.ORG_PN=OGV;",
                "because the reference falls back to the extension without its dot, upper-cased");
        }

        /// <summary>
        /// The LG workaround: .mp3 is configured as audio/mp4, and that must survive into protocolInfo.
        /// </summary>
        [Test]
        public void GetResource_ForTheLgMp3Workaround_AdvertisesAudioMp4()
        {
            // Arrange
            // Act
            var protocolInfo = DlnaProtocolInfo.GetResource(DlnaMime.AudioMp4, "MP4", ".mp3", wasCached: out _).ProtocolInfo;

            // Assert
            protocolInfo.Should().StartWith("http-get:*:audio/mp4:DLNA.ORG_PN=MP4;",
                "because LG TVs accept audio/mp4 for MP3 files and reject audio/mpeg3 - "
                + "this mapping is a deliberate device workaround carried over from the reference");
        }

        [Test]
        public void ForThumbnail_AdvertisesNoSeekAndTheThumbnailContentIndex()
        {
            // Arrange
            // Act
            var protocolInfo = DlnaProtocolInfo.ForThumbnail(DlnaMime.ImageJpeg, "JPEG_TN");

            // Assert
            protocolInfo.Should().Be(
                "http-get:*:image/jpeg:DLNA.ORG_PN=JPEG_TN;DLNA.ORG_OP=00;DLNA.ORG_CI=1;"
                + "DLNA.ORG_FLAGS=20F00000000000000000000000000000",
                "because a thumbnail declares no seek support and marks itself as an index-1 resource");
        }

        /// <summary>
        /// The <c>contentFeatures.dlna.org</c> header and the resource's own <c>protocolInfo</c> must
        /// agree: a renderer compares the two, and a mismatch is a refusal to play with no diagnostic.
        /// </summary>
        [Test]
        public void GetResource_ContentFeatures_IsTheProtocolInfoWithoutItsTransportAndMimeFields()
        {
            // Arrange
            // Act
            var protocolInfo = DlnaProtocolInfo.GetResource(
                DlnaMime.VideoMp4,
                dlnaProfileName: "AVC_MP4_BL_CIF15_AAC_520",
                fileExtension: ".mp4", wasCached: out _).ProtocolInfo;

            var contentFeatures = DlnaProtocolInfo.GetResource(
                DlnaMime.VideoMp4,
                dlnaProfileName: "AVC_MP4_BL_CIF15_AAC_520",
                fileExtension: ".mp4", wasCached: out _).ContentFeatures;

            // Assert
            protocolInfo.Should().Be($"http-get:*:video/mp4:{contentFeatures}",
                "because the header form is the same feature list the browse result advertised");
        }

        [Test]
        public void GetResource_ContentFeatures_ForVideo_MatchesTheAdvertisedFeatureList()
        {
            // Arrange
            // Act
            var contentFeatures = DlnaProtocolInfo.GetResource(
                DlnaMime.VideoMp4,
                dlnaProfileName: "AVC_MP4_BL_CIF15_AAC_520",
                fileExtension: ".mp4", wasCached: out _).ContentFeatures;

            // Assert
            contentFeatures.Should().Be(
                "DLNA.ORG_PN=AVC_MP4_BL_CIF15_AAC_520;DLNA.ORG_OP=01;DLNA.ORG_CI=0;"
                + "DLNA.ORG_FLAGS=21F00000000000000000000000000000",
                "because this is the exact header value a renderer reads off a video response");
        }

        [Test]
        public void ContentFeaturesForThumbnail_IsTheThumbnailProtocolInfoWithoutItsTransportAndMimeFields()
        {
            // Arrange
            // Act
            var protocolInfo = DlnaProtocolInfo.ForThumbnail(
                DlnaMime.ImageJpeg,
                DlnaProtocolInfo.ThumbnailProfileName);

            var contentFeatures = DlnaProtocolInfo.ContentFeaturesForThumbnail(
                DlnaMime.ImageJpeg,
                DlnaProtocolInfo.ThumbnailProfileName);

            // Assert
            protocolInfo.Should().Be($"http-get:*:image/jpeg:{contentFeatures}",
                "because the thumbnail endpoint and the DIDL-Lite thumbnail resource describe one thing");
        }

        [Test]
        public void ThumbnailProfileName_IsTheProfileTheDidlThumbnailResourceAdvertises()
        {
            // Assert
            DlnaProtocolInfo.ThumbnailProfileName.Should().Be("JPEG_TN",
                "because renderers match this profile literally when deciding a preview is a thumbnail");
        }

        /// <summary>
        /// ConnectionManager's <c>Source</c> list. The reference returns it empty, which reads as
        /// "serves nothing" to a renderer that pre-filters on it.
        /// </summary>
        [Test]
        public void BuildSourceList_ListsOneWildcardEntryPerMimeType()
        {
            // Arrange
            // Act
            var source = DlnaProtocolInfo.BuildSourceList(
                [DlnaMime.VideoMp4, DlnaMime.ImageJpeg]);

            // Assert
            source.Should().Be("http-get:*:image/jpeg:*,http-get:*:video/mp4:*",
                "because each entry claims any profile of that MIME type over HTTP");
        }

        /// <summary>
        /// Several configured extensions map to one MIME type - .jpg and .jpeg both being image/jpeg -
        /// and a repeated entry would claim the same capability twice.
        /// </summary>
        [Test]
        public void BuildSourceList_DeduplicatesRepeatedMimeTypes()
        {
            // Arrange
            // Act
            var source = DlnaProtocolInfo.BuildSourceList(
                [DlnaMime.ImageJpeg, DlnaMime.ImageJpeg, DlnaMime.VideoMp4]);

            // Assert
            source.Should().Be("http-get:*:image/jpeg:*,http-get:*:video/mp4:*",
                "because .jpg and .jpeg are two extensions but one capability");
        }

        [Test]
        public void BuildSourceList_ForNoConfiguredTypes_IsEmpty()
        {
            // Arrange
            // Act
            var source = DlnaProtocolInfo.BuildSourceList([]);

            // Assert
            source.Should().BeEmpty(
                "because a server with nothing configured has nothing to claim, and an empty list is the "
                + "honest answer rather than a wildcard that promises everything");
        }

        /// <summary>
        /// Everything but an image is streamed, which is the reference's own test.
        /// </summary>
        /// <remarks>
        /// <c>BrowseItemMapper.GetResourceProtocolInfo</c> asks exactly this single question, so subtitles
        /// and unmapped files take the streaming flag set on the reference wire too. Pinned because the
        /// obvious-looking repair for the transfer-mode disagreement was to narrow this instead - and
        /// these values are matched literally by televisions that were validated against them.
        /// </remarks>
        [TestCase(DlnaMedia.Video, true)]
        [TestCase(DlnaMedia.Audio, true)]
        [TestCase(DlnaMedia.Subtitle, true)]
        [TestCase(DlnaMedia.Unknown, true)]
        [TestCase(DlnaMedia.Container, true)]
        [TestCase(DlnaMedia.Image, false)]
        public void IsStreamed_MatchesTheReferencesImageOnlyTest(DlnaMedia media, bool expected)
        {
            // Assert
            DlnaProtocolInfo.IsStreamed(media).Should().Be(expected,
                $"because the reference sends the interactive flags for images and the streaming flags "
                + $"for everything else, and {media} is no exception to that");
        }

        /// <summary>
        /// A subtitle's feature list carries the reference's streaming flags, unchanged.
        /// </summary>
        [Test]
        public void GetResource_ContentFeatures_ForASubtitle_KeepsTheReferenceFlags()
        {
            // Arrange
            // Act
            var contentFeatures = DlnaProtocolInfo.GetResource(
                DlnaMime.SubtitleSubrip,
                dlnaProfileName: null,
                fileExtension: ".srt", wasCached: out _).ContentFeatures;

            // Assert
            contentFeatures.Should().EndWith("DLNA.ORG_FLAGS=21F00000000000000000000000000000",
                "because the reference tests the item class for Image alone, so a subtitle lands on the "
                + "streaming flag set - the header is what had to move to agree with it, not this");
        }

        /// <summary>
        /// Every value the tables and the cache hand out is the one a fresh build makes, for every catalogue
        /// MIME with no profile, a blank one, each listed profile and an operator's own, and for each extension.
        /// </summary>
        [Test]
        public void GetResource_ForEveryCatalogueMime_IsTheFreshlyBuiltValue()
        {
            // Arrange
            var mismatches = new List<string>();
            var checkedCount = 0;

            // Act
            foreach (var info in DlnaMimeCatalog.All)
            {
                string?[] profiles = [null, string.Empty, "  ", "OPERATOR_OWN", .. info.ProfileNames];
                string[] extensions =
                [
                    string.Empty,
                    ".UPPER",
                    .. info.FileExtensions,
                    .. info.FileExtensions.Select(static e => e.ToUpperInvariant()),
                ];

                foreach (var profile in profiles)
                {
                    foreach (var extension in extensions)
                    {
                        var fresh = DlnaProtocolInfo.BuildResource(mime: info.Mime, dlnaProfileName: profile, fileExtension: extension);
                        var protocolInfo = DlnaProtocolInfo.GetResource(mime: info.Mime, dlnaProfileName: profile, fileExtension: extension, wasCached: out _).ProtocolInfo;
                        var contentFeatures = DlnaProtocolInfo.GetResource(
                            mime: info.Mime,
                            dlnaProfileName: profile,
                            fileExtension: extension, wasCached: out _).ContentFeatures;
                        checkedCount++;

                        if (protocolInfo != fresh.ProtocolInfo || contentFeatures != fresh.ContentFeatures)
                        {
                            mismatches.Add($"{info.Mime} '{profile}' '{extension}': {protocolInfo} / {contentFeatures}");
                        }
                    }
                }
            }

            // Assert
            checkedCount.Should().BeGreaterThan(1_000,
                "because the sweep has to cover the whole catalogue, not a handful of MIMEs");
            mismatches.Should().BeEmpty(
                "because a television matches these strings literally, so a cached value must be the fresh one");
        }

        /// <summary>
        /// A MIME the catalogue does not know still gets the value a fresh build makes.
        /// </summary>
        [Test]
        public void GetResource_ForAMimeOutsideTheCatalogue_IsTheFreshlyBuiltValue()
        {
            // Arrange
            var unknown = (DlnaMime)987_654;

            // Act
            var protocolInfo = DlnaProtocolInfo.GetResource(mime: unknown, dlnaProfileName: null, fileExtension: ".xyz", wasCached: out _).ProtocolInfo;

            // Assert
            protocolInfo.Should().Be(
                DlnaProtocolInfo.BuildResource(mime: unknown, dlnaProfileName: null, fileExtension: ".xyz").ProtocolInfo,
                "because a MIME outside the catalogue goes through the bounded cache, built by the same function");
            protocolInfo.Should().Be(
                "http-get:*:application/octet-stream:DLNA.ORG_PN=XYZ;DLNA.ORG_OP=01;DLNA.ORG_CI=0;"
                + "DLNA.ORG_FLAGS=21F00000000000000000000000000000",
                "because an unknown MIME is octet-stream, its profile the extension and its flags the streaming set");
        }

        /// <summary>
        /// A catalogue value is built once: the second ask returns the same instance as the first.
        /// </summary>
        [Test]
        public void GetResource_ForACatalogueProfile_ReturnsTheSameInstanceEveryTime()
        {
            // Arrange
            // Act
            var first = DlnaProtocolInfo.GetResource(
                mime: DlnaMime.VideoXMatroska,
                dlnaProfileName: "MATROSKA",
                fileExtension: ".mkv",
                wasCached: out var isFirstCached);
            var second = DlnaProtocolInfo.GetResource(
                mime: DlnaMime.VideoXMatroska,
                dlnaProfileName: "MATROSKA",
                fileExtension: ".mkv",
                wasCached: out _);

            // Assert
            isFirstCached.Should().BeTrue("because every catalogue profile is in the precomputed table");
            second.Should().BeSameAs(first,
                "because a value precomputed once is what removes the per-item build from a Browse page");
        }

        /// <summary>
        /// The cache for profiles the catalogue does not know is bounded: past the cap a value is built for its
        /// one call, and is still the right value.
        /// </summary>
        [Test]
        public void GetResource_PastTheCap_BuildsTheValueWithoutKeepingIt()
        {
            // Arrange
            var refused = 0;
            var wrong = 0;

            // Act
            for (var index = 0; index <= DlnaProtocolInfo.MaxUncataloguedResources; index++)
            {
                var profile = $"OPERATOR_{Guid.NewGuid():N}";
                var resource = DlnaProtocolInfo.GetResource(
                    mime: DlnaMime.VideoMp4,
                    dlnaProfileName: profile,
                    fileExtension: ".mp4",
                    wasCached: out var isCached);
                var fresh = DlnaProtocolInfo.BuildResource(mime: DlnaMime.VideoMp4, dlnaProfileName: profile, fileExtension: ".mp4");

                refused += isCached ? 0 : 1;
                wrong += resource == fresh ? 0 : 1;
            }

            // Assert
            refused.Should().BeGreaterThan(0,
                "because one more distinct profile than the cap holds cannot all be kept");
            wrong.Should().Be(0, "because a refused value is built for the call, never left out");
        }

        /// <summary>
        /// Concurrent first asks for one new key all receive the same value.
        /// </summary>
        [Test]
        public void GetResource_AskedConcurrentlyForOneNewProfile_GivesEveryCallerTheSameValue()
        {
            // Arrange
            var profile = $"RACE_{Guid.NewGuid():N}";
            var results = new string[64];

            // Act
            _ = Parallel.For(0, results.Length, index =>
            {
                results[index] = DlnaProtocolInfo.GetResource(
                    mime: DlnaMime.AudioFlac,
                    dlnaProfileName: profile,
                    fileExtension: ".flac",
                    wasCached: out _).ProtocolInfo;
            });

            // Assert
            results.Distinct(StringComparer.Ordinal).Should().ContainSingle(
                "because however the first adds race, every caller is handed one and the same string");
        }

        /// <summary>
        /// Every thumbnail arm - each catalogue MIME with no profile, the thumbnail profile or another - is the
        /// value a fresh build makes.
        /// </summary>
        [Test]
        public void ForThumbnail_ForEveryCatalogueMime_IsTheFreshlyBuiltValue()
        {
            // Arrange
            var mismatches = new List<string>();

            // Act
            foreach (var info in DlnaMimeCatalog.All)
            {
                foreach (var profile in new[] { null, DlnaProtocolInfo.ThumbnailProfileName, "OTHER", string.Empty })
                {
                    var fresh = DlnaProtocolInfo.BuildThumbnail(mime: info.Mime, dlnaProfileName: profile);
                    var protocolInfo = DlnaProtocolInfo.ForThumbnail(mime: info.Mime, dlnaProfileName: profile);
                    var contentFeatures = DlnaProtocolInfo.ContentFeaturesForThumbnail(mime: info.Mime, dlnaProfileName: profile);

                    if (protocolInfo != fresh.ProtocolInfo || contentFeatures != fresh.ContentFeatures)
                    {
                        mismatches.Add($"{info.Mime} '{profile}'");
                    }
                }
            }

            // Assert
            mismatches.Should().BeEmpty(
                "because a preview's protocolInfo and its header are matched literally, cached or not");
        }

        [Test]
        public void Flags_AreThirtyTwoCharactersLong()
        {
            // Assert
            DlnaProtocolInfo.FlagsStreaming.Should().HaveLength(32,
                "because DLNA.ORG_FLAGS is 8 hex digits followed by 24 zeros");
            DlnaProtocolInfo.FlagsInteractive.Should().HaveLength(32,
                "because DLNA.ORG_FLAGS is 8 hex digits followed by 24 zeros");
        }
    }
}
