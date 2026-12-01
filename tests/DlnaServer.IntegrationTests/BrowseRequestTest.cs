using DlnaServer.Host.Upnp.Control;

namespace DlnaServer.IntegrationTests
{
    /// <summary>
    /// Covers how a Browse <c>Filter</c> is read: the properties it names, and when it names everything.
    /// </summary>
    [TestFixture]
    internal sealed class BrowseRequestTest
    {
        /// <summary>
        /// A filter lists properties separated by commas; blanks around and between them mean nothing, a property
        /// is matched whatever its case, and only the properties a filter can leave out are kept.
        /// </summary>
        [Test]
        public void Parse_ANamedFilter_KeepsTheOptionalPropertiesItNames()
        {
            // Arrange
            // Act
            var request = Parse(filter: " dc:title, ,upnp:class,res@size ,, UPNP:AlbumArtURI, sec:captioninfoex ,");

            // Assert
            request.IncludesAllProperties.Should().BeFalse("because the filter names its properties");
            request.RequestedProperties.Should().BeEquivalentTo(
                ["upnp:albumArtURI", "sec:CaptionInfoEx"],
                "because each entry is trimmed, and a name nothing can leave out decides nothing and is not kept");
            request.Includes("upnp:albumArtURI").Should().BeTrue("because property names are matched without case");
            request.Includes("dc:date").Should().BeFalse("because the filter does not name it");
        }

        /// <summary>
        /// <c>*</c>, a blank filter or none at all asks for every property and names none.
        /// </summary>
        [TestCase("*")]
        [TestCase("  *  ")]
        [TestCase("")]
        [TestCase("   ")]
        [TestCase(null)]
        public void Parse_AWildcardOrBlankFilter_IncludesEveryProperty(string? filter)
        {
            // Arrange
            // Act
            var request = Parse(filter: filter);

            // Assert
            request.IncludesAllProperties.Should().BeTrue("because the specification reads these as everything");
            request.RequestedProperties.Should().BeEmpty("because no property is singled out");
            request.Includes("sec:CaptionInfoEx").Should().BeTrue("because everything is included");
        }

        /// <summary>
        /// A filter that only contains a <c>*</c> among others is a list, not the wildcard.
        /// </summary>
        [Test]
        public void Parse_AListContainingAStar_IsAList()
        {
            // Arrange
            // Act
            var request = Parse(filter: "*,dc:title");

            // Assert
            request.IncludesAllProperties.Should().BeFalse("because only a filter that is nothing but * is the wildcard");
            request.RequestedProperties.Should().BeEmpty("because neither * nor dc:title is a property a filter can leave out");
            request.Includes("upnp:icon").Should().BeFalse("because a list is not the wildcard, whatever it holds");
        }

        /// <summary>
        /// The filter is the renderer's: neither a run of commas nor a long list of names it made up may make
        /// parsing it allocate by how much it holds.
        /// </summary>
        [TestCase(false, TestName = "{m}(200,000 commas)")]
        [TestCase(true, TestName = "{m}(30,000 distinct names)")]
        public void Parse_AHugeFilterOfNothingOptional_KeepsNothingAndAllocatesLittle(bool distinctNames)
        {
            // Arrange
            var filter = distinctNames
                ? string.Join(',', Enumerable.Range(0, 30_000).Select(static i => $"x:{i}"))
                : new string(',', 200_000);
            _ = Parse(filter: ",");

            // Act
            var before = GC.GetAllocatedBytesForCurrentThread();
            var request = Parse(filter: filter);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            // Assert
            request.IncludesAllProperties.Should().BeFalse("because a list of entries is still a list, not the wildcard");
            request.RequestedProperties.Should().BeEmpty("because nothing in it is a property a filter can leave out");
            allocated.Should().BeLessThan(4_096,
                "because what a renderer sends must not become a set that grows with it onto the large object heap");
        }

        private static BrowseRequest Parse(string? filter)
        {
            return BrowseRequest.Parse(
                browseFlag: "BrowseDirectChildren",
                filter: filter,
                startingIndex: 0,
                requestedCount: 10,
                sortCriteria: null,
                maximumCount: 100);
        }
    }
}
