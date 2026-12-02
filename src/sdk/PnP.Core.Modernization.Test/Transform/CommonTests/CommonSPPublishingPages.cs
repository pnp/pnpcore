using System;
using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PnP.Core.Modernization.Pages;
using PnP.Core.Modernization.Publishing;
using PnP.Core.Modernization.Telemetry;
using PnP.Core.Modernization.Telemetry.Observers;

namespace PnP.Core.Modernization.Tests.Transform.CommonTests
{
    [TestClass]
    [TestCategory("Integration")]
    public class CommonSPPublishingPages
    {
        public TestContext TestContext { get; set; }

        [TestCategory(TestCategories.SPO)]
        [TestMethod]
        public void AllCommonPublishingPages_SPO()
        {
            TransformPage(SPPlatformVersion.SPO);
        }

        private void TransformPage(SPPlatformVersion version, string fullPageLayoutMapping = "", string pageNameStartsWith = "Common")
        {
            using (var targetClientContext = TestCommon.CreateClientContext(TestCommon.AppSetting("SPOTargetSiteUrl")))
            using (var sourceClientContext = TestCommon.CreateSPPlatformClientContext(version, TransformType.PublishingPage))
            {
                var pageTransformator = new PublishingPageTransformator(sourceClientContext, targetClientContext, fullPageLayoutMapping);
                pageTransformator.RegisterObserver(new MarkdownObserver(folder: TestContext.ResultsDirectory, includeVerbose: true));
                pageTransformator.RegisterObserver(new UnitTestLogObserver());

                var pages = sourceClientContext.Web.GetPagesFromList("Pages", pageNameStartsWith);
                pages.FailTestIfZero();

                foreach (IListItem page in pages)
                {
                    var pageName = page.Values["FileLeafRef"].ToString();
                    var information = new PublishingPageTransformationInformation(page)
                    {
                        Overwrite = true,
                        SkipTelemetry = true,
                        KeepPageSpecificPermissions = false,
                        TargetPageName = TestCommon.UpdatePageToIncludeVersion(version, pageName)
                    };

                    Console.WriteLine("SharePoint Version: {0}", information.SourceVersion);
                    information.MappingProperties["SummaryLinksToQuickLinks"] = "true";
                    information.MappingProperties["UseCommunityScriptEditor"] = "true";

                    Assert.IsFalse(string.IsNullOrEmpty(pageTransformator.Transform(information)));
                }

                pageTransformator.FlushObservers();
            }
        }
    }

    /// <summary>
    /// Test class to access base page methods.
    /// </summary>
    public class TestBasePage : BasePage
    {
        public TestBasePage(IListItem item, IFile file, PageTransformation pt, IList<ILogObserver> logObservers) : base(item, file, pt, logObservers)
        {
        }
    }
}
