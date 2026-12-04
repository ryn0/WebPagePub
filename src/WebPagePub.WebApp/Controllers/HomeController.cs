using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Schema.NET;
using WebPagePub.Core;
using WebPagePub.Data.Constants;
using WebPagePub.Data.Enums;
using WebPagePub.Data.Models;
using WebPagePub.Data.Models.Db;
using WebPagePub.Data.Repositories.Interfaces;
using WebPagePub.Services;
using WebPagePub.Services.Interfaces;
using WebPagePub.Services.Models.Sponsors;
using WebPagePub.Web.Helpers;
using WebPagePub.Web.Models;
using WebPagePub.WebApp.Helpers;
using WebPagePub.WebApp.Models;
using WebPagePub.WebApp.Models.Author;
using WebPagePub.WebApp.Models.SitePage;
using WebPagePub.WebApp.Models.StructuredData;

namespace WebPagePub.Web.Controllers
{
    // todo: cache keys which are retrieved for lookups
    public class HomeController : Controller
    {
        // rough sizing for entries (units ≈ bytes; doesn't need to be exact)
        private const long DefaultPageEntrySize = 128 * 1024; // 128 KB in byte
        private const long DefaultSectionEntrySize = 8 * 1024;   // ~8 KB per section

        private const long AdsHtmlEntrySize = 16 * 1024; // ~16 KB rough sizing
        private static readonly TimeSpan AdsHtmlCacheDuration = TimeSpan.FromMinutes(5);

        private static readonly TimeSpan CacheSlidingExpiry = TimeSpan.FromMinutes(IntegerConstants.PageCachingMinutes);

        private readonly ISpamFilterService spamFilterService;
        private readonly ISitePageCommentRepository sitePageCommentRepository;
        private readonly ISitePageRepository sitePageRepository;
        private readonly ISitePageSectionRepository sitePageSectionRepository;
        private readonly ISitePageTagRepository sitePageTagRepository;
        private readonly ITagRepository tagRepository;
        private readonly IMemoryCache memoryCache;
        private readonly ICacheService cacheService;
        private readonly IHttpContextAccessor accessor;
        private readonly ICaptchaService captcha;
        private readonly ISnippetFetcher snippetFetcher;
        private readonly ISponsorJsonClient sponsorJsonClient;

        public HomeController(
            IHttpContextAccessor accessor,
            ISpamFilterService spamFilterService,
            ISitePageCommentRepository stePageCommentRepository,
            ISitePageRepository sitePageRepository,
            ISitePageSectionRepository sitePageSectionRepository,
            ISitePageTagRepository sitePageTagRepository,
            ITagRepository tagRepository,
            IMemoryCache memoryCache,
            ICacheService cacheService,
            ICaptchaService captcha,
            ISnippetFetcher snippetFetcher,
            ISponsorJsonClient sponsorJsonClient)
        {
            this.accessor = accessor;
            this.spamFilterService = spamFilterService;
            this.sitePageCommentRepository = stePageCommentRepository;
            this.sitePageRepository = sitePageRepository;
            this.sitePageSectionRepository = sitePageSectionRepository;
            this.sitePageTagRepository = sitePageTagRepository;
            this.tagRepository = tagRepository;
            this.memoryCache = memoryCache;
            this.cacheService = cacheService;
            this.captcha = captcha;
            this.snippetFetcher = snippetFetcher;
            this.sponsorJsonClient = sponsorJsonClient;
        }

        [HttpGet]
        public IActionResult Index()
        {
            var homeSection = this.sitePageSectionRepository.GetHomeSection();

            if (homeSection == null)
            {
                return this.Show404Page();
            }

            var homePage = this.sitePageRepository.GetSectionHomePage(homeSection.SitePageSectionId);

            if (homePage == null)
            {
                return this.Show404Page();
            }

            return this.CatchAllRequests(homeSection.Key, homePage.Key);
        }

        [Route("{sectionKey}/page/{pageNumber}")]
        [HttpGet]
        public IActionResult SectionPage(string sectionKey, int pageNumber = 1)
        {
            var section = this.sitePageSectionRepository.Get(sectionKey);
            if (section == null)
            {
                return this.Show404Page();
            }

            var homePage = this.sitePageRepository.GetSectionHomePage(section.SitePageSectionId);
            if (homePage == null)
            {
                return this.Show404Page();
            }

            return this.CatchAllRequests(sectionKey, homePage.Key, false, pageNumber);
        }

        [Route("tag/{tagName}/page/{pageNumber}")]
        [HttpGet]
        public IActionResult TagPage(string tagName, int pageNumber = 1)
        {
            var homeSection = this.sitePageSectionRepository.GetHomeSection();
            if (homeSection == null)
            {
                return this.Show404Page();
            }

            var homePage = this.sitePageRepository.GetSectionHomePage(homeSection.SitePageSectionId);
            if (homePage == null)
            {
                return this.Show404Page();
            }

            return this.CatchAllRequests(
                        tagKey: tagName,
                        pageKey: homePage.Key,
                        isPreview: false,
                        pageNumber: pageNumber);
        }

        [Route("tag/{tagName}")]
        [HttpGet]
        public IActionResult TagPage(string tagName)
        {
            var homeSection = this.sitePageSectionRepository.GetHomeSection();
            var homePage = this.sitePageRepository.GetSectionHomePage(homeSection.SitePageSectionId);

            if (homePage == null)
            {
                return this.Show404Page();
            }

            return this.CatchAllRequests(
                        tagKey: tagName,
                        pageKey: homePage.Key,
                        isPreview: false);
        }

        [Route("{sectionKey}/{pageKey}")]
        [HttpGet]
        public IActionResult Index(string sectionKey, string pageKey)
        {
            return this.CatchAllRequests(sectionKey, pageKey);
        }

        [Route("{sectionKey}")]
        [HttpGet]
        public IActionResult Index(string sectionKey)
        {
            var section = this.sitePageSectionRepository.Get(sectionKey);

            if (section == null)
            {
                return this.Show404Page();
            }

            var homePage = this.sitePageRepository.GetSectionHomePage(section.SitePageSectionId);

            if (homePage == null)
            {
                return this.Show404Page();
            }

            return this.CatchAllRequests(sectionKey, homePage.Key);
        }

        [Route(StringConstants.PreviewKey + "/{sitePageId}")]
        [HttpGet]
        [Microsoft.AspNetCore.Authorization.Authorize(Roles = WebPagePub.Data.Constants.StringConstants.AdminRole)]
        public IActionResult Preview(int sitePageId)
        {
            var dbModel = this.sitePageRepository.Get(sitePageId);
            var siteSection = this.sitePageSectionRepository.Get(dbModel.SitePageSectionId);

            return this.CatchAllRequests(siteSection.Key, dbModel.Key, true);
        }

        [Route(StringConstants.Tags)]
        [HttpGet]
        public IActionResult Tags()
        {
            var allSitePageTags = this.sitePageTagRepository.GetTagsForLivePages();
            var allTags = this.tagRepository.GetAll();

            allTags = allTags.OrderBy(x => x.Name).ToList();

            var sb = new StringBuilder();

            sb.AppendLine("<ul>");
            foreach (var tag in allTags)
            {
                if (allSitePageTags.FirstOrDefault(x => x.TagId == tag.TagId) != null)
                {
                    var totalTagged = allSitePageTags.Count(x => x.TagId == tag.TagId);
                    sb.Append("<li>");
                    sb.AppendFormat(@"<a href=""/tag/{0}"">{1}</a> ({2})", tag.Key, tag.Name, totalTagged);
                    sb.Append("</li>");
                    sb.AppendLine();
                }
            }

            sb.AppendLine("</ul>");

            var title = "Tags";
            var sitePage = new SitePageDisplayModel(this.cacheService);
            this.ViewData["Title"] = title;
            sitePage.PageContent.Title = title;
            sitePage.PageContent.PageHeader = title;
            sitePage.PageContent.Content = sb.ToString();

            return this.View(sitePage);
        }

        [HttpPost]
        public IActionResult Comment(SitePageCommentModel model)
        {
            var existingComment = this.sitePageCommentRepository.Get(model.RequestId);
            if (existingComment != null)
            {
                return this.View("Commented");
            }

            if (!this.ModelState.IsValid)
            {
                return this.View("CommentError");
            }

            if (!this.captcha.IsValid(this.Request))
            {
                return this.View("CommentError");
            }

            if (LinkChecker.ContainsLink(model.Comment))
            {
                return this.View("Commented");
            }

            var context = this.accessor.HttpContext ??
                throw new InvalidOperationException("HttpContext is not available.");
            var ipAddress = context.Connection.RemoteIpAddress?.ToString();
            if (string.IsNullOrEmpty(ipAddress))
            {
                throw new InvalidOperationException("IP address is not available.");
            }

            if (this.spamFilterService.IsBlocked(ipAddress))
            {
                return this.BadRequest();
            }

            // Rule-based spam check: spam is filed as Spam (still visible to the admin under
            // Comment Management) instead of piling up in the moderation list.
            var spamVerdict = WebPagePub.Core.Utilities.CommentSpamFilter.Evaluate(
                model.Name,
                model.Email,
                model.Website,
                model.Comment,
                this.Request.HasFormContentType ? this.Request.Form["contact_me_by_fax"].ToString() : null);

            this.sitePageCommentRepository.Create(new SitePageComment()
            {
                Comment = model.Comment.Trim(),
                Email = model.Email.Trim(),
                CommentStatus = spamVerdict.IsSpam ? CommentStatus.Spam : CommentStatus.AwaitingModeration,
                Name = model.Name.Trim(),
                RequestId = model.RequestId,
                IpAddress = ipAddress,
                SitePageId = model.SitePageId,
                WebSite = model.Website?.Trim()
            });

            return this.View("Commented");
        }

        private static void SetPagingText(int pageNumber, SitePageDisplayModel displayModel)
        {
            var pagingFormat = "{0} - Page: {1}";

            displayModel.PageContent.Title =
                string.Format(pagingFormat, displayModel.PageContent.Title, pageNumber);

            if (string.IsNullOrWhiteSpace(displayModel.PageContent.MetaDescription))
            {
                displayModel.PageContent.MetaDescription = displayModel.PageContent.Title;
            }
            else
            {
                displayModel.PageContent.MetaDescription =
                string.Format(pagingFormat, displayModel.PageContent.MetaDescription, pageNumber);
            }
        }

        private static string SetAuthorName(Data.Models.Db.Author author)
        {
            if (author == null ||
               (author.FirstName == null ||
               author.LastName == null))
            {
                return string.Empty;
            }

            return string.Format("{0} {1}", author.FirstName, author.LastName);
        }

        private static string ConvertBlobToCdnUrl(string blobPrefix, string cdnPrefix, string blobUrl)
        {
            if (string.IsNullOrWhiteSpace(blobPrefix) ||
                string.IsNullOrWhiteSpace(cdnPrefix) ||
                string.IsNullOrWhiteSpace(blobUrl))
            {
                return string.Empty; // Return an empty string instead of null
            }

            return blobUrl.Replace(blobPrefix, cdnPrefix);
        }

        private static void LoadPhotos(SitePage sitePage, string blobPrefix, string cdnPrefix, SitePageContentModel displayModel)
        {
            sitePage.Photos = sitePage.Photos.OrderBy(x => x.Rank).ToList();

            foreach (var photo in sitePage.Photos)
            {
                displayModel.Photos.Add(new SitePagePhotoModel()
                {
                    Description = photo.Description,
                    IsDefault = photo.IsDefault,
                    PhotoOriginalCdnUrl = ConvertBlobToCdnUrl(blobPrefix, cdnPrefix, photo.PhotoOriginalUrl),
                    PhotoOriginalUrl = photo.PhotoOriginalUrl,
                    PhotoFullScreenCdnUrl = ConvertBlobToCdnUrl(blobPrefix, cdnPrefix, photo.PhotoFullScreenUrl),
                    PhotoFullScreenUrl = photo.PhotoFullScreenUrl,
                    PhotoPreviewCdnUrl = ConvertBlobToCdnUrl(blobPrefix, cdnPrefix, photo.PhotoPreviewUrl),
                    PhotoPreviewUrl = photo.PhotoPreviewUrl,
                    PhotoThumbCdnUrl = ConvertBlobToCdnUrl(blobPrefix, cdnPrefix, photo.PhotoThumbUrl),
                    PhotoThumbUrl = photo.PhotoThumbUrl,
                    SitePagePhotoId = photo.SitePagePhotoId,
                    Title = photo.Title
                });
            }
        }

        private static SitePageContentModel CreateDisplayModel(
            SitePageSection sitePageSection,
            SitePage sitePage,
            string blobPrefix,
            string cdnPrefix,
            Uri canonicalUrl,
            SitePagePhoto? defaultPhotoUrl)
        {
            string? originalUrl = defaultPhotoUrl?.PhotoFullScreenUrl;
            string? thumbUrl = defaultPhotoUrl?.PhotoThumbUrl;

            return new SitePageContentModel()
            {
                BreadcrumbName = sitePage.BreadcrumbName,
                Title = sitePage.Title,
                PageHeader = sitePage.PageHeader,
                MetaDescription = sitePage.MetaDescription,
                Content = sitePage.Content,
                LastUpdatedDateTimeUtc = sitePage.UpdateDate ?? sitePage.CreateDate,
                PublishedDateTimeUtc = sitePage.PublishDateTimeUtc,
                CanonicalUrl = canonicalUrl.ToString(),
                PhotoOriginalUrl = originalUrl != null ? ConvertBlobToCdnUrl(blobPrefix, cdnPrefix, originalUrl) : string.Empty,
                PhotoUrlHeight = defaultPhotoUrl?.PhotoFullScreenUrlHeight ?? 0,
                PhotoUrlWidth = defaultPhotoUrl?.PhotoFullScreenUrlWidth ?? 0,
                MetaKeywords = sitePage.MetaKeywords,
                UrlPath = UrlBuilder.BlogUrlPath(sitePageSection.Key, sitePage.Key),
                Key = sitePage.Key,
                SectionKey = sitePageSection.Key,
                DefaultPhotoThumbCdnUrl = thumbUrl != null ? ConvertBlobToCdnUrl(blobPrefix, cdnPrefix, thumbUrl) : string.Empty,
                ExcludePage = sitePage.ExcludePageFromSiteMapXml
            };
        }

        /// <summary>
        /// Rewrites common relative URL patterns inside an HTML/CSS snippet to absolute URLs
        /// based on the provided baseUri's origin (scheme + host + port).
        /// Handles href/src/action, srcset, css url(...), and "~/path".
        /// </summary>
        private static string RewriteRelativeUrlsToAbsolute(string html, Uri baseUri)
        {
            if (string.IsNullOrEmpty(html))
            {
                return string.Empty;
            }

            var origin = baseUri.GetLeftPart(UriPartial.Authority);

            // 1) href/src/action with double quotes: attr="/path"
            html = Regex.Replace(
                html,
                @"\b(href|src|action)\s*=\s*""\s*(/[^""]*)""",
                m => $"{m.Groups[1].Value}=\"{origin}{m.Groups[2].Value}\"",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

            // 2) href/src/action with single quotes: attr='/path'
            html = Regex.Replace(
                html,
                @"\b(href|src|action)\s*=\s*'\s*(/[^']*)'",
                m => $"{m.Groups[1].Value}='{origin}{m.Groups[2].Value}'",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

            // 3) Tilde-root variants: attr="~/path" or attr='~/path'
            html = Regex.Replace(
                html,
                @"\b(href|src|action)\s*=\s*""\s*~(/[^""]*)""",
                m => $"{m.Groups[1].Value}=\"{origin}{m.Groups[2].Value}\"",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            html = Regex.Replace(
                html,
                @"\b(href|src|action)\s*=\s*'\s*~(/[^']*)'",
                m => $"{m.Groups[1].Value}='{origin}{m.Groups[2].Value}'",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

            // 4) srcset: multiple candidates, e.g. "/img 1x, /img@2x 2x"
            html = Regex.Replace(
                html,
                @"\bsrcset\s*=\s*""([^""]+)""",
                m => $"srcset=\"{RewriteSrcSetCandidates(m.Groups[1].Value, origin)}\"",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            html = Regex.Replace(
                html,
                @"\bsrcset\s*=\s*'([^']+)'",
                m => $"srcset='{RewriteSrcSetCandidates(m.Groups[1].Value, origin)}'",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

            // 5) CSS url(/path) inside <style> or inline styles
            html = Regex.Replace(
                html,
                @"url\(\s*(['""]?)(/[^)'""]+)\1\s*\)",
                m => $"url({m.Groups[1].Value}{origin}{m.Groups[2].Value}{m.Groups[1].Value})",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

            return html;
        }

        private static string RewriteSrcSetCandidates(string srcsetValue, string origin)
        {
            // srcset: comma-separated candidates; each is: URL [descriptor]
            // We upgrade any candidate whose URL starts with "/" or "~/".
            var parts = srcsetValue.Split(',');
            for (int i = 0; i < parts.Length; i++)
            {
                var cand = parts[i].Trim();
                if (string.IsNullOrEmpty(cand))
                {
                    continue;
                }

                // split on first whitespace to separate URL from descriptor (e.g., "2x", "480w")
                var firstSpace = cand.IndexOf(' ');
                string urlPart, descriptorPart;

                if (firstSpace >= 0)
                {
                    urlPart = cand.Substring(0, firstSpace).Trim();
                    descriptorPart = cand.Substring(firstSpace).Trim();
                }
                else
                {
                    urlPart = cand.Trim();
                    descriptorPart = string.Empty;
                }

                if (urlPart.StartsWith("~/"))
                {
                    urlPart = origin + urlPart.Substring(1); // "~/" -> "/"
                }
                else if (urlPart.StartsWith("/"))
                {
                    urlPart = origin + urlPart;
                }

                parts[i] = string.IsNullOrEmpty(descriptorPart) ? urlPart : $"{urlPart} {descriptorPart}";
            }

            return string.Join(", ", parts);
        }

        private static WebApp.Models.StructuredData.Author SetAuthor(Data.Models.Db.Author author)
        {
            if (author == null)
            {
                return new WebApp.Models.StructuredData.Author();
            }

            var authorItem = new AuthorItem(author.AuthorId, author.FirstName, author.LastName);
            var structuredDataAuthor = new WebApp.Models.StructuredData.Author()
            {
                Name = authorItem.FullName,
            };

            return structuredDataAuthor;
        }

        private IActionResult CatchAllRequests(
                                string? sectionKey = null,
                                string? pageKey = null,
                                bool isPreview = false,
                                int pageNumber = 1,
                                string? tagKey = null)
        {
            sectionKey ??= string.Empty;
            pageKey ??= string.Empty;
            tagKey ??= string.Empty;

            // Page 0, negative pages and numbers so large the paging math would overflow are never real.
            if (pageNumber < 1 || pageNumber > int.MaxValue / WebApp.Constants.IntegerConstants.AmountPerPage)
            {
                return this.Show404Page();
            }

            var cacheKey = CacheHelper.ForHost(
                CacheHelper.GetPageCacheKey(sectionKey, pageKey, pageNumber, tagKey), this.Request.Host.Value);
            var model = this.memoryCache.Get<SitePageDisplayModel>(cacheKey);

            if (model == null)
            {
                if (string.IsNullOrWhiteSpace(tagKey))
                {
                    model = this.GetPageContentForRequest(sectionKey, pageKey, tagKey, pageNumber, isPreview);
                }
                else
                {
                    model = this.CreateDisplayListModel(tagKey: tagKey, pageNumber: pageNumber);
                }

                if (model != null && this.IsHomePagePathDuplicateContent(sectionKey, model))
                {
                    return this.RedirectPermanent("~/");
                }

                // Only real pages are cached. A miss (made-up address, unknown tag, page number past
                // the end) used to be stored as a full 128 KB entry, so about 1,600 junk requests
                // pushed every real page out of the size-limited cache. Misses now cost a lookup each
                // time instead, which is cheap next to rebuilding every real page.
                if (model != null)
                {
                    // ENFORCE: 20-min sliding + size for global cache limit (~200 MB)
                    var options = new MemoryCacheEntryOptions()
                        .SetSlidingExpiration(CacheSlidingExpiry)
                        .SetPriority(CacheItemPriority.Normal)
                        .SetSize(DefaultPageEntrySize);

                    this.memoryCache.Set(cacheKey, model, options);
                }
            }

            if (model == default ||
                (!isPreview && !model.IsLive && string.IsNullOrWhiteSpace(tagKey)) ||
                (!isPreview && model.IsLive && model.PageContent.PublishedDateTimeUtc > DateTime.UtcNow))
            {
                return this.Show404Page();
            }

            if (this.IsHomePagePathDuplicateContent(sectionKey, model))
            {
                return this.RedirectPermanent("~/");
            }

            if (this.IsSectionPagePathDuplicateContent(model))
            {
                return this.RedirectPermanent(string.Format("~/{0}", model.SectionKey));
            }

            this.ViewData["Title"] = model.PageContent.Title;
            this.ViewData["PhotoUrl"] = model.PageContent.PhotoOriginalUrl;
            this.ViewData["PhotoUrlWidth"] = model.PageContent.PhotoUrlWidth;
            this.ViewData["PhotoUrlHeight"] = model.PageContent.PhotoUrlHeight;
            this.ViewData["MetaDescription"] = model.PageContent.MetaDescription;
            this.ViewData[WebApp.Constants.StringConstants.CanonicalUrl] = model.PageContent.CanonicalUrl;
            this.ViewData["ExcludePage"] = model.PageContent.ExcludePage;
            this.ViewData[WebApp.Constants.StringConstants.ArticleJson] = model.ArticleSchema;
            this.ViewData[WebApp.Constants.StringConstants.FaqJson] = model.FaqSchema;

            if (model.PageContent.LastUpdatedDateTimeUtc == DateTime.MinValue ||
                ((model.PageType == PageType.PageList || model.PageType == PageType.PageListWithSideBarAdNetwork) && model.Items.Count > 0))
            {
                this.ViewData[WebApp.Constants.StringConstants.ArticlePublishTime] = model.Items
                                                                                          .OrderByDescending(x => x.PublishedDateTimeUtc)
                                                                                          .First()
                                                                                          .LastUpdatedDateTimeUtcIso;
            }
            else
            {
                this.ViewData[WebApp.Constants.StringConstants.ArticlePublishTime] = model.PageContent.LastUpdatedDateTimeUtcIso;
            }

            if (this.ViewData[WebApp.Constants.StringConstants.CanonicalUrl] == null)
            {
                var currentDomain = UrlHelper.GetCurrentDomain(this.HttpContext);
                this.ViewData[WebApp.Constants.StringConstants.CanonicalUrl] =
                    string.Format("{0}{1}", currentDomain, this.HttpContext.Request.Path);
            }

            this.ViewData["AuthorName"] = model.AuthorName;

            // Server-side ads fetch controlled by a single setting (URL)
            if (model.PageType == PageType.ContentWithSideBarAdNetwork ||
                model.PageType == PageType.PageListWithSideBarAdNetwork ||
                model.PageType == PageType.ReviewWithSideBarAdNetwork)
            {
                this.ViewBag.AdsHtml = this.FetchAdsHtmlFromSetting();
            }

            // Server-side main sponsor cards (no JS on client). Fail-soft, cached upstream.
            this.ViewBag.MainSponsors = this.LoadMainSponsorsForView();

            switch (model.PageType)
            {
                case PageType.AffiliateContent:
                    return this.View("AffiliateContent", model);
                case PageType.Informational:
                    return this.View("Informational", model);
                case PageType.PageList:
                    return this.View("PageList", model);
                case PageType.PageListWithSideBarAdNetwork:
                    return this.View("PageListWithSideBarAdNetwork", model);
                case PageType.Review:
                    return this.View("Review", model);
                case PageType.ReviewWithSideBar:
                    return this.View("ReviewWithSideBar", model);
                case PageType.ReviewWithSideBarAdNetwork:
                    return this.View("ReviewWithSideBarAdNetwork", model);
                case PageType.ContentWithSideBar:
                    return this.View("ContentWithSideBar", model);
                case PageType.ContentWithSideBarAdNetwork:
                    return this.View("ContentWithSideBarAdNetwork", model);
                case PageType.Content:
                default:
                    return this.View("Content", model);
            }
        }

        private SitePageDisplayModel? GetPageContentForRequest(
            string sectionKey,
            string pageKey,
            string tagKey,
            int pageNumber,
            bool isPreview)
        {
            SitePageDisplayModel model;
            var siteSection = this.sitePageSectionRepository.Get(sectionKey);

            if (siteSection == null)
            {
                return default;
            }

            var dbModel = this.sitePageRepository.Get(siteSection.SitePageSectionId, pageKey);

            if (dbModel == null || (!isPreview && !dbModel.IsLive))
            {
                return default;
            }

            switch (dbModel.PageType)
            {
                case PageType.PageList:
                case PageType.PageListWithSideBarAdNetwork:
                    var listModel = this.CreateDisplayListModel(siteSection, dbModel, tagKey, pageNumber);
                    if (listModel == null)
                    {
                        return default;
                    }

                    model = listModel;
                    break;
                case PageType.Content:
                case PageType.Review:
                case PageType.ReviewWithSideBarAdNetwork:
                case PageType.Photo:
                default:
                    model = this.CreateDisplayModel(siteSection, dbModel);
                    break;
            }

            model.SitePageId = dbModel.SitePageId;
            model.SectionKey = siteSection.Key;
            model.IsHomePageSection = siteSection.IsHomePageSection;
            model.IsSectionHomePage = dbModel.IsSectionHomePage;
            model.AuthorName = SetAuthorName(dbModel.Author);

            return model;
        }

        private bool IsHomePagePathDuplicateContent(string? sectionKey, SitePageDisplayModel model)
        {
            return model.IsHomePageSection &&
                   model.PageContent.IsIndex &&
                   !string.IsNullOrEmpty(sectionKey) &&
                   this.Request.Path != "/" &&
                   (model?.Paging?.CurrentPageNumber == 1 || model?.Paging?.CurrentPageNumber == 0);
        }

        private bool IsSectionPagePathDuplicateContent(SitePageDisplayModel model)
        {
            string pathValue = this.Request.Path.Value ?? string.Empty;

            return model.IsSectionHomePage &&
                   !pathValue.Contains(string.Format("/{0}/page", model.SectionKey)) &&
                   !pathValue.EndsWith(string.Format("/{0}", model.SectionKey)) &&
                   pathValue != "/";
        }

        // Returns null when the list doesn't exist (unknown tag) or the page number is past the
        // last page, so the caller shows 404 and nothing is cached.
        private SitePageDisplayModel? CreateDisplayListModel(
            SitePageSection? sitePageSection = null,
            SitePage? sitePage = null,
            string? tagKey = null,
            int pageNumber = 1)
        {
            if (!string.IsNullOrWhiteSpace(tagKey) && this.tagRepository.Get(tagKey) == null)
            {
                return null;
            }

            var displayModel = new SitePageDisplayModel(this.cacheService);
            List<SitePage> pages;
            int total;
            if (string.IsNullOrWhiteSpace(tagKey))
            {
                if (sitePageSection == null || sitePage == null)
                {
                    throw new Exception("No section or site");
                }

                this.SetPageDisplayWithoutTags(sitePageSection, sitePage, pageNumber, out displayModel, out pages, out total);
            }
            else
            {
                this.SetPageDisplayWithTags(tagKey, pageNumber, displayModel, out pages, out total);
            }

            if (pageNumber > 1)
            {
                SetPagingText(pageNumber, displayModel);
            }

            var pageCount = (double)total / WebApp.Constants.IntegerConstants.AmountPerPage;

            // Page 1 always exists (it may be an empty list); anything past the last page is a miss.
            // This check comes before the page items are built, which is the costly part.
            if (pageNumber > Math.Max(1, (int)Math.Ceiling(pageCount)))
            {
                return null;
            }

            displayModel.Paging = new SitePagePagingModel()
            {
                CurrentPageNumber = pageNumber,
                PageCount = (int)Math.Ceiling(pageCount),
                QuantityPerPage = WebApp.Constants.IntegerConstants.AmountPerPage,
                Total = total
            };

            foreach (var page in pages)
            {
                var itemPageModel = this.CreatePageContentModel(page.SitePageSection, page);

                if (itemPageModel.IsIndex)
                {
                    continue;
                }

                displayModel.Items.Add(itemPageModel);
            }

            return displayModel;
        }

        private void SetPageDisplayWithoutTags(
            SitePageSection sitePageSection,
            SitePage sitePage,
            int pageNumber,
            out SitePageDisplayModel displayModel,
            out List<SitePage> pages,
            out int total)
        {
            var contentModel = this.CreatePageContentModel(sitePageSection, sitePage);

            displayModel = new SitePageDisplayModel(this.cacheService)
            {
                BreadcrumbList = this.BuildBreadcrumbList(sitePageSection, sitePage),
                PageType = sitePage.PageType,
                Review = this.BuildReviewModel(sitePage),
                PageContent = contentModel,
                AuthorName = SetAuthorName(sitePage.Author),
                IsLive = sitePage.IsLive,
            };

            pages = this.sitePageRepository.GetLivePageBySection(
                                                        sitePageSection.SitePageSectionId,
                                                        pageNumber,
                                                        WebApp.Constants.IntegerConstants.AmountPerPage,
                                                        out total).ToList();

            pages = pages.Where(x => x.IsSectionHomePage == false).ToList();
        }

        private void SetPageDisplayWithTags(
            string tagKey,
            int pageNumber,
            SitePageDisplayModel displayModel,
            out List<SitePage> pages,
            out int total)
        {
            displayModel.TagKey = tagKey;
            displayModel.TagKeyword = this.tagRepository.Get(tagKey).Name;
            displayModel.PageContent.Title = $"{displayModel.TagKeyword} - Pages Tagged";
            displayModel.PageContent.PageHeader = displayModel.PageContent.Title;
            displayModel.PageContent.MetaDescription = $"Pages which are tagged {displayModel.TagKeyword}";
            displayModel.PageType = PageType.PageList;

            pages = this.sitePageRepository.GetLivePageByTag(
                                                        tagKey,
                                                        pageNumber,
                                                        WebApp.Constants.IntegerConstants.AmountPerPage,
                                                        out total).ToList();
        }

        private SitePageDisplayModel CreateDisplayModel(SitePageSection sitePageSection, SitePage sitePage)
        {
            var contentModel = this.CreatePageContentModel(sitePageSection, sitePage);
            var comments = this.BuildComments(sitePage);

            var displayModel = new SitePageDisplayModel(this.cacheService)
            {
                ArticleSchema = this.BuildArticleSchema(sitePage),
                FaqSchema = this.BuildFaqSchema(sitePage),
                BreadcrumbList = this.BuildBreadcrumbList(sitePageSection, sitePage),
                PageType = sitePage.PageType,
                Review = this.BuildReviewModel(sitePage),
                PageContent = contentModel,
                Comments = comments,
                AllowCommenting = sitePage.AllowsComments,
                IsLive = sitePage.IsLive,
            };

            displayModel.PostComment.SitePageId = sitePage.SitePageId;

            if (!sitePage.IsSectionHomePage)
            {
                var now = DateTime.UtcNow;
                var previous = this.CreatePageContentModel(
                    sitePageSection,
                    this.sitePageRepository.GetPreviousEntry(sitePage.PublishDateTimeUtc, now, sitePage.SitePageSectionId));
                var next = this.CreatePageContentModel(
                    sitePageSection,
                    this.sitePageRepository.GetNextEntry(sitePage.PublishDateTimeUtc, now, sitePage.SitePageSectionId));
                displayModel.PreviousAndNext = new PreviousAndNextModel()
                {
                    DefaultNextPhotoThumbCdnUrl = next?.DefaultPhotoThumbCdnUrl ?? string.Empty,
                    DefaultPreviousPhotoThumbCdnUrl = previous?.DefaultPhotoThumbCdnUrl ?? string.Empty,
                    NextName = next?.BreadcrumbName ?? string.Empty,
                    NextUrlPath = next?.UrlPath ?? string.Empty,
                    PreviousUrlPath = previous?.UrlPath ?? string.Empty,
                    PreviousName = previous?.BreadcrumbName ?? string.Empty
                };
            }

            return displayModel;
        }

        private List<SitePageCommentDisplayModel> BuildComments(SitePage sitePage)
        {
            var commentModel = new List<SitePageCommentDisplayModel>();

            if (!sitePage.AllowsComments)
            {
                return commentModel;
            }

            var pageComments = this.sitePageCommentRepository.GetCommentsForPage(
                sitePage.SitePageId,
                CommentStatus.Approved);

            foreach (var commentItem in pageComments)
            {
                commentModel.Add(new SitePageCommentDisplayModel()
                {
                    Comment = commentItem.Comment,
                    Email = commentItem.Email,
                    Name = commentItem.Name,
                    Website = commentItem.WebSite,
                    CreateDate = commentItem.CreateDate
                });
            }

            return commentModel.OrderByDescending(x => x.CreateDate).ToList();
        }

        private SitePageContentModel CreatePageContentModel(SitePageSection sitePageSection, SitePage sitePage)
        {
            if (sitePage == null)
            {
                return new SitePageContentModel();
            }

            var blobPrefix = this.cacheService.GetSnippet(SiteConfigSetting.BlobPrefix);
            var cdnPrefix = this.cacheService.GetSnippet(SiteConfigSetting.CdnPrefixWithProtocol);
            Uri canonicalUrl = this.SetCanonicalUrl();

            var defaultPhotoUrl = sitePage.Photos.FirstOrDefault(x => x.IsDefault == true);

            var displayModel = CreateDisplayModel(
                sitePageSection,
                sitePage,
                blobPrefix,
                cdnPrefix,
                canonicalUrl,
                defaultPhotoUrl);

            if (sitePage.Photos.Any())
            {
                LoadPhotos(sitePage, blobPrefix, cdnPrefix, displayModel);
            }

            if (displayModel.Tags != null)
            {
                foreach (var tagEntry in sitePage.SitePageTags)
                {
                    displayModel.Tags.Add(tagEntry.Tag.Name);
                }

                displayModel.Tags = displayModel.Tags.OrderBy(x => x).ToList();
            }

            return displayModel;
        }

        private Uri SetCanonicalUrl()
        {
            var location = new Uri($"{this.Request.Scheme}://{this.Request.Host}{this.Request.Path}");
            var url = location.AbsoluteUri;
            var canonicalUrl = new Uri(url);
            return canonicalUrl;
        }

        private StructureDataReviewModel BuildReviewModel(SitePage sitePage)
        {
            if (!this.IsReview(sitePage.PageType))
            {
                return new StructureDataReviewModel(this.cacheService); // Return a default instance instead of null
            }

            var ratingPercentage =
                (sitePage.ReviewRatingValue / (sitePage.ReviewBestValue - sitePage.ReviewWorstValue)) * 100;

            WebApp.Models.StructuredData.Author author = SetAuthor(sitePage.Author);

            return new StructureDataReviewModel(this.cacheService)
            {
                Name = sitePage.ReviewItemName,
                Description = sitePage.MetaDescription,
                Review = new WebApp.Models.StructuredData.Review()
                {
                    Author = author,
                    ReviewRating = new ReviewRating()
                    {
                        BestRating = sitePage.ReviewBestValue.ToString("0.0"),
                        RatingValue = sitePage.ReviewRatingValue.ToString("0.0"),
                        WorstRating = sitePage.ReviewWorstValue.ToString("0.0"),
                        RatingPercentage = ratingPercentage.ToString("0.0")
                    }
                },
            };
        }

        private bool IsReview(PageType pageType)
        {
            if (pageType == PageType.Review || pageType == PageType.ReviewWithSideBar || pageType == PageType.ReviewWithSideBarAdNetwork)
            {
                return true;
            }

            return false;
        }

        private string BuildArticleSchema(SitePage sitePage)
        {
            // The page visibly shows "Last updated: <UpdateDate>", so surface that same date as the
            // article's published date in the structured data too. Otherwise search engines echo the
            // original PublishDateTimeUtc in the SERP, which looks stale next to freshly-updated content.
            var modifiedUtc = sitePage.UpdateDate ?? sitePage.PublishDateTimeUtc;
            var publicDateUtc = modifiedUtc > sitePage.PublishDateTimeUtc
                ? modifiedUtc
                : sitePage.PublishDateTimeUtc;

            var article = new Article()
            {
                WordCount = sitePage.WordCount,
                ArticleBody = sitePage.Content,
                Headline = sitePage.Title,
                InLanguage = WebApp.Constants.StringConstants.DefaultLanguage,
                DateCreated = new DateTimeOffset(sitePage.CreateDate, TimeSpan.Zero),
                DateModified = new DateTimeOffset(modifiedUtc, TimeSpan.Zero),
                DatePublished = new DateTimeOffset(publicDateUtc, TimeSpan.Zero)
            };

            var defaultImage = sitePage.Photos.FirstOrDefault(x => x.IsDefault);

            if (defaultImage != null)
            {
                var blobPrefix = this.cacheService.GetSnippet(SiteConfigSetting.BlobPrefix);
                var cdnPrefix = this.cacheService.GetSnippet(SiteConfigSetting.CdnPrefixWithProtocol);
                article.Image = new Uri(ConvertBlobToCdnUrl(blobPrefix, cdnPrefix, defaultImage.PhotoThumbUrl));
            }

            if (sitePage.Author != null)
            {
                article.Author = this.GetAuthorDetails(sitePage.Author);
            }

            var result = article.ToHtmlEscapedString();

            return result;
        }

        // Turns the visible "Frequently Asked Questions" block in the page body into FAQPage
        // structured data so the FAQ can earn rich results. The FAQ format is consistent across
        // the site's pages: <h2>Frequently Asked Questions</h2> followed by <h3>question</h3>
        // + answer markup, repeated. Returns empty (no schema emitted) when there's no real FAQ.
        private string BuildFaqSchema(SitePage sitePage)
        {
            if (string.IsNullOrWhiteSpace(sitePage.Content))
            {
                return string.Empty;
            }

            var section = Regex.Match(
                sitePage.Content,
                @"<h2[^>]*>\s*Frequently Asked Questions\s*</h2>(.*?)(?=<h2|$)",
                RegexOptions.IgnoreCase | RegexOptions.Singleline);

            if (!section.Success)
            {
                return string.Empty;
            }

            var pairs = Regex.Matches(
                section.Groups[1].Value,
                @"<h3[^>]*>(.*?)</h3>(.*?)(?=<h3|$)",
                RegexOptions.IgnoreCase | RegexOptions.Singleline);

            var mainEntity = new List<object>();
            foreach (Match pair in pairs)
            {
                var question = CleanHtmlToText(pair.Groups[1].Value);
                var answer = CleanHtmlToText(pair.Groups[2].Value);

                if (string.IsNullOrWhiteSpace(question) || string.IsNullOrWhiteSpace(answer))
                {
                    continue;
                }

                mainEntity.Add(new Dictionary<string, object>
                {
                    ["@type"] = "Question",
                    ["name"] = question,
                    ["acceptedAnswer"] = new Dictionary<string, object>
                    {
                        ["@type"] = "Answer",
                        ["text"] = answer,
                    },
                });
            }

            // Google wants a genuine multi-question FAQ; don't emit schema for a trivial one.
            if (mainEntity.Count < 2)
            {
                return string.Empty;
            }

            var faqPage = new Dictionary<string, object>
            {
                ["@context"] = "https://schema.org",
                ["@type"] = "FAQPage",
                ["mainEntity"] = mainEntity,
            };

            // Printed raw inside a script tag, so escape anything that could close it (see JsonLd).
            return WebPagePub.WebApp.Helpers.JsonLd.Serialize(faqPage);
        }

        private static string CleanHtmlToText(string html)
        {
            if (string.IsNullOrEmpty(html))
            {
                return string.Empty;
            }

            var text = Regex.Replace(html, "<[^>]+>", " ");
            text = System.Net.WebUtility.HtmlDecode(text);
            text = Regex.Replace(text, @"\s+", " ").Trim();
            return text;
        }

        private Values<IOrganization, IPerson> GetAuthorDetails(Data.Models.Db.Author author)
        {
            var authorItem = new AuthorItem(author.AuthorId, author.FirstName, author.LastName);

            return new List<object>()
            {
                new Person() { Name = authorItem.FullName }
            };
        }

        private StructuredDataBreadcrumbModel BuildBreadcrumbList(SitePageSection sitePageSection, SitePage sitePage)
        {
            var domain = UrlHelper.GetCurrentDomain(this.HttpContext);
            var cacheKey = CacheHelper.GetPageCacheKey(sitePageSection);
            var homeSection = this.memoryCache.Get<SitePageSection>(cacheKey);

            if (homeSection == null)
            {
                homeSection = this.sitePageSectionRepository.GetHomeSection();

                // ENFORCE: 20-min sliding + size for global cache limit (~200 MB)
                var options = new MemoryCacheEntryOptions()
                    .SetSlidingExpiration(CacheSlidingExpiry)
                    .SetPriority(CacheItemPriority.Normal)
                    .SetSize(DefaultSectionEntrySize);

                this.memoryCache.Set(cacheKey, homeSection, options);
            }

            if (homeSection == null)
            {
                return new StructuredDataBreadcrumbModel();
            }

            var position = 1;
            var breadcrumbList = new StructuredDataBreadcrumbModel()
            {
                ItemListElement = new List<BreadcrumbListItem>()
                {
                    new BreadcrumbListItem()
                    {
                        Position = position++,
                        Item = new BreadcrumbListItemProperties()
                        {
                            Name = homeSection.BreadcrumbName,
                            PageUrl = new Uri(domain)
                        }
                    }
                }
            };

            if (!sitePageSection.IsHomePageSection)
            {
                breadcrumbList.ItemListElement.Add(new BreadcrumbListItem()
                {
                    Position = position++,
                    Item = new BreadcrumbListItemProperties()
                    {
                        Name = sitePageSection.BreadcrumbName,
                        PageUrl = new Uri(new Uri(domain), sitePageSection.Key),
                    },
                });
            }

            if (!sitePage.IsSectionHomePage)
            {
                breadcrumbList.ItemListElement.Add(new BreadcrumbListItem()
                {
                    Position = position++,
                    Item = new BreadcrumbListItemProperties()
                    {
                        Name = sitePage.BreadcrumbName,
                        PageUrl = new Uri(
                            new Uri(domain),
                            UrlBuilder.BlogUrlPath(sitePageSection.Key, sitePage.Key))
                    }
                });
            }

            return breadcrumbList;
        }

        private IActionResult Show404Page()
        {
            this.ViewData["Title"] = "Page Not Found";
            this.Response.StatusCode = 404;

            return this.View("Page404");
        }

        /// <summary>
        /// Reads the single config setting (AdNetworkProviderUrl). If present and absolute, fetches HTML and
        /// rewrites any root-relative URLs (/path or ~/path) to absolute using the ad provider origin.
        /// Otherwise returns empty string.
        /// </summary>
        private string FetchAdsHtmlFromSetting()
        {
            var rawUrl = (this.cacheService.GetSnippet(SiteConfigSetting.AdNetworkProviderUrl) ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(rawUrl) || !Uri.TryCreate(rawUrl, UriKind.Absolute, out var baseUri))
            {
                return string.Empty;
            }

            var cacheKey = $"ads-html:{rawUrl}";
            if (this.memoryCache.TryGetValue<string>(cacheKey, out var cached))
            {
                return cached ?? string.Empty;
            }

            string html;
            try
            {
                html = this.snippetFetcher.GetAsync(rawUrl).GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                // log it now that we know how silent catches bite
                return string.Empty;
            }

            var rewritten = RewriteRelativeUrlsToAbsolute(html, baseUri);

            var options = new MemoryCacheEntryOptions()
                .SetAbsoluteExpiration(AdsHtmlCacheDuration)
                .SetPriority(CacheItemPriority.Low)
                .SetSize(AdsHtmlEntrySize);
            this.memoryCache.Set(cacheKey, rewritten, options);

            return rewritten;
        }

        /// <summary>
        /// Pulls the current main sponsors via the JSON client (cached upstream).
        /// Returns an empty list on any failure so the page render is never broken.
        /// </summary>
        private IReadOnlyList<SponsorCardItem> LoadMainSponsorsForView()
        {
            try
            {
                return this.sponsorJsonClient
                    .GetMainSponsorsAsync(this.HttpContext.RequestAborted)
                    .GetAwaiter()
                    .GetResult();
            }
            catch
            {
                return Array.Empty<SponsorCardItem>();
            }
        }
    }
}