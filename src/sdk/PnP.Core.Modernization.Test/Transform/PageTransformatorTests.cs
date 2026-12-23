using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Net.Http;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using PnP.Core.Modernization.Cache;
using PnP.Core.Modernization.Telemetry;
using PnP.Core.Modernization.Transform;

namespace PnP.Core.Modernization.Tests.Transform
{
    [TestClass]
    [TestCategory("Offline")]
    public class PageTransformatorTests
    {
        [DataTestMethod]
        [DataRow("{B6917CB1-93A0-4B97-A84D-7CF49975D4EC}", true)]
        [DataRow("b6917cb1-93a0-4b97-a84d-7cf49975d4ec", true)]
        [DataRow("invalid", false)]
        [DataRow(null, false)]
        public void ModernPageGuardAcceptsStreamGuidFormatting(string applicationId, bool modern)
        {
            using var context = CoreTestContext.Create(respond: (_, _) =>
                CoreTestContext.Json(new { value = Array.Empty<object>() }));
            var item = CoreTestContext.Item(context);
            item[Constants.FileRefField] = "/sites/test/SitePages/input.aspx";
            item[Constants.FileLeafRefField] = "input.aspx";
            item[Constants.ClientSideApplicationIdField] = applicationId;
            item["PageLayoutType"] = "Article";
            var transformator = new PageTransformator(context, new PageTransformation());
            var observer = new Mock<ILogObserver>();
            transformator.RegisterObserver(observer.Object);

            var error = Assert.ThrowsException<ArgumentException>(() =>
                transformator.Transform(new PageTransformationInformation(item) { SkipTelemetry = true }));

            var expected = modern ? LogStrings.Error_SourcePageIsModern : LogStrings.Error_BasicASPXPageCannotTransform;
            Assert.AreEqual(expected, error.Message);
            observer.Verify(log => log.Error(It.Is<LogEntry>(entry => entry.Message == expected)), Times.Once);
        }

        [DataTestMethod]
        [DataRow("WikiField", "Classic wiki", "WikiPage")]
        [DataRow("HTML_x0020_File_x0020_Type", "SharePoint.WebPartPage.Document", "WebPartPage")]
        [DataRow("Body", "Classic blog", "BlogPage")]
        public void ModernGuidDetectionPreservesClassicPageTypes(string field, string value, string expected)
        {
            using var context = CoreTestContext.Create();
            var item = CoreTestContext.Item(context);
            item[field] = value;
            item[Constants.ClientSideApplicationIdField] = Guid.Empty;
            Assert.AreEqual(expected, item.PageType());
            item[Constants.ClientSideApplicationIdField] = Constants.FeatureId_Web_ModernPage;
            item[field] = null;
            Assert.AreEqual("ClientSidePage", item.PageType());
        }

        [DataTestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void CriticalFailuresPropagateWithAndWithoutLogObservers(bool logging)
        {
            var failure = new InvalidOperationException("Cannot load the source web");
            using var context = CoreTestContext.Create(respond: (_, _) => throw failure);
            var transformator = new PageTransformator(context, BasePageTransformator.LoadDefaultWebPartMapping());
            var observer = new Mock<ILogObserver>();
            if (logging)
            {
                transformator.RegisterObserver(observer.Object);
            }
            var information = new PageTransformationInformation(null)
            {
                SourceFile = Mock.Of<IFile>(),
                SkipTelemetry = true
            };

            var thrown = Assert.ThrowsException<InvalidOperationException>(() => transformator.Transform(information));

            Assert.AreSame(failure, thrown);
            observer.Verify(log => log.Error(It.Is<LogEntry>(entry =>
                entry.IsCriticalException && entry.Exception == failure)), logging ? Times.Once() : Times.Never());
        }

        [TestMethod]
        public void MetadataProjectionLoadsNamesAndTypesNeededByFieldSelection()
        {
            var listId = Guid.NewGuid();
            var fieldId = Guid.NewGuid();
            var schemaReads = 0;
            using var context = CoreTestContext.Create(respond: (request, _) =>
            {
                if (request.RequestUri.AbsolutePath.Contains("/GetFileBy", StringComparison.OrdinalIgnoreCase))
                {
                    return CoreTestContext.Json(new { Name = "target.aspx", ListItemAllFields = new { Id = 2 } });
                }
                if (request.RequestUri.AbsolutePath.Contains("/GetList", StringComparison.OrdinalIgnoreCase) ||
                    request.RequestUri.AbsolutePath.Contains("/Lists(", StringComparison.OrdinalIgnoreCase))
                {
                    var query = Uri.UnescapeDataString(request.RequestUri.Query);
                    var field = new Dictionary<string, object>
                    {
                        ["Id"] = fieldId, ["Title"] = "Custom metadata", ["InternalName"] = "CustomMetadata",
                        ["Hidden"] = false, ["Required"] = false
                    };
                    if (query.Contains("Fields/StaticName")) field["StaticName"] = "CustomMetadata";
                    if (query.Contains("Fields/TypeAsString")) field["TypeAsString"] = "Text";
                    if (query.Contains("Fields/")) schemaReads++;
                    return CoreTestContext.Json(new
                    {
                        Id = listId, Title = "Site Pages", RootFolder = new { ServerRelativeUrl = "/sites/test/SitePages" },
                        Fields = new[] { field }
                    });
                }
                throw new InvalidOperationException($"Unexpected metadata fixture request: {request.RequestUri}");
            });
            var transformator = new PageTransformator(context, BasePageTransformator.LoadDefaultWebPartMapping());
            var information = new PageTransformationInformation(null)
            {
                TargetPageName = "target.aspx", CopyPageMetadata = true, KeepPageSpecificPermissions = false
            };

            transformator.Load(context, information, "WikiPage", out var library);
            var fields = CacheManager.Instance.GetFieldsToCopy(context.Web, library, "WikiPage");

            Assert.AreEqual(1, schemaReads);
            Assert.AreEqual(1, fields.Count);
            Assert.AreEqual(fieldId, fields[0].FieldId);
            Assert.AreEqual("CustomMetadata", fields[0].FieldName);
            Assert.AreEqual("Text", fields[0].FieldType);
        }

        [DataTestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void SummaryLinksUsesCoreProtocolOnlyWhenLosslessFieldDataIsNeeded(bool populated)
        {
            using var context = CoreTestContext.Create(respond: (_, _) =>
                CoreTestContext.Json(new { SummaryLinks = populated ? "<div>Link label</div>" : "" }));
            var rawItem = CoreTestContext.Item(context);
            var field = new Mock<IField>();
            field.SetupGet(value => value.InternalName).Returns("SummaryLinks");
            field.SetupGet(value => value.EntityPropertyName).Returns("SummaryLinks");
            field.SetupGet(value => value.TypeAsString).Returns("SummaryLinks");
            var fields = new Mock<IFieldCollection>();
            fields.SetupGet(value => value.RequestedItems).Returns(new[] { field.Object });
            fields.Setup(value => value.LoadAsync(It.IsAny<Expression<Func<IField, object>>[]>()))
                .Returns(Task.CompletedTask);
            var result = new Mock<ICamlQueryCsomResult>();
            result.SetupGet(value => value.Items).Returns(new[] { rawItem });
            var list = new Mock<IList>();
            list.SetupGet(value => value.Id).Returns(Guid.NewGuid());
            list.SetupGet(value => value.Fields).Returns(fields.Object);
            list.Setup(value => value.LoadItemsByCamlQueryViaCsom(It.IsAny<CamlQueryOptions>())).Returns(result.Object);
            var page = new Mock<IListItem>();
            page.SetupGet(value => value.ParentList).Returns(list.Object);
            page.SetupGet(value => value.PnPContext).Returns(context);
            page.SetupGet(value => value.Id).Returns(1);
            page.SetupGet(value => value.Values).Returns(rawItem.Values);

            var loaded = BasePageTransformator.LoadSourcePageFields(page.Object);

            Assert.AreSame(populated ? rawItem : page.Object, loaded);
            list.Verify(value => value.LoadItemsByCamlQueryViaCsom(It.Is<CamlQueryOptions>(
                query => query.DatesInUtc == true && query.ViewXml.Contains("<RowLimit>1</RowLimit>"))),
                populated ? Times.Once() : Times.Never());
        }

        [TestMethod]
        public void PublishingLayoutIdentifiesPublishingPagesWhenRestOmitsAudience()
        {
            using var context = CoreTestContext.Create();
            var item = CoreTestContext.Item(context);
            item[Constants.PublishingPageLayoutField] = Mock.Of<IFieldUrlValue>(
                value => value.Url == "https://contoso.sharepoint.com/_catalogs/masterpage/ArticleLeft.aspx");

            Assert.AreEqual("PublishingPage", item.PageType());
            item[Constants.ClientSideApplicationIdField] = Constants.FeatureId_Web_ModernPage.ToString();
            Assert.AreEqual("ClientSidePage", item.PageType());
        }

        [TestMethod]
        public void SourceFieldsLoadThroughCoreWithoutBecomingPendingMetadataWrites()
        {
            using var context = CoreTestContext.Create();
            var item = CoreTestContext.Item(context);
            item["Title"] = "Source title";
            var names = new[] { "Title", "FileRef", "FileLeafRef", "FileDirRef", "HTML_x0020_File_x0020_Type", "PublishingPageImage", "PublishingImageCaption" };
            var fields = names.Select(name => new
            {
                Id = Guid.NewGuid(), InternalName = name, EntityPropertyName = name, Title = name,
                TypeAsString = name == "PublishingPageImage" ? "Image" : "Text", FieldTypeKind = 2
            }).ToArray();
            var requests = 0;
            CoreTestContext.SetResponse(context, (request, body) =>
            {
                if (request.Method == HttpMethod.Get)
                {
                    if (request.RequestUri.AbsolutePath.EndsWith("/items", StringComparison.OrdinalIgnoreCase))
                        return CoreTestContext.Json(new { value = new[] { new { Id = 1, Title = "Source title" } } });
                    if (request.RequestUri.AbsolutePath.Contains("/items(", StringComparison.OrdinalIgnoreCase))
                        return CoreTestContext.Json(new
                        {
                            Id = 1, Title = "Source title", PublishingImageCaption = "<p>Raw caption</p>",
                            ParentList = new { Id = item.ParentList.Id, Fields = fields }
                        });
                    return request.RequestUri.AbsolutePath.EndsWith("/fields", StringComparison.OrdinalIgnoreCase)
                        ? CoreTestContext.Json(new { value = fields })
                        : CoreTestContext.Json(new { Id = item.ParentList.Id, Fields = fields });
                }
                requests++;
                Assert.AreEqual(HttpMethod.Post, request.Method);
                StringAssert.Contains(body, "FileRef");
                StringAssert.Contains(body, "FileLeafRef");
                StringAssert.Contains(body, "FileDirRef");
                StringAssert.Contains(body, "HTML_x0020_File_x0020_Type");
                StringAssert.Contains(body, "PublishingPageImage");
                return CoreTestContext.Json(new
                {
                    Row = new[]
                    {
                        new
                        {
                            ID = "1", Title = "Source title", FileRef = "/sites/test/SitePages/source.aspx",
                            FileLeafRef = "source.aspx", FileDirRef = "/sites/test/SitePages",
                            HTML_x0020_File_x0020_Type = "SharePoint.WebPartPage.Document",
                            PublishingPageImage = "<img alt='Original image' src='/image.png'>",
                            PublishingImageCaption = "<div class=\"ms-rtestate-field\"><p>Raw caption</p></div>"
                        }
                    }
                });
            });

            var loaded = BasePageTransformator.LoadSourcePageFields(item);
            BasePageTransformator.LoadSourcePageFields(loaded);

            Assert.AreEqual("source.aspx", loaded["FileLeafRef"]);
            Assert.AreEqual("Source title", loaded["Title"]);
            Assert.AreEqual("WebPartPage", loaded.PageType());
            Assert.AreEqual("<p>Raw caption</p>", loaded["PublishingImageCaption"]);
            Assert.IsFalse(loaded.Values.HasChanges);
            Assert.AreEqual(1, requests);
        }

        [DataTestMethod]
        [DataRow("https://contoso.sharepoint.com/sites/source", "https://contoso.sharepoint.com/sites/source")]
        [DataRow("https://contoso.sharepoint.com/sites/source", "https://contoso.sharepoint.com/sites/source/")]
        [DataRow("https://contoso.sharepoint.com/sites/source/subweb", "https://contoso.sharepoint.com/sites/source/subweb/")]
        public void NormalizeSameSiteTargetContext_UsesSourceOnlyModeAndPreservesTargetFolder(string sourceUrl, string targetUrl)
        {
            using (var sourceContext = CoreTestContext.Create(sourceUrl))
            using (var targetContext = CoreTestContext.Create(targetUrl))
            {
                CacheManager.Instance.SetSharePointVersion(new Uri(sourceContext.Uri.AbsoluteUri), SPVersion.SPO);
                CacheManager.Instance.SetSharePointVersion(new Uri(targetContext.Uri.AbsoluteUri), SPVersion.SPO);
                var transformationInformation = new PageTransformationInformation(null)
                {
                    TargetPageFolder = "Modernized",
                    TargetPageFolderOverridesDefaultFolder = true,
                    TargetPageName = "Converted.aspx"
                };
                var transformator = new PageTransformator(sourceContext, targetContext, new PageTransformation());
                transformator.CrossFarmTransformationValidation(transformationInformation);
                Assert.IsFalse(transformationInformation.IsCrossSiteTransformation);

                var siteId = Guid.NewGuid();
                var webId = Guid.NewGuid();
                var normalized = transformator.NormalizeSameSiteTargetContext(siteId, siteId, webId, webId, transformationInformation);

                Assert.IsTrue(normalized);
                Assert.IsNull(transformator.targetClientContext);
                Assert.AreSame(sourceContext, transformator.sourceClientContext);
                Assert.AreEqual("Modernized", transformationInformation.TargetPageFolder);
                Assert.IsTrue(transformationInformation.TargetPageFolderOverridesDefaultFolder);
                Assert.AreEqual("Converted.aspx", transformationInformation.TargetPageName);
                Assert.IsFalse(transformationInformation.TargetPageTakesSourcePageName);
                Assert.IsFalse(transformationInformation.IsCrossSiteTransformation);
                Assert.IsFalse(transformationInformation.IsCrossFarmTransformation);
                Assert.AreEqual(SPVersion.SPO, transformationInformation.TargetVersion);
                Assert.AreEqual(transformationInformation.SourceVersionNumber, transformationInformation.TargetVersionNumber);
            }
        }

        [DataTestMethod]
        [DataRow("https://contoso.sharepoint.com/sites/source", "https://contoso.sharepoint.com/sites/source/subweb", false)]
        [DataRow("https://contoso.sharepoint.com/sites/source/subweb", "https://contoso.sharepoint.com/sites/source", true)]
        [DataRow("https://contoso.sharepoint.com/sites/source/first", "https://contoso.sharepoint.com/sites/source/second", false)]
        public void NormalizeSameSiteTargetContext_DifferentWebInSameSiteRejectsWithoutChangingState(
            string sourceUrl, string targetUrl, bool overwrite)
        {
            using (var sourceContext = CoreTestContext.Create(sourceUrl))
            using (var targetContext = CoreTestContext.Create(targetUrl))
            {
                var information = new PageTransformationInformation(null)
                {
                    IsCrossSiteTransformation = true,
                    SourceVersion = SPVersion.SPO,
                    SourceVersionNumber = "16.0.0.0",
                    TargetVersion = SPVersion.SPO,
                    TargetVersionNumber = "16.0.0.0",
                    TargetPageName = "Converted.aspx",
                    TargetPageFolder = "Modernized",
                    TargetPageFolderOverridesDefaultFolder = true,
                    Overwrite = overwrite
                };
                var observer = new Mock<ILogObserver>();
                var transformator = new PageTransformator(sourceContext, targetContext, new PageTransformation());
                transformator.RegisterObserver(observer.Object);
                var siteId = Guid.NewGuid();

                var exception = Assert.ThrowsException<ArgumentException>(() =>
                    transformator.NormalizeSameSiteTargetContext(siteId, siteId, Guid.NewGuid(), Guid.NewGuid(), information));

                Assert.AreEqual(LogStrings.Error_SameSiteTransferDifferentWeb, exception.Message);
                observer.Verify(log => log.Error(It.Is<LogEntry>(entry =>
                    entry.Message == LogStrings.Error_SameSiteTransferDifferentWeb &&
                    entry.Heading == LogStrings.Heading_SharePointConnection)), Times.Once);
                Assert.AreSame(sourceContext, transformator.sourceClientContext);
                Assert.AreSame(targetContext, transformator.targetClientContext);
                Assert.IsTrue(information.IsCrossSiteTransformation);
                Assert.IsFalse(information.IsCrossFarmTransformation);
                Assert.AreEqual(SPVersion.SPO, information.TargetVersion);
                Assert.AreEqual("16.0.0.0", information.TargetVersionNumber);
                Assert.AreEqual("Converted.aspx", information.TargetPageName);
                Assert.AreEqual("Modernized", information.TargetPageFolder);
                Assert.IsTrue(information.TargetPageFolderOverridesDefaultFolder);
                Assert.IsFalse(information.TargetPageTakesSourcePageName);
                Assert.AreEqual(overwrite, information.Overwrite);
            }
        }

        [TestMethod]
        public void NormalizeSameSiteTargetContext_DifferentSitePreservesTargetSettings()
        {
            using (var sourceContext = CoreTestContext.Create("https://contoso.sharepoint.com/sites/source"))
            using (var targetContext = CoreTestContext.Create("https://fabrikam.sharepoint.com/sites/target"))
            {
                var information = new PageTransformationInformation(null)
                {
                    IsCrossSiteTransformation = true,
                    IsCrossFarmTransformation = true,
                    SourceVersion = SPVersion.SP2019,
                    TargetVersion = SPVersion.SPO,
                    TargetVersionNumber = "16.0.0.0",
                    TargetPageFolder = "Modernized"
                };
                var transformator = new PageTransformator(sourceContext, targetContext, new PageTransformation());

                Assert.IsFalse(transformator.NormalizeSameSiteTargetContext(
                    Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), information));
                Assert.AreSame(targetContext, transformator.targetClientContext);
                Assert.IsTrue(information.IsCrossSiteTransformation);
                Assert.IsTrue(information.IsCrossFarmTransformation);
                Assert.AreEqual(SPVersion.SPO, information.TargetVersion);
                Assert.AreEqual("16.0.0.0", information.TargetVersionNumber);
                Assert.AreEqual("Modernized", information.TargetPageFolder);
            }
        }
    }
}
