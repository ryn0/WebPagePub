using System;
using System.IO;
using ImageMagick;
using WebPagePub.Core.Utilities;
using Xunit;

namespace WebPagePub.Core.UnitTests.UtilitiesTests
{
    public class ImageUtilitiesTests
    {
        [Fact]
        public void Rotate90Degrees_ShouldRotateImageCorrectly()
        {
            // Arrange — build a 2x3 image with a distinct color at each pixel.
            // Layout (x, y):
            //   (0,0)=Red    (1,0)=Green
            //   (0,1)=Blue   (1,1)=Yellow
            //   (0,2)=White  (1,2)=Black
            using var original = new MagickImage(MagickColors.Black, 2, 3);
            using (var pixels = original.GetPixels())
            {
                pixels.SetPixel(0, 0, Rgba(MagickColors.Red));
                pixels.SetPixel(1, 0, Rgba(MagickColors.Green));
                pixels.SetPixel(0, 1, Rgba(MagickColors.Blue));
                pixels.SetPixel(1, 1, Rgba(MagickColors.Yellow));
                pixels.SetPixel(0, 2, Rgba(MagickColors.White));
                pixels.SetPixel(1, 2, Rgba(MagickColors.Black));
            }

            using var input = new MemoryStream(original.ToByteArray(MagickFormat.Png));

            // Act
            using var resultStream = ImageUtilities.Rotate90Degrees(input);
            using var result = new MagickImage(resultStream);

            // Assert — after 90° clockwise rotation, the 2x3 becomes 3x2:
            //   (0,0)=White  (1,0)=Blue    (2,0)=Red
            //   (0,1)=Black  (1,1)=Yellow  (2,1)=Green
            Assert.Equal(MagickFormat.Png, result.Format);
            Assert.Equal(3u, result.Width);
            Assert.Equal(2u, result.Height);
            Assert.Equal(MagickColors.White, ColorAt(result, 0, 0));
            Assert.Equal(MagickColors.Blue, ColorAt(result, 1, 0));
            Assert.Equal(MagickColors.Red, ColorAt(result, 2, 0));
            Assert.Equal(MagickColors.Black, ColorAt(result, 0, 1));
            Assert.Equal(MagickColors.Yellow, ColorAt(result, 1, 1));
            Assert.Equal(MagickColors.Green, ColorAt(result, 2, 1));
        }

        [Fact]
        public void Rotate90Degrees_KeepsJpegAsJpeg()
        {
            using var original = new MagickImage(MagickColors.Orange, 40, 20);
            using var input = new MemoryStream(original.ToByteArray(MagickFormat.Jpeg));

            using var resultStream = ImageUtilities.Rotate90Degrees(input);
            using var result = new MagickImage(resultStream);

            Assert.Equal(MagickFormat.Jpeg, result.Format);
            Assert.Equal(20u, result.Width);
            Assert.Equal(40u, result.Height);
        }

        [Fact]
        public void Rotate90Degrees_WithNullStream_ShouldThrowArgumentNullException()
        {
            Stream nullStream = null;
            Assert.Throws<ArgumentNullException>(() => ImageUtilities.Rotate90Degrees(nullStream));
        }

        [Fact]
        public void ScaleImage_WithImageSmallerThanMaxDimensions_ShouldReturnOriginalBytes()
        {
            // Arrange
            using var original = new MagickImage(MagickColors.White, 50, 50);
            var bytes = original.ToByteArray(MagickFormat.Png);
            using var input = new MemoryStream(bytes);

            // Act
            using var resultStream = ImageUtilities.ScaleImage(input, 100, 100);

            // Assert — passed through untouched (no re-encode)
            Assert.Equal(bytes, resultStream.ToArray());
        }

        [Theory]
        [InlineData(100, 50, 50, 100, 50, 25)] // width is the binding constraint
        [InlineData(50, 100, 100, 50, 25, 50)] // height is the binding constraint
        public void ScaleImage_ScalesProportionally(int w, int h, int maxW, int maxH, int expectW, int expectH)
        {
            // Arrange
            using var original = new MagickImage(MagickColors.White, (uint)w, (uint)h);
            using var input = new MemoryStream(original.ToByteArray(MagickFormat.Png));

            // Act
            using var resultStream = ImageUtilities.ScaleImage(input, maxW, maxH);
            using var result = new MagickImage(resultStream);

            // Assert
            Assert.Equal(MagickFormat.Png, result.Format);
            Assert.Equal((uint)expectW, result.Width);
            Assert.Equal((uint)expectH, result.Height);
        }

        [Fact]
        public void ScaleImage_WithNullStream_ShouldThrowArgumentNullException()
        {
            Stream nullStream = null;
            Assert.Throws<ArgumentNullException>(() => ImageUtilities.ScaleImage(nullStream, 100, 100));
        }

        private static ushort[] Rgba(MagickColor c) => new[] { c.R, c.G, c.B, c.A };

        private static IMagickColor<ushort> ColorAt(MagickImage image, int x, int y)
        {
            using var pixels = image.GetPixels();
            return pixels.GetPixel(x, y).ToColor();
        }
    }
}
