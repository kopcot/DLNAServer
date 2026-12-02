using SkiaSharp;

namespace DlnaServer.Media.Processing.Thumbnails
{
    /// <summary>
    /// Whether decoding an image at a reduced size also allocates only for the reduced size.
    /// </summary>
    /// <remarks>
    /// True only for the two layouts whose decoders work a row at a time: a single-frame sequential JPEG
    /// whose first scan carries every component, and a simple lossy WebP. Everything else keeps a
    /// full-resolution buffer whatever size is asked for - a progressive or multi-scan JPEG holds every
    /// coefficient of the image (a 48 MP progressive photo peaked at 173 MB where the baseline one took
    /// 35 MB), a lossless WebP or one with an alpha plane decodes every pixel - so for those the full size
    /// is what the decode budget must be tested against. Read from the file's own header, which is as
    /// attacker-chosen as the dimensions, but only ever to allow less memory than those dimensions imply.
    /// </remarks>
    internal static class ScaledDecode
    {
        // Every JPEG segment a decoder reads before the first scan fits within this; a file that has not
        // reached its first scan by then is not one this answers yes for.
        private const int MaxJpegHeaderBytes = 1024 * 1024;

        // JPEG marker codes, the byte after 0xFF.
        private const int StartOfFrameBaseline = 0xC0;
        private const int StartOfFrameExtended = 0xC1;
        private const int DefineHuffmanTable = 0xC4;
        private const int JpegExtension = 0xC8;
        private const int DefineArithmeticCoding = 0xCC;
        private const int StartOfFrameLast = 0xCF;
        private const int FirstRestart = 0xD0;
        private const int LastRestart = 0xD7;
        private const int StartOfImage = 0xD8;
        private const int StartOfScan = 0xDA;
        private const int Temporary = 0x01;

        /// <summary>
        /// The format the stream is, when it is one whose decoder works a row at a time; otherwise null.
        /// </summary>
        /// <remarks>
        /// Reads from the start of the stream and leaves it at the start, so it runs on the stream the codec
        /// is then created from rather than on a second open of the file, which could read other bytes.
        /// </remarks>
        public static SKEncodedImageFormat? ReadBoundedLayout(Stream stream)
        {
            var first = stream.ReadByte();
            stream.Position = 0;

            SKEncodedImageFormat? layout = first switch
            {
                0xFF when IsSingleScanSequentialJpeg(stream) => SKEncodedImageFormat.Jpeg,
                'R' when IsSimpleLossyWebp(stream) => SKEncodedImageFormat.Webp,
                _ => null,
            };

            stream.Position = 0;

            return layout;
        }

        internal static bool IsSingleScanSequentialJpeg(Stream stream)
        {
            if (stream.ReadByte() != 0xFF || stream.ReadByte() != StartOfImage)
            {
                return false;
            }

            var frameComponents = -1;

            while (stream.Position < MaxJpegHeaderBytes)
            {
                var marker = ReadMarker(stream);

                if (marker < 0)
                {
                    return false;
                }

                // Markers that carry no length: the start-of-image again, the restart markers, TEM.
                if (marker is StartOfImage or Temporary or (>= FirstRestart and <= LastRestart))
                {
                    continue;
                }

                var length = (stream.ReadByte() << 8) | stream.ReadByte();

                if (length < 2)
                {
                    return false;
                }

                var segmentEnd = stream.Position + length - 2;

                switch (marker)
                {
                    // Baseline and extended sequential, Huffman-coded: the only frames decoded a row at a time.
                    case StartOfFrameBaseline or StartOfFrameExtended:
                        if (frameComponents >= 0)
                        {
                            return false;
                        }

                        // Past the sample precision (1 byte), the height and the width (2 each), to Nf.
                        stream.Position += 5;
                        frameComponents = stream.ReadByte();
                        break;

                    // Every other start-of-frame: progressive, lossless, hierarchical, arithmetic.
                    case > StartOfFrameExtended and <= StartOfFrameLast
                        and not DefineHuffmanTable and not JpegExtension and not DefineArithmeticCoding:
                        return false;

                    // The first scan: one that leaves a component out means more scans, and a whole-image buffer.
                    // Its first byte, Ns, is how many components it carries.
                    case StartOfScan:
                        return frameComponents > 0 && stream.ReadByte() == frameComponents;
                }

                stream.Position = segmentEnd;
            }

            return false;
        }

        internal static bool IsSimpleLossyWebp(Stream stream)
        {
            Span<byte> header = stackalloc byte[16];

            return stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) == header.Length
                && header[..4].SequenceEqual("RIFF"u8)
                && header[8..12].SequenceEqual("WEBP"u8)
                // "VP8 " (with the space) is the simple lossy format; "VP8L" is lossless and "VP8X" extended.
                && header[12..16].SequenceEqual("VP8 "u8);
        }

        // The marker code after one or more 0xFF fill bytes, or -1 at the end of the stream or on a byte
        // that is not a marker - which, before the first scan, means the file is not laid out as a JPEG.
        private static int ReadMarker(Stream stream)
        {
            if (stream.ReadByte() != 0xFF)
            {
                return -1;
            }

            int code;

            // Capped like the header itself: a file of nothing but fill bytes is not read to its end.
            do
            {
                code = stream.ReadByte();
            }
            while (code == 0xFF && stream.Position < MaxJpegHeaderBytes);

            return code is < 0 or 0x00 or 0xFF ? -1 : code;
        }
    }
}
