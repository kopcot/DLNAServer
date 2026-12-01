using DlnaServer.Upnp.Didl;
using DlnaServer.Upnp.Soap.ContentDirectory;

namespace DlnaServer.UnitTests.Upnp
{
    /// <summary>
    /// Pins the <c>Result</c> a Browse reply carries before its document is assigned.
    /// </summary>
    [TestFixture]
    internal sealed class BrowseResponseTest
    {
        [Test]
        public void Result_BeforeDidlIsAssigned_IsTheSerialisedEmptyDocument()
        {
            // Arrange
            var expected = DidlSerializer.Serialize(new DidlDocument());

            // Act
            var result = new BrowseResponse().Result;

            // Assert
            result.Should().Be(expected,
                "because serialising the empty document once per process must not change a byte of what "
                + "a reply without a document carries");
        }

        [Test]
        public void Result_BeforeDidlIsAssigned_IsSharedRatherThanSerialisedPerResponse()
        {
            // Arrange
            // Act
            var first = new BrowseResponse().Result;
            var second = new BrowseResponse().Result;

            // Assert
            ReferenceEquals(first, second).Should().BeTrue(
                "because every Browse assigns its own document, so serialising an empty one per response "
                + "was work thrown away on the hottest path in the service");
        }

        [Test]
        public void Result_AfterDidlIsAssigned_IsThatDocumentSerialised()
        {
            // Arrange
            var document = new DidlDocument
            {
                Containers = [new DidlContainer { ObjectId = "1", ParentId = "0", Title = "Films" }],
            };

            // Act
            var response = new BrowseResponse { Didl = document };

            // Assert
            response.Result.Should().Be(DidlSerializer.Serialize(document),
                "because assigning the document is what produces the Result the renderer reads");
        }

        [Test]
        public void Didl_WhenItCannotBeSerialised_ThrowsOnAssignment()
        {
            // Arrange
            var document = new DidlDocument
            {
                Containers = [new DidlContainer { ObjectId = "1", ParentId = "0", Title = "bad \u0001 title" }],
            };
            var response = new BrowseResponse();

            // Act
            var assign = () => response.Didl = document;

            // Assert
            assign.Should().Throw<InvalidOperationException>(
                "because a document that cannot be serialised must fail inside the service call, where SoapCore can "
                + "still turn it into a fault, not while the response body is being written");
        }

        [Test]
        public void Result_ReadAfterDisposing_Throws()
        {
            // Arrange
            var response = new BrowseResponse { Didl = new DidlDocument() };
            response.Dispose();

            // Act
            var read = () => response.Result;

            // Assert
            read.Should().Throw<ObjectDisposedException>(
                "because disposing returns the buffer the Result was in, and reading it then would read another renter's data");
        }

        [Test]
        public void ResultLength_AfterDidlIsAssigned_IsTheLengthOfTheResult()
        {
            // Arrange
            using var response = new BrowseResponse
            {
                Didl = new DidlDocument { Containers = [new DidlContainer { ObjectId = "1", ParentId = "0", Title = "Films" }] },
            };

            // Act
            var length = response.ResultLength;

            // Assert
            length.Should().Be(response.Result.Length,
                "because the envelope buffer is sized from it before Result is ever made a string");
        }

        [Test]
        public void Didl_BeforeItIsAssigned_IsADocumentOfItsOwn()
        {
            // Arrange
            // Act
            var first = new BrowseResponse().Didl;
            var second = new BrowseResponse().Didl;

            // Assert
            first.Should().NotBeSameAs(second,
                "because the document is mutable, so one shared between replies would let one reply change another");
        }
    }
}
