using Microsoft.VisualStudio.TestTools.UnitTesting;
using PnP.Core.Modernization.Transform;

namespace PnP.Core.Modernization.Tests.Transform.Headers
{
    [TestClass]
    [TestCategory("Manual")]
    public class HeaderTests
    {
        [TestMethod]
        [Ignore("Run manually after configuring SPODevSiteUrl with header_ fixtures; overwrites target pages and requires visual inspection of page headers.")]
        public void RunHeaderTest()
        {
            using (var context = TestCommon.CreateClientContext())
            {
                var transformator = new PageTransformator(context);
                var pages = WebExtensions.GetPages(context.Web, "header_");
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
