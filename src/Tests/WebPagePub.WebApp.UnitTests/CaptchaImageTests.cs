using ImageMagick;
using WebPagePub.Web.Controllers;
using Xunit;

namespace WebPagePub.WebApp.UnitTests
{
    public class CaptchaImageTests
    {
        [Fact]
        public void RenderPng_ProducesA150x50PngWithDarkText()
        {
            var bytes = CaptchaController.RenderPng("AB23CD");

            using var image = new MagickImage(bytes);
            Assert.Equal(MagickFormat.Png, image.Format);
            Assert.Equal(150u, image.Width);
            Assert.Equal(50u, image.Height);

            // The code is drawn in black: the image must contain clearly dark pixels.
            using var pixels = image.GetPixels();
            var dark = 0;
            for (var y = 0; y < (int)image.Height; y++)
            {
                for (var x = 0; x < (int)image.Width; x++)
                {
                    var c = pixels.GetPixel(x, y).ToColor()!;
                    if (c.R < 16000 && c.G < 16000 && c.B < 16000)
                    {
                        dark++;
                    }
                }
            }

            Assert.True(dark > 100, $"only {dark} dark pixels: text was not drawn");
        }
    }
}
