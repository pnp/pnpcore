using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PnP.Core.Modernization.Publishing;

namespace PnP.Core.Modernization.Tests.Transform.Publishing
{
    [TestClass]
    [TestCategory("Offline")]
    public class PublishingFunctionProcessorTests
    {
        public string ExpectedPropertyName = "Title";

        [DataTestMethod]
        [DataRow("<img alt='Original image' src='/images/photo.png'>", "")]
        [DataRow("<div class='ms-rtestate-field'><img alt='Original image' src='/images/photo.png'></div>", "")]
        [DataRow("<div class='ms-rtestate-field'><a href='/guide'><img alt='Original image' src='/images/photo.png'></a></div>", "/guide")]
        [DataRow(" \r\n<DIV dir='' class='extra ms-rtestate-field'><A href='/guide?source=page'><IMG alt='Original image' src='/images/photo.png?RenditionID=2'></A></DIV>", "/guide")]
        [DataRow("<span><img alt='Original image' src='/images/photo.png'></span>", "")]
        public void PublishingImageFunctionsAcceptCoreRestStreamWrappers(string html, string anchor)
        {
            using var context = CoreTestContext.Create();
            var functions = new PublishingBuiltIn(new PublishingPageTransformationInformation(null), context, context);

            Assert.AreEqual("/images/photo.png", functions.ToImageUrl(html));
            Assert.AreEqual("Original image", functions.ToImageAltText(html));
            Assert.AreEqual(anchor, functions.ToImageAnchor(html));
            Assert.AreEqual("/images/plain.png", functions.ToImageUrl("/images/plain.png"));
        }

        [DataTestMethod]
        [DataRow("<div dir=\"\" class=\"ms-rtestate-field\"></div>")]
        [DataRow(" \r\n<DIV class='extra ms-rtestate-field'><br></DIV>")]
        [DataRow("<div class='ms-rtestate-field'><span>No image</span></div>")]
        [DataRow("<div class='ms-rtestate-field'><a href='/guide'>No image</a></div>")]
        [DataRow("<div><p>No image</p></div>")]
        [DataRow("<span>No image</span>")]
        [DataRow("<a href='/guide'>No image</a>")]
        public void PublishingImageFunctionsReturnEmptyForMarkupWithoutImages(string html)
        {
            using var context = CoreTestContext.Create();
            var functions = new PublishingBuiltIn(new PublishingPageTransformationInformation(null), context, context);

            Assert.AreEqual("", functions.ToImageUrl(html));
            Assert.AreEqual("", functions.ToImageAltText(html));
            Assert.AreEqual("", functions.ToImageAnchor(html));
            Assert.AreEqual("", functions.ToPreviewImageUrl(html));
        }

        [DataTestMethod]
        [DataRow(null)]
        [DataRow("")]
        [DataRow("/images/plain.png?RenditionID=2")]
        [DataRow("https://contoso.sharepoint.com/images/plain.png?x=1&y=2")]
        public void PublishingImageFunctionsPreserveNonMarkupValues(string value)
        {
            using var context = CoreTestContext.Create();
            var functions = new PublishingBuiltIn(new PublishingPageTransformationInformation(null), context, context);

            Assert.AreEqual(value, functions.ToImageUrl(value));
            Assert.AreEqual(value, functions.ToImageAltText(value));
            Assert.AreEqual(value, functions.ToImageAnchor(value));
        }

        [DataTestMethod]
        [DataRow(null)]
        [DataRow("")]
        [DataRow("<div dir=\"\" class=\"ms-rtestate-field\"></div>")]
        [DataRow("<div class='ms-rtestate-field'><img alt='No source'></div>")]
        public void PreviewImageWithoutUrlDoesNotLookUpAnAsset(string value)
        {
            using var context = CoreTestContext.Create();
            var functions = new PublishingBuiltIn(new PublishingPageTransformationInformation(null), context, null);

            Assert.AreEqual("", functions.ToPreviewImageUrl(value));
        }

        [DataTestMethod]
        [DataRow("/sites/test/images/photo.png")]
        [DataRow("<img src='/sites/test/images/photo.png?RenditionID=2'>")]
        [DataRow("<div class='ms-rtestate-field'><a href='/guide'><img src='/sites/test/images/photo.png'></a></div>")]
        public void PreviewImageAcceptsPlainUrlsAndImageMarkup(string value)
        {
            var imageId = Guid.NewGuid();
            using var context = CoreTestContext.WithFile("https://contoso.sharepoint.com/sites/test",
                new { UniqueId = imageId, ListId = Guid.NewGuid(), Properties = new { } });
            var functions = new PublishingBuiltIn(new PublishingPageTransformationInformation(null), context, context);

            var preview = functions.ToPreviewImageUrl(value);

            Assert.AreEqual($"https://contoso.sharepoint.com/sites/test/_layouts/15/getpreview.ashx?guidSite={context.Site.Id:N}&guidWeb={context.Web.Id:N}&guidFile={imageId:N}&ext=png", preview);
        }

        [TestMethod]
        public void ResolveFunctionToken_SimpleReplacementTest()
        {
            // Arrange
            var funcProc = new PublishingFunctionProcessor(null, null, null, null, null, null);
            // use nothing other than the token as the input function
            string functionString = funcProc.NameAttributeToken;

            // Act
            string newFunction = funcProc.ResolveFunctionToken(functionString, ExpectedPropertyName);

            // Assert
            Assert.AreEqual(ExpectedPropertyName, newFunction);
        }

        [TestMethod]
        public void ResolveFunctionToken_CaseSensitivityTest()
        {
            // Arrange
            var funcProc = new PublishingFunctionProcessor(null, null, null, null, null, null);
            // use nothing other than the token as the input function
            string functionStringLower = funcProc.NameAttributeToken.ToLower();
            string functionStringUpper = funcProc.NameAttributeToken.ToUpper();

            // Act
            string newFunctionLower = funcProc.ResolveFunctionToken(functionStringLower, ExpectedPropertyName);
            string newFunctionUpper = funcProc.ResolveFunctionToken(functionStringUpper, ExpectedPropertyName);

            // Assert
            Assert.AreEqual(ExpectedPropertyName, newFunctionLower);
            Assert.AreEqual(ExpectedPropertyName, newFunctionUpper);
        }

        [TestMethod]
        public void ResolveFunctionToken_MultipleOccurencesTest()
        {
            // Arrange
            var funcProc = new PublishingFunctionProcessor(null, null, null, null, null, null);
            // use nothing other than the token as the input function

            var templateString = "A='{0}';B='{1}';C='{2}'";
            
            // enter the token value in a multitude of formats
            string inputFunctionString = string.Format(templateString,
                funcProc.NameAttributeToken,
                funcProc.NameAttributeToken.ToUpper(),
                funcProc.NameAttributeToken.ToLower());

            // get our expected output .. where all tokens are resolved to our "property name"
            string expectedOutput = string.Format(templateString,
                ExpectedPropertyName, ExpectedPropertyName, ExpectedPropertyName);


            // Act
            // do our token resolution
            string newFunction = funcProc.ResolveFunctionToken(inputFunctionString, ExpectedPropertyName);

            // Assert
            // check the processed string matches our expected output
            Assert.AreEqual(expectedOutput, newFunction);
        }


        [TestMethod]
        public void ResolveFunctionToken_WithoutTokens()
        {
            // Arrange
            var funcProc = new PublishingFunctionProcessor(null, null, null, null, null, null);
            // use nothing other than the token as the input function

            var functionString = "A='foo'";

            // Act
            // if this throws any exceptions the test will fail
            string newFunction = funcProc.ResolveFunctionToken(functionString, ExpectedPropertyName);

            // Assert
            // make sure it hasn't changed
            Assert.AreEqual(functionString, newFunction);
        }
    }

}