using System;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PnP.Core.Modernization.Publishing;
using PnP.Core.Modernization.Telemetry.Observers;
using PnP.Core.Modernization.Transform;

namespace PnP.Core.Modernization.Tests.Transform.Publishing
{
    [TestClass]
    [TestCategory("Manual")]
    public class PublishingPageTests
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        [Ignore("Run manually after configuring SPOPublishingSite/SPOTargetSiteUrl and the volvo fixtures/mappings; overwrites and publishes target pages as news.")]
        public void BasicPublishingPageTest()
        {
            Directory.CreateDirectory(TestContext.ResultsDirectory);
            var mappingPath = Path.Combine(AppContext.BaseDirectory, "Transform", "Publishing", "custompagelayoutmapping.xml");
            var mapping = new PageLayoutManager().LoadPageLayoutMappingFile(mappingPath);

            using (var targetContext = TestCommon.CreateClientContext(TestCommon.AppSetting("SPOTargetSiteUrl")))
            using (var sourceContext = TestCommon.CreateClientContext(TestCommon.AppSetting("SPOPublishingSite")))
            {
                var transformator = new PublishingPageTransformator(
                    sourceContext, targetContext, BasePageTransformator.LoadDefaultWebPartMapping(), mapping);
                transformator.RegisterObserver(new MarkdownObserver(folder: TestContext.ResultsDirectory, includeVerbose: true));

                var pages = sourceContext.Web.GetPagesFromList("Pages", "volvo");
                pages.FailTestIfZero();

                foreach (IListItem page in pages)
                {
                    var information = new PublishingPageTransformationInformation(page)
                    {
                        Overwrite = true,
                        SkipTelemetry = true,
                        KeepPageCreationModificationInformation = true,
                        PostAsNews = true,
                        TermMappingFile = Path.Combine(AppContext.BaseDirectory, "Transform", "Mapping", "termmapping_sample2.csv"),
                        UrlMappingFile = Path.Combine(AppContext.BaseDirectory, "Transform", "Mapping", "urlmapping_sample.csv"),
                        UserMappingFile = Path.Combine(AppContext.BaseDirectory, "Transform", "Mapping", "usermapping_sample2.csv"),
                        DisablePageComments = true,
                        PublishCreatedPage = true
                    };

                    information.MappingProperties["SummaryLinksToQuickLinks"] = "true";
                    information.MappingProperties["UseCommunityScriptEditor"] = "true";

                    Assert.IsFalse(string.IsNullOrEmpty(transformator.Transform(information)));
                }

                transformator.FlushObservers();
            }
        }

        [TestMethod]
        [Ignore("Run manually after configuring SPOPublishingSite with publishing fixtures; inspect the generated mappingtest.xml in the test results directory.")]
        public void PageLayout_AnalyzeByPages_Test()
        {
            Directory.CreateDirectory(TestContext.ResultsDirectory);
            using (var sourceContext = TestCommon.CreateClientContext(TestCommon.AppSetting("SPOPublishingSite")))
            {
                var pages = sourceContext.Web.GetPagesFromList("Pages");
                pages.FailTestIfZero();
                var analyzer = new PageLayoutAnalyser(sourceContext);

                foreach (IListItem page in pages)
                {
                    analyzer.AnalysePageLayoutFromPublishingPage(page);
                }

                var mappingPath = analyzer.GenerateMappingFile(TestContext.ResultsDirectory, "mappingtest.xml");
                Assert.IsTrue(File.Exists(mappingPath));
            }
        }

        [TestMethod]
        [Ignore("Run manually after configuring SPOPublishingSite; inspect the generated mappingalltest.xml in the test results directory.")]
        public void PageLayout_AnalyseAll_Test()
        {
            Directory.CreateDirectory(TestContext.ResultsDirectory);
            using (var sourceContext = TestCommon.CreateClientContext(TestCommon.AppSetting("SPOPublishingSite")))
            {
                var analyzer = new PageLayoutAnalyser(sourceContext);
                analyzer.AnalyseAll();

                var mappingPath = analyzer.GenerateMappingFile(TestContext.ResultsDirectory, "mappingalltest.xml");
                Assert.IsTrue(File.Exists(mappingPath));
            }
        }

        [TestMethod]
        [Ignore("Run manually with D88_specs fixtures in SPOPublishingSite, SPOTargetSiteUrl, and a matching Transform/Publishing/contosomapping.xml; overwrites and publishes target pages as news.")]
        public void PageTransformationDemoTest()
        {
            Directory.CreateDirectory(TestContext.ResultsDirectory);
            var mappingPath = Path.Combine(AppContext.BaseDirectory, "Transform", "Publishing", "contosomapping.xml");
            var mapping = new PageLayoutManager().LoadPageLayoutMappingFile(mappingPath);

            using (var targetContext = TestCommon.CreateClientContext(TestCommon.AppSetting("SPOTargetSiteUrl")))
            using (var sourceContext = TestCommon.CreateClientContext(TestCommon.AppSetting("SPOPublishingSite")))
            {
                var transformator = new PublishingPageTransformator(
                    sourceContext, targetContext, BasePageTransformator.LoadDefaultWebPartMapping(), mapping);
                transformator.RegisterObserver(new MarkdownObserver(folder: TestContext.ResultsDirectory, includeVerbose: true));

                var pages = sourceContext.Web.GetPagesFromList("Pages", "D88_specs");
                pages.FailTestIfZero();

                foreach (IListItem page in pages)
                {
                    var information = new PublishingPageTransformationInformation(page)
                    {
                        Overwrite = true,
                        SkipTelemetry = true,
                        KeepPageCreationModificationInformation = true,
                        PostAsNews = true,
                        PublishCreatedPage = true
                    };

                    information.MappingProperties["SummaryLinksToQuickLinks"] = "true";
                    information.MappingProperties["UseCommunityScriptEditor"] = "true";

                    Assert.IsFalse(string.IsNullOrEmpty(transformator.Transform(information)));
                }

                transformator.FlushObservers();
            }
        }
    }
}
