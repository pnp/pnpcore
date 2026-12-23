using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using AngleSharp.Html.Parser;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Newtonsoft.Json.Linq;
using PnP.Core.Modernization.Cache;
using PnP.Core.Modernization.Entities;
using PnP.Core.Modernization.Functions;
using PnP.Core.Modernization.Telemetry;
using PnP.Core.Modernization.Transform;

namespace PnP.Core.Modernization.Test.Transform.Functions
{
    [TestClass]
    [TestCategory("Offline")]
    public class BuiltInSummaryLinksTests
    {
        private const string Host = "https://contoso.sharepoint.com";
        private const string SourceUrl = Host + "/sites/summary-source";
        private const string TargetUrl = Host + "/sites/summary-target";
        private const string Group = "<div title='_link'><div title='_title'>Group one</div><div title='_groupstyle'>DefaultHeader</div></div>";

        [DataTestMethod]
        [DataRow("")]
        [DataRow("<div title='_linkurl'></div>")]
        [DataRow("<div title='_linkurl'><a>no href</a></div>")]
        [DataRow("<div title='_linkurl'><a href=''></a></div>")]
        [DataRow("<div title='_linkurl'><a href=' &#9; '></a></div>")]
        public void GetLinks_IncompleteEntryIsSkippedWithDiagnostic(string urlField)
        {
            var observer = new Mock<ILogObserver>();
            var transformator = new SummaryLinksHtmlTransformator(new[] { observer.Object });

            var links = transformator.GetLinks(Entry("Incomplete", urlField));

            Assert.AreEqual(0, links.Count);
            VerifyWarning(observer, "Incomplete", "skipped");
        }

        [DataTestMethod]
        [DataRow("")]
        [DataRow("<div title='_linkurl'></div>")]
        [DataRow("<div title='_linkurl'><a>no href</a></div>")]
        [DataRow("<div title='_linkurl'><a href=''></a></div>")]
        [DataRow("<div title='_linkurl'><a href=' &#9; '></a></div>")]
        public void TextTransform_IncompleteEntryRetainsEncodedTitleWithoutHyperlink(string urlField)
        {
            var observer = new Mock<ILogObserver>();
            var transformator = new SummaryLinksHtmlTransformator(new[] { observer.Object });

            using (var document = new HtmlParser().ParseDocument(
                transformator.Transform(Entry("A &amp; &lt;script&gt;", urlField), false)))
            {
                Assert.AreEqual("A & <script>", document.QuerySelector("li").TextContent);
                Assert.AreEqual(0, document.QuerySelectorAll("a, script").Length);
            }
            VerifyWarning(observer, "A & <script>", "plain text");
        }

        [TestMethod]
        public void TextTransform_PreservesEncodedDescriptionsIncludingEntriesWithoutUrls()
        {
            var transformator = new SummaryLinksHtmlTransformator();
            var description = "<div title='_description'>Arrival &amp; &lt;script&gt;alert(1)&lt;/script&gt;</div>";
            var html = Group + Entry("Linked", UrlField("https://example.org/") + description) +
                Entry("Missing", description) + Link("No description", "https://example.org/other");
            using var document = new HtmlParser().ParseDocument(transformator.Transform(html, false));
            var items = document.QuerySelectorAll("li");
            Assert.AreEqual(3, items.Length);
            foreach (var item in items.Take(2))
            {
                Assert.AreEqual("Arrival & <script>alert(1)</script>", item.QuerySelector("span").TextContent);
                Assert.IsNotNull(item.QuerySelector("br"));
            }
            Assert.IsNull(items[2].QuerySelector("br"));
            Assert.AreEqual(0, document.QuerySelectorAll("script").Length);
            Assert.AreEqual(2, document.QuerySelectorAll("a").Length);
        }

        [TestMethod]
        public void GetLinks_PreservesValidUrlsAndMetadataWithoutTreatingGroupsAsMissingUrls()
        {
            var observer = new Mock<ILogObserver>();
            var transformator = new SummaryLinksHtmlTransformator(new[] { observer.Object });
            var html = Group + Link("Relative", "../Pages/relative.aspx") +
                Entry("Absolute", UrlField("https://example.org/page?a=1&amp;b=2") +
                    "<div title='_description'>Description</div><div title='_imageurl'><a href='/image.png'></a></div>" +
                    "<div title='_imageurlalttext'>Image</div><div title='_linktooltip'>Tooltip</div>" +
                    "<div title='_style'>Default</div><div title='_openinnewwindow'>true</div>");

            var links = transformator.GetLinks(html);

            CollectionAssert.AreEqual(new[] { "../Pages/relative.aspx", "https://example.org/page?a=1&b=2" },
                links.Select(link => link.Url).ToArray());
            Assert.AreEqual("Absolute", links[1].Title);
            Assert.AreEqual("Description", links[1].Description);
            Assert.AreEqual("/image.png", links[1].ImageUrl);
            Assert.AreEqual("Image", links[1].ImageAltText);
            Assert.AreEqual("Tooltip", links[1].ToolTip);
            Assert.AreEqual("Default", links[1].Style);
            Assert.IsTrue(links[1].OpenInNewWindow);
            observer.Verify(log => log.Warning(It.IsAny<LogEntry>()), Times.Never);
        }

        [DataTestMethod]
        [DataRow(false, false)]
        [DataRow(false, true)]
        [DataRow(true, false)]
        [DataRow(true, true)]
        public void QuickLinksMapping_MixedEntriesProducesOnlyValidContiguousItems(bool crossSite, bool skipUrlRewrite)
        {
            using (var source = CreateContext(SourceUrl))
            using (var target = CreateContext(crossSite ? TargetUrl : SourceUrl))
            {
                var observer = new Mock<ILogObserver>();
                var html = Group + Entry("Missing", "<div title='_imageurl'><a href='/sites/summary-source/SiteAssets/unused.png'></a></div>") +
                    Link("Relative", "../Pages/relative.aspx") +
                    Entry("Empty", UrlField("")) + Link("Server relative", "/sites/summary-source/SitePages/local.aspx") +
                    Entry("Whitespace", UrlField(" &#9; ")) + Link("Absolute", "https://example.org/page.aspx") +
                    Link("Source absolute", SourceUrl + "/SitePages/absolute.aspx");

                var output = ProcessMapping(source, target, observer, html, true, skipUrlRewrite);
                var json = JObject.Parse(output);
                var properties = (JObject)json["properties"];
                var processed = json["serverProcessedContent"];
                var links = (JObject)processed["links"];
                var texts = (JObject)processed["searchablePlainTexts"];

                CollectionAssert.AreEqual(new[] { 1, 2, 3, 4 }, properties["items"].Select(item => (int)item["id"]).ToArray());
                Assert.AreEqual(5, links.Count);
                Assert.AreEqual(13, texts.Count);
                Assert.AreEqual("../Pages/relative.aspx", (string)links["items[0].sourceItem.url"]);
                Assert.AreEqual(crossSite && !skipUrlRewrite ? "/sites/summary-target/sitepages/local.aspx" : "/sites/summary-source/SitePages/local.aspx",
                    (string)links["items[1].sourceItem.url"]);
                Assert.AreEqual("https://example.org/page.aspx", (string)links["items[2].sourceItem.url"]);
                var expectedAbsolute = crossSite
                    ? (skipUrlRewrite ? "/sites/summary-source/SitePages/absolute.aspx" : "/sites/summary-target/sitepages/absolute.aspx")
                    : SourceUrl + "/SitePages/absolute.aspx";
                Assert.AreEqual(expectedAbsolute, (string)links["items[3].sourceItem.url"]);
                CollectionAssert.AreEqual(new[] { "Relative", "Server relative", "Absolute", "Source absolute" },
                    Enumerable.Range(0, 4).Select(index => (string)texts[$"items[{index}].title"]).ToArray());
                Assert.AreEqual(0, ((JObject)processed["imageSources"]).Count);
                Assert.IsFalse(output.Contains("{JsonProperties}"));
                VerifyWarning(observer, "Missing", "skipped");
                VerifyWarning(observer, "Empty", "skipped");
                VerifyWarning(observer, "Whitespace", "skipped");
                observer.Verify(log => log.Warning(It.Is<LogEntry>(entry => entry.Message.Contains("Summary link"))), Times.Exactly(3));
            }
        }

        [DataTestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void QuickLinksMapping_AllIncompleteEntriesProducesNoBlankItemsAndIsHidden(bool skipUrlRewrite)
        {
            using (var source = CreateContext(SourceUrl))
            using (var target = CreateContext(TargetUrl))
            {
                var observer = new Mock<ILogObserver>();
                var html = Entry("PB3-summary-link-one", "") + Entry("PB3-summary-link-two", UrlField(""));
                var json = JObject.Parse(ProcessMapping(source, target, observer, html, true, skipUrlRewrite));

                Assert.AreEqual(0, ((JArray)json["properties"]["items"]).Count);
                Assert.IsTrue((bool)json["properties"]["hideWebPartWhenEmpty"]);
                Assert.AreEqual(1, ((JObject)json["serverProcessedContent"]["links"]).Count);
                Assert.AreEqual(1, ((JObject)json["serverProcessedContent"]["searchablePlainTexts"]).Count);
                Assert.AreEqual(0, ((JObject)json["serverProcessedContent"]["imageSources"]).Count);
                VerifyWarning(observer, "PB3-summary-link-one", "skipped");
                VerifyWarning(observer, "PB3-summary-link-two", "skipped");
            }
        }

        [DataTestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void TextMapping_MixedEntriesPreservesGroupsTitlesAndValidLinks(bool skipUrlRewrite)
        {
            using (var source = CreateContext(SourceUrl))
            using (var target = CreateContext(TargetUrl))
            {
                var observer = new Mock<ILogObserver>();
                var html = Group + Entry("Missing", "") +
                    Entry("Valid", UrlField("/sites/summary-source/SitePages/local.aspx") + "<div title='_openinnewwindow'>true</div>") +
                    Group.Replace("Group one", "Group two") + Entry("Empty", UrlField("")) +
                    Link("Relative", "../Pages/relative.aspx") + Link("Absolute", "https://example.org/page.aspx");

                using (var document = new HtmlParser().ParseDocument(ProcessMapping(source, target, observer, html, false, skipUrlRewrite)))
                {
                    Assert.AreEqual("Summary links", document.QuerySelector("h3").TextContent);
                    CollectionAssert.AreEqual(new[] { "Group one", "Group two" },
                        document.QuerySelectorAll("strong").Select(element => element.TextContent).ToArray());
                    CollectionAssert.AreEqual(new[] { "MissingValid", "EmptyRelativeAbsolute" },
                        document.QuerySelectorAll("ul").Select(element => element.TextContent).ToArray());
                    Assert.AreEqual(5, document.QuerySelectorAll("li").Length);
                    var anchors = document.QuerySelectorAll("a");
                    Assert.AreEqual(3, anchors.Length);
                    Assert.AreEqual(skipUrlRewrite ? "/sites/summary-source/SitePages/local.aspx" : "/sites/summary-target/sitepages/local.aspx",
                        anchors[0].GetAttribute("href"));
                    Assert.AreEqual("_blank", anchors[0].GetAttribute("target"));
                    Assert.AreEqual("off", anchors[0].GetAttribute("data-interception"));
                    Assert.AreEqual("../Pages/relative.aspx", anchors[1].GetAttribute("href"));
                    Assert.AreEqual("https://example.org/page.aspx", anchors[2].GetAttribute("href"));
                }
                VerifyWarning(observer, "Missing", "plain text");
                VerifyWarning(observer, "Empty", "plain text");
                observer.Verify(log => log.Warning(It.IsAny<LogEntry>()), Times.Exactly(2));
            }
        }

        private static string ProcessMapping(PnPContext source, PnPContext target, Mock<ILogObserver> observer,
            string html, bool useQuickLinks, bool skipUrlRewrite)
        {
            var transformation = BasePageTransformator.LoadDefaultWebPartMapping();
            var mapping = transformation.WebParts.Single(part => part.Type == WebParts.SummaryLink);
            var webPart = new WebPartEntity { Type = mapping.Type };
            foreach (var property in mapping.Properties)
            {
                webPart.Properties[property.Name] = string.Empty;
            }
            var additionalProperties = new Dictionary<string, string>
            {
                ["SummaryLinkStore"] = html, ["ChromeType"] = "1", ["Title"] = "Summary links",
                ["Host"] = Host, ["Web"] = new Uri(target.Uri.AbsoluteUri).AbsolutePath,
                ["SummaryLinksToQuickLinks"] = useQuickLinks.ToString()
            };
            foreach (var property in additionalProperties)
            {
                webPart.Properties[property.Key] = property.Value;
                if (!mapping.Properties.Any(value => value.Name == property.Key))
                {
                    mapping.Properties = mapping.Properties.Concat(new[]
                    {
                        new Property { Name = property.Key, Type = PropertyType.@string }
                    }).ToArray();
                }
            }
            var page = new Mock<IPage>();
            page.SetupGet(value => value.PageTitle).Returns("summary-links-test");
            var information = new PageTransformationInformation(null) { SkipTelemetry = true, SkipUrlRewrite = skipUrlRewrite };
            var processor = new FunctionProcessor(source, target, page.Object, transformation, information, new[] { observer.Object });
            var selected = processor.Process(ref mapping, webPart);
            Assert.AreEqual(useQuickLinks ? "UseQuickLinks" : "UseText", selected);
            var selectedMapping = mapping.Mappings.Mapping.Single(value => value.Name == selected);
            processor.ProcessMappingFunctions(ref mapping, webPart, selectedMapping);
            observer.Verify(log => log.Error(It.IsAny<LogEntry>()), Times.Never);

            return useQuickLinks
                ? WebUtility.HtmlDecode(TokenParser.ReplaceTokens(selectedMapping.ClientSideWebPart.Single().JsonControlData, webPart))
                : TokenParser.ReplaceTokens(selectedMapping.ClientSideText.Single().Text, webPart);
        }

        [DataTestMethod]
        [DataRow(false, false, false)]
        [DataRow(false, false, true)]
        [DataRow(true, false, false)]
        [DataRow(true, false, true)]
        [DataRow(true, true, false)]
        [DataRow(true, true, true)]
        public void SummaryLinksMapping_UsesActualTransferredAssetAndPreservesInPlaceLinks(
            bool crossSite, bool useQuickLinks, bool skipUrlRewrite)
        {
            using var source = CreateContext(SourceUrl);
            using var target = CreateContext(crossSite ? TargetUrl : SourceUrl);
            const string folder = "/sites/summary-target/SiteAssets/SitePages/summary-links-test";
            var original = $"/sites/summary-source/SiteAssets/campus-{crossSite}-{useQuickLinks}-{skipUrlRewrite}.png";
            const string transferred = folder + "/actual-campus.png";
            var id = Guid.NewGuid();
            var library = new
            {
                Id = id, Title = "Site Assets",
                RootFolder = new { UniqueId = id, ServerRelativeUrl = "/sites/summary-target/SiteAssets" }
            };
            var folders = new[]
            {
                new { UniqueId = Guid.NewGuid(), Name = "SitePages", ServerRelativeUrl = "/sites/summary-target/SiteAssets/SitePages" },
                new { UniqueId = Guid.NewGuid(), Name = "summary-links-test", ServerRelativeUrl = folder }
            };
            CoreTestContext.SetResponse(target, (request, _) =>
            {
                var path = request.RequestUri.AbsolutePath;
                if (path.Contains("EnsureSiteAssetsLibrary", StringComparison.OrdinalIgnoreCase))
                    return CoreTestContext.Json(library);
                Assert.AreEqual("GET", request.Method.Method, "The cached transfer must not upload again.");
                if (path.Contains("GetFileBy", StringComparison.OrdinalIgnoreCase))
                    return CoreTestContext.Json(new { ListId = id, UniqueId = id });
                if (path.EndsWith("/lists", StringComparison.OrdinalIgnoreCase))
                    return CoreTestContext.Json(new { value = new[] { library } });
                if (path.Contains("/lists", StringComparison.OrdinalIgnoreCase))
                    return CoreTestContext.Json(library);
                if (path.EndsWith("/folders", StringComparison.OrdinalIgnoreCase))
                    return CoreTestContext.Json(new { value = folders });
                if (path.Contains("GetFolderBy", StringComparison.OrdinalIgnoreCase))
                    return CoreTestContext.Json(folders.Last());
                throw new InvalidOperationException("Unexpected asset request: " + request.RequestUri);
            });
            new AssetTransfer(source, target).StoreAssetTransferred(new AssetTransferredEntity
            {
                SourceAssetUrl = original, TargetAssetFolderUrl = folder, TargetAssetTransferredUrl = transferred
            });
            var observer = new Mock<ILogObserver>();
            var html = Entry("Campus", UrlField(original) + "<div title='_description'>Accessible arrival</div>");
            var output = ProcessMapping(source, target, observer, html, useQuickLinks, skipUrlRewrite);
            if (useQuickLinks)
            {
                var data = JObject.Parse(output);
                Assert.AreEqual(transferred, (string)data["serverProcessedContent"]["links"]["items[0].sourceItem.url"]);
            }
            else
            {
                using var document = new HtmlParser().ParseDocument(output);
                Assert.AreEqual(crossSite ? transferred : original, document.QuerySelector("a").GetAttribute("href"));
                StringAssert.Contains(document.QuerySelector("li").TextContent, "Accessible arrival");
            }
        }

        [TestMethod]
        public void TextMapping_UncachedSameNameAssetsKeepDistinctContentsAndReuseOnlyTheSameSource()
        {
            using var fixture = new SummaryAssetFixture();
            var first = fixture.AddSource("A/logo.png", "first image");
            var second = fixture.AddSource("B/logo.png", "different image");
            var observer = new Mock<ILogObserver>();

            var links = fixture.Convert(Link("First", first) + Link("Second", second) + Link("Again", first), observer);

            Assert.AreNotEqual(links[0], links[1]);
            Assert.AreEqual(links[0], links[2]);
            fixture.AssertContents(links[0], "first image");
            fixture.AssertContents(links[1], "different image");
            Assert.AreEqual(2, fixture.Downloads);
            Assert.AreEqual(3, fixture.Uploads);
            observer.Verify(log => log.Warning(It.Is<LogEntry>(entry =>
                entry.Message.Contains("already exists") && entry.Message.Contains("without overwriting"))), Times.Once);
        }

        [DataTestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void TextMapping_SameTitleDraftAndRacingUploadCannotOverwriteUnownedAsset(bool race)
        {
            using var fixture = new SummaryAssetFixture();
            var source = fixture.AddSource("new/logo.png", "new image");
            if (race)
            {
                fixture.RaceOnNextUpload = true;
            }
            else
            {
                fixture.TargetFiles[SummaryAssetFixture.Folder + "/logo.png"] = Encoding.UTF8.GetBytes("existing image");
            }

            const string suffix = "?rev=%2fA+%20#legend";
            var link = fixture.Convert(Link("New", source + suffix)).Single();

            Assert.AreNotEqual(SummaryAssetFixture.Folder + "/logo.png" + suffix, link);
            Assert.IsTrue(link.EndsWith(suffix, StringComparison.Ordinal));
            fixture.AssertContents(SummaryAssetFixture.Folder + "/logo.png", "existing image");
            fixture.AssertContents(link, "new image");
            Assert.AreEqual(2, fixture.Uploads);
        }

        [TestMethod]
        public void TextMapping_EmptyCacheDoesNotClaimOwnershipOfExistingSameSourceFile()
        {
            using var fixture = new SummaryAssetFixture();
            var source = fixture.AddSource("logo.png", "image");
            var first = fixture.Convert(Link("First draft", source)).Single();
            fixture.ClearTransfers();

            var second = fixture.Convert(Link("Second draft", source)).Single();

            Assert.AreNotEqual(first, second);
            fixture.AssertContents(first, "image");
            fixture.AssertContents(second, "image");
        }

        [DataTestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public void TextMapping_TransferCacheDoesNotReuseAnotherHostsAsset(bool differentSourceHost)
        {
            using var fixture = new SummaryAssetFixture();
            var source = fixture.AddSource("logo.png", "correct image");
            var other = new AssetTransferredEntity
            {
                SourceAssetUrl = (differentSourceHost ? "https://other.sharepoint.com" : Host) + source,
                TargetAssetFolderUrl = (differentSourceHost ? Host : "https://other.sharepoint.com") + SummaryAssetFixture.Folder,
                TargetAssetTransferredUrl = SummaryAssetFixture.Folder + "/unrelated.png"
            };
            CacheManager.Instance.AddAssetTransferredEntity(other);
            try
            {
                var link = fixture.Convert(Link("Image", source)).Single();
                fixture.AssertContents(link, "correct image");
                Assert.AreEqual(1, fixture.Uploads);
            }
            finally
            {
                fixture.ClearTransfers();
            }
        }

        [DataTestMethod]
        [DataRow(false, "map.png", "?rev=2#legend", false)]
        [DataRow(true, "map.png", "?rev=%2fA+%20&lang=en#Legend%2fA", false)]
        [DataRow(false, "map.png", "#legend?unchanged=1", false)]
        [DataRow(true, "map.png", "?rev=2", true)]
        [DataRow(false, "map%23room.png", "?rev=2#legend", false)]
        [DataRow(true, "map%3Froom.png", "?rev=2#legend", false)]
        [DataRow(false, "map%2523room.png", "?rev=2#legend", false)]
        public void TextMapping_UncachedUploadSeparatesSuffixAndEscapedFilename(
            bool absolute, string filename, string suffix, bool skipUrlRewrite)
        {
            using var fixture = new SummaryAssetFixture();
            var source = fixture.AddSource(filename, "image with suffix");
            var url = (absolute ? Host : "") + source;

            var links = fixture.Convert(Link("First", url + WebUtility.HtmlEncode(suffix)) +
                Link("Second", url + "#other"), skipUrlRewrite: skipUrlRewrite);

            Assert.AreEqual(SummaryAssetFixture.Folder + "/" + filename + suffix, links[0]);
            Assert.AreEqual(SummaryAssetFixture.Folder + "/" + filename + "#other", links[1]);
            fixture.AssertContents(links[0], "image with suffix");
            Assert.AreEqual(1, fixture.Uploads);
            Assert.AreEqual(1, fixture.Downloads);
            CollectionAssert.AreEqual(new[] { Uri.UnescapeDataString(source) }, fixture.SourceLookups.ToArray());
        }

        [TestMethod]
        public void TextMapping_LayoutsAssetKeepsEscapedFilenameAndSuffixWithoutUploading()
        {
            using var fixture = new SummaryAssetFixture();
            const string path = "/_layouts/15/images/icon%23logo.png?rev=2#legend";
            var link = fixture.Convert(Link("Icon", "/sites/summary-source" + path)).Single();
            Assert.AreEqual("/sites/summary-target" + path, link);
            Assert.AreEqual(0, fixture.Uploads);
            Assert.AreEqual(0, fixture.SourceLookups.Count);
        }

        [TestMethod]
        public void TextMapping_MissingAssetRetainsExactSourceAndSuffixAndCanBeRetried()
        {
            using var fixture = new SummaryAssetFixture();
            var source = fixture.SourcePrefix + "/missing.png";
            var url = Host + source + "?rev=2#legend";
            var observer = new Mock<ILogObserver>();
            Assert.AreEqual(url, fixture.Convert(Link("Missing", url), observer).Single());
            Assert.AreEqual(0, fixture.Uploads);
            observer.Verify(log => log.Warning(It.Is<LogEntry>(entry =>
                entry.Message.Contains("not found in the source web"))), Times.Once);

            fixture.AddSource("missing.png", "now available");
            var transferred = fixture.Convert(Link("Available", url)).Single();
            fixture.AssertContents(transferred, "now available");
            Assert.IsTrue(transferred.EndsWith("?rev=2#legend", StringComparison.Ordinal));
            Assert.AreEqual(1, fixture.Uploads);
        }

        [DataTestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void TextMapping_InPlaceAndExternalUrlsWithSuffixesAreNotTransferred(bool skipUrlRewrite)
        {
            using var fixture = new SummaryAssetFixture();
            var source = fixture.AddSource("map%23room.png", "image");
            const string external = "https://example.org/map.png?rev=2#legend";
            var original = Host + source + "?rev=2#legend";
            var observer = new Mock<ILogObserver>();
            using var document = new HtmlParser().ParseDocument(ProcessMapping(fixture.Source, fixture.Source,
                observer, Link("In place", original) + Link("External", external), false, skipUrlRewrite));
            CollectionAssert.AreEqual(new[] { original, external },
                document.QuerySelectorAll("a").Select(anchor => anchor.GetAttribute("href")).ToArray());
            Assert.AreEqual(external, fixture.Convert(Link("External", external), skipUrlRewrite: skipUrlRewrite).Single());
            Assert.AreEqual(0, fixture.Uploads);
            Assert.AreEqual(0, fixture.SourceLookups.Count);
        }

        [DataTestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void TextMapping_UploadFailuresSurfaceWithoutOverwriteOrUnboundedRetry(bool collision)
        {
            using var fixture = new SummaryAssetFixture { RejectUploads = true, RejectAsCollision = collision };
            var source = fixture.AddSource("logo.png", "image");
            var exception = Assert.ThrowsException<TargetInvocationException>(() => fixture.Convert(Link("Image", source)));
            Assert.IsInstanceOfType(exception.InnerException, typeof(ServiceException));
            Assert.AreEqual(collision ? 2 : 1, fixture.Uploads);
            Assert.AreEqual(0, fixture.TargetFiles.Count);
        }

        private sealed class SummaryAssetFixture : IDisposable
        {
            internal const string Folder = "/sites/summary-target/SiteAssets/SitePages/summary-links-test";
            internal string SourcePrefix { get; } = "/sites/summary-source/SiteAssets/" + Guid.NewGuid().ToString("N");
            internal PnPContext Source { get; }
            internal PnPContext Target { get; }
            internal Dictionary<string, byte[]> TargetFiles { get; } = new(StringComparer.OrdinalIgnoreCase);
            internal List<string> SourceLookups { get; } = new();
            internal int Uploads { get; private set; }
            internal int Downloads { get; private set; }
            internal bool RaceOnNextUpload { get; set; }
            internal bool RejectUploads { get; set; }
            internal bool RejectAsCollision { get; set; }
            private readonly Dictionary<string, (Guid Id, byte[] Content)> sources = new(StringComparer.OrdinalIgnoreCase);
            private readonly Guid libraryId = Guid.NewGuid();
            private readonly Guid folderId = Guid.NewGuid();

            internal SummaryAssetFixture()
            {
                CacheManager.Instance.SetSharePointVersion(new Uri(SourceUrl), SPVersion.SPO);
                CacheManager.Instance.SetSharePointVersion(new Uri(TargetUrl), SPVersion.SPO);
                Source = CoreTestContext.Create(SourceUrl, (request, _) =>
                {
                    var path = request.RequestUri.AbsolutePath;
                    if (path.Contains("GetWebUrlFromPageUrl", StringComparison.OrdinalIgnoreCase))
                        return CoreTestContext.Json(new { value = SourceUrl });
                    if (path.Contains("GetFileBy", StringComparison.OrdinalIgnoreCase))
                    {
                        var source = Regex.Match(Uri.UnescapeDataString(request.RequestUri.Query), "@u='(.*)'").Groups[1].Value.Replace("''", "'");
                        SourceLookups.Add(source);
                        if (!sources.TryGetValue(source, out var file))
                            return CoreTestContext.Error("System.IO.FileNotFoundException", "File not found.", -2147024894);
                        return CoreTestContext.Json(new
                        {
                            UniqueId = file.Id, Name = source.Split('/').Last(), ServerRelativeUrl = source, Length = file.Content.Length
                        });
                    }
                    if (path.EndsWith("/download.aspx", StringComparison.OrdinalIgnoreCase))
                    {
                        Downloads++;
                        var id = Guid.Parse(request.RequestUri.Query.Substring("?UniqueId=".Length));
                        return new HttpResponseMessage(HttpStatusCode.OK)
                        {
                            Content = new ByteArrayContent(sources.Values.Single(file => file.Id == id).Content)
                        };
                    }
                    throw new InvalidOperationException("Unexpected source request: " + request.RequestUri);
                });
                Target = CoreTestContext.Create(TargetUrl, (request, _) =>
                {
                    var path = Uri.UnescapeDataString(request.RequestUri.AbsolutePath);
                    var library = new
                    {
                        Id = libraryId, Title = "Site Assets",
                        RootFolder = new { UniqueId = libraryId, ServerRelativeUrl = "/sites/summary-target/SiteAssets" }
                    };
                    var folders = new[]
                    {
                        new { UniqueId = libraryId, Name = "SitePages", ServerRelativeUrl = "/sites/summary-target/SiteAssets/SitePages" },
                        new { UniqueId = folderId, Name = "summary-links-test", ServerRelativeUrl = Folder }
                    };
                    if (path.Contains("/files/addusingpath(", StringComparison.OrdinalIgnoreCase))
                    {
                        Uploads++;
                        StringAssert.Contains(path, "overwrite=false", "Asset writes must be atomically non-overwriting.");
                        var name = Regex.Match(path, "decodedUrl='(.*)',overwrite=").Groups[1].Value.Replace("''", "'");
                        var destination = Folder + "/" + name;
                        var content = request.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
                        if (RaceOnNextUpload)
                        {
                            TargetFiles.Add(destination, Encoding.UTF8.GetBytes("existing image"));
                            RaceOnNextUpload = false;
                        }
                        if (TargetFiles.ContainsKey(destination) || RejectUploads && RejectAsCollision)
                        {
                            return CoreTestContext.Json(new Dictionary<string, object>
                            {
                                ["odata.error"] = new
                                {
                                    code = "-2130575257, Microsoft.SharePoint.SPException",
                                    message = new { lang = "en-US", value = "A file or folder with the name already exists." }
                                }
                            }, HttpStatusCode.BadRequest);
                        }
                        if (RejectUploads)
                            return CoreTestContext.Error("System.UnauthorizedAccessException", "Access denied.", -2147024891);
                        TargetFiles.Add(destination, content);
                        return CoreTestContext.Json(new { UniqueId = Guid.NewGuid(), Name = name, ServerRelativeUrl = destination });
                    }
                    if (path.Contains("EnsureSiteAssetsLibrary", StringComparison.OrdinalIgnoreCase))
                        return CoreTestContext.Json(library);
                    Assert.AreEqual(HttpMethod.Get, request.Method);
                    if (path.EndsWith("/lists", StringComparison.OrdinalIgnoreCase))
                        return CoreTestContext.Json(new { value = new[] { library } });
                    if (path.Contains("/lists", StringComparison.OrdinalIgnoreCase))
                        return CoreTestContext.Json(library);
                    if (path.EndsWith("/folders", StringComparison.OrdinalIgnoreCase))
                        return CoreTestContext.Json(new { value = folders });
                    if (path.Contains("GetFolderBy", StringComparison.OrdinalIgnoreCase))
                        return CoreTestContext.Json(folders.Last());
                    throw new InvalidOperationException("Unexpected target request: " + request.RequestUri);
                });
            }

            internal string AddSource(string name, string content)
            {
                var path = SourcePrefix + "/" + name;
                sources.Add(Uri.UnescapeDataString(path), (Guid.NewGuid(), Encoding.UTF8.GetBytes(content)));
                return path;
            }

            internal string[] Convert(string html, Mock<ILogObserver> observer = null, bool skipUrlRewrite = false)
            {
                using var document = new HtmlParser().ParseDocument(
                    ProcessMapping(Source, Target, observer ?? new Mock<ILogObserver>(), html, false, skipUrlRewrite));
                return document.QuerySelectorAll("a").Select(anchor => anchor.GetAttribute("href")).ToArray();
            }

            internal void AssertContents(string url, string expected)
            {
                var suffixIndex = url.IndexOfAny(new[] { '?', '#' });
                var path = Uri.UnescapeDataString(suffixIndex < 0 ? url : url.Substring(0, suffixIndex));
                CollectionAssert.AreEqual(Encoding.UTF8.GetBytes(expected), TargetFiles[path]);
            }

            internal void ClearTransfers()
            {
                var cache = CacheManager.Instance;
                var assets = cache.GetAssetsTransferred();
                assets.RemoveAll(asset => asset.SourceAssetUrl.Contains(SourcePrefix, StringComparison.Ordinal));
                cache.Store.Set(cache.StoreOptions.GetKey("assetsTransferred"), assets, cache.StoreOptions.EntryOptions);
            }

            public void Dispose()
            {
                ClearTransfers();
                Source.Dispose();
                Target.Dispose();
            }
        }

        private static PnPContext CreateContext(string siteUrl)
        {
            CacheManager.Instance.SetSharePointVersion(new Uri(siteUrl), SPVersion.SPO);
            var web = new Dictionary<string, object>
            {
                ["Url"] = siteUrl, ["ServerRelativeUrl"] = new Uri(siteUrl).AbsolutePath,
                ["Id"] = "9d03e0aa-cb94-4463-b885-15a55d03ed52"
            };
            return CoreTestContext.WithFile(siteUrl, new
            {
                ListId = "f266cd97-f155-4360-b802-47bb9f0d9b55",
                UniqueId = "a9b5b53e-2014-47d9-b26c-fc8d52047d1e"
            }, web, new Dictionary<string, object>
            {
                ["Id"] = "c6815669-f27c-4ff6-b937-0825b2cdfa93", ["RootWeb"] = web
            });
        }

        private static void VerifyWarning(Mock<ILogObserver> observer, string title, string action)
        {
            observer.Verify(log => log.Warning(It.Is<LogEntry>(entry =>
                entry.Message.Contains(title) && entry.Message.Contains("URL") && entry.Message.Contains(action))), Times.Once);
            observer.Verify(log => log.Error(It.IsAny<LogEntry>()), Times.Never);
        }

        private static string Entry(string title, string fields)
        {
            return $"<div title='_link'><div title='_title'>{title}</div>{fields}</div>";
        }

        private static string UrlField(string url)
        {
            return $"<div title='_linkurl'><a href='{url}'></a></div>";
        }

        private static string Link(string title, string url)
        {
            return Entry(title, UrlField(url));
        }
    }
}
