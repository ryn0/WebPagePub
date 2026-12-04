using WebPagePub.Data.Models.Db;

namespace WebPagePub.Web.Helpers
{
    public class CacheHelper
    {
        public static string GetPageCacheKey(
                                string? sectionKey = null,
                                string? pageKey = null,
                                int pageNumber = 1,
                                string? tagKey = null)
        {
            sectionKey ??= string.Empty;
            pageKey ??= string.Empty;
            tagKey ??= string.Empty;

            var cacheKey = $"{tagKey}/{sectionKey}/{pageKey}/{pageNumber}".ToLower();

            return cacheKey;
        }

        /// <summary>Added to a page cache key for requests that arrive on the onion address.</summary>
        public const string OnionSuffix = "|onion";

        /// <summary>
        /// Cached pages, the sitemap and llms.txt contain absolute links built from the request host
        /// (canonical, og:url, breadcrumbs). Tor visitors therefore get their own cached copy: without
        /// this, a page first loaded over the onion address was served to everyone, search engines
        /// included, with the onion address as its canonical URL.
        /// </summary>
        public static string ForHost(string cacheKey, string? host) =>
            IsOnionHost(host) ? cacheKey + OnionSuffix : cacheKey;

        public static bool IsOnionHost(string? host)
        {
            if (string.IsNullOrWhiteSpace(host))
            {
                return false;
            }

            var name = host.Trim();
            var colon = name.LastIndexOf(':');
            if (colon > 0)
            {
                name = name[..colon];
            }

            return name.TrimEnd('.').EndsWith(".onion", System.StringComparison.OrdinalIgnoreCase);
        }

        public static string GetPageCacheKey(SitePageSection sitePageSection)
        {
            var cacheKey = $"sitepagesection-{sitePageSection.Key}".ToLower();

            return cacheKey;
        }

        public static string GetLinkCacheKey(string key)
        {
            var cacheKey = $"link-{key}".ToLower();

            return cacheKey;
        }
    }
}
