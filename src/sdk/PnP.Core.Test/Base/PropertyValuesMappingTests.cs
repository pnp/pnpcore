using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PnP.Core.Auth;
using PnP.Core.Model;
using PnP.Core.Model.SharePoint;
using PnP.Core.Services;
using PnP.Core.Test.Utilities;
using System;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace PnP.Core.Test.Base
{
    [TestClass]
    public class PropertyValuesMappingTests
    {
        [ClassInitialize]
        public static void TestFixtureSetup(TestContext context)
        {
            // All these tests are offline by design - no real SharePoint calls are made.
        }

        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public async Task FilePropertyUpdateTargetsExpectedIdOrPublicUrl(bool useExpectedId)
        {
            var handler = new PropertyUpdateHandler();
            using var client = new HttpClient(handler);
            var settings = new PnPGlobalSettingsOptions();
            var rest = new SharePointRestClient(client, NullLogger<SharePointRestClient>.Instance, Options.Create(settings));
            using var context = new PnPContext(NullLogger.Instance, new ExternalAuthenticationProvider((_, _) => "offline"),
                rest, null, new PnPContextFactoryOptions(), settings) { Uri = new Uri("https://example.com") };
            ((Site)context.Site).Id = Guid.NewGuid();
            ((Web)context.Web).Id = Guid.NewGuid();
            var file = new File { PnPContext = context, ServerRelativeUrl = "/SitePages/page.aspx" };
            var expectedId = Guid.NewGuid();
            file.Properties["Stamp"] = "1";

            if (useExpectedId)
            {
                await ((PropertyValues)file.Properties).UpdateAsync(expectedId);
            }
            else
            {
                await file.Properties.UpdateAsync();
            }

            var xml = handler.Request;
            XNamespace ns = xml.Name.Namespace;
            var paths = xml.Element(ns + "ObjectPaths");
            var identity = paths.Elements(ns + "Identity").Single();
            var web = $":site:{context.Site.Id}:web:{context.Web.Id}";
            var target = identity;
            if (useExpectedId)
            {
                StringAssert.EndsWith((string)identity.Attribute("Name"), web);
                target = paths.Elements(ns + "Method").Single();
                Assert.AreEqual("GetFileById", (string)target.Attribute("Name"));
                Assert.AreEqual((int)identity.Attribute("Id"), (int)target.Attribute("ParentId"));
                var parameter = target.Descendants(ns + "Parameter").Single();
                Assert.AreEqual("Guid", (string)parameter.Attribute("Type"));
                Assert.AreEqual(expectedId, Guid.Parse(parameter.Value));
            }
            else
            {
                StringAssert.EndsWith((string)identity.Attribute("Name"), $"{web}:file:{file.ServerRelativeUrl}");
                Assert.IsFalse(paths.Elements(ns + "Method").Any());
            }

            var properties = paths.Elements(ns + "Property").Single();
            Assert.AreEqual("Properties", (string)properties.Attribute("Name"));
            Assert.AreEqual((int)target.Attribute("Id"), (int)properties.Attribute("ParentId"));
            var actions = xml.Element(ns + "Actions").Elements(ns + "Method").ToDictionary(a => (string)a.Attribute("Name"));
            Assert.AreEqual((int)properties.Attribute("Id"), (int)actions["SetFieldValue"].Attribute("ObjectPathId"));
            Assert.AreEqual((int)target.Attribute("Id"), (int)actions["Update"].Attribute("ObjectPathId"));
        }

        private sealed class PropertyUpdateHandler : HttpMessageHandler
        {
            internal XElement Request { get; private set; }

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Request = XElement.Parse(await request.Content.ReadAsStringAsync(cancellationToken));
                return new HttpResponseMessage { Content = new StringContent("[{\"ErrorInfo\":null}]") };
            }
        }

        [TestMethod]
        public async Task PropertyValuesWithCustomIdEntry_DoesNotThrow_Issue1698()
        {
            using (var context = await TestCommon.Instance.GetContextWithoutInitializationAsync(TestCommon.TestSite))
            {
                var propertyValues = new PropertyValues();
                ((IDataModelWithContext)propertyValues).PnPContext = context;

                // Simulated SP REST response shape for a folder/file property bag containing
                // a custom property literally named "ID" with a non-Guid value.
                using var jsonDoc = JsonDocument.Parse(
                    "{\"ID\":\"467327\",\"vti_isbrowsable\":\"true\",\"vti_level\":1}");

                var apiCall = new ApiCall("_api/dummy", ApiType.SPORest);
                var apiResponse = new ApiResponse(apiCall, jsonDoc.RootElement, Guid.NewGuid());

                // Before the fix this throws FormatException trying to Guid.Parse("467327").
                await ((IDataModelProcess)propertyValues).ProcessResponseAsync(apiResponse);

                // The custom "ID" property bag entry must end up in the overflow dictionary,
                // not be coerced into the synthetic Id property.
                Assert.IsTrue(propertyValues.Values.ContainsKey("ID"));
                Assert.AreEqual("467327", propertyValues.Values["ID"].ToString());

                // The synthetic Id stays unloaded - it has no real server-side counterpart
                // for SP.PropertyValues, so it must NOT be populated from the user property bag.
                Assert.IsFalse(propertyValues.HasValue(nameof(PropertyValues.Id)));

                // Other property bag entries are mapped as before.
                Assert.IsTrue(propertyValues.Values.ContainsKey("vti_isbrowsable"));
                Assert.AreEqual("true", propertyValues.Values["vti_isbrowsable"].ToString());
                Assert.IsTrue(propertyValues.Values.ContainsKey("vti_level"));
            }
        }

        [TestMethod]
        public async Task FieldStringValuesWithCustomIdEntry_DoesNotThrow_Issue1698()
        {
            using (var context = await TestCommon.Instance.GetContextWithoutInitializationAsync(TestCommon.TestSite))
            {
                var fieldStringValues = new FieldStringValues();
                ((IDataModelWithContext)fieldStringValues).PnPContext = context;

                using var jsonDoc = JsonDocument.Parse(
                    "{\"ID\":\"not-an-int\",\"Title\":\"hello\"}");

                var apiCall = new ApiCall("_api/dummy", ApiType.SPORest);
                var apiResponse = new ApiResponse(apiCall, jsonDoc.RootElement, Guid.NewGuid());

                // Before the fix this throws FormatException trying to int.Parse("not-an-int").
                await ((IDataModelProcess)fieldStringValues).ProcessResponseAsync(apiResponse);

                Assert.IsTrue(fieldStringValues.Values.ContainsKey("ID"));
                Assert.AreEqual("not-an-int", fieldStringValues.Values["ID"].ToString());
                Assert.IsFalse(fieldStringValues.HasValue(nameof(FieldStringValues.Id)));
                Assert.IsTrue(fieldStringValues.Values.ContainsKey("Title"));
                Assert.AreEqual("hello", fieldStringValues.Values["Title"].ToString());
            }
        }
    }
}
