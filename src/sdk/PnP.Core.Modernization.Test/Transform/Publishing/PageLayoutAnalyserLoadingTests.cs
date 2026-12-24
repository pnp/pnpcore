using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using PnP.Core.Modernization.Publishing;
using PnP.Core.Modernization.Telemetry;

namespace PnP.Core.Modernization.Tests.Transform.Publishing
{
    [TestClass]
    [TestCategory("Offline")]
    public class PageLayoutAnalyserLoadingTests
    {
        [DataTestMethod]
        [DataRow(null)]
        [DataRow(" ")]
        [DataRow(";#Incomplete;#")]
        [DataRow("Article;#invalid")]
        public void LayoutWithoutUsableAssociationAndNoPageIsSkippedWithGuidance(string association)
        {
            using var context = CoreTestContext.Create();
            var item = CoreTestContext.Item(context);
            item[Constants.FileLeafRefField] = "Incomplete.aspx";
            item[Constants.PublishingAssociatedContentTypeField] = association;
            var observer = new Mock<ILogObserver>();
            var analyser = new PageLayoutAnalyser(context, new[] { observer.Object });

            Assert.IsNull(analyser.AnalysePageLayout(item));
            observer.Verify(log => log.Warning(It.Is<LogEntry>(entry =>
                entry.Message.Contains("Incomplete.aspx") && entry.Message.Contains("explicit page layout mapping"))), Times.Once);
            observer.Verify(log => log.Error(It.IsAny<LogEntry>()), Times.Never);
        }

        [TestMethod]
        public void MissingAssociationUsesOnlyTheCurrentPagesLibrarySchemaAndRetriesFailures()
        {
            var layoutName = $"Shared-{Guid.NewGuid():N}";
            var layoutPath = $"/sites/test/_catalogs/masterpage/{layoutName}.aspx";
            var fileId = Guid.NewGuid();
            var observer = new Mock<ILogObserver>();
            using var context = CoreTestContext.Create();
            var page = CoreTestContext.Item(context);
            page[Constants.PublishingPageLayoutField] = Mock.Of<IFieldUrlValue>(
                value => value.Url == "https://contoso.sharepoint.com" + layoutPath);
            var listId = page.ParentList.Id;
            var contentTypeId = "0x0101";
            var markup = "<%@ Register Tagprefix='Publishing' Namespace='Microsoft.SharePoint.Publishing.WebControls' %>" +
                "<Publishing:RichHtmlField FieldName='PublishingPageContent' runat='server' />";
            CoreTestContext.SetResponse(context, (request, _) =>
            {
                var path = request.RequestUri.AbsolutePath;
                if (path.Contains("/GetFileBy", StringComparison.OrdinalIgnoreCase))
                    return CoreTestContext.Json(new
                    {
                        UniqueId = fileId, ServerRelativeUrl = layoutPath,
                        ListItemAllFields = new
                        {
                            Id = 7, FileLeafRef = layoutName + ".aspx", FileRef = layoutPath,
                            PublishingAssociatedContentType = " "
                        }
                    });
                if (path.EndsWith("/contenttypes", StringComparison.OrdinalIgnoreCase))
                {
                    StringAssert.Contains(path, listId.ToString());
                    StringAssert.Contains(Uri.UnescapeDataString(request.RequestUri.Query).Replace('+', ' '),
                        $"StringId eq '{contentTypeId}'");
                    if (contentTypeId == "0x0101")
                        return CoreTestContext.Json(new { value = Array.Empty<object>() });
                    var name = contentTypeId == "0x0102" ? "PublishingPageContent" : "OtherContent";
                    var field = new { Id = Guid.NewGuid(), InternalName = name, StaticName = name, TypeAsString = "HTML", Hidden = false };
                    return CoreTestContext.Json(new { value = new[] { new { StringId = contentTypeId, Fields = new[] { field } } } });
                }
                if (path.EndsWith("/_layouts/15/download.aspx", StringComparison.OrdinalIgnoreCase))
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(markup) };
                throw new InvalidOperationException($"Unexpected request: {request.RequestUri}");
            });
            var manager = new PageLayoutManager(new[] { observer.Object });
            var mappings = manager.LoadDefaultPageLayoutMappingFile();
            page[Constants.ContentTypeIdField] = contentTypeId;
            Assert.ThrowsException<Exception>(() => manager.GetPageLayoutMappingModel(mappings, page));
            observer.Verify(log => log.Warning(It.Is<LogEntry>(entry => entry.Message.Contains("explicit page layout mapping"))), Times.Once);

            page[Constants.ContentTypeIdField] = contentTypeId = "0x0102";
            var article = manager.GetPageLayoutMappingModel(mappings, page);
            Assert.AreEqual("PublishingPageContent", article.WebParts.Single().Name);
            observer.Verify(log => log.Warning(It.Is<LogEntry>(entry => entry.Message.Contains("source page's library content type"))), Times.Once);

            page[Constants.ContentTypeIdField] = contentTypeId = "0x0103";
            Assert.ThrowsException<Exception>(() => manager.GetPageLayoutMappingModel(mappings, page));
            observer.Verify(log => log.Warning(It.Is<LogEntry>(entry => entry.Message.Contains("No content fields"))), Times.Once);
            markup += "<Publishing:WebPartZone ID='Body' runat='server'></Publishing:WebPartZone>";
            var zones = manager.GetPageLayoutMappingModel(mappings, page);
            Assert.IsNull(zones.WebParts);
            Assert.AreEqual("Body", zones.WebPartZones.Single().ZoneId);
        }

        [TestMethod]
        public void MissingAssociatedContentTypeIdentifiesSkippedLayout()
        {
            using var context = CoreTestContext.Create(respond: (request, _) =>
            {
                StringAssert.EndsWith(request.RequestUri.AbsolutePath.ToLowerInvariant(), "/contenttypes");
                return CoreTestContext.Json(new { value = Array.Empty<object>() });
            });
            var item = CoreTestContext.Item(context);
            item[Constants.FileLeafRefField] = "Unresolved.aspx";
            item[Constants.PublishingAssociatedContentTypeField] = ";#Missing;#0x0101;#";
            var observer = new Mock<ILogObserver>();
            var analyser = new PageLayoutAnalyser(context, new[] { observer.Object });

            Assert.IsNull(analyser.AnalysePageLayout(item));
            observer.Verify(log => log.Warning(It.Is<LogEntry>(entry =>
                entry.Message.Contains("Unresolved.aspx") && entry.Message.Contains("0x0101"))), Times.Once);
            observer.Verify(log => log.Error(It.IsAny<LogEntry>()), Times.Never);
        }

        [DataTestMethod]
        [DataRow(false, "")]
        [DataRow(true, "<a href='/other'><img src='/other.png' alt='Other'></a>")]
        public void MissingAssociationBindsImageFunctionsToTheMatchedField(bool useFieldId, string defaultImage)
        {
            const string layoutPath = "/sites/test/_catalogs/masterpage/Hero.aspx";
            var fileId = Guid.NewGuid();
            var field = new
            {
                Id = Guid.NewGuid(), InternalName = "HeroImage", StaticName = useFieldId ? "Hero" : "HeroImage",
                TypeAsString = "Image", Hidden = false
            };
            var fieldName = useFieldId ? field.Id.ToString() : field.StaticName;
            using var context = CoreTestContext.Create(respond: (request, _) =>
            {
                var path = request.RequestUri.AbsolutePath;
                if (path.Contains("/GetFileBy", StringComparison.OrdinalIgnoreCase))
                    return CoreTestContext.Json(new
                    {
                        UniqueId = fileId, ServerRelativeUrl = layoutPath,
                        ListItemAllFields = new { Id = 7, FileLeafRef = "Hero.aspx", FileRef = layoutPath, PublishingAssociatedContentType = "" }
                    });
                if (path.EndsWith("/contenttypes", StringComparison.OrdinalIgnoreCase))
                    return CoreTestContext.Json(new { value = new[] { new { StringId = "0x0102", Fields = new[] { field } } } });
                if (path.EndsWith("/download.aspx", StringComparison.OrdinalIgnoreCase))
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(
                            "<%@ Register Tagprefix='Publishing' Namespace='Microsoft.SharePoint.Publishing.WebControls' %>" +
                            $"<Publishing:RichImageField FieldName='{fieldName}' runat='server' />")
                    };
                throw new InvalidOperationException($"Unexpected request: {request.RequestUri}");
            });
            var page = CoreTestContext.Item(context);
            page[Constants.PublishingPageLayoutField] = Mock.Of<IFieldUrlValue>(
                value => value.Url == "https://contoso.sharepoint.com" + layoutPath);
            page[Constants.ContentTypeIdField] = "0x0102";
            page["HeroImage"] = "<a href='/hero'><img src='/hero.png' alt='Hero'></a>";
            page["PublishingPageImage"] = defaultImage;
            page["PublishingImageCaption"] = "<p>Caption</p>";

            var image = new PageLayoutAnalyser(context).AnalysePageLayoutFromPublishingPage(page).WebParts.Single();
            var processor = new PublishingFunctionProcessor(page, context, context,
                new PublishingPageTransformation(), new PublishingPageTransformationInformation(page));
            var values = image.Property.ToDictionary(p => p.Name, p =>
                processor.Process(p.Functions, p.Name, PublishingFunctionProcessor.FieldType.String).Item2);

            Assert.AreEqual("HeroImage", image.Name);
            Assert.AreEqual("/hero.png", values["ImageUrl"]);
            Assert.AreEqual("Hero", values["AlternativeText"]);
            Assert.AreEqual("/hero", values["Anchor"]);
            Assert.AreEqual("Caption", values["Caption"]);
        }

        [TestMethod]
        public void GalleryAnalysisLoadsNativeLayoutFieldsAcrossCamlPages()
        {
            var galleryId = Guid.NewGuid();
            const string association = ";#Custom Page;#0x0101;#";
            const string cursor = "Paged=TRUE&p_ID=7";
            int reads = 0;
            using var context = CoreTestContext.Create(respond: (request, body) =>
            {
                var path = request.RequestUri.AbsolutePath;
                if (path.EndsWith("/lists", StringComparison.OrdinalIgnoreCase))
                {
                    return CoreTestContext.Json(new { value = new[] { new { Id = galleryId, BaseTemplate = 116 } } });
                }
                if (path.EndsWith("/client.svc/ProcessQuery", StringComparison.OrdinalIgnoreCase))
                {
                    var xml = XDocument.Parse(body);
                    var properties = xml.Descendants().Where(e => e.Name.LocalName == "Property");
                    var view = XElement.Parse(properties.Single(e => (string)e.Attribute("Name") == "ViewXml").Value);
                    Assert.AreEqual("RecursiveAll", (string)view.Attribute("Scope"));
                    CollectionAssert.IsSubsetOf(new[] { "FileLeafRef", "FileRef", "PublishingAssociatedContentType" },
                        view.Element("ViewFields").Elements("FieldRef").Select(f => (string)f.Attribute("Name")).ToArray());
                    Assert.AreEqual(reads == 0 ? null : cursor,
                        properties.SingleOrDefault(e => (string)e.Attribute("Name") == "PagingInfo")?.Value);
                    var queryId = (int)xml.Descendants().Single(e => e.Name.LocalName == "Query" && e.Attribute("Id") != null).Attribute("Id");
                    string name = ++reads == 1 ? "EnterpriseWiki.aspx" : "Custom.aspx";
                    return CoreTestContext.Json(new object[]
                    {
                        new { ErrorInfo = (object)null, TraceCorrelationId = Guid.NewGuid() }, queryId,
                        new
                        {
                            ListItemCollectionPosition = reads == 1 ? new { PagingInfo = cursor } : null,
                            _Child_Items_ = new[] { new { Id = reads + 6, FileLeafRef = name,
                                FileRef = "/sites/test/_catalogs/masterpage/" + name, PublishingAssociatedContentType = association } }
                        }
                    });
                }
                if (path.Contains(galleryId.ToString(), StringComparison.OrdinalIgnoreCase))
                {
                    var fields = new[]
                    {
                        new { Id = Guid.NewGuid(), InternalName = "PublishingAssociatedContentType", TypeAsString = "ContentTypeId", FieldTypeKind = 25 },
                        new { Id = Guid.NewGuid(), InternalName = "FileLeafRef", TypeAsString = "File", FieldTypeKind = 18 },
                        new { Id = Guid.NewGuid(), InternalName = "FileRef", TypeAsString = "Lookup", FieldTypeKind = 7 }
                    };
                    return CoreTestContext.Json(new { Id = galleryId, Fields = fields });
                }
                throw new InvalidOperationException($"Unexpected gallery request: {request.RequestUri}");
            });

            var layouts = new PageLayoutAnalyser(context).GetAllPageLayouts();

            CollectionAssert.AreEqual(new[] { "EnterpriseWiki.aspx", "Custom.aspx" },
                layouts.Select(layout => layout[Constants.FileLeafRefField]).ToArray());
            Assert.AreEqual(association, layouts[1][Constants.PublishingAssociatedContentTypeField]);
            Assert.IsFalse(context.HasPendingRequests);
        }

        [DataTestMethod]
        [DataRow(false, false, "<%@ Register", false)]
        [DataRow(true, false, "<%@Register", false)]
        [DataRow(true, true, "<%@\tRegister\r\n", false)]
        [DataRow(false, false, "<%@ Register", true)]
        public void PublishingPageAnalysisLoadsGalleryFieldsAndProducesPopulatedMapping(bool hasAssociatedContentType, bool hasFileName, string registration, bool nullCamlAssociation)
        {
            const string siteUrl = "https://contoso.sharepoint.com/sites/test";
            const string layoutPath = "/sites/test/_catalogs/masterpage/CustomLayout.aspx";
            const string contentTypeId = "0x010100C568Db52D9D0A14D9B2FDCC96666E9F2";
            const string canonicalContentTypeId = "0x010100C568DB52D9D0A14D9B2FDCC96666E9F2";
            var fileId = Guid.NewGuid();
            var galleryId = Guid.NewGuid();
            var fields = new[]
            {
                new
                {
                    Id = Guid.NewGuid(), InternalName = "PublishingPageContent", StaticName = "PublishingPageContent",
                    TypeAsString = "HTML", Hidden = false
                },
                new
                {
                    Id = Guid.NewGuid(), InternalName = "CustomMetadata", StaticName = "CustomMetadata",
                    TypeAsString = "Text", Hidden = false
                }
            };
            var contentReads = 0;
            var camlReads = 0;
            using var context = CoreTestContext.Create(siteUrl, (request, body) =>
            {
                var path = request.RequestUri.AbsolutePath;
                var query = Uri.UnescapeDataString(request.RequestUri.Query);
                if (path.EndsWith("/client.svc/ProcessQuery", StringComparison.OrdinalIgnoreCase))
                {
                    camlReads++;
                    var requestXml = XDocument.Parse(body);
                    var viewXml = XDocument.Parse(requestXml.Descendants().Single(element =>
                        element.Name.LocalName == "Property" && (string)element.Attribute("Name") == "ViewXml").Value);
                    Assert.AreEqual("RecursiveAll", (string)viewXml.Root.Attribute("Scope"));
                    Assert.AreEqual("ID", (string)viewXml.Descendants("Eq").Single().Element("FieldRef").Attribute("Name"));
                    Assert.AreEqual("7", viewXml.Descendants("Value").Single().Value);
                    Assert.AreEqual("1", viewXml.Root.Element("RowLimit").Value);
                    CollectionAssert.AreEquivalent(new[] { "PublishingAssociatedContentType", "FileLeafRef" },
                        viewXml.Root.Element("ViewFields").Elements("FieldRef").Select(field => (string)field.Attribute("Name")).ToArray());
                    var queryId = (int)requestXml.Descendants().Single(element =>
                        element.Name.LocalName == "Query" && element.Attribute("Id") != null).Attribute("Id");
                    return CoreTestContext.Json(new object[]
                    {
                        new { ErrorInfo = (object)null, TraceCorrelationId = Guid.NewGuid().ToString() },
                        queryId,
                        new
                        {
                            _ObjectType_ = "SP.ListItemCollection",
                            _Child_Items_ = new[]
                            {
                                new
                                {
                                    Id = 7, FileLeafRef = "CustomLayout.aspx",
                                    PublishingAssociatedContentType = nullCamlAssociation ? null : $";#Custom Page;#{contentTypeId};#"
                                }
                            }
                        }
                    });
                }
                if (path.EndsWith("/_layouts/15/download.aspx", StringComparison.OrdinalIgnoreCase))
                {
                    StringAssert.Contains(query, fileId.ToString());
                    contentReads++;
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(
                            $"{registration} Tagprefix='PublishingWebControls' Namespace='Microsoft.SharePoint.Publishing.WebControls' %>" +
                            "<PublishingWebControls:RichHtmlField FieldName='PublishingPageContent' runat='server' />")
                    };
                }
                if (path.Contains("/GetFileBy", StringComparison.OrdinalIgnoreCase))
                {
                    if (path.EndsWith("/listitemallfields", StringComparison.OrdinalIgnoreCase))
                        return CoreTestContext.Json(new { Id = 7, File = new { UniqueId = fileId, ServerRelativeUrl = layoutPath } });
                    var item = new Dictionary<string, object>
                    {
                        ["Id"] = 7,
                        ["ParentList"] = new { Id = galleryId }
                    };
                    // SharePoint can omit this native field even with explicit or wildcard REST selectors.
                    if (hasAssociatedContentType)
                        item["PublishingAssociatedContentType"] = $"Custom Page;#{contentTypeId}";
                    if (hasFileName)
                        item["FileLeafRef"] = "CustomLayout.aspx";
                    return CoreTestContext.Json(new
                    {
                        UniqueId = fileId, ServerRelativeUrl = layoutPath, ListItemAllFields = item
                    });
                }
                if (path.Contains("/lists", StringComparison.OrdinalIgnoreCase) && !path.Contains("/contenttypes", StringComparison.OrdinalIgnoreCase))
                {
                    StringAssert.Contains(path, galleryId.ToString());
                    if (path.EndsWith("/items(7)", StringComparison.OrdinalIgnoreCase))
                        return CoreTestContext.Json(new { Id = 7, File = new { UniqueId = fileId, ServerRelativeUrl = layoutPath } });
                    var galleryFields = new[]
                    {
                        new { Id = Guid.NewGuid(), InternalName = "PublishingAssociatedContentType", TypeAsString = "ContentTypeId", FieldTypeKind = 25 },
                        new { Id = Guid.NewGuid(), InternalName = "FileLeafRef", TypeAsString = "File", FieldTypeKind = 18 }
                    };
                    return CoreTestContext.Json(new { Id = galleryId, ListItemEntityTypeFullName = "SP.Data.MasterPageGalleryItem", Fields = galleryFields });
                }
                if (path.Contains("/contenttypes", StringComparison.OrdinalIgnoreCase))
                {
                    Assert.AreEqual(nullCamlAssociation, path.Contains("/lists", StringComparison.OrdinalIgnoreCase));
                    StringAssert.Contains(Uri.UnescapeDataString(request.RequestUri.AbsoluteUri), canonicalContentTypeId);
                    if (path.EndsWith("/contenttypes", StringComparison.OrdinalIgnoreCase))
                    {
                        StringAssert.Contains(query.Replace('+', ' '), $"StringId eq '{canonicalContentTypeId}'");
                        return CoreTestContext.Json(new { value = new[] { new { StringId = canonicalContentTypeId, Fields = fields } } });
                    }
                    if (path.EndsWith("/fields", StringComparison.OrdinalIgnoreCase))
                        return CoreTestContext.Json(new { value = fields });
                    return CoreTestContext.Json(new { StringId = canonicalContentTypeId, Fields = fields });
                }
                throw new InvalidOperationException($"Unexpected layout fixture request: {request.Method} {request.RequestUri}");
            });
            var page = CoreTestContext.Item(context);
            page[Constants.ContentTypeIdField] = canonicalContentTypeId;
            page[Constants.PublishingPageLayoutField] = Mock.Of<IFieldUrlValue>(
                value => value.Url == siteUrl + "/_catalogs/masterpage/CustomLayout.aspx");
            var analyser = new PageLayoutAnalyser(context, new[] { new UnitTestLogObserver(failOnNonCritical: true) });

            var layout = analyser.AnalysePageLayoutFromPublishingPage(page);

            Assert.IsNotNull(layout);
            Assert.AreEqual("CustomLayout", layout.Name);
            Assert.AreEqual("PublishingPageContent", layout.WebParts.Single().Name);
            Assert.AreEqual("SharePointPnP.Modernization.WikiTextPart", layout.WebParts.Single().TargetWebPart);
            Assert.AreEqual("CustomMetadata", layout.MetaData.Field.Single().Name);
            Assert.AreEqual(1, contentReads);
            Assert.AreEqual(hasAssociatedContentType && hasFileName ? 0 : 1, camlReads);

            var mappingPath = Path.Combine(Path.GetTempPath(), $"PageLayoutMapping-{Guid.NewGuid():N}.xml");
            try
            {
                Assert.AreEqual(mappingPath, analyser.GenerateMappingFile(Path.GetDirectoryName(mappingPath), Path.GetFileName(mappingPath)));
                var document = XDocument.Load(mappingPath);
                var ns = document.Root.Name.Namespace;
                Assert.AreEqual("CustomLayout", (string)document.Descendants(ns + "PageLayout").Single().Attribute("Name"));
                Assert.AreEqual("PublishingPageContent", (string)document.Descendants(ns + "WebParts").Elements(ns + "Field").Single().Attribute("Name"));
            }
            finally
            {
                File.Delete(mappingPath);
            }
        }
    }
}
