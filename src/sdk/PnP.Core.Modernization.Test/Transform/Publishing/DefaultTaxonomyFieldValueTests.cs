using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PnP.Core.Modernization.Cache;
using PnP.Core.Modernization.Publishing;

namespace PnP.Core.Modernization.Tests.Transform.Publishing
{
    [TestClass]
    [TestCategory("Offline")]
    public class DefaultTaxonomyFieldValueTests
    {
        [TestMethod]
        public void DefaultTaxonomyFieldValue_ResolvesTermsViaCoreApiAndCachesLabels()
        {
            var term1Id = Guid.NewGuid();
            var term2Id = Guid.NewGuid();
            var labels = new Dictionary<Guid, string>
            {
                [term1Id] = "Category Alpha",
                [term2Id] = "Category Beta"
            };
            var requestBodies = new List<string>();

            using var context = CoreTestContext.Create(respond: (request, body) =>
            {
                Assert.AreEqual(HttpMethod.Post, request.Method);
                StringAssert.EndsWith(request.RequestUri.AbsolutePath, "/_vti_bin/client.svc/ProcessQuery");
                requestBodies.Add(body);

                var requestedTermId = ExtractGuidParameter(body);
                return CreateTermCsomResponse(body, labels[requestedTermId]);
            });

            var functions = new PublishingBuiltIn(new PublishingPageTransformationInformation(null), context, context);

            var firstResult = functions.DefaultTaxonomyFieldValue(string.Empty, $"{term1Id}|{term2Id}", "true");
            var secondResult = functions.DefaultTaxonomyFieldValue(string.Empty, $"{term1Id}|{term2Id}", "true");

            Assert.AreEqual($"Category Alpha|{term1Id}§Category Beta|{term2Id}", firstResult);
            Assert.AreEqual(firstResult, secondResult);
            Assert.AreEqual(2, requestBodies.Count, "Second lookup should be served from CacheManager without additional requests.");
            foreach (var body in requestBodies)
            {
                StringAssert.Contains(body, "ApplicationName=\"pnp core sdk\"");
                StringAssert.Contains(body, "Name=\"GetTerm\"");
            }
        }

        [TestMethod]
        public void DefaultTaxonomyFieldValue_RespectsOverwriteFalseWithoutCallingTermStore()
        {
            var termId = Guid.NewGuid();
            int requests = 0;

            using var context = CoreTestContext.Create(respond: (_, _) =>
            {
                requests++;
                throw new AssertFailedException("Term store should not be called when field already has a value and overwrite is false.");
            });

            var functions = new PublishingBuiltIn(new PublishingPageTransformationInformation(null), context, context);

            var result = functions.DefaultTaxonomyFieldValue("Existing|00000000-0000-0000-0000-000000000001", termId.ToString(), "false");

            Assert.IsNull(result);
            Assert.AreEqual(0, requests);
        }

        [TestMethod]
        public void DefaultTaxonomyFieldValue_SkipsMissingTermsAndDoesNotCacheNull()
        {
            var missingTermId = Guid.NewGuid();
            var existingTermId = Guid.NewGuid();
            int missingCalls = 0;

            using var context = CoreTestContext.Create(respond: (_, body) =>
            {
                var requestedTermId = ExtractGuidParameter(body);
                if (requestedTermId == missingTermId)
                {
                    missingCalls++;
                    return CreateNullTermCsomResponse(body);
                }

                return CreateTermCsomResponse(body, "Found Term");
            });

            var functions = new PublishingBuiltIn(new PublishingPageTransformationInformation(null), context, context);

            var result = functions.DefaultTaxonomyFieldValue(string.Empty, $"{missingTermId}|not-a-guid|{existingTermId}", "true");
            var missingRetry = CacheManager.Instance.GetTermFromId(context, missingTermId);

            Assert.AreEqual($"Found Term|{existingTermId}", result);
            Assert.IsNull(missingRetry);
            Assert.AreEqual(2, missingCalls, "Missing terms should not be cached.");
        }

        [DataTestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void MalformedLookupResponsePropagatesAndIsNotCached(bool emptyResponse)
        {
            var termId = Guid.NewGuid();
            int calls = 0;
            using var context = CoreTestContext.Create(respond: (_, body) =>
            {
                calls++;
                if (calls == 1)
                {
                    return emptyResponse
                        ? new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(string.Empty) }
                        : CoreTestContext.Json(new object[] { new { ErrorInfo = (object)null } });
                }
                return CreateTermCsomResponse(body, "Recovered label");
            });
            var functions = new PublishingBuiltIn(new PublishingPageTransformationInformation(null), context, context);

            Assert.ThrowsException<InvalidDataException>(() =>
                functions.DefaultTaxonomyFieldValue(string.Empty, termId.ToString(), "true"));
            Assert.AreEqual($"Recovered label|{termId}",
                functions.DefaultTaxonomyFieldValue(string.Empty, termId.ToString(), "true"));
            Assert.AreEqual(2, calls);
        }

        [TestMethod]
        public async Task PublicAsyncLabelLookupUsesCorePipeline()
        {
            var termId = Guid.NewGuid();
            int calls = 0;
            using var context = CoreTestContext.Create(respond: (_, body) =>
            {
                calls++;
                Assert.AreEqual(termId, ExtractGuidParameter(body));
                return CreateTermCsomResponse(body, "Resolved label");
            });

            Assert.AreEqual("Resolved label", await context.TermStore.GetTermLabelByIdAsync(termId.ToString()).ConfigureAwait(false));
            Assert.AreEqual(1, calls);
        }

        private static Guid ExtractGuidParameter(string csomBody)
        {
            var match = Regex.Match(csomBody, @"<Parameter Type=""Guid"">\{?(?<id>[0-9a-fA-F-]+)\}?</Parameter>");
            Assert.IsTrue(match.Success, $"Expected Guid parameter in CSOM payload: {csomBody}");
            return Guid.Parse(match.Groups["id"].Value);
        }

        private static int ExtractQueryActionId(string csomBody)
        {
            var matches = Regex.Matches(csomBody, @"<Query Id=""(?<id>\d+)"" ObjectPathId=""\d+""");
            Assert.AreEqual(1, matches.Count, $"Expected one label Query action in CSOM payload: {csomBody}");
            return int.Parse(matches[0].Groups["id"].Value);
        }

        private static HttpResponseMessage CreateTermCsomResponse(string requestBody, string label)
        {
            return CoreTestContext.Json(new object[]
            {
                new { ErrorInfo = (object)null },
                ExtractQueryActionId(requestBody),
                new { Name = label }
            });
        }

        private static HttpResponseMessage CreateNullTermCsomResponse(string requestBody)
        {
            return CoreTestContext.Json(new object[]
            {
                new { ErrorInfo = (object)null },
                ExtractQueryActionId(requestBody),
                null
            });
        }
    }
}
