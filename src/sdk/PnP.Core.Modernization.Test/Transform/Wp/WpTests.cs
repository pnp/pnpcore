using Microsoft.VisualStudio.TestTools.UnitTesting;
using PnP.Core.Modernization.Telemetry.Observers;
using PnP.Core.Modernization.Transform;

namespace PnP.Core.Modernization.Tests.Transform.Wp
{
    [TestClass]
    [TestCategory("Manual")]
    public class WpTests
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        [Ignore("Run manually after configuring SPODevSiteUrl with wp_ fixtures; overwrites target pages and requires inspection of web parts and the generated report.")]
        public void RunWPTest()
        {
            using (var context = TestCommon.CreateClientContext())
            {
                var transformator = new PageTransformator(context);
                transformator.RegisterObserver(new MarkdownObserver(folder: TestContext.ResultsDirectory, includeVerbose: true, includeDebugEntries: true));
                transformator.RegisterObserver(new ConsoleObserver());

                var pages = WebExtensions.GetPages(context.Web, "wp_");
                pages.FailTestIfZero();

                foreach (IListItem page in pages)
                {
                    var information = new PageTransformationInformation(page)
                    {
                        Overwrite = true,
                        SkipTelemetry = true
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
