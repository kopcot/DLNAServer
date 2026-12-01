using DlnaServer.Upnp.Didl;

namespace DlnaServer.IntegrationTests
{
    /// <summary>
    /// Covers the serialised DIDL-Lite bytes, which nothing exercised before.
    /// </summary>
    /// <remarks>
    /// The Browse body is the one document every listing reads, and it had no test at all: the mapper
    /// was covered on its object model, so element order, namespace prefixes and XML escaping - the three
    /// things that decide whether a television renders a listing - were only ever verified by pointing a
    /// television at the server.
    /// <para>
    /// The expected element order here is not invented. It is the order the reference actually emits,
    /// read off the capture in <c>GoldenFiles/reference-browse-response.xml</c>: <c>res</c>,
    /// <c>upnp:class</c>, <c>dc:title</c>, <c>dc:date</c>, the thumbnail <c>res</c>,
    /// <c>upnp:albumArtURI</c>, then <c>upnp:icon</c>.
    /// </para>
    /// </remarks>
    [TestFixture]
    internal sealed class DidlSerializerTest
    {
        private static readonly string[] _subtitleLanguages = ["en", "cs", "de", "fr"];

        [Test]
        public void Serialize_CarriesNoDeclarationAndNoIndentation()
        {
            // Arrange
            var document = CreateDocument();

            // Act
            var xml = DidlSerializer.Serialize(document);

            // Assert
            xml.Should().StartWith("<DIDL-Lite",
                "because the result is embedded as escaped text inside the SOAP Result element, where an "
                + "XML declaration would make the outer document invalid");
            xml.Should().NotContain("\n",
                "because the compact form is what goes on the wire");
        }

        /// <summary>
        /// XmlSerializer writes an attribute without its prefix when the attribute's namespace is the
        /// element's own - which turned <c>sec:type</c> into a bare <c>type</c> the first time this ran.
        /// </summary>
        [Test]
        public void Serialize_ForASubtitle_WritesSamsungsCaptionElementWithItsPrefixedType()
        {
            // Arrange
            var document = CreateDocument();
            document.Items[0].CaptionInfo = new DidlCaptionInfo { Type = "srt", Url = "http://host/fileserver/subtitle/a.srt" };

            // Act
            var xml = DidlSerializer.Serialize(document);

            // Assert
            xml.Should().Contain("<sec:CaptionInfoEx sec:type=\"srt\">http://host/fileserver/subtitle/a.srt</sec:CaptionInfoEx>",
                "because Samsung televisions read the subtitle's format from sec:type");
        }

        [Test]
        public void Serialize_DeclaresEveryNamespaceARendererExpects()
        {
            // Arrange
            var document = CreateDocument();

            // Act
            var xml = DidlSerializer.Serialize(document);

            // Assert
            xml.Should().Contain("xmlns=\"urn:schemas-upnp-org:metadata-1-0/DIDL-Lite/\"",
                "because DIDL-Lite must be the default namespace or every element is unqualified");
            xml.Should().Contain("xmlns:dc=\"http://purl.org/dc/elements/1.1/\"",
                "because dc:title and dc:date are read from that namespace");
            xml.Should().Contain("xmlns:upnp=\"urn:schemas-upnp-org:metadata-1-0/upnp/\"",
                "because upnp:class is what tells a renderer the object type");
            xml.Should().Contain("xmlns:dlna=\"urn:schemas-dlna-org:metadata-1-0/\"",
                "because the reference declares it and some renderers key off its presence");
            xml.Should().Contain("xmlns:sec=",
                "because Samsung televisions look for the sec namespace");
        }

        /// <summary>
        /// Element order is contractual, not cosmetic.
        /// </summary>
        [Test]
        public void Serialize_WritesElementsInTheOrderTheReferenceEmits()
        {
            // Arrange
            var document = CreateDocument();

            // Act
            var xml = DidlSerializer.Serialize(document);

            // Assert
            // Scoped to the item: the container is written first and carries its own upnp:class, so
            // searching the whole document would compare elements from two different objects.
            var itemStart = xml.IndexOf("<item ", StringComparison.Ordinal);
            var item = xml[itemStart..];

            var res = item.IndexOf("<res ", StringComparison.Ordinal);
            var upnpClass = item.IndexOf("<upnp:class>", StringComparison.Ordinal);
            var title = item.IndexOf("<dc:title>", StringComparison.Ordinal);
            var date = item.IndexOf("<dc:date>", StringComparison.Ordinal);
            var albumArt = item.IndexOf("<upnp:albumArtURI>", StringComparison.Ordinal);

            res.Should().BeLessThan(upnpClass, "because res is written first, as in the reference");
            upnpClass.Should().BeLessThan(title, "because upnp:class precedes dc:title in the reference");
            title.Should().BeLessThan(date, "because dc:date follows dc:title in the reference");
            date.Should().BeLessThan(albumArt, "because the thumbnail metadata trails the descriptive elements");
        }

        /// <summary>
        /// An ampersand in a file name must not break the enclosing SOAP document.
        /// </summary>
        /// <remarks>
        /// This is the escaping case that has no other cover. Media libraries are full of names like
        /// <c>Tom &amp; Jerry</c>, and an unescaped ampersand makes the whole Browse response unparseable,
        /// so a renderer shows an empty folder rather than one bad title.
        /// </remarks>
        [Test]
        public void Serialize_EscapesMarkupInATitle()
        {
            // Arrange
            var document = CreateDocument();
            document.Items[0].Title = "Tom & Jerry <best> \"picks\"";

            // Act
            var xml = DidlSerializer.Serialize(document);

            // Assert
            xml.Should().Contain("Tom &amp; Jerry &lt;best&gt;",
                "because an unescaped ampersand or angle bracket makes the entire response unparseable");
            xml.Should().NotContain("Tom & Jerry",
                "because the raw ampersand must not survive into the document");
        }

        [Test]
        public void Serialize_WritesContainersBeforeItems()
        {
            // Arrange
            var document = CreateDocument();

            // Act
            var xml = DidlSerializer.Serialize(document);

            // Assert
            xml.IndexOf("<container ", StringComparison.Ordinal)
                .Should()
                .BeLessThan(
                    xml.IndexOf("<item ", StringComparison.Ordinal),
                    "because a renderer draws folders above files and takes that order from the document");
        }

        /// <summary>
        /// Every document shares one set of namespace declarations, and serializing many at once leaves it as it
        /// was: each one declares the same prefixes in the same order.
        /// </summary>
        [Test]
        public void Serialize_ManyDocumentsAtOnce_DeclareTheSameNamespaces()
        {
            // Arrange
            var expected = DidlSerializer.Serialize(CreateDocument());
            var results = new string[256];

            // Act
            _ = Parallel.For(0, results.Length, index => results[index] = DidlSerializer.Serialize(CreateDocument()));

            // Assert
            results.Distinct(StringComparer.Ordinal).Should().Equal([expected],
                "because the shared declarations are only read, so no serialization can change another's");
            new DidlDocument().Namespaces.Should().BeSameAs(new DidlDocument().Namespaces,
                "because one instance serves every document rather than one built per Browse");
            new DidlDocument().Namespaces.ToArray().Select(static name => name.Name).Should().Equal(
                ["dc", "dlna", "upnp", "sec", string.Empty],
                "because the declarations and their order are the reference's");
        }

        /// <summary>
        /// The pooled writer replaced a <see cref="StringWriter"/>, so the two must produce the same text for anything a
        /// title can hold, across every regrowth of the pooled buffer.
        /// </summary>
        [Test]
        public void Serialize_ALargeDocumentWithAwkwardText_WritesWhatAStringWriterWrote()
        {
            // Arrange
            var document = CreateDocument();
            document.Containers =
            [
                .. Enumerable.Range(0, 300).Select(static i => new DidlContainer
                {
                    ObjectId = i.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    ParentId = "0",
                    Title = "\u010Ce\u0161tina & <Films> \"quoted\" 'single' ]]> \U0001F3AC \u00A0\u2028 \t tab",
                }),
            ];
            using var expected = new StringWriter();

            using (var writer = System.Xml.XmlWriter.Create(expected, new System.Xml.XmlWriterSettings
            {
                Indent = false,
                OmitXmlDeclaration = true,
                NamespaceHandling = System.Xml.NamespaceHandling.OmitDuplicates,
                Encoding = System.Text.Encoding.UTF8,
            }))
            {
                new System.Xml.Serialization.XmlSerializer(typeof(DidlDocument)).Serialize(writer, document, document.Namespaces);
            }

            // Act
            var xml = DidlSerializer.Serialize(document);

            // Assert
            xml.Length.Should().BeGreaterThan(16_384,
                "because the document must be larger than the pooled writer's smallest buffer");
            xml.Should().Be(expected.ToString(),
                "because swapping the StringWriter for a pooled one must not change a character of what a television reads");
        }

        /// <summary>
        /// The buffer is rented for the page at once, sized from how many objects it holds, rather than grown to it.
        /// </summary>
        [Test]
        public void SerializeToPool_APageOfPlainItems_RentsTheBufferForThePageAtOnce()
        {
            // Arrange
            var document = CreateDocument();
            document.Items = [.. Enumerable.Repeat(document.Items[0], 32)];

            // Act
            using var text = DidlSerializer.SerializeToPool(document: document);

            // Assert
            text.Capacity.Should().BeGreaterThanOrEqualTo(DidlSerializer.CapacityFor(document: document),
                "because a buffer grown from its smallest size stops at the page's own size, below the size it was rented for");
        }

        /// <summary>
        /// A full page of subtitled films with long titles - the page that used to reach the large object heap - fits
        /// the size the buffer is rented for, so it never grows.
        /// </summary>
        [Test]
        public void CapacityFor_AFullPageOfSubtitledFilms_HoldsThePageWithoutGrowing()
        {
            // Arrange
            var document = new DidlDocument { Items = [.. Enumerable.Range(0, 32).Select(static index => SubtitledFilm(index))] };

            // Act
            using var text = DidlSerializer.SerializeToPool(document: document);

            // Assert
            text.Length.Should().BeGreaterThan(40_000, "because the page must be as large as a real subtitled one");
            text.Length.Should().BeLessThanOrEqualTo(DidlSerializer.CapacityFor(document: document),
                "because the size the buffer is rented for must hold the page, or it grows through every size on the way");
        }

        /// <summary>
        /// Past the size it was rented for, the writer grows and keeps every character in order.
        /// </summary>
        [Test]
        public void PooledStringWriter_WrittenPastItsCapacity_KeepsEveryCharacterInOrder()
        {
            // Arrange
            var expected = new System.Text.StringBuilder();
            using var writer = new PooledStringWriter(capacity: 0);

            // Act
            for (var index = 0; index < 5_000; index++)
            {
                var chunk = index.ToString(System.Globalization.CultureInfo.InvariantCulture) + ";";
                writer.Write(chunk);
                writer.Write('|');
                _ = expected.Append(chunk).Append('|');
            }

            // Assert
            writer.Capacity.Should().BeGreaterThan(PooledStringWriter.MinimumCapacity,
                "because the text is several times the smallest buffer, so the writer had to grow");
            new string(writer.WrittenSpan).Should().Be(expected.ToString(),
                "because each regrowth copies what was written before it into the larger buffer");
        }

        private static DidlItem SubtitledFilm(int index)
        {
            var id = new Guid(index, 0, 0, new byte[8]).ToString();
            var url = $"http://192.168.100.200:26852/fileserver/file/{id}";
            var title = $"Film {index:D2} - A Rather Long Title & Its Subtitles, the Extended Cut, Remastered with Commentary";

            return new DidlItem
            {
                ObjectId = id,
                ParentId = "22222222-2222-2222-2222-222222222222",
                Class = "object.item.videoItem.movie",
                Title = title,
                Date = "2026-01-01T10:00:00.0000000Z",
                Resources =
                [
                    new DidlResource
                    {
                        ProtocolInfo = "http-get:*:video/x-matroska:DLNA.ORG_PN=MKV;DLNA.ORG_OP=01;DLNA.ORG_CI=0;"
                            + "DLNA.ORG_FLAGS=21F00000000000000000000000000000",
                        Size = "1234567890",
                        Duration = "1:35:00.000",
                        Resolution = "1920x1080",
                        Bitrate = "1000000",
                        AudioChannels = "6",
                        SampleFrequency = "48000",
                        Url = url,
                    },
                    .. _subtitleLanguages.Select(language => new DidlResource
                    {
                        ProtocolInfo = "http-get:*:text/srt:*",
                        Url = $"http://192.168.100.200:26852/fileserver/subtitle/{id}-{language}.srt",
                    }),
                ],
                VideoCodec = "h264",
                AudioCodec = "ac3",
                ThumbnailResource = new DidlResource
                {
                    ProtocolInfo = "http-get:*:image/jpeg:DLNA.ORG_PN=JPEG_TN;DLNA.ORG_OP=00;DLNA.ORG_CI=1;"
                        + "DLNA.ORG_FLAGS=20F00000000000000000000000000000",
                    Url = $"http://192.168.100.200:26852/fileserver/thumbnail/{id}",
                },
                AlbumArtUri = $"http://192.168.100.200:26852/fileserver/thumbnail/{id}",
                Icon = $"http://192.168.100.200:26852/fileserver/thumbnail/{id}",
                CaptionInfo = new DidlCaptionInfo
                {
                    Type = "srt",
                    Url = $"http://192.168.100.200:26852/fileserver/subtitle/{id}-en.srt",
                },
            };
        }

        private static DidlDocument CreateDocument()
        {
            return new DidlDocument
            {
                Containers =
                [
                    new DidlContainer
                    {
                        ObjectId = "22222222-2222-2222-2222-222222222222",
                        ParentId = "0",
                        Class = "object.container.storageFolder",
                        Title = "Movies",
                        ChildCount = "3",
                    },
                ],
                Items =
                [
                    new DidlItem
                    {
                        ObjectId = "11111111-1111-1111-1111-111111111111",
                        ParentId = "0",
                        Class = "object.item.videoItem",
                        Title = "Film",
                        Date = "2026-01-01T00:00:00.0000000",
                        Resources =
                        [
                            new DidlResource
                            {
                                ProtocolInfo = "http-get:*:video/x-matroska:DLNA.ORG_PN=MATROSKA",
                                Size = "1024",
                                Duration = "1:30:15.250",
                                Resolution = "1920x1080",
                                Bitrate = "1000000",
                                Url = "http://192.168.1.50:26852/fileserver/file/11111111-1111-1111-1111-111111111111",
                            },
                        ],
                        AlbumArtUri = "http://192.168.1.50:26852/fileserver/thumbnail/33333333-3333-3333-3333-333333333333",
                    },
                ],
            };
        }
    }
}
