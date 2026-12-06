using Microsoft.VisualStudio.TestTools.UnitTesting;
using PnP.Core.Modernization.Transform;

namespace PnP.Core.Modernization.Tests.Transform.Bullets
{
    [TestClass]
    [TestCategory("Manual")]
    public class DetectionTests
    {
        [TestMethod]
        [Ignore("Run manually after configuring SPODevSiteUrl with bullets_ fixtures; overwrites target pages and requires visual inspection of bullet formatting.")]
        public void RunHeaderTest()
        {
            using (var context = TestCommon.CreateClientContext())
            {
                var transformator = new PageTransformator(context);
                var pages = WebExtensions.GetPages(context.Web, "bullets_");
                pages.FailTestIfZero();

                foreach (IListItem page in pages)
                {
                    var information = new PageTransformationInformation(page)
                    {
                        Overwrite = true,
                        SkipTelemetry = true
                    };

                    Assert.IsFalse(string.IsNullOrEmpty(transformator.Transform(information)));
                }
            }
        }
    }
}
