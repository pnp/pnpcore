using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.ApplicationInsights.Channel;
using Microsoft.ApplicationInsights.DataContracts;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PnP.Core.Modernization.Publishing;
using PnP.Core.Modernization.Telemetry;
using PnP.Core.Modernization.Transform;

namespace PnP.Core.Modernization.Tests.Transform
{
    [TestClass]
    [TestCategory("Offline")]
    public class PageTelemetryTests
    {
        [TestMethod]
        public void LogTransformationDone_IncludesCoreProductIdentifierAndMetadata()
        {
            var channel = new CapturingTelemetryChannel();
            var telemetry = new PageTelemetry("1.19.0", channel);
            var info = new PageTransformationInformation(null)
            {
                IsCrossSiteTransformation = true,
                IsCrossFarmTransformation = false,
                SourceVersion = SPVersion.SPO,
                SourceVersionNumber = "16.0.26000.12000",
                TargetVersion = SPVersion.SPO,
                TargetVersionNumber = "16.0.26000.12000"
            };

            telemetry.LogTransformationDone(TimeSpan.FromSeconds(4.5), "WikiPage", info);
            telemetry.Flush();

            Assert.AreEqual(1, channel.Items.Count);
            Assert.AreEqual(1, channel.FlushCount);

            var evt = channel.Items.Single() as EventTelemetry;
            Assert.IsNotNull(evt);
            Assert.AreEqual("PageTransformed", evt.Name);
            Assert.AreEqual(PageTelemetry.ProductIdentifier, evt.Properties[PageTelemetry.ProductProperty]);
            Assert.AreEqual("PnP.Core.Modernization", evt.Properties["Product"]);
            Assert.AreEqual("1.19.0", evt.Properties["Version"]);
            Assert.AreEqual("WikiPage", evt.Properties["PageType"]);
            Assert.AreEqual("True", evt.Properties["CrossSite"]);
            Assert.AreEqual("False", evt.Properties["CrossFarm"]);
            Assert.AreEqual("SPO", evt.Properties["SourceVersion"]);
            Assert.AreEqual("SPO", evt.Properties["TargetVersion"]);
            Assert.AreEqual("SharePointPnPPageTransformation", evt.Context.Cloud.RoleInstance);
            Assert.AreEqual(4.5, evt.Metrics["Duration"], 0.001);
        }

        [TestMethod]
        public void LogError_IncludesCoreProductIdentifierAndLocation()
        {
            var channel = new CapturingTelemetryChannel();
            var telemetry = new PageTelemetry("1.19.0", channel);
            var exception = new InvalidOperationException("Boom");

            telemetry.LogError(exception, "TestLocation");
            telemetry.LogError(null, "IgnoredNullException");

            Assert.AreEqual(1, channel.Items.Count);

            var exTelemetry = channel.Items.Single() as ExceptionTelemetry;
            Assert.IsNotNull(exTelemetry);
            Assert.AreSame(exception, exTelemetry.Exception);
            Assert.AreEqual(PageTelemetry.ProductIdentifier, exTelemetry.Properties[PageTelemetry.ProductProperty]);
            Assert.AreEqual("PnP.Core.Modernization", exTelemetry.Properties["Product"]);
            Assert.AreEqual("TestLocation", exTelemetry.Properties["Location"]);
            Assert.IsTrue(exTelemetry.Properties.ContainsKey("AADTenantId"));
        }

        [TestMethod]
        public void SkipTelemetry_DefaultsToFalseAndOptOutSuppressesTrackingForWikiAndPublishingTransformators()
        {
            int requests = 0;
            using var context = CoreTestContext.Create(
                siteUrl: $"https://telemetry-{Guid.NewGuid():N}.sharepoint.com/sites/test",
                respond: (_, _) =>
                {
                    Interlocked.Increment(ref requests);
                    return CoreTestContext.Json(new { }, System.Net.HttpStatusCode.Unauthorized);
                });

            var wikiInfo = new PageTransformationInformation(null);
            var publishingInfo = new PublishingPageTransformationInformation(null);
            Assert.IsFalse(wikiInfo.SkipTelemetry);
            Assert.IsFalse(publishingInfo.SkipTelemetry);

            var wikiChannel = new CapturingTelemetryChannel();
            var wikiTransformator = new PageTransformator(context, BasePageTransformator.LoadDefaultWebPartMapping());
            wikiTransformator.pageTelemetry = new PageTelemetry("1.19.0", wikiChannel);

            wikiInfo.SkipTelemetry = true;
            wikiTransformator.PopulateGlobalProperties(context, context, wikiInfo);
            wikiTransformator.TrackTransformationTelemetry(DateTime.Now.AddSeconds(-2), "WikiPage", wikiInfo);

            Assert.AreEqual(0, requests, "SkipTelemetry must prevent tenant discovery requests for wiki pages.");
            Assert.AreEqual(0, wikiChannel.Items.Count);
            Assert.AreEqual(0, wikiChannel.FlushCount);

            wikiInfo.SkipTelemetry = false;
            wikiTransformator.TrackTransformationTelemetry(DateTime.Now.AddSeconds(-2), "WikiPage", wikiInfo);

            Assert.AreEqual(1, wikiChannel.Items.Count);
            Assert.AreEqual(1, wikiChannel.FlushCount);
            Assert.AreEqual("PnP.Core.Modernization", ((EventTelemetry)wikiChannel.Items[0]).Properties["Product"]);

            var publishingChannel = new CapturingTelemetryChannel();
            var publishingTransformator = PublishingPageTransformator.CreateInPlace(context, BasePageTransformator.LoadDefaultWebPartMapping(), null);
            publishingTransformator.pageTelemetry = new PageTelemetry("1.19.0", publishingChannel);

            publishingInfo.SkipTelemetry = true;
            publishingTransformator.PopulateGlobalProperties(context, context, publishingInfo);
            publishingTransformator.TrackTransformationTelemetry(DateTime.Now.AddSeconds(-3), "PublishingPage", publishingInfo);

            Assert.AreEqual(0, requests, "SkipTelemetry must prevent tenant discovery requests for publishing pages.");
            Assert.AreEqual(0, publishingChannel.Items.Count);
            Assert.AreEqual(0, publishingChannel.FlushCount);

            publishingInfo.SkipTelemetry = false;
            publishingTransformator.TrackTransformationTelemetry(DateTime.Now.AddSeconds(-3), "PublishingPage", publishingInfo);

            Assert.AreEqual(1, publishingChannel.Items.Count);
            Assert.AreEqual(1, publishingChannel.FlushCount);
            Assert.AreEqual("PnP.Core.Modernization", ((EventTelemetry)publishingChannel.Items[0]).Properties["Product"]);

            wikiTransformator.PopulateGlobalProperties(context, context, wikiInfo);
            Assert.AreEqual(1, requests, "The uncached tenant lookup must reach the HTTP fixture when telemetry is enabled.");
        }

        private sealed class CapturingTelemetryChannel : ITelemetryChannel
        {
            public List<ITelemetry> Items { get; } = new();
            public int FlushCount { get; private set; }
            public bool? DeveloperMode { get; set; }
            public string EndpointAddress { get; set; }

            public void Send(ITelemetry item) => Items.Add(item);

            public void Flush() => FlushCount++;

            public void Dispose()
            {
            }
        }
    }
}
