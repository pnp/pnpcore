using Microsoft.VisualStudio.TestTools.UnitTesting;
using PnP.Core.Model.SharePoint;
using PnP.Core.Services.Core.CSOM;
using PnP.Core.Services.Core.CSOM.Requests.Terms;
using PnP.Core.Services.Core.CSOM.Utils;
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace PnP.Core.Test.Services.Core.CSOM.Requests
{
    [TestClass]
    public class GetTermLabelByIdRequestTests
    {
        [TestMethod]
        public void RequestQueriesOnlyTheTermName()
        {
            var termId = Guid.NewGuid();
            var request = new GetTermLabelByIdRequest(termId);
            var builder = new CSOMApiCallBuilder();
            builder.AddRequest(request);
            var xml = XElement.Parse(builder.SerializeCSOMRequests());
            XNamespace ns = xml.Name.Namespace;

            var paths = xml.Element(ns + "ObjectPaths");
            var session = paths.Element(ns + "StaticMethod");
            var store = paths.Elements(ns + "Method").Single(p => (string)p.Attribute("Name") == "GetDefaultSiteCollectionTermStore");
            var term = paths.Elements(ns + "Method").Single(p => (string)p.Attribute("Name") == "GetTerm");
            Assert.AreEqual("GetTaxonomySession", (string)session.Attribute("Name"));
            Assert.AreEqual((string)session.Attribute("Id"), (string)store.Attribute("ParentId"));
            Assert.AreEqual((string)store.Attribute("Id"), (string)term.Attribute("ParentId"));
            Assert.AreEqual(termId, Guid.Parse(term.Element(ns + "Parameters").Element(ns + "Parameter").Value));

            var action = xml.Element(ns + "Actions").Elements().Single();
            Assert.AreEqual(request.QueryActionId, (int)action.Attribute("Id"));
            Assert.AreEqual((string)term.Attribute("Id"), (string)action.Attribute("ObjectPathId"));
            var select = action.Element(ns + "Query");
            Assert.AreEqual("false", (string)select.Attribute("SelectAllProperties"));
            Assert.AreEqual("Name", (string)select.Element(ns + "Properties").Elements().Single().Attribute("Name"));
        }

        [TestMethod]
        public void ResponseReturnsLabelWithoutCreatingMutableModels()
        {
            var request = CreateRequest();
            var label = "Category & \"quoted\" \u65e5\u672c\u8a9e";
            request.ProcessResponse(JsonSerializer.Serialize(new object[]
            {
                new { ErrorInfo = (object)null },
                request.QueryActionId + 1, new { Name = "Another action" },
                request.QueryActionId, new { Name = label }
            }));

            Assert.AreEqual(label, request.Result);
        }

        [DataTestMethod]
        [DataRow("null")]
        [DataRow("{\"IsNull\":true}")]
        public void ExplicitNullTermReturnsNull(string result)
        {
            var request = CreateRequest();
            request.ProcessResponse(Response(request, "{\"Name\":\"Previously resolved\"}"));
            request.ProcessResponse(Response(request, result));

            Assert.IsNull(request.Result);
        }

        [DataTestMethod]
        [DataRow("42")]
        [DataRow("false")]
        [DataRow("\"not a term\"")]
        [DataRow("[]")]
        [DataRow("{}")]
        [DataRow("{\"Name\":null}")]
        [DataRow("{\"Name\":42}")]
        [DataRow("{\"Name\":\"\"}")]
        public void InvalidTermResultThrows(string result)
        {
            var request = CreateRequest();
            Assert.ThrowsException<InvalidDataException>(() => request.ProcessResponse(Response(request, result)));
        }

        [DataTestMethod]
        [DataRow(null)]
        [DataRow("")]
        [DataRow("not JSON")]
        [DataRow("null")]
        [DataRow("{}")]
        [DataRow("[]")]
        [DataRow("[{\"ErrorInfo\":null}]")]
        public void InvalidResponseThrows(string response)
        {
            var request = CreateRequest();
            Assert.ThrowsException<InvalidDataException>(() => request.ProcessResponse(response));
        }

        [TestMethod]
        public void MissingAndTruncatedActionResultsThrow()
        {
            var request = CreateRequest();
            Assert.ThrowsException<InvalidDataException>(() => request.ProcessResponse(
                $"[{{\"ErrorInfo\":null}},{request.QueryActionId}]"));
            Assert.ThrowsException<InvalidDataException>(() => request.ProcessResponse(
                $"[{{\"ErrorInfo\":null}},{request.QueryActionId + 1},{request.QueryActionId}]"));
        }

        [TestMethod]
        public async Task LabelLookupValidatesTermId()
        {
            var store = new TermStore();
            Assert.ThrowsException<ArgumentNullException>(() => store.GetTermLabelById(null));
            Assert.ThrowsException<ArgumentNullException>(() => store.GetTermLabelById(string.Empty));
            Assert.ThrowsException<ArgumentException>(() => store.GetTermLabelById("not-a-guid"));
            await Assert.ThrowsExceptionAsync<ArgumentException>(() => store.GetTermLabelByIdAsync("not-a-guid"));
        }

        private static GetTermLabelByIdRequest CreateRequest()
        {
            var request = new GetTermLabelByIdRequest(Guid.NewGuid());
            request.GetRequest(new IteratorIdProvider());
            return request;
        }

        private static string Response(GetTermLabelByIdRequest request, string result) =>
            $"[{{\"ErrorInfo\":null}},{request.QueryActionId},{result}]";
    }
}
