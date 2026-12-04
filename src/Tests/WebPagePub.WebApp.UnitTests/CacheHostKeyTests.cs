using WebPagePub.Web.Helpers;
using Xunit;

namespace WebPagePub.WebApp.UnitTests
{
    // Cached pages hold absolute links built from the request host (canonical, og:url). A page first
    // loaded over the onion address must never be served to clearnet visitors or search engines.
    public class CacheHostKeyTests
    {
        [Theory]
        [InlineData("blog.monerica.com", false)]
        [InlineData("www.example.com:443", false)]
        [InlineData("73iamr5zq7wluj6akqqwn3e2xbe35nvdniqeabt2x335fopavjkk7bad.onion", true)]
        [InlineData("ABCDEF.ONION", true)]
        [InlineData("abcdef.onion:80", true)]
        [InlineData("abcdef.onion.", true)]
        [InlineData("onion.example.com", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void IsOnionHost_OnlyForOnionAddresses(string? host, bool expected) =>
            Assert.Equal(expected, CacheHelper.IsOnionHost(host));

        [Fact]
        public void OnionRequests_GetTheirOwnCacheEntry_ClearnetKeyIsUnchanged()
        {
            var key = CacheHelper.GetPageCacheKey("articles", "best-monero-wallet");

            Assert.Equal(key, CacheHelper.ForHost(key, "blog.monerica.com"));
            Assert.Equal(key + CacheHelper.OnionSuffix, CacheHelper.ForHost(key, "abcdef.onion"));
            Assert.NotEqual(CacheHelper.ForHost(key, "blog.monerica.com"), CacheHelper.ForHost(key, "abcdef.onion"));
        }
    }
}
