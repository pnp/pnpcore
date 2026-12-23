using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using PnP.Core.Modernization.Cache;
using PnP.Core.Modernization.Publishing;
using PnP.Core.Modernization.Telemetry;
using PnP.Core.Modernization.Transform;

namespace PnP.Core.Modernization.Tests.Transform.Publishing
{
    [TestClass]
    [TestCategory("Offline")]
    public class PublishingPageInPlaceTransformationTests
    {
        private static readonly Guid SourceSiteId = Guid.Parse("c33f44c0-e1ce-4d87-a961-98669e76bca6");
        private static readonly Guid SourceWebId = Guid.Parse("a467c0f4-dcf4-49f3-8a08-e33de32d3202");

        public TestContext TestContext { get; set; }

        [DataTestMethod]
        [DataRow("lookup", "Access denied when reading the page.")]
        [DataRow("stamp", "Access denied when updating the page property bag.")]
        [DataRow("publish", "You can only publish documents in a minor version enabled list.")]
        [DataRow("reload", "Could not reload the published page item.")]
        [DataRow("client", "The page request failed before reaching SharePoint.")]
        public void StampAndPublishPage_ReportsTheErrorWithoutAssumingPublicationState(string failure, string errorMessage)
        {
            var fixture = new PublishingFixture { Failure = failure, ErrorMessage = errorMessage };
            using (var context = fixture.CreateContext())
            {
                var transformator = CreateTransformator(context, context);
                var observer = new Mock<ILogObserver>();
                transformator.RegisterObserver(observer.Object);

                Assert.IsFalse(transformator.StampAndPublishPage(context, fixture.SavedPage,
                    new PublishingPageTransformationInformation(null) { PublishCreatedPage = true }));

                bool publicationSkipped = failure == "lookup" || failure == "stamp" || failure == "client";
                observer.Verify(log => log.Warning(It.Is<LogEntry>(entry =>
                    entry.Heading == LogStrings.Heading_ArticlePageHandling &&
                    entry.Message.Contains(errorMessage) &&
                    entry.Message.Contains("non-critical") &&
                    entry.Message.Contains("Check the destination page's publication status") == (failure == "publish") &&
                    entry.Message.Contains("If this error states") == (failure == "publish") &&
                    entry.Message.Contains("page item reload") == (failure == "reload") &&
                    entry.Message.Contains("version stamp") == publicationSkipped &&
                    entry.Message.Contains("Requested publication was not attempted") == publicationSkipped &&
                    !entry.Message.Contains("Page could not be published") &&
                    !entry.Message.Contains("one request"))), Times.Once);
                observer.Verify(log => log.Error(It.IsAny<LogEntry>()), Times.Never);
                Assert.AreEqual(failure == "lookup" || failure == "client" ? 0 : 1, fixture.StampRequests);
                Assert.AreEqual(failure == "publish" || failure == "reload" ? 1 : 0, fixture.PublishRequests);
                Assert.AreEqual(failure == "reload" ? 1 : 0, fixture.ReloadRequests);
            }
        }

        [DataTestMethod]
        [DataRow(null, false, false, false)]
        [DataRow("stamp", false, false, false)]
        [DataRow("stamp", true, true, false)]
        [DataRow("stamp", true, false, true)]
        public void ArticleDraftOrDeferredPublicationDoesNotReportSkippedPublication(
            string failure, bool publish, bool keepCreationInformation, bool postAsNews)
        {
            var fixture = new PublishingFixture { Failure = failure, ErrorMessage = "Property bag access denied" };
            using var context = fixture.CreateContext();
            var transformator = new PageTransformator(context, new PageTransformation());
            var observer = new Mock<ILogObserver>();
            transformator.RegisterObserver(observer.Object);

            var reloaded = transformator.StampAndPublishPage(context, fixture.SavedPage,
                new PageTransformationInformation(null)
                {
                    PublishCreatedPage = publish,
                    KeepPageCreationModificationInformation = keepCreationInformation,
                    PostAsNews = postAsNews
                });

            Assert.AreEqual(failure == null, reloaded);
            Assert.AreEqual(1, fixture.StampRequests);
            Assert.AreEqual(0, fixture.PublishRequests);
            Assert.AreEqual(failure == null ? 1 : 0, fixture.ReloadRequests);
            observer.Verify(log => log.Warning(It.IsAny<LogEntry>()), Times.Exactly(failure == null ? 0 : 1));
            if (failure != null)
            {
                observer.Verify(log => log.Warning(It.Is<LogEntry>(entry => entry.Message.Contains("version stamp") &&
                    entry.Message.Contains(fixture.ErrorMessage) && !entry.Message.Contains("publish") &&
                    !entry.Message.Contains("publication"))), Times.Once);
            }
        }

        [DataTestMethod]
        [DataRow(true, false, false, 1)]
        [DataRow(false, false, false, 0)]
        [DataRow(true, true, false, 0)]
        [DataRow(true, false, true, 0)]
        public void StampAndPublishPage_PreservesPublicationOptionsAndReloadsTheItem(
            bool publish, bool keepCreationInformation, bool postAsNews, int expectedPublishRequests)
        {
            var fixture = new PublishingFixture();
            using (var context = fixture.CreateContext())
            {
                var transformator = CreateTransformator(context, context);
                var observer = new Mock<ILogObserver>();
                transformator.RegisterObserver(observer.Object);

                Assert.IsTrue(transformator.StampAndPublishPage(context, fixture.SavedPage,
                    new PublishingPageTransformationInformation(null)
                    {
                        PublishCreatedPage = publish,
                        KeepPageCreationModificationInformation = keepCreationInformation,
                        PostAsNews = postAsNews
                    }));

                Assert.AreEqual(expectedPublishRequests, fixture.PublishRequests);
                Assert.AreEqual(1, fixture.StampRequests);
                Assert.AreEqual(1, fixture.ReloadRequests);
                observer.Verify(log => log.Warning(It.IsAny<LogEntry>()), Times.Never);
                Assert.IsFalse(context.HasPendingRequests);
            }
        }

        [TestMethod]
        public void ModelCreateInPlaceUsesSourceContextAsTarget()
        {
            using (var sourceContext = CreateContext("https://contoso.sharepoint.com/sites/enterprise-wiki"))
            {
                var transformator = PublishingPageTransformator.CreateInPlace(sourceContext, new PageTransformation(), null);

                Assert.AreSame(sourceContext, transformator.sourceClientContext);
                Assert.AreSame(sourceContext, transformator.targetClientContext);
            }
        }

        [TestMethod]
        public void FileMappingCreateInPlaceUsesSourceContextAsTarget()
        {
            Directory.CreateDirectory(TestContext.TestResultsDirectory);
            var mappingPath = Path.Combine(TestContext.TestResultsDirectory, $"webpartmapping-{Guid.NewGuid():N}.xml");
            File.WriteAllText(mappingPath, BasePageTransformator.LoadDefaultWebPartMappingFile());

            try
            {
                using (var sourceContext = CreateContext("https://contoso.sharepoint.com/sites/enterprise-wiki"))
                {
                    var transformator = PublishingPageTransformator.CreateInPlace(sourceContext, mappingPath, null);

                    Assert.AreSame(sourceContext, transformator.sourceClientContext);
                    Assert.AreSame(sourceContext, transformator.targetClientContext);
                }
            }
            finally
            {
                File.Delete(mappingPath);
            }
        }

        [TestMethod]
        public void ModelConstructorStillRejectsANullTargetContext()
        {
            using (var sourceContext = CreateContext("https://contoso.sharepoint.com/sites/enterprise-wiki"))
            {
                Assert.ThrowsException<ArgumentException>(() => CreateTransformator(sourceContext, null));
            }
        }

        [TestMethod]
        public void FileMappingConstructorStillRejectsANullTargetContext()
        {
            Directory.CreateDirectory(TestContext.TestResultsDirectory);
            var mappingPath = Path.Combine(TestContext.TestResultsDirectory, $"webpartmapping-{Guid.NewGuid():N}.xml");
            File.WriteAllText(mappingPath, BasePageTransformator.LoadDefaultWebPartMappingFile());

            try
            {
                using (var sourceContext = CreateContext("https://contoso.sharepoint.com/sites/enterprise-wiki"))
                {
                    Assert.ThrowsException<ArgumentException>(
                        () => new PublishingPageTransformator(sourceContext, null, mappingPath, null));
                }
            }
            finally
            {
                File.Delete(mappingPath);
            }
        }

        [TestMethod]
        public void SameWebTargetIsAcceptedWithoutAdditionalOptions()
        {
            var result = ValidateSameWeb(hasWritableSitePages: true);

            Assert.AreEqual(PublishingPageTransformationTarget.SameWeb, result);
        }

        [TestMethod]
        public void SameSiteCollectionDifferentWebFailsClosed()
        {
            var result = PublishingPageTransformationValidator.ValidateTarget(
                SourceSiteId,
                SourceSiteId,
                SourceWebId,
                Guid.Parse("7896708f-f5ea-4f22-aeb3-6223bf8897b0"),
                true);

            Assert.AreEqual(PublishingPageTransformationTarget.SameSiteCollectionDifferentWeb, result);
        }

        [TestMethod]
        public void ConstructorRetainsAnExplicitTargetContext()
        {
            using (var sourceContext = CreateContext("https://contoso.sharepoint.com/sites/enterprise-wiki"))
            using (var targetContext = CreateContext("https://contoso.sharepoint.com/sites/modern-target"))
            {
                var transformator = CreateTransformator(sourceContext, targetContext);

                Assert.AreSame(sourceContext, transformator.sourceClientContext);
                Assert.AreSame(targetContext, transformator.targetClientContext);
            }
        }

        [TestMethod]
        public void ConstructorStillRequiresSourceContext()
        {
            Assert.ThrowsException<ArgumentException>(() => CreateTransformator(null, null));
        }

        [TestMethod]
        public void SameWebSupportsGeneralPublishingPagesAndRequiresWritableSitePages()
        {
            Assert.AreEqual(
                PublishingPageTransformationTarget.SameWebRequiresWritableSitePages,
                ValidateSameWeb(false));
            Assert.AreEqual(
                PublishingPageTransformationTarget.SameWeb,
                ValidateSameWeb(true));
        }

        [DataTestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void SitePagesFeaturePreflightRejectsMissingFeatureWithActionableError(bool hasUnrelatedFeature)
        {
            var fixture = new SitePagesFeatureFixture();
            if (hasUnrelatedFeature)
            {
                fixture.AddFeature(Guid.Parse("94c94ca6-b32f-4da9-a9e3-1f3d343d7ecb"));
            }

            using (var context = fixture.CreateContext())
            {
                var transformator = CreateTransformator(context, context);
                var exception = Assert.ThrowsException<InvalidOperationException>(() =>
                    transformator.EnsureSitePagesFeatureEnabled(PublishingPageTransformationTarget.SameWeb));

                StringAssert.Contains(exception.Message, LogStrings.Error_InPlacePublishingPageSitePagesFeatureNotEnabled);
                StringAssert.Contains(exception.Message, context.Uri.AbsoluteUri);
                StringAssert.Contains(exception.Message, Constants.FeatureId_Web_ModernPage.ToString());
                StringAssert.Contains(exception.Message, "Manage site features");
                Assert.AreEqual(1, fixture.RequestCount);
                Assert.IsFalse(context.HasPendingRequests);
            }
        }

        [TestMethod]
        public void SitePagesFeaturePreflightAcceptsEnabledFeatureWithoutWrites()
        {
            var fixture = new SitePagesFeatureFixture();
            fixture.AddFeature(Constants.FeatureId_Web_ModernPage);

            using (var context = fixture.CreateContext())
            {
                CreateTransformator(context, context).EnsureSitePagesFeatureEnabled(PublishingPageTransformationTarget.SameWeb);

                Assert.AreEqual(1, fixture.RequestCount);
                Assert.IsFalse(context.HasPendingRequests);
            }
        }

        [DataTestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void SitePagesFeaturePreflightRefreshesAReusedContext(bool initiallyEnabled)
        {
            var fixture = new SitePagesFeatureFixture();
            if (initiallyEnabled)
            {
                fixture.AddFeature(Constants.FeatureId_Web_ModernPage);
            }

            using (var context = fixture.CreateContext())
            {
                var transformator = CreateTransformator(context, context);
                Action preflight = () => transformator.EnsureSitePagesFeatureEnabled(PublishingPageTransformationTarget.SameWeb);
                if (initiallyEnabled)
                {
                    preflight();
                    fixture.Features.Clear();
                    Assert.ThrowsException<InvalidOperationException>(preflight);
                }
                else
                {
                    Assert.ThrowsException<InvalidOperationException>(preflight);
                    fixture.AddFeature(Constants.FeatureId_Web_ModernPage);
                    preflight();
                }

                Assert.AreEqual(2, fixture.RequestCount);
            }
        }

        [TestMethod]
        public void SitePagesFeaturePreflightDoesNotQueryCrossSiteTargets()
        {
            var fixture = new SitePagesFeatureFixture();
            using (var context = fixture.CreateContext())
            {
                CreateTransformator(context, context).EnsureSitePagesFeatureEnabled(PublishingPageTransformationTarget.CrossSiteCollection);

                Assert.AreEqual(0, fixture.RequestCount);
                Assert.IsFalse(context.HasPendingRequests);
            }
        }

        [TestMethod]
        public void SitePagesFeaturePreflightPreservesQueryFailures()
        {
            var fixture = new SitePagesFeatureFixture { FailRequests = true };
            using (var context = fixture.CreateContext())
            {
                var exception = Assert.ThrowsException<SharePointRestServiceException>(() =>
                    CreateTransformator(context, context).EnsureSitePagesFeatureEnabled(PublishingPageTransformationTarget.SameWeb));

                StringAssert.Contains(((SharePointRestError)exception.Error).Message, "Feature query failed");
                Assert.IsFalse(exception.ToString().Contains(LogStrings.Error_InPlacePublishingPageSitePagesFeatureNotEnabled));
                Assert.AreEqual(1, fixture.RequestCount);
            }
        }

        [TestMethod]
        public void CrossSiteCollectionKeepsExistingTargetPolicyAndPermissionSemantics()
        {
            var result = PublishingPageTransformationValidator.ValidateTarget(
                SourceSiteId,
                Guid.Parse("2e33ad34-f43a-4d75-af55-e0deba981252"),
                SourceWebId,
                Guid.Empty,
                false);

            Assert.AreEqual(PublishingPageTransformationTarget.CrossSiteCollection, result);
            Assert.IsTrue(PublishingPageTransformationValidator.CanOverwriteTarget(result, true));
            Assert.IsTrue(PublishingPageTransformationValidator.UsesCrossSitePermissionSemantics(result));
        }

        [TestMethod]
        public void SameWebNeverOverwritesAndUsesInPlacePermissionSemantics()
        {
            var result = ValidateSameWeb(true);

            Assert.IsFalse(PublishingPageTransformationValidator.CanOverwriteTarget(result, true));
            Assert.IsFalse(PublishingPageTransformationValidator.UsesCrossSitePermissionSemantics(result));
        }

        [TestMethod]
        public void SameWebUrlTransformationIsANoOp()
        {
            const string webUrl = "https://contoso.sharepoint.com/sites/enterprise-wiki";
            const string sourceUrl = "/sites/enterprise-wiki/Pages/source.aspx";

            using (var sourceContext = CreateContext(webUrl))
            using (var targetContext = CreateContext(webUrl))
            {
                var information = new PublishingPageTransformationInformation(null);
                var transformator = new UrlTransformator(information, sourceContext, targetContext);

                Assert.AreEqual(sourceUrl, transformator.Transform(sourceUrl));
            }
        }

        [TestMethod]
        public void SameWebAssetTransferIsANoOp()
        {
            const string webUrl = "https://contoso.sharepoint.com/sites/enterprise-wiki";
            const string sourceAssetUrl = "/sites/enterprise-wiki/PublishingImages/image.png";

            using (var sourceContext = CreateContext(webUrl))
            using (var targetContext = CreateContext(webUrl))
            {
                var transfer = new AssetTransfer(sourceContext, targetContext);

                Assert.AreEqual(sourceAssetUrl, transfer.TransferAsset(sourceAssetUrl, "target.aspx"));
            }
        }

        [TestMethod]
        public void TransformSeamKnownCollisionNeverInvokesAddAndKeepsSourceUnchanged()
        {
            using (var sourceContext = CreateContext("https://contoso.sharepoint.com/sites/enterprise-wiki"))
            using (var targetContext = CreateContext("https://contoso.sharepoint.com/sites/enterprise-wiki"))
            {
                var information = CreateInPlaceInformation(sourceContext, overwrite: true);
                var sourceBefore = SnapshotSource(information.SourcePage);
                var sourceHadPendingRequest = sourceContext.HasPendingRequests;
                var addCalls = 0;
                var transformator = CreateTransformator(sourceContext, targetContext);

                Assert.ThrowsException<ArgumentException>(() => transformator.CreateTargetPageAfterCollisionProbe(
                    PublishingPageTransformationTarget.SameWeb,
                    information,
                    () => null,
                    _ =>
                    {
                        addCalls++;
                        return null;
                    },
                    out _));

                Assert.AreEqual(0, addCalls, "AddClientSidePage seam must not run for a known in-place collision.");
                AssertSourceUnchanged(sourceBefore, information.SourcePage);
                Assert.AreEqual(sourceHadPendingRequest, sourceContext.HasPendingRequests, "The source context request state changed.");
            }
        }

        [TestMethod]
        public void TransformSeamRejectedInPlaceTargetsNeverProbeOrAddAndKeepSourceUnchanged()
        {
            using (var sourceContext = CreateContext("https://contoso.sharepoint.com/sites/enterprise-wiki"))
            using (var targetContext = CreateContext("https://contoso.sharepoint.com/sites/enterprise-wiki"))
            {
                var information = CreateInPlaceInformation(sourceContext, overwrite: true);
                var sourceBefore = SnapshotSource(information.SourcePage);
                var sourceHadPendingRequest = sourceContext.HasPendingRequests;
                var transformator = CreateTransformator(sourceContext, targetContext);

                foreach (var rejectedTarget in new[]
                {
                    PublishingPageTransformationTarget.SameSiteCollectionDifferentWeb,
                    PublishingPageTransformationTarget.SameWebRequiresWritableSitePages,
                })
                {
                    var probeCalls = 0;
                    var addCalls = 0;

                    var exception = Assert.ThrowsException<ArgumentException>(() => transformator.CreateTargetPageAfterCollisionProbe(
                        rejectedTarget,
                        information,
                        () =>
                        {
                            probeCalls++;
                            return null;
                        },
                        _ =>
                        {
                            addCalls++;
                            return null;
                        },
                        out _));

                    Assert.AreEqual(
                        rejectedTarget == PublishingPageTransformationTarget.SameSiteCollectionDifferentWeb
                            ? LogStrings.Error_SameSiteTransferDifferentWeb
                            : LogStrings.Error_InPlacePublishingPageRequiresWritableSitePages,
                        exception.Message);
                    Assert.AreEqual(0, probeCalls, $"Target probe ran for rejected target '{rejectedTarget}'.");
                    Assert.AreEqual(0, addCalls, $"AddClientSidePage seam ran for rejected target '{rejectedTarget}'.");
                    AssertSourceUnchanged(sourceBefore, information.SourcePage);
                    Assert.AreEqual(sourceHadPendingRequest, sourceContext.HasPendingRequests, "The source context request state changed.");
                }
            }
        }

        [TestMethod]
        public void TransformSeamInconclusiveProbeNeverInvokesAddAndKeepsSourceUnchanged()
        {
            using (var sourceContext = CreateContext("https://contoso.sharepoint.com/sites/enterprise-wiki"))
            using (var targetContext = CreateContext("https://contoso.sharepoint.com/sites/enterprise-wiki"))
            {
                var information = CreateInPlaceInformation(sourceContext, overwrite: true);
                var sourceBefore = SnapshotSource(information.SourcePage);
                var sourceHadPendingRequest = sourceContext.HasPendingRequests;
                var addCalls = 0;
                var transformator = CreateTransformator(sourceContext, targetContext);

                var exception = Assert.ThrowsException<InvalidOperationException>(() => transformator.CreateTargetPageAfterCollisionProbe(
                    PublishingPageTransformationTarget.SameWeb,
                    information,
                    () => throw new InvalidOperationException("target probe inconclusive"),
                    _ =>
                    {
                        addCalls++;
                        return null;
                    },
                    out _));

                Assert.AreEqual("target probe inconclusive", exception.Message);
                Assert.AreEqual(0, addCalls, "AddClientSidePage seam must not run after an inconclusive in-place probe.");
                AssertSourceUnchanged(sourceBefore, information.SourcePage);
                Assert.AreEqual(sourceHadPendingRequest, sourceContext.HasPendingRequests, "The source context request state changed.");
            }
        }

        [TestMethod]
        public void TransformSeamConfirmedMissingTargetInvokesAddOnce()
        {
            using (var sourceContext = CreateContext("https://contoso.sharepoint.com/sites/enterprise-wiki"))
            using (var targetContext = CreateContext("https://contoso.sharepoint.com/sites/enterprise-wiki"))
            {
                var information = CreateInPlaceInformation(sourceContext, overwrite: false);
                var addCalls = 0;
                var addedPageName = string.Empty;
                var transformator = CreateTransformator(sourceContext, targetContext);

                transformator.CreateTargetPageAfterCollisionProbe(
                    PublishingPageTransformationTarget.SameWeb,
                    information,
                    () => throw new PageDoesNotExistInWebException($"{information.TargetPageName} - {LogStrings.TransformPageDoesNotExistInWeb}"),
                    pageName =>
                    {
                        addCalls++;
                        addedPageName = pageName;
                        return null;
                    },
                    out _);

                Assert.AreEqual(1, addCalls);
                Assert.AreEqual("converted/source.aspx", addedPageName);
            }
        }

        [TestMethod]
        public void TargetPageNameWithoutExtensionIsCanonicalized()
        {
            // Saving appends .aspx, so an uncanonicalized name would probe and read back a different
            // file than the one written, letting an existing target page be overwritten unnoticed.
            Assert.AreEqual("existing.aspx", BasePageTransformator.EnsureAspxExtension("existing"));
        }

        [TestMethod]
        public void TargetPageNameKeepsAnExistingExtensionRegardlessOfCasing()
        {
            Assert.AreEqual("existing.aspx", BasePageTransformator.EnsureAspxExtension("existing.aspx"));
            Assert.AreEqual("existing.ASPX", BasePageTransformator.EnsureAspxExtension("existing.ASPX"));
        }

        [TestMethod]
        public void TargetPageNameCanonicalizationIsIdempotent()
        {
            var canonicalized = BasePageTransformator.EnsureAspxExtension("existing");

            Assert.AreEqual(canonicalized, BasePageTransformator.EnsureAspxExtension(canonicalized));
        }

        [TestMethod]
        public void TargetPageNameCanonicalizationKeepsEmbeddedDots()
        {
            Assert.AreEqual("report.v2.aspx", BasePageTransformator.EnsureAspxExtension("report.v2"));
        }

        [TestMethod]
        public void TargetPageNameCanonicalizationLeavesAnAbsentNameToTheSourcePageDefault()
        {
            Assert.IsNull(BasePageTransformator.EnsureAspxExtension(null));
            Assert.AreEqual(string.Empty, BasePageTransformator.EnsureAspxExtension(string.Empty));
        }

        private static PublishingPageTransformationTarget ValidateSameWeb(
            bool hasWritableSitePages)
        {
            return PublishingPageTransformationValidator.ValidateTarget(
                SourceSiteId,
                SourceSiteId,
                SourceWebId,
                SourceWebId,
                hasWritableSitePages);
        }

        private static PublishingPageTransformator CreateTransformator(PnPContext sourceContext, PnPContext targetContext)
        {
            return new PublishingPageTransformator(sourceContext, targetContext, new PageTransformation(), null);
        }

        private static PublishingPageTransformationInformation CreateInPlaceInformation(PnPContext sourceContext, bool overwrite)
        {
            var sourcePage = CoreTestContext.Item(sourceContext, 7);
            sourcePage["CCD_SourceIdentity"] = "Pages/7/v3";
            sourcePage["CCD_SourceDigest"] = "sha256:unchanged";

            return new PublishingPageTransformationInformation(sourcePage, overwrite)
            {
                Folder = "converted/",
                TargetPageName = "source.aspx",
            };
        }

        private static Dictionary<string, string> SnapshotSource(IListItem sourcePage)
        {
            return sourcePage.Values.ToDictionary(
                pair => pair.Key,
                pair => pair.Value?.ToString());
        }

        private static void AssertSourceUnchanged(Dictionary<string, string> expected, IListItem actual)
        {
            var actualSnapshot = SnapshotSource(actual);
            CollectionAssert.AreEquivalent(expected.Keys.ToArray(), actualSnapshot.Keys.ToArray());

            foreach (var pair in expected)
            {
                Assert.AreEqual(pair.Value, actualSnapshot[pair.Key], $"Source field '{pair.Key}' changed.");
            }
        }

        private sealed class PublishingFixture
        {
            private const string PageUrl = "/sites/enterprise-wiki/SitePages/modern.aspx";
            private static readonly Guid FileId = Guid.Parse("ab7b36cc-940f-4721-9b1e-bd26876ced64");
            internal string Failure { get; set; }
            internal string ErrorMessage { get; set; }
            internal IFile SavedPage { get; private set; }
            internal int StampRequests { get; private set; }
            internal int PublishRequests { get; private set; }
            internal int ReloadRequests { get; private set; }

            internal PnPContext CreateContext()
            {
                var context = PublishingPageInPlaceTransformationTests.CreateContext("https://contoso.sharepoint.com/sites/enterprise-wiki");
                var item = CoreTestContext.Item(context);
                SavedPage = Mock.Of<IFile>(file => file.ServerRelativeUrl == PageUrl && file.ListItemAllFields == item);
                CoreTestContext.SetResponse(context, Respond);
                return context;
            }

            private HttpResponseMessage Respond(HttpRequestMessage request, string body)
            {
                var path = request.RequestUri.AbsolutePath;
                string operation;
                if (path.EndsWith("/_vti_bin/client.svc/ProcessQuery", StringComparison.OrdinalIgnoreCase))
                {
                    Assert.AreEqual(HttpMethod.Post, request.Method);
                    var xml = XDocument.Parse(body);
                    var setValue = xml.Descendants().Single(element =>
                        element.Name.LocalName == "Method" && (string)element.Attribute("Name") == "SetFieldValue");
                    var parameters = setValue.Descendants().Where(element => element.Name.LocalName == "Parameter").ToArray();
                    Assert.AreEqual("sharepointpnp_pagemodernization", parameters[0].Value);
                    Assert.IsFalse(string.IsNullOrEmpty(parameters[1].Value));
                    Assert.IsTrue(xml.Descendants().Any(element => element.Name.LocalName == "Identity" &&
                        ((string)element.Attribute("Name")).EndsWith(":file:" + PageUrl, StringComparison.Ordinal)));
                    StampRequests++;
                    return Failure == "stamp"
                        ? CoreTestContext.Json(new object[] { new { TraceCorrelationId = Guid.NewGuid(), ErrorInfo = new
                            { ErrorMessage, ErrorCode = -2147024891, ErrorTypeName = "System.UnauthorizedAccessException" } } })
                        : CoreTestContext.Json(new object[] { new { ErrorInfo = (object)null } });
                }
                if (path.Contains("/publish(", StringComparison.OrdinalIgnoreCase))
                {
                    Assert.AreEqual(HttpMethod.Post, request.Method);
                    Assert.AreEqual(1, StampRequests, "The file property bag must be persisted before publication.");
                    PublishRequests++;
                    operation = "publish";
                }
                else if (path.EndsWith("/items(1)", StringComparison.OrdinalIgnoreCase))
                {
                    Assert.AreEqual(HttpMethod.Get, request.Method);
                    ReloadRequests++;
                    operation = "reload";
                }
                else if (path.Contains("/GetFileBy", StringComparison.OrdinalIgnoreCase))
                {
                    Assert.AreEqual(HttpMethod.Get, request.Method, "SP.File does not support HTTP PATCH; update its Properties instead.");
                    operation = "lookup";
                }
                else
                {
                    throw new InvalidOperationException($"Unexpected publishing request: {request.Method} {request.RequestUri}");
                }

                if (Failure == "client")
                    throw new InvalidOperationException(ErrorMessage);
                if (Failure == operation)
                    return CoreTestContext.Error("Microsoft.SharePoint.SPException", ErrorMessage, -2146232832);
                if (operation == "reload")
                    return CoreTestContext.Json(new { Id = 1 });
                if (operation == "publish" || request.Method != HttpMethod.Get)
                    return CoreTestContext.Json(new { });
                return CoreTestContext.Json(new
                {
                    UniqueId = FileId,
                    ServerRelativeUrl = PageUrl,
                    Properties = new Dictionary<string, object>()
                });
            }
        }

        private sealed class SitePagesFeatureFixture
        {
            private const string WebUrl = "https://contoso.sharepoint.com/sites/enterprise-wiki";
            internal readonly List<object> Features = new List<object>();
            internal bool FailRequests { get; set; }
            internal int RequestCount { get; private set; }

            internal void AddFeature(Guid id)
            {
                Features.Add(new { DefinitionId = id });
            }

            internal PnPContext CreateContext()
            {
                var context = PublishingPageInPlaceTransformationTests.CreateContext(WebUrl);
                CoreTestContext.SetResponse(context, Respond);
                return context;
            }

            private HttpResponseMessage Respond(HttpRequestMessage request, string body)
            {
                RequestCount++;
                Assert.AreEqual(HttpMethod.Get, request.Method,
                    "The Site Pages preflight must only read the active feature collection.");
                var expanded = request.RequestUri.AbsolutePath.EndsWith("/_api/web", StringComparison.OrdinalIgnoreCase);
                Assert.IsTrue(expanded
                    ? Uri.UnescapeDataString(request.RequestUri.Query).Contains("Features", StringComparison.OrdinalIgnoreCase)
                    : request.RequestUri.AbsolutePath.EndsWith("/features", StringComparison.OrdinalIgnoreCase));
                if (FailRequests)
                {
                    return CoreTestContext.Error("System.UnauthorizedAccessException", "Feature query failed", -2147024891);
                }
                return expanded
                    ? CoreTestContext.Json(new { Features })
                    : CoreTestContext.Json(new { value = Features });
            }
        }

        private static PnPContext CreateContext(string webUrl)
        {
            CacheManager.Instance.SetSharePointVersion(new Uri(webUrl), SPVersion.SPO);
            CacheManager.Instance.SetExactSharePointVersion(new Uri(webUrl), "16.0.0.26000");
            return CoreTestContext.Create(webUrl);
        }
    }
}
