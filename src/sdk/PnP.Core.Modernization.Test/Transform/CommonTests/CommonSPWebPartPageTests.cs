using Microsoft.VisualStudio.TestTools.UnitTesting;
using PnP.Core.Modernization.Telemetry.Observers;
using PnP.Core.Modernization.Transform;

namespace PnP.Core.Modernization.Tests.Transform.CommonTests
{
    [TestClass]
    [TestCategory("Integration")]
    public class CommonSPWebPartPageTests
    {
        public TestContext TestContext { get; set; }

        [TestCategory(TestCategories.SPO)]
        [TestMethod]
        public void AllCommonWikiPages_SPO()
        {
            TransformPage(SPPlatformVersion.SPO);
        }

        private void TransformPage(SPPlatformVersion version, string pageNameStartsWith = "Common-WebPartPage")
        {
            using (var targetClientContext = TestCommon.CreateClientContext(TestCommon.AppSetting("SPOTargetSiteUrl")))
            using (var sourceClientContext = TestCommon.CreateSPPlatformClientContext(version, TransformType.WebPartPage))
            {
                var pageTransformator = new PageTransformator(sourceClientContext, targetClientContext);
                pageTransformator.RegisterObserver(new MarkdownObserver(folder: TestContext.ResultsDirectory, includeVerbose: true));
                pageTransformator.RegisterObserver(new UnitTestLogObserver());

                var pages = WebExtensions.GetPages(sourceClientContext.Web, pageNameStartsWith);
                pages.FailTestIfZero();

                foreach (IListItem page in pages)
                {
                    var pageName = page.Values["FileLeafRef"].ToString();
                    var information = new PageTransformationInformation(page)
                    {
                        Overwrite = true,
                        SkipTelemetry = true,
                        KeepPageSpecificPermissions = false,
                        TargetPageName = TestCommon.UpdatePageToIncludeVersion(version, pageName)
                    };

                    information.MappingProperties["SummaryLinksToQuickLinks"] = "true";
                    information.MappingProperties["UseCommunityScriptEditor"] = "true";

                    Assert.IsFalse(string.IsNullOrEmpty(pageTransformator.Transform(information)));
                }

                pageTransformator.FlushObservers();
            }
        }
    }
}
