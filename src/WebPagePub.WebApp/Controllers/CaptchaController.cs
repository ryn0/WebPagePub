// Controllers/CaptchaController.cs
using System.Security.Cryptography;
using ImageMagick;
using ImageMagick.Drawing;
using Microsoft.AspNetCore.Mvc;

namespace WebPagePub.Web.Controllers
{
    [Route("captcha")]
    public class CaptchaController : Controller
    {
        private const int Width = 150;
        private const int Height = 50;
        private const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

        // Bold sans-serif font file, resolved once. Drawn with Magick.NET (ImageSharp was
        // dropped 2026-11-28: its security fixes need a paid license key).
        private static readonly string CaptchaFontPath = FindFont();

        [HttpGet("image")]
        [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
        public IActionResult Image([FromQuery] string? ctx = "default")
        {
            // 1) generate a 6-char code (A-Z 2-9, skip confusing chars)
            string code = string.Concat(Enumerable.Range(0, 6)
                .Select(_ => Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)]));

            // 2) stash in session (both ctx-specific and legacy fallback key)
            string keyCtx = $"CaptchaCode:{(string.IsNullOrWhiteSpace(ctx) ? "default" : ctx)}";
            this.HttpContext.Session.SetString(keyCtx, code);
            this.HttpContext.Session.SetString("CaptchaCode", code);

            // 3) render and return a basic PNG
            return this.File(RenderPng(code), "image/png");
        }

        /// <summary>Draws the code centered on white with light-gray noise lines.</summary>
        /// <returns>PNG bytes.</returns>
        public static byte[] RenderPng(string code)
        {
            using var image = new MagickImage(MagickColors.White, Width, Height);

            var noise = new Drawables().StrokeColor(MagickColors.LightGray).StrokeWidth(1);
            for (int i = 0; i < 8; i++)
            {
                noise.Line(
                    RandomNumberGenerator.GetInt32(0, Width),
                    RandomNumberGenerator.GetInt32(0, Height),
                    RandomNumberGenerator.GetInt32(0, Width),
                    RandomNumberGenerator.GetInt32(0, Height));
            }

            noise.Draw(image);

            new Drawables()
                .Font(CaptchaFontPath)
                .FontPointSize(24)
                .FillColor(MagickColors.Black)
                .StrokeColor(MagickColors.Transparent)
                .Gravity(Gravity.Center)
                .Text(0, 0, code)
                .Draw(image);

            return image.ToByteArray(MagickFormat.Png);
        }

        private static string FindFont()
        {
            string[] candidates =
            {
                "/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf",            // Debian/Ubuntu (fonts-dejavu)
                "/usr/share/fonts/truetype/liberation/LiberationSans-Bold.ttf",    // fonts-liberation
                "/usr/share/fonts/truetype/noto/NotoSans-Bold.ttf",
                "/usr/share/fonts/dejavu-sans-fonts/DejaVuSans-Bold.ttf",          // RHEL/Fedora
                "/Library/Fonts/Arial Bold.ttf",                                    // macOS
                "C:\\Windows\\Fonts\\arialbd.ttf",                                  // Windows
            };

            return candidates.FirstOrDefault(System.IO.File.Exists)
                ?? throw new InvalidOperationException(
                    "No captcha font found. On Debian/Ubuntu install: sudo apt install fonts-dejavu");
        }
    }
}
