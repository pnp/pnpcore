using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using PnP.Core.Auth;
using PnP.Core.Modernization.Functions;
using PnP.Core.Modernization.Publishing;
using PnP.Core.Modernization.Telemetry;
using PnP.Core.Modernization.Transform;

namespace PnP.Core.Modernization.Tests
{
    [TestClass]
    [TestCategory("Live")]
    [DoNotParallelize]
    public class WarningLiveTests
    {
        public TestContext TestContext { get; set; }

        [DataTestMethod]
        [DataRow("default", false)]
        [DataRow("visible", false)]
        [DataRow("hidden", true)]
        [DataRow("query", true)]
        [DataRow("fields", true)]
        [DataRow("row-limit", true)]
        public void ListViewWarningsUseLiveViewDefinitions(string scenario, bool expectWarning)
        {
            WithOwnedList("PNP_MODERNIZATION_WIKI_SOURCE", ListTemplateType.GenericList, (context, list) =>
            {
                var matchingView = list.Views.Add(new ViewOptions
                {
                    Title = "Scoped matching view",
                    Query = "<OrderBy><FieldRef Name='Title' Ascending='FALSE'/></OrderBy>",
                    ViewFields = new[] { "Title" },
                    RowLimit = 17
                });
                if (scenario == "hidden")
                {
                    matchingView.Hidden = true;
                    matchingView.Update();
                }
                list.Load(l => l.Views.QueryProperties(v => v.Id, v => v.Hidden, v => v.DefaultView, v => v.ListViewXml));
                var viewsBefore = list.Views.AsRequested().ToDictionary(v => v.Id, v => v.ListViewXml);
                var defaultView = list.Views.AsRequested().Single(v => v.DefaultView);
                var sourceXml = XElement.Parse(scenario == "visible" || scenario == "hidden"
                    ? list.Views.AsRequested().Single(v => v.Id == matchingView.Id).ListViewXml
                    : defaultView.ListViewXml);
                switch (scenario)
                {
                    case "query":
                        sourceXml.Element("Query").ReplaceWith(XElement.Parse(
                            "<Query><Where><Eq><FieldRef Name='Title'/><Value Type='Text'>Scoped warning test</Value></Eq></Where></Query>"));
                        break;
                    case "fields":
                        sourceXml.Element("ViewFields").ReplaceWith(XElement.Parse("<ViewFields><FieldRef Name='ID'/></ViewFields>"));
                        break;
                    case "row-limit":
                        sourceXml.Element("RowLimit").Value = "777";
                        break;
                }

                var warnings = new List<LogEntry>();
                var observer = new Mock<ILogObserver>();
                observer.Setup(log => log.Warning(It.IsAny<LogEntry>())).Callback<LogEntry>(warnings.Add);
                var functions = new BuiltIn(new PageTransformationInformation(null) { SkipTelemetry = true }, context,
                    logObservers: new[] { observer.Object });
                var actualViewId = functions.ListDetectUsedView(list.Id, sourceXml.ToString());
                var expectedViewId = scenario == "visible" ? matchingView.Id : defaultView.Id;

                Assert.AreEqual(expectedViewId.ToString(), actualViewId);
                Assert.AreEqual(expectWarning ? 1 : 0, warnings.Count);
                if (expectWarning)
                {
                    StringAssert.Contains(warnings[0].Message, list.Id.ToString());
                    StringAssert.Contains(warnings[0].Message, defaultView.Id.ToString());
                    StringAssert.Contains(warnings[0].Message, "filters, sorting, columns and row limit");
                    TestContext.WriteLine($"Observed warning: {warnings[0].Message}");
                }
                list.Load(l => l.Views.QueryProperties(v => v.Id, v => v.ListViewXml));
                foreach (var view in list.Views.AsRequested())
                    Assert.AreEqual(viewsBefore[view.Id], view.ListViewXml, "View detection must not change the source views.");
                TestContext.WriteLine($"PASS {scenario}: selected view {actualViewId}; warnings={warnings.Count}; live view definitions unchanged.");
            });
        }

        [DataTestMethod]
        [DataRow(false, true, false, false, true)]
        [DataRow(false, false, false, false, false)]
        [DataRow(true, true, false, false, false)]
        [DataRow(true, false, false, false, false)]
        [DataRow(true, true, true, false, false)]
        [DataRow(true, true, false, true, false)]
        public void PublishingWarningsRetainLiveServerErrors(
            bool minorVersions, bool publish, bool keepCreationInformation, bool postAsNews, bool expectWarning)
        {
            WithOwnedList("PNP_MODERNIZATION_PUBLISHING_SOURCE", ListTemplateType.DocumentLibrary, (context, library) =>
            {
                library.EnableVersioning = true;
                library.EnableMinorVersions = minorVersions;
                library.ForceCheckout = false;
                library.Update();
                library.Load(l => l.RootFolder, l => l.EnableVersioning, l => l.EnableMinorVersions);
                Assert.AreEqual(minorVersions, library.EnableMinorVersions);
                using var content = new MemoryStream(Encoding.UTF8.GetBytes(
                    "<html><body>Run-owned modernization publication warning fixture.</body></html>"));
                var page = library.RootFolder.Files.Add("warning-fixture.aspx", content, overwrite: false);
                page.Load(f => f.ServerRelativeUrl, f => f.ListItemAllFields, f => f.Level);
                page.ListItemAllFields.EnsureProperties(item => item.ParentList.QueryProperties(list => list.Id));
                var originalLevel = page.Level;
                TestContext.WriteLine($"Owned page: {page.ServerRelativeUrl}; minorVersions={minorVersions}; initialLevel={originalLevel}");

                string serverError = null;
                if (expectWarning)
                {
                    var error = Assert.ThrowsException<SharePointRestServiceException>(() => page.Publish("Scoped warning preflight"));
                    serverError = ((SharePointRestError)error.Error).Message;
                    StringAssert.Contains(serverError.ToLowerInvariant(), "minor");
                    TestContext.WriteLine($"Actual server exception: {error.GetType().Name}: {serverError}");
                }

                var warnings = new List<LogEntry>();
                var observer = new Mock<ILogObserver>();
                observer.Setup(log => log.Warning(It.IsAny<LogEntry>())).Callback<LogEntry>(warnings.Add);
                var transformator = new PublishingPageTransformator(context, context, new PageTransformation(), null);
                transformator.RegisterObserver(observer.Object);
                var reloaded = transformator.StampAndPublishPage(context, page, new PublishingPageTransformationInformation(null)
                {
                    PublishCreatedPage = publish,
                    KeepPageCreationModificationInformation = keepCreationInformation,
                    PostAsNews = postAsNews,
                    SkipTelemetry = true
                });

                foreach (var warning in warnings)
                    TestContext.WriteLine($"Observed warning: {warning.Message}");
                Assert.AreEqual(!expectWarning, reloaded, "Non-critical failure must preserve the caller's item-reload signal.");
                Assert.AreEqual(expectWarning ? 1 : 0, warnings.Count);
                if (expectWarning)
                {
                    StringAssert.Contains(warnings[0].Message, serverError);
                    StringAssert.Contains(warnings[0].Message, "If this error states");
                    StringAssert.Contains(warnings[0].Message, "Check the destination page's publication status");
                    Assert.IsFalse(warnings[0].Message.Contains("Page could not be published"));
                }
                observer.Verify(log => log.Error(It.IsAny<LogEntry>()), Times.Never);
                using var verification = TestCommon.CreateClientContext(context.Uri.AbsoluteUri);
                var actualPage = verification.Web.GetFileByServerRelativeUrl(page.ServerRelativeUrl, f => f.Level, f => f.Properties);
                Assert.IsFalse(string.IsNullOrEmpty(actualPage.Properties.GetString("sharepointpnp_pagemodernization", null)),
                    "The version stamp must be persisted even when subsequent explicit publication is rejected.");
                var expectedLevel = publish && !keepCreationInformation && !postAsNews && !expectWarning
                    ? PublishedStatus.Published : originalLevel;
                Assert.AreEqual(expectedLevel, actualPage.Level);
                TestContext.WriteLine($"PASS publication: publish={publish}; keepCreation={keepCreationInformation}; news={postAsNews}; warnings={warnings.Count}; persistedLevel={actualPage.Level}");
            });
        }

        private void WithOwnedList(string webSetting, ListTemplateType template, Action<PnPContext, IList> test)
        {
            if (Environment.GetEnvironmentVariable("PNP_MODERNIZATION_LIVE") != "1" ||
                Environment.GetEnvironmentVariable("PNP_MODERNIZATION_LIVE_WARNINGS") != "1")
                Assert.Inconclusive("Set PNP_MODERNIZATION_LIVE=1 and PNP_MODERNIZATION_LIVE_WARNINGS=1 to create and delete isolated warning-test lists.");
            var url = Environment.GetEnvironmentVariable(webSetting);
            if (string.IsNullOrWhiteSpace(url))
                Assert.Inconclusive($"Configure {webSetting} for the scoped live warning test.");
            using var context = TestCommon.CreateClientContext(url);
            var name = $"pnpcore-warning-{Guid.NewGuid():N}";
            Assert.IsNull(context.Web.Lists.FirstOrDefault(l => l.Title == name));
            foreach (var assembly in new[] { typeof(BuiltIn).Assembly, typeof(PnPContext).Assembly, typeof(X509CertificateAuthenticationProvider).Assembly })
                TestContext.WriteLine($"Loaded {assembly.GetName().Name} {assembly.GetName().Version}: {assembly.Location}");
            TestContext.WriteLine($"Owned list: {url}; title={name}; template={template}");
            try
            {
                var list = context.Web.Lists.Add(name, template);
                TestContext.WriteLine($"Owned list ID: {list.Id}");
                test(context, list);
            }
            finally
            {
                using var cleanup = TestCommon.CreateClientContext(url);
                var list = cleanup.Web.Lists.FirstOrDefault(l => l.Title == name);
                if (list != null)
                    list.Delete();
                Assert.IsNull(cleanup.Web.Lists.FirstOrDefault(l => l.Title == name),
                    "The exact run-owned list and its contents must be removed.");
                TestContext.WriteLine($"Cleanup verified: {name}");
            }
        }
    }
}
