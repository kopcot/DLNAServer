using DlnaServer.Media.Processing.Thumbnails;
using SkiaSharp;

namespace DlnaServer.UnitTests.Media
{
    /// <summary>
    /// Covers which image layouts may be judged by the size they are decoded at rather than their full
    /// size. A wrong yes lets an attacker-sized progressive JPEG or lossless WebP past the decode budget.
    /// </summary>
    [TestFixture]
    internal sealed class ScaledDecodeTest
    {
        [Test]
        public void IsSingleScanSequentialJpeg_ForABaselineJpeg_IsTrue()
        {
            // Arrange
            using var stream = new MemoryStream(Encode(SKEncodedImageFormat.Jpeg, quality: 80));

            // Act
            var isBounded = ScaledDecode.IsSingleScanSequentialJpeg(stream);

            // Assert
            isBounded.Should().BeTrue("because a baseline JPEG with one interleaved scan decodes a row at a time");
        }

        [Test]
        public void IsSingleScanSequentialJpeg_ForAProgressiveFrame_IsFalse()
        {
            // Arrange
            var bytes = Encode(SKEncodedImageFormat.Jpeg, quality: 80);
            var frame = IndexOfMarker(bytes, 0xC0);
            bytes[frame + 1] = 0xC2;
            using var stream = new MemoryStream(bytes);

            // Act
            var isBounded = ScaledDecode.IsSingleScanSequentialJpeg(stream);

            // Assert
            isBounded.Should().BeFalse(
                "because a progressive JPEG keeps every coefficient of the full image, whatever size is asked for");
        }

        [Test]
        public void IsSingleScanSequentialJpeg_ForAFirstScanMissingAComponent_IsFalse()
        {
            // Arrange
            var bytes = Encode(SKEncodedImageFormat.Jpeg, quality: 80);
            var scan = IndexOfMarker(bytes, 0xDA);
            bytes[scan + 4] = 1;
            using var stream = new MemoryStream(bytes);

            // Act
            var isBounded = ScaledDecode.IsSingleScanSequentialJpeg(stream);

            // Assert
            isBounded.Should().BeFalse("because a scan leaving a component out means more scans and a whole-image buffer");
        }

        [Test]
        public void IsSingleScanSequentialJpeg_ForSomethingThatIsNotAJpeg_IsFalse()
        {
            // Arrange
            using var stream = new MemoryStream(Encode(SKEncodedImageFormat.Png, quality: 100));

            // Act
            var isBounded = ScaledDecode.IsSingleScanSequentialJpeg(stream);

            // Assert
            isBounded.Should().BeFalse("because only a JPEG's own layout can answer yes");
        }

        [Test]
        public void IsSimpleLossyWebp_ForALossyAndALosslessWebp_AnswersOnlyForTheLossyOne()
        {
            // Arrange
            using var lossy = new MemoryStream(Encode(SKEncodedImageFormat.Webp, quality: 80));

            // Skia encodes a WebP losslessly at quality 100.
            using var lossless = new MemoryStream(Encode(SKEncodedImageFormat.Webp, quality: 100));

            // Act
            var isLossyBounded = ScaledDecode.IsSimpleLossyWebp(lossy);
            var isLosslessBounded = ScaledDecode.IsSimpleLossyWebp(lossless);

            // Assert
            isLossyBounded.Should().BeTrue("because a simple lossy WebP decodes a macroblock row at a time");
            isLosslessBounded.Should().BeFalse("because a lossless WebP decodes every pixel of the full image");
        }

        [Test]
        public void IsSingleScanSequentialJpeg_ForARunOfFillBytes_StopsAtTheHeaderLimit()
        {
            // Arrange
            var bytes = new byte[3 * 1024 * 1024];
            Array.Fill(bytes, (byte)0xFF);
            bytes[1] = 0xD8;
            using var stream = new MemoryStream(bytes);

            // Act
            var isBounded = ScaledDecode.IsSingleScanSequentialJpeg(stream);

            // Assert
            isBounded.Should().BeFalse("because a file that never reaches a marker is not laid out as a JPEG");
            stream.Position.Should().BeLessThanOrEqualTo(1024 * 1024,
                "because fill bytes count against the same 1 MB as the header, not read to the end of the file");
        }

        [Test]
        public void ReadBoundedLayout_ForEachFormat_NamesOnlyTheLayoutsDecodedARowAtATime()
        {
            // Arrange
            using var jpeg = new MemoryStream(Encode(SKEncodedImageFormat.Jpeg, quality: 80));
            using var webp = new MemoryStream(Encode(SKEncodedImageFormat.Webp, quality: 80));
            using var png = new MemoryStream(Encode(SKEncodedImageFormat.Png, quality: 100));

            // Act
            var jpegLayout = ScaledDecode.ReadBoundedLayout(jpeg);
            var webpLayout = ScaledDecode.ReadBoundedLayout(webp);
            var pngLayout = ScaledDecode.ReadBoundedLayout(png);

            // Assert
            jpegLayout.Should().Be(SKEncodedImageFormat.Jpeg, "because a baseline JPEG decodes a row at a time");
            webpLayout.Should().Be(SKEncodedImageFormat.Webp, "because a simple lossy WebP decodes a row at a time");
            pngLayout.Should().BeNull("because a PNG decodes whole");
        }

        [Test]
        public void ReadBoundedLayout_LeavesTheStreamAtItsStart()
        {
            // Arrange
            using var stream = new MemoryStream(Encode(SKEncodedImageFormat.Jpeg, quality: 80));

            // Act
            _ = ScaledDecode.ReadBoundedLayout(stream);

            // Assert
            stream.Position.Should().Be(0, "because the codec is created from the same stream straight after");
        }

        private static byte[] Encode(SKEncodedImageFormat format, int quality)
        {
            using var bitmap = new SKBitmap(64, 48, SKColorType.Rgba8888, SKAlphaType.Opaque);
            bitmap.Erase(SKColors.CornflowerBlue);
            using var encoded = bitmap.Encode(format, quality);

            return encoded.ToArray();
        }

        private static int IndexOfMarker(byte[] bytes, byte code)
        {
            for (var index = 0; index < bytes.Length - 1; index++)
            {
                if (bytes[index] == 0xFF && bytes[index + 1] == code)
                {
                    return index;
                }
            }

            throw new InvalidOperationException($"No 0xFF{code:X2} marker in the encoded image");
        }
    }
}
