using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using PnP.Core.Modernization.Entities;
using PnP.Core.Modernization.Telemetry;
using PnP.Core.Modernization.Transform;

namespace PnP.Core.Modernization.Tests.Transform
{
    [TestClass]
    [TestCategory("Offline")]
    public class ContentTransformatorWarningTests
    {
        private static readonly Guid ListId = Guid.Parse("22ecea10-5274-4ef4-9038-09f48163fe63");

        [DataTestMethod]
        [DataRow(false, false, 1)]
        [DataRow(true, false, 0)]
        [DataRow(false, true, 0)]
        public void SimpleFormWarnsOnlyForSelectedEmptyMapping(bool customMapping, bool skipHidden, int expectedWarnings)
        {
            using var context = Context("source");
            var mapping = BasePageTransformator.LoadDefaultWebPartMapping();
            var definition = mapping.WebParts.Single(part => part.Type == WebParts.SimpleForm);
            if (customMapping)
                definition.Mappings.Mapping.Single(m => m.Name == "NoScriptEditor").ClientSideText =
                    new[] { new ClientSideText { Order = "1", Text = "Use the replacement form." } };
            var part = Part(definition);
            part.Properties["Content"] = "<input name='feedback'><button>Save</button>";
            part.Hidden = skipHidden;
            var page = Page(context);
            var warnings = new List<LogEntry>();

            Transform(context, context, page, mapping, part, warnings, skipHidden);

            Assert.AreEqual(expectedWarnings, warnings.Count);
            Assert.AreEqual(customMapping ? 1 : 0, page.Object.Controls.Count);
            if (expectedWarnings > 0)
            {
                StringAssert.Contains(warnings.Single().Message, "NoScriptEditor");
                StringAssert.Contains(warnings.Single().Message, "script execution is not enabled");
                StringAssert.Contains(warnings.Single().Message, part.Id.ToString());
            }
        }

        [DataTestMethod]
        [DataRow(WebParts.ContentByQuery)]
        [DataRow(WebParts.ContentBySearch)]
        [DataRow(WebParts.ResultScript)]
        public void UnsupportedCrossSiteQueryWarnsWithoutReadingResults(string type)
        {
            using var source = Context("source");
            using var target = Context("target");
            var mapping = BasePageTransformator.LoadDefaultWebPartMapping();
            var part = Part(mapping.WebParts.Single(p => p.Type == type));
            var page = Page(target);
            var warnings = new List<LogEntry>();

            Transform(source, target, page, mapping, part, warnings);

            Assert.AreEqual(0, page.Object.Controls.Count);
            Assert.AreEqual(1, warnings.Count);
            StringAssert.Contains(warnings[0].Message, part.Title);
            StringAssert.Contains(warnings[0].Message, part.TypeShort());
            StringAssert.Contains(warnings[0].Message, "no results");
            StringAssert.Contains(warnings[0].Message, "Configure a modern query/search replacement");
        }

        [DataTestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void SupportedQueryMappingDoesNotWarn(bool crossSite)
        {
            using var source = Context("source");
            using var target = Context("target");
            var mapping = BasePageTransformator.LoadDefaultWebPartMapping();
            var definition = mapping.WebParts.Single(p => p.Type == WebParts.ContentByQuery);
            definition.CrossSiteTransformationSupported = crossSite;
            definition.Properties = Array.Empty<Property>();
            definition.Mappings = new Mappings { Mapping = new[] { new PnP.Core.Modernization.Mapping
            {
                Default = true, ClientSideText = new[] { new ClientSideText { Order = "1", Text = "Retained query" } }
            } } };
            var page = Page(target);
            var warnings = new List<LogEntry>();

            Transform(crossSite ? source : target, target, page, mapping, Part(definition), warnings);

            Assert.AreEqual(0, warnings.Count);
            Assert.AreEqual(1, page.Object.Controls.Count);
        }

        [DataTestMethod]
        [DataRow(WebParts.XsltListView, false, HttpStatusCode.NotFound)]
        [DataRow(WebParts.ListView, false, HttpStatusCode.NotFound)]
        [DataRow(WebParts.XsltListView, true, HttpStatusCode.NotFound)]
        [DataRow(WebParts.ListView, true, HttpStatusCode.NotFound)]
        [DataRow(WebParts.XsltListView, false, HttpStatusCode.InternalServerError)]
        [DataRow(WebParts.ListView, false, HttpStatusCode.InternalServerError)]
        [DataRow(WebParts.XsltListView, true, HttpStatusCode.InternalServerError)]
        [DataRow(WebParts.ListView, true, HttpStatusCode.InternalServerError)]
        public void UnavailableListWarnsOnceWithDependencyIdentity(string type, bool mappingFunction, HttpStatusCode status)
        {
            using var source = Context("source", ListResponse);
            using var target = Context("target", (request, _) =>
            {
                StringAssert.Contains(request.RequestUri.AbsolutePath, "/getbytitle(");
                var response = CoreTestContext.Error("System.IO.FileNotFoundException", "List does not exist.", -2147024894);
                response.StatusCode = status;
                return response;
            });
            var mapping = ListMapping(type, mappingFunction, out var part);
            var page = Page(target);
            var warnings = new List<LogEntry>();
            var observer = Observer(warnings);

            new ContentTransformator(source, target, page.Object, mapping, new PageTransformationInformation(null),
                new[] { observer.Object }).Transform(new List<WebPartEntity> { part });

            Assert.AreEqual(0, page.Object.Controls.Count);
            Assert.AreEqual(1, warnings.Count);
            StringAssert.Contains(warnings[0].Message, "Opening milestones");
            StringAssert.Contains(warnings[0].Message, ListId.ToString());
            StringAssert.Contains(warnings[0].Message, part.Id.ToString());
            StringAssert.Contains(warnings[0].Message, "does not copy list data");
            observer.Verify(log => log.Error(It.IsAny<LogEntry>()), Times.Never);
        }

        [DataTestMethod]
        [DataRow(WebParts.XsltListView, false)]
        [DataRow(WebParts.ListView, false)]
        [DataRow(WebParts.XsltListView, true)]
        [DataRow(WebParts.ListView, true)]
        public void AvailableListRetainsControlWithoutSkipWarning(string type, bool mappingFunction)
        {
            using var source = Context("source", ListResponse);
            using var target = Context("target", ListResponse);
            var mapping = ListMapping(type, mappingFunction, out var part);
            var page = Page(target);
            var warnings = new List<LogEntry>();

            Transform(source, target, page, mapping, part, warnings);

            Assert.AreEqual(1, page.Object.Controls.Count);
            Assert.AreEqual(0, warnings.Count);
        }

        [DataTestMethod]
        [DataRow(false, "timeout")]
        [DataRow(true, "timeout")]
        [DataRow(false, "access")]
        [DataRow(true, "access")]
        [DataRow(false, "service")]
        [DataRow(true, "service")]
        [DataRow(false, "argument")]
        [DataRow(true, "argument")]
        public void DestinationLookupFailureIsLoggedAndRethrown(bool mappingFunction, string failure)
        {
            var sourceRequests = 0;
            var targetRequests = 0;
            using var source = Context("source", (request, body) =>
            {
                sourceRequests++;
                return ListResponse(request, body);
            });
            var cause = new TimeoutException("Destination lookup timed out.");
            var errorType = failure switch
            {
                "access" => "System.UnauthorizedAccessException",
                "argument" => "System.ArgumentException",
                _ => "Microsoft.SharePoint.SPException"
            };
            var errorCode = failure switch
            {
                "access" => -2147024891,
                "argument" => -2147024809,
                _ => -1
            };
            using var target = Context("target", (request, _) =>
            {
                StringAssert.Contains(request.RequestUri.AbsolutePath, "/getbytitle(");
                targetRequests++;
                if (failure == "timeout")
                    throw cause;
                return CoreTestContext.Error(errorType, "Destination lookup failed.", errorCode);
            });
            var mapping = ListMapping(WebParts.XsltListView, mappingFunction, out var part);
            var page = Page(target);
            var warnings = new List<LogEntry>();
            var observer = Observer(warnings);

            var error = Assert.ThrowsException<TargetInvocationException>(() =>
                new ContentTransformator(source, target, page.Object, mapping, new PageTransformationInformation(null),
                    new[] { observer.Object }).Transform(new List<WebPartEntity> { part }));

            Assert.IsTrue(sourceRequests > 0, "The source lookup must succeed before the destination failure.");
            Assert.IsTrue(targetRequests > 0);
            Assert.AreEqual(0, page.Object.Controls.Count);
            Assert.AreEqual(0, warnings.Count);
            if (failure == "timeout")
            {
                Assert.AreSame(cause, error.InnerException);
            }
            else
            {
                Assert.IsInstanceOfType<SharePointRestServiceException>(error.InnerException);
                var serviceError = (SharePointRestError)((SharePointRestServiceException)error.InnerException).Error;
                Assert.AreEqual(errorType, serviceError.Code);
                Assert.AreEqual(errorCode, serviceError.ServerErrorCode);
                Assert.AreEqual(failure == "access" ? 403 : 500, serviceError.HttpResponseCode);
                Assert.AreEqual("Destination lookup failed.", serviceError.Message);
            }
            observer.Verify(log => log.Error(It.Is<LogEntry>(entry =>
                entry.Exception == error && !entry.IgnoreException)), Times.Once);
        }

        [TestMethod]
        public void UnexpectedFunctionFailureStillThrows()
        {
            using var source = Context("source", (_, _) => throw new InvalidOperationException("Unexpected source failure"));
            using var target = Context("target");
            var mapping = BasePageTransformator.LoadDefaultWebPartMapping();
            var part = Part(mapping.WebParts.Single(p => p.Type == WebParts.XsltListView));
            part.Properties["ListId"] = ListId.ToString();
            var warnings = new List<LogEntry>();
            var observer = Observer(warnings);

            var error = Assert.ThrowsException<TargetInvocationException>(() =>
                new ContentTransformator(source, target, Page(target).Object, mapping, new PageTransformationInformation(null),
                    new[] { observer.Object }).Transform(new List<WebPartEntity> { part }));

            StringAssert.Contains(error.ToString(), "Unexpected source failure");
            Assert.AreEqual(0, warnings.Count);
            observer.Verify(log => log.Error(It.Is<LogEntry>(entry => !entry.IgnoreException)), Times.Once);
        }

        [DataTestMethod]
        [DataRow(false, true, 1)]
        [DataRow(true, true, 0)]
        [DataRow(false, false, 0)]
        public void SiteFeedWarnsOnlyAfterNewsIsAdded(bool customMapping, bool componentAvailable, int expectedWarnings)
        {
            using var context = Context("source");
            var mapping = BasePageTransformator.LoadDefaultWebPartMapping();
            var definition = mapping.WebParts.Single(p => p.Type == WebParts.SiteFeed);
            if (customMapping)
                definition.Mappings.Mapping[0].ClientSideWebPart[0].Type = ClientSideWebPartType.List;
            var page = Page(context, componentAvailable);
            var warnings = new List<LogEntry>();

            Transform(context, context, page, mapping, Part(definition), warnings);

            Assert.AreEqual(componentAvailable ? 1 : 0, page.Object.Controls.Count);
            Assert.AreEqual(expectedWarnings, warnings.Count(w => w.Message.Contains("posting behavior")));
            Assert.AreEqual(componentAvailable ? expectedWarnings : 1, warnings.Count);
            if (!componentAvailable)
                Assert.AreEqual(LogStrings.ContentWarnModernNotFound, warnings.Single().Message);
        }

        private static HttpResponseMessage ListResponse(HttpRequestMessage request, string body)
        {
            Assert.AreEqual(HttpMethod.Get, request.Method, "Diagnostics must not write list data.");
            var list = new
            {
                Id = ListId, Title = "Opening milestones", BaseType = 0, BaseTemplate = 100,
                RootFolder = new { ServerRelativeUrl = "/sites/target/Lists/Milestones" },
                Views = new[] { new { Id = Guid.NewGuid(), DefaultView = true, Hidden = false, ListViewXml = "<View/>" } }
            };
            return request.RequestUri.AbsolutePath.EndsWith("/lists", StringComparison.OrdinalIgnoreCase)
                ? CoreTestContext.Json(new { value = new[] { list } }) : CoreTestContext.Json(list);
        }

        private static PageTransformation ListMapping(string type, bool mappingFunction, out WebPartEntity part)
        {
            var mapping = BasePageTransformator.LoadDefaultWebPartMapping();
            var definition = mapping.WebParts.Single(p => p.Type == type);
            if (mappingFunction)
            {
                definition.Properties = new[] { new Property { Name = "ListId", Type = PropertyType.guid } };
                definition.Mappings = new Mappings { Mapping = new[] { new PnP.Core.Modernization.Mapping
                {
                    Default = true, Functions = "{ListId} = ListCrossSiteCheck({ListId})",
                    ClientSideWebPart = new[] { new ClientSideWebPart
                    {
                        Type = ClientSideWebPartType.List, Order = "1",
                        JsonControlData = "{\"properties\":{\"selectedListId\":\"{ListId}\"}}"
                    } }
                } } };
            }
            part = Part(definition);
            part.Properties["ListId"] = ListId.ToString();
            part.Properties["ListName"] = ListId.ToString();
            part.Properties["XmlDefinition"] = "<View/>";
            part.Properties["ListViewXml"] = "<View/>";
            return mapping;
        }

        private static PnPContext Context(string name, Func<HttpRequestMessage, string, HttpResponseMessage> respond = null)
        {
            var url = $"https://contoso.sharepoint.com/sites/{name}";
            return CoreTestContext.Create(url, respond,
                new Dictionary<string, object> { ["Id"] = Guid.NewGuid() },
                new Dictionary<string, object> { ["RootWeb"] = new { ServerRelativeUrl = $"/sites/{name}" } });
        }

        private static WebPartEntity Part(WebPart definition)
        {
            return new WebPartEntity
            {
                Type = definition.Type, Id = Guid.NewGuid(), Title = "Source control", Row = 1, Column = 1,
                Properties = (definition.Properties ?? Array.Empty<Property>()).ToDictionary(p => p.Name, _ => "")
            };
        }

        private static Mock<IPage> Page(PnPContext context, bool componentAvailable = true)
        {
            var page = new Mock<IPage>();
            page.SetupGet(p => p.PnPContext).Returns(context);
            var controls = new List<ICanvasControl>();
            page.SetupGet(p => p.Controls).Returns(controls);
            var column = Mock.Of<ICanvasColumn>(c => c.Controls == controls);
            page.SetupGet(p => p.Sections).Returns(new List<ICanvasSection>
            {
                Mock.Of<ICanvasSection>(s => s.Columns == new List<ICanvasColumn> { column })
            });
            page.Setup(p => p.AvailablePageComponentsAsync(null)).ReturnsAsync(componentAvailable
                ? new List<IPageComponent> { Mock.Of<IPageComponent>(c => c.Name == "component" && c.Id == "00000000-0000-0000-0000-000000000001") }
                : new List<IPageComponent>());
            page.Setup(p => p.DefaultWebPartToWebPartId(It.IsAny<DefaultWebPart>())).Returns("component");
            page.Setup(p => p.NewWebPart(It.IsAny<IPageComponent>())).Returns(() => new Mock<IPageWebPart>().Object);
            page.Setup(p => p.NewTextPart(It.IsAny<string>())).Returns(() => new Mock<IPageText>().Object);
            page.Setup(p => p.AddControl(It.IsAny<ICanvasControl>(), column, It.IsAny<int>()))
                .Callback<ICanvasControl, ICanvasColumn, int, ControlFlexLayoutPosition>((control, _, _, _) => controls.Add(control));
            return page;
        }

        private static Mock<ILogObserver> Observer(List<LogEntry> warnings)
        {
            var observer = new Mock<ILogObserver>();
            observer.Setup(log => log.Warning(It.IsAny<LogEntry>())).Callback<LogEntry>(warnings.Add);
            return observer;
        }

        private static void Transform(PnPContext source, PnPContext target, Mock<IPage> page, PageTransformation mapping,
            WebPartEntity part, List<LogEntry> warnings, bool skipHidden = false)
        {
            new ContentTransformator(source, target, page.Object, mapping,
                new PageTransformationInformation(null) { SkipHiddenWebParts = skipHidden },
                new[] { Observer(warnings).Object }).Transform(new List<WebPartEntity> { part });
        }
    }
}
