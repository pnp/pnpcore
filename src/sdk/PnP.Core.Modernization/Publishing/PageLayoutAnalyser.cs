using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web;
using System.Xml.Serialization;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using PnP.Core.Modernization.Publishing.Layouts;
using PnP.Core.Modernization.Telemetry;
using PnP.Core.Modernization.Transform;

namespace PnP.Core.Modernization.Publishing
{
    public class PageLayoutAnalyser : BaseTransform
    {
        /// <summary>
        /// Simple entity for the extracted blocks of data
        /// </summary>
        internal class ExtractedHtmlBlocksEntity
        {
            internal ExtractedHtmlBlocksEntity()
            {
                WebPartFields = new List<WebPartField>();
                WebPartZones = new List<WebPartZone>();
                FixedWebParts = new List<FixedWebPart>();
            }

            internal List<WebPartField> WebPartFields { get; set; }
            internal List<WebPartZone> WebPartZones { get; set; }
            internal List<FixedWebPart> FixedWebParts { get; set; }
        }

        private PnPContext _siteCollContext;
        private PublishingPageTransformation _mapping;
        private string _defaultFileName = "PageLayoutMapping.xml";
        private HtmlParser parser;
        private Dictionary<string, IFieldCollection> _contentTypeFieldCache;
        private Dictionary<string, string> _pageLayoutFileCache;

        #region Construction
        /// <summary>
        /// Analyse Page Layouts class constructor
        /// </summary>
        /// <param name="sourceContext">This should be the context of the source web</param>
        /// <param name="logObservers">List of log observers</param>
        public PageLayoutAnalyser(PnPContext sourceContext, IList<ILogObserver> logObservers = null)
        {
            // Register observers
            if (logObservers != null)
            {
                foreach (var observer in logObservers)
                {
                    base.RegisterObserver(observer);
                }
            }

            _mapping = new PublishingPageTransformation();
            _contentTypeFieldCache = new Dictionary<string, IFieldCollection>();
            _pageLayoutFileCache = new Dictionary<string, string>();

            EnsureSiteCollectionContext(sourceContext);

            //parser = new HtmlParser(new HtmlParserOptions() { IsEmbedded = true,}, Configuration.Default.WithDefaultLoader().WithCss());
            parser = new HtmlParser();
        }
        #endregion

        #region Public interface
        /// <summary>
        /// Main entry point into the class to analyse the page layouts
        /// </summary>
        /// <param name="skipOOBPageLayouts">Skip OOB page layouts</param>
        public void AnalyseAll(bool skipOOBPageLayouts = false)
        {
            // Determine if ‘default’ layouts for the OOB page layouts
            // When there’s no layout we “generate” a best effort one and store it in cache. Generation can 
            // be done by looking at the field types and inspecting the layout aspx file. This same generation 
            // part can be used in point 2 for customers to generate a starting layout mapping file which they then can edit
            // Don't assume that you are in a top level site, you maybe in a sub site

            var spPageLayouts = GetAllPageLayouts();

            if (spPageLayouts.Count > 0)
            {
                foreach (IListItem layout in spPageLayouts)
                {
                    try
                    {
                        if (skipOOBPageLayouts)
                        {
                            // Check if this is an OOB page layout and skip if so
                            string pageLayoutName = Path.GetFileNameWithoutExtension(layout[Constants.FileLeafRefField].ToString());                            
                            var oobPageLayoutFile = Constants.OobPublishingPageLayouts.Any(o => o.Equals(pageLayoutName, StringComparison.InvariantCultureIgnoreCase));
                            if (oobPageLayoutFile)
                            {
                                LogInfo(String.Format(LogStrings.OOBPageLayoutSkipped, pageLayoutName), LogStrings.Heading_PageLayoutAnalyser);
                                continue;
                            }
                        }

                        AnalysePageLayout(layout);
                    }
                    catch (Exception ex)
                    {
                        LogError(LogStrings.Error_CannotProcessPageLayoutAnalyseAll, LogStrings.Heading_PageLayoutAnalyser, ex);
                    }

                }
            }
            else
            {
                LogInfo(LogStrings.AnalyserNoLayoutsFound, LogStrings.Heading_PageLayoutAnalyser);
            }
        }

        /// <summary>
        /// Analyses a single page layout from a provided file
        /// </summary>
        /// <param name="pageLayoutItem">Page layout list item</param>
        public PageLayout AnalysePageLayout(IListItem pageLayoutItem)
        {
            return AnalysePageLayout(pageLayoutItem, null, out _);
        }

        private PageLayout AnalysePageLayout(IListItem pageLayoutItem, IListItem publishingPage, out bool usesPageSchema)
        {
            usesPageSchema = false;
            try
            {
                // REST omits native publishing fields even when explicitly selected.
                if (!pageLayoutItem.Values.ContainsKey(Constants.PublishingAssociatedContentTypeField) ||
                    !pageLayoutItem.Values.ContainsKey(Constants.FileLeafRefField))
                {
                    pageLayoutItem.EnsureProperties(item => item.Id, item => item.ParentList.QueryProperties(list => list.Id));
                    pageLayoutItem = pageLayoutItem.ParentList.LoadItemsByCamlQueryViaCsom(new CamlQueryOptions
                    {
                        ViewXml = $"<View Scope='RecursiveAll'><Query><Where><Eq>" +
                            $"<FieldRef Name='ID'/><Value Type='Counter'>{pageLayoutItem.Id}</Value>" +
                            $"</Eq></Where></Query><ViewFields>" +
                            $"<FieldRef Name='{Constants.PublishingAssociatedContentTypeField}'/>" +
                            $"<FieldRef Name='{Constants.FileLeafRefField}'/>" +
                            $"</ViewFields><RowLimit>1</RowLimit></View>"
                    }).Items.Single();
                }

                var fileName = pageLayoutItem[Constants.FileLeafRefField].ToString();
                pageLayoutItem.Values.TryGetValue(Constants.PublishingAssociatedContentTypeField, out var association);
                IFieldCollection contentTypeFields;
                if (string.IsNullOrWhiteSpace(association?.ToString()))
                {
                    contentTypeFields = publishingPage == null ? null : LoadPageContentTypeFields(publishingPage);
                    if (contentTypeFields == null || !contentTypeFields.AsRequested().Any())
                    {
                        LogWarning(string.Format(LogStrings.Warning_NoLayoutSchema, fileName), LogStrings.Heading_PageLayoutAnalyser);
                        return null;
                    }

                    usesPageSchema = true;
                    LogWarning(string.Format(LogStrings.Warning_UsingPageContentType, fileName), LogStrings.Heading_PageLayoutAnalyser);
                }
                else
                {
                    var parts = association.ToString().Split(new[] { ";#" }, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length != 2 || !Regex.IsMatch(parts[1], @"^0[xX][0-9a-fA-F]+$"))
                    {
                        LogWarning(string.Format(LogStrings.Warning_NoLayoutSchema, fileName), LogStrings.Heading_PageLayoutAnalyser);
                        return null;
                    }

                    contentTypeFields = LoadContentTypeFields(parts[1]);
                    if (contentTypeFields == null)
                    {
                        LogWarning(string.Format(LogStrings.Warning_MissingLayoutContentType, fileName, parts[1]), LogStrings.Heading_PageLayoutAnalyser);
                        return null;
                    }
                }

                var extractedHeader = ExtractPageHeaderFromPageLayoutAssociatedContentType(contentTypeFields);

                // Analyze the pagelayout file content
                var extractedHtmlBlocks = ExtractControlsFromPageLayoutHtml(pageLayoutItem);
                extractedHtmlBlocks.WebPartFields = CleanExtractedWebPartFields(extractedHtmlBlocks.WebPartFields, contentTypeFields, usesPageSchema);
                if (usesPageSchema && extractedHtmlBlocks.WebPartFields.Count == 0 &&
                    extractedHtmlBlocks.WebPartZones.Count == 0 && extractedHtmlBlocks.FixedWebParts.Count == 0)
                {
                    LogWarning(string.Format(LogStrings.Warning_NoLayoutControls, fileName), LogStrings.Heading_PageLayoutAnalyser);
                    return null;
                }

                // Detect the fields that will become metadata in the target site
                var extractedMetaDataFields = ExtractMetaDataFromPageLayoutAssociatedContentType(contentTypeFields, extractedHtmlBlocks.WebPartFields, extractedHeader);

                var metaData = new MetaData
                {                    
                    Field = extractedMetaDataFields
                };

                // Combine all data to a single PageLayout mapping
                var layoutMapping = new PageLayout()
                {
                    // Display name of the page layout
                    Name = Path.GetFileNameWithoutExtension(fileName),
                    // Default to no page header for now
                    PageHeader = extractedHeader != null ? PageLayoutPageHeader.Custom : PageLayoutPageHeader.None,
                    // Default to autodetect layout model
                    PageLayoutTemplate = PageLayoutPageLayoutTemplate.AutoDetect,
                    // The content type to be used on the target modern page
                    AssociatedContentType = "",
                    // Set the header details (if any)
                    Header = extractedHeader,
                    // Fields that will become metadata fields for the target page
                    MetaData = metaData,
                    // Fields that will become web parts on the target page
                    WebParts = extractedHtmlBlocks.WebPartFields.Count > 0 ? extractedHtmlBlocks.WebPartFields.ToArray() : null,
                    // Web part zones that can hold zero or more web parts
                    WebPartZones = extractedHtmlBlocks.WebPartZones.Count > 0 ? extractedHtmlBlocks.WebPartZones.ToArray() : null,
                    // Fixed web parts, this are web parts which are 'hardcoded' in the pagelayout aspx file
                    FixedWebParts = extractedHtmlBlocks.FixedWebParts.Count > 0 ? extractedHtmlBlocks.FixedWebParts?.ToArray() : null,
                };

                // Add to mappings list
                if (_mapping.PageLayouts != null)
                {
                    var expandMappings = _mapping.PageLayouts.ToList();

                    // Prevent duplicate references to the same page layout
                    if (!expandMappings.Any(o => o.Name == layoutMapping.Name))
                    {
                        expandMappings.Add(layoutMapping);
                    }

                    _mapping.PageLayouts = expandMappings.ToArray();
                }
                else
                {
                    _mapping.PageLayouts = new[] { layoutMapping };
                }

                LogInfo(string.Format(LogStrings.AnalyserMappingLayout, layoutMapping.Name), LogStrings.Heading_PageLayoutAnalyser);

                return layoutMapping;

            }
            catch (Exception ex)
            {
                LogError(LogStrings.Error_CannotProcessPageLayoutAnalyse, LogStrings.Heading_PageLayoutAnalyser, ex);
            }

            return null;
        }

        /// <summary>
        /// Determine the page layout from a publishing page
        /// </summary>
        /// <param name="publishingPage">Publishing page to analyze the page layout for</param>
        public PageLayout AnalysePageLayoutFromPublishingPage(IListItem publishingPage)
        {
            return AnalysePageLayoutFromPublishingPage(publishingPage, out _);
        }

        internal PageLayout AnalysePageLayoutFromPublishingPage(IListItem publishingPage, out bool usesPageSchema)
        {
            usesPageSchema = false;
            var pageLayoutFileUrl = publishingPage.PageLayoutFile();

            if (!string.IsNullOrEmpty(pageLayoutFileUrl))
            {
                Uri uri = new Uri(pageLayoutFileUrl);
                var host = $"{uri.Scheme}://{uri.Host}";
                var path = pageLayoutFileUrl.Replace(host, "");

                IFile file = _siteCollContext.Web.GetFileByServerRelativeUrl(path,
                    o => o.ListItemAllFields.QueryProperties(
                        item => item.Id,
                        item => item.ParentList.QueryProperties(list => list.Id)));

                return AnalysePageLayout(file.ListItemAllFields, publishingPage, out usesPageSchema);
            }
            else
            {
                LogWarning(LogStrings.Warning_PageLayoutsCannotBeDetermined, LogStrings.Heading_PageLayoutAnalyser);
            }

            return null;
        }

        /// <summary>
        /// Generate the mapping file to output from the analysis
        /// </summary>
        /// <returns>Mapping file fully qualified path</returns>
        public string GenerateMappingFile()
        {
            return GenerateMappingFile(Environment.CurrentDirectory, _defaultFileName);
        }

        /// <summary>
        /// Generate the mapping file to output from the analysis
        /// </summary>
        /// <param name="folder">Folder to generate the file in</param>
        /// <returns>Mapping file fully qualified path</returns>
        public string GenerateMappingFile(string folder)
        {
            return GenerateMappingFile(folder, _defaultFileName);
        }

        /// <summary>
        /// Generate the mapping file to output from the analysis
        /// </summary>
        /// <param name="folder">Folder to generate the file in</param>
        /// <param name="fileName">name of the mapping file</param>
        /// <returns>Mapping file fully qualified path</returns>
        public string GenerateMappingFile(string folder, string fileName)
        {
            try
            {
                XmlSerializer xmlMapping = new XmlSerializer(typeof(PublishingPageTransformation));

                var mappingFileName = Path.Combine(folder, fileName);
                using (StreamWriter sw = new StreamWriter(mappingFileName, false))
                {
                    xmlMapping.Serialize(sw, _mapping);
                }

                LogInfo($"{LogStrings.XmlMappingSavedAs}: {mappingFileName}", LogStrings.Heading_PageLayoutAnalyser);
                return mappingFileName;
            }
            catch (Exception ex)
            {
                var message = string.Format(LogStrings.Error_CannotWriteToXmlFile, ex.Message, ex.StackTrace);
                Console.WriteLine(message);
                LogError(message, LogStrings.Heading_PageLayoutAnalyser, ex);
            }

            return string.Empty;
        }
        #endregion

        #region Internal methods
        /// <summary>
        /// Determines the page layouts in the current web
        /// </summary>
        internal IReadOnlyList<IListItem> GetAllPageLayouts()
        {
            try
            {
                var masterPageGallery = _siteCollContext.Web.Lists.AsQueryable().First(l => l.TemplateType == ListTemplateType.MasterPageCatalog);

                CamlQueryOptions query = new CamlQueryOptions
                {
                    // Use query Scope='RecursiveAll' to iterate through sub folders of Master page library because we might have file in folder hierarchy
                    // Ensure that we are getting layouts with at least one published version, not hidden layouts
                    ViewXml =
                    $"<View Scope='RecursiveAll'>" +
                        $"<Query>" +
                            $"<Where>" +
                                $"<And>" +
                                    $"<Contains>" +
                                        $"<FieldRef Name='File_x0020_Type'/><Value Type='Text'>aspx</Value>" +
                                    $"</Contains>" +
                                    $"<And>" +
                                        $"<And>" +
                                            $"<Geq>" +
                                                $"<FieldRef Name='_UIVersionString'/><Value Type='Text'>1.0</Value>" +
                                            $"</Geq>" +
                                            $"<BeginsWith>" +
                                                $"<FieldRef Name='ContentTypeId'/><Value Type='ContentTypeId'>{Constants.PageLayoutBaseContentTypeId}</Value>" +
                                            $"</BeginsWith>" +
                                        $"</And>" +
                                        $"<Or>" +
                                            $"<Eq>" +
                                                $"<FieldRef Name='PublishingHidden'/><Value Type='Boolean'>0</Value>" +
                                            $"</Eq>" +
                                            $"<IsNull>" +
                                                $"<FieldRef Name='PublishingHidden'/>" +
                                            $"</IsNull>" +
                                        $"</Or>" +
                                    $"</And>" +
                                $"</And>" +
                             $"</Where>" +
                        $"</Query>" +
                        $"<ViewFields>" +
                            $"<FieldRef Name='{Constants.PublishingAssociatedContentTypeField}' />" +
                            $"<FieldRef Name='{Constants.FileLeafRefField}' />" +
                            $"<FieldRef Name='{Constants.FileRefField}' />" +
                        $"</ViewFields>" +
                        $"<RowLimit Paged='TRUE'>500</RowLimit>" +
                      $"</View>"
                };

                // REST omits native publishing fields. Use only this query's rows, not the cumulative list collection.
                var galleryItems = new List<IListItem>();
                do
                {
                    var result = masterPageGallery.LoadItemsByCamlQueryViaCsom(query);
                    galleryItems.AddRange(result.Items);
                    query.PagingInfo = result.PagingInfo;
                }
                while (!string.IsNullOrEmpty(query.PagingInfo));

                LogInfo(String.Format(LogStrings.AnalyserFoundItems, galleryItems.Count), LogStrings.Heading_PageLayoutAnalyser);
                return galleryItems;
            }
            catch (Exception ex)
            {
                LogError(LogStrings.Error_AnalyserCouldNotFindLayouts, LogStrings.Heading_PageLayoutAnalyser, ex);
                throw;
            }
        }

        /// <summary>
        /// Get Metadata mapping from the page layout associated content type
        /// </summary>
        internal MetaDataField[] ExtractMetaDataFromPageLayoutAssociatedContentType(IFieldCollection spFields, List<WebPartField> webPartFields, Header extractedHeader)
        {
            List<MetaDataField> fields = new List<MetaDataField>();

            try
            {

                // Get unique field types for which we've defined web part mapping defaults
                List<string> fieldTypesToSkip = new List<string>();
                foreach (var defaultWebPartField in PublishingDefaults.WebPartFieldProperties)
                {
                    if (!fieldTypesToSkip.Contains(defaultWebPartField.FieldType))
                    {
                        fieldTypesToSkip.Add(defaultWebPartField.FieldType);
                    }
                }

                // Skip hidden fields by default
                foreach (IField spField in spFields.AsRequested().Where(o => o.Hidden == false))
                {
                    if (!PublishingDefaults.IgnoreMetadataFields.Any(o => o.Equals(spField.InternalName, StringComparison.InvariantCultureIgnoreCase)))
                    {
                        // Was this field already defined as a field that will be mapped to a web part? If so it can't be a metadata field
                        if (webPartFields.Where(p => p.Name.Equals(spField.InternalName, StringComparison.InvariantCultureIgnoreCase)).Any())
                        {
                            continue;
                        }

                        // Was this field already defined as a field that will be mapped to a header property? If so it can't be a metadata field
                        if (extractedHeader != null)
                        {
                            if (extractedHeader.Field.Where(p => p.Name.Equals(spField.InternalName, StringComparison.InvariantCultureIgnoreCase)).Any())
                            {
                                continue;
                            }
                        }

                        // Any field of a type that by default has as target a web part typically is not meant as metadata field for users
                        if (fieldTypesToSkip.Contains(spField.TypeAsString))
                        {
                            continue;
                        }

                        // Load the default mapping information for this field
                        var defaultMapping = PublishingDefaults.MetaDataFieldToTargetMappings.FirstOrDefault(o => o.FieldName.Equals(spField.InternalName, StringComparison.InvariantCultureIgnoreCase));
                        fields.Add(new MetaDataField()
                        {
                            Name = spField.InternalName,
                            Functions = defaultMapping?.Functions ?? "",
                            TargetFieldName = defaultMapping?.TargetFieldName ?? "",
                        });
                    }
                }
            }
            catch (Exception ex)
            {
                LogError(LogStrings.Error_AnalyserErrorOccurredExtractMetadata, LogStrings.Heading_PageLayoutAnalyser, ex);
            }

            return fields.ToArray();
        }

        /// <summary>
        /// Scan through the file to find the TagPrefixes in ASPX Header
        /// </summary>
        /// <param name="pageLayout"></param>
        /// <returns>
        ///     List&lt;Tuple&lt;string, string&gt;&gt;
        ///     Item1 = tagprefix
        ///     Item2 = Namespace
        /// </returns>
        internal List<Tuple<string, string>> ExtractWebPartPrefixesFromNamespaces(IListItem pageLayout)
        {
            var tagPrefixes = new List<Tuple<string, string>>();

            try
            {
                string fileHtml = LoadPageLayoutFile(pageLayout);

                using (var document = this.parser.ParseDocument(fileHtml))
                {
                    var registrations = Regex.Matches(document.DocumentElement.InnerHtml,
                        @"&lt;%@\s*(Register\s+.*?)%&gt;", RegexOptions.IgnoreCase | RegexOptions.Singleline);

                    StringBuilder blockHtml = new StringBuilder();
                    foreach (Match registration in registrations)
                    {
                        blockHtml.Append('<').Append(registration.Groups[1].Value).AppendLine(" />");
                    }

                    var fullBlock = blockHtml.ToString();
                    using (var subDocument = this.parser.ParseDocument(fullBlock))
                    {
                        var registers = subDocument.All.Where(o => o.TagName == "REGISTER");

                        foreach (var register in registers)
                        {
                            var prefix = register.GetAttribute("Tagprefix");
                            var nameSpace = register.GetAttribute("Namespace");
                            tagPrefixes.Add(new Tuple<string, string>(prefix, nameSpace));
                        }

                    }

                }
            }
            catch (Exception ex)
            {
                LogError(LogStrings.Error_AnalyserErrorOccurredExtractNamespaces, LogStrings.Heading_PageLayoutAnalyser, ex);
            }

            return tagPrefixes;
        }

        /// <summary>
        /// Extract the web parts from the page layout HTML outside of web part zones
        /// </summary>
        internal ExtractedHtmlBlocksEntity ExtractControlsFromPageLayoutHtml(IListItem pageLayout)
        {
            /*Plan
             * Scan through the file to find the web parts by the tags
             * Extract and convert to definition 
            */

            ExtractedHtmlBlocksEntity extractedHtmlBlocks = new ExtractedHtmlBlocksEntity();

            try
            {
                // Data from SharePoint
                var fileHtml = LoadPageLayoutFile(pageLayout);

                // replace cdata tags to 'fool' AngleSharp
                fileHtml = fileHtml.Replace("<![CDATA[", "<encodeddata>");
                fileHtml = fileHtml.Replace("]]>", "</encodeddata>");

                using (var document = this.parser.ParseDocument(fileHtml))
                {

                    // Item 1 - WebPart Name, Item 2 - Full assembly reference
                    List<Tuple<string, string>> possibleWebPartsUsed = new List<Tuple<string, string>>();
                    List<IEnumerable<IElement>> multipleTagFinds = new List<IEnumerable<IElement>>();

                    //List of all the assembly references and prefixes in the page
                    List<Tuple<string, string>> prefixesAndNameSpaces = ExtractWebPartPrefixesFromNamespaces(pageLayout);

                    // Determine the possible web parts from the page from the namespaces used in the aspx header
                    prefixesAndNameSpaces.ForEach(p =>
                    {
                        var possibleParts = WebParts.GetListOfWebParts(p.Item2);
                        foreach (var part in possibleParts)
                        {
                            var webPartName = part.Substring(0, part.IndexOf(",")).Replace($"{p.Item2}.", "");
                            possibleWebPartsUsed.Add(new Tuple<string, string>(webPartName, part));
                        }
                    });

                    // Cycle through all the nodes in the document
                    foreach (var docNode in document.All)
                    {
                        foreach (var prefixAndNameSpace in prefixesAndNameSpaces)
                        {
                            if (docNode.TagName.Contains(prefixAndNameSpace.Item1.ToUpper()))
                            {

                                // Expand, as this may contain many elements
                                //foreach (var control in tagFind)
                                //{

                                var attributes = docNode.Attributes;

                                if (attributes.Any(o => o.Name == "fieldname"))
                                {

                                    var fieldName = attributes["fieldname"].Value;

                                    //DeDup - Some controls can be inside an edit panel
                                    if (!extractedHtmlBlocks.WebPartFields.Any(o => o.Name == fieldName))
                                    {
                                        List<WebPartProperty> webPartProperties = new List<WebPartProperty>();

                                        foreach (var attr in attributes)
                                        {
                                            // This might need a filter

                                            webPartProperties.Add(new WebPartProperty()
                                            {
                                                Name = attr.Name,
                                                Type = WebPartProperyType.@string,
                                                Functions = "" // Need defaults here
                                            });
                                        }

                                        extractedHtmlBlocks.WebPartFields.Add(new WebPartField()
                                        {
                                            Name = fieldName,
                                            TargetWebPart = "",
                                            Row = 1,
                                            //RowSpecified = true,
                                            Column = 1,
                                            //ColumnSpecified = true,
                                            Property = webPartProperties.ToArray()
                                        });
                                    }
                                }

                                if (docNode.TagName.Contains("WEBPARTZONE"))
                                {

                                    extractedHtmlBlocks.WebPartZones.Add(new WebPartZone()
                                    {
                                        ZoneId = docNode.Id,
                                        Column = 1,
                                        Row = 1,
                                        //ZoneIndex = control. // TODO: Is this used?
                                    });
                                }

                                //Fixed web part zone
                                //This should only find one match
                                var matchedParts = possibleWebPartsUsed.Where(o => o.Item1.ToUpper() == docNode.TagName.Replace($"{prefixAndNameSpace.Item1.ToUpper()}:", ""));

                                if (matchedParts.Any())
                                {
                                    var match = matchedParts.FirstOrDefault();
                                    if (match != default(Tuple<string, string>))
                                    {
                                        //Process Child properties
                                        List<FixedWebPartProperty> fixedProperties = new List<FixedWebPartProperty>();
                                        if (docNode.HasChildNodes && docNode.FirstElementChild != null && docNode.FirstElementChild.HasChildNodes)
                                        {
                                            var childProperties = docNode.FirstElementChild.ChildNodes;
                                            foreach (var childProp in childProperties)
                                            {

                                                if (childProp.NodeName != "#text")
                                                {
                                                    var stronglyTypedChild = (IElement)childProp;
                                                    //var content = !string.IsNullOrEmpty(childProp.TextContent) ? childProp.TextContent : stronglyTypedChild.InnerHtml;
                                                    var content = stronglyTypedChild.InnerHtml;

                                                    fixedProperties.Add(new FixedWebPartProperty()
                                                    {
                                                        Name = stronglyTypedChild.NodeName,
                                                        Type = WebPartProperyType.@string,
                                                        Value = EncodingAndCleanUpContent(content)
                                                    });
                                                }
                                            }
                                        }
                                        else
                                        {
                                            // Another scenario where there are no child nodes, just attributes
                                            foreach (var attr in attributes)
                                            {
                                                // This might need a filter

                                                fixedProperties.Add(new FixedWebPartProperty()
                                                {
                                                    Name = attr.Name,
                                                    Type = WebPartProperyType.@string,
                                                    Value = attr.Value
                                                });
                                            }
                                        }

                                        extractedHtmlBlocks.FixedWebParts.Add(new FixedWebPart()
                                        {
                                            Column = 1,
                                            //ColumnSpecified = true,
                                            Row = 1,
                                            //RowSpecified = true,
                                            Type = match.Item2,
                                            Property = fixedProperties.ToArray()
                                        });
                                    }
                                }
                            }
                        }
                    }

                }
            }
            catch (Exception ex)
            {
                LogError(LogStrings.Error_AnalyserErrorOccurredExtractHtmlBlocks, LogStrings.Heading_PageLayoutAnalyser, ex);
            }

            return extractedHtmlBlocks;
        }

        /// <summary>
        /// Cleans and encodes content data
        /// </summary>
        /// <param name="content">web part value</param>
        /// <returns></returns>
        internal string EncodingAndCleanUpContent(string content)
        {
            if (string.IsNullOrEmpty(content))
            {
                return "";
            }

            if (content.Contains("encodeddata>"))
            {
                // Drop the 'fake' tags again...we'll the XML serializer deal with the encoding work
                content = content.Replace("<encodeddata>", "").Replace("</encodeddata>", "");
                return content;
            }
            else
            {
                return HttpUtility.HtmlEncode(content);
            }
        }

        #endregion

        #region Helper methods
        private string LoadPageLayoutFile(IListItem pageLayout)
        {
            pageLayout.Values.TryGetValue(Constants.FileRefField, out var fileRef);
            string fileUrl = fileRef?.ToString();
            if (string.IsNullOrEmpty(fileUrl))
            {
                pageLayout.EnsureProperties(o => o.File.QueryProperties(f => f.ServerRelativeUrl));
                fileUrl = pageLayout.File.ServerRelativeUrl;
            }

            // Try to get from cache
            if (_pageLayoutFileCache.TryGetValue(fileUrl, out string fileContentsFromCache))
            {
                return fileContentsFromCache;
            }

            // Load from SharePoint
            string fileContents = _siteCollContext.Web.GetFileByServerRelativeUrlAsString(fileUrl);

            // Store in cache
            _pageLayoutFileCache.Add(fileUrl, fileContents);

            return fileContents;
        }

        private static IFieldCollection LoadPageContentTypeFields(IListItem page)
        {
            page.Values.TryGetValue(Constants.ContentTypeIdField, out var value);
            var contentTypeId = value?.ToString() ?? page.EnsureProperty(p => p.ContentType).EnsureProperty(c => c.Id);
            if (string.IsNullOrWhiteSpace(contentTypeId))
            {
                return null;
            }

            // A list content type may have fields that its site parent doesn't have.
            page.EnsureProperties(p => p.ParentList.QueryProperties(list => list.Id));
            return page.ParentList.ContentTypes.QueryProperties(type => type.Fields)
                .FirstOrDefault(type => type.StringId == contentTypeId)?.Fields;
        }

        /// <summary>
        /// Loads the content type fields
        /// </summary>
        /// <param name="contentTypeId"></param>
        /// <returns></returns>
        private IFieldCollection LoadContentTypeFields(string contentTypeId)
        {
            try
            {
                // Try loading from cache first
                if (_contentTypeFieldCache.TryGetValue(contentTypeId, out IFieldCollection spFieldsFromCache))
                {
                    return spFieldsFromCache;
                }

                // REST equality filters use StringId with canonical uppercase hexadecimal digits.
                var queryContentTypeId = "0x" + contentTypeId.Substring(2).ToUpperInvariant();
                IContentType cType = _siteCollContext.Web.ContentTypes
                    .QueryProperties(type => type.Fields)
                    .FirstOrDefault(type => type.StringId == queryContentTypeId);
                IFieldCollection spFields = cType?.Fields;

                // Add to cache
                _contentTypeFieldCache.Add(contentTypeId, spFields);

                return spFields;
            }
            catch (Exception ex)
            {
                LogError(LogStrings.Error_CannotMapMetadataFields, LogStrings.Heading_PageLayoutAnalyser, ex);
                throw;
            }
        }

        /// <summary>
        /// Perform cleanup of web part fields
        /// </summary>
        /// <param name="webPartFields">List of extracted web parts</param>
        /// <param name="spFields">Collection of fields</param>
        /// <returns></returns>
        private List<WebPartField> CleanExtractedWebPartFields(List<WebPartField> webPartFields, IFieldCollection spFields, bool usesPageSchema)
        {
            List<WebPartField> cleanedWebPartFields = new List<WebPartField>();

            try
            {

                foreach (var webPartField in webPartFields)
                {
                    if (PublishingDefaults.IgnoreWebPartFieldControls.Contains(webPartField.Name))
                    {
                        // This is field we're ignoring as it's not meant to be translated into a web part on the modern page
                        continue;
                    }

                    Guid fieldId = Guid.Empty;
                    Guid.TryParse(webPartField.Name, out fieldId);

                    // Find the field, we'll use the field's type to get the 'default' transformation behaviour
                    IField spField = spFields.AsRequested().FirstOrDefault(p => p.StaticName.Equals(webPartField.Name, StringComparison.InvariantCultureIgnoreCase) || p.Id == fieldId);
                    if (spField == null && usesPageSchema)
                    {
                        LogWarning(string.Format(LogStrings.Warning_FieldNotFoundInSourcePage, webPartField.Name), LogStrings.Heading_PageLayoutAnalyser);
                    }
                    if (spField != null)
                    {
                        var webPartFieldDefaults = PublishingDefaults.WebPartFieldProperties.Where(p => p.FieldType.Equals(spField.TypeAsString));
                        if (webPartFieldDefaults.Any())
                        {
                            // Copy basic fields
                            WebPartField wpf = new WebPartField()
                            {
                                Name = spField.TypeAsString == "Image" ? spField.InternalName : spField.StaticName,
                                Row = webPartField.Row,
                                //RowSpecified = webPartField.RowSpecified,
                                Column = webPartField.Column,
                                //ColumnSpecified = webPartField.ColumnSpecified,
                                TargetWebPart = webPartFieldDefaults.First().TargetWebPart,
                            };

                            if (fieldId != Guid.Empty)
                            {
                                wpf.FieldId = fieldId.ToString();
                            }

                            // Copy the default target web part properties
                            var properties = PublishingDefaults.WebPartFieldProperties.Where(p => p.FieldType.Equals(spField.TypeAsString));
                            if (properties.Any())
                            {
                                List<WebPartProperty> webPartProperties = new List<WebPartProperty>();
                                foreach (var property in properties)
                                {
                                    webPartProperties.Add(new WebPartProperty()
                                    {
                                        Name = property.Name,
                                        Type = this.CastToEnum<WebPartProperyType>(property.Type),
                                        Functions = property.Functions?.Replace("{SourceField}", $"{{{wpf.Name}}}"),
                                    });
                                }

                                wpf.Property = webPartProperties.ToArray();
                            }

                            cleanedWebPartFields.Add(wpf);
                        }
                    }
                }

            }catch(Exception ex)
            {
                LogError(LogStrings.Error_AnalyserCleaningExtractedWebPartFields, LogStrings.Heading_PageLayoutAnalyser, ex);
            }

            return cleanedWebPartFields;
        }

        /// <summary>
        /// Sets the page layout header field defaults
        /// </summary>
        /// <param name="spFields"></param>
        private Header ExtractPageHeaderFromPageLayoutAssociatedContentType(IFieldCollection spFields)
        {
            try
            {
                // If we've a publishing rollup image then let's try to use that as page header image...at conversion time we'll still switch back to no header in case there
                // was no publishing rollup image set at content level
                if (spFields.AsRequested().Any(p => p.InternalName.Equals("PublishingRollupImage", StringComparison.InvariantCultureIgnoreCase)))
                {
                    var pageLayoutHeaderFields = PublishingDefaults.PageLayoutHeaderMetadata.Where(o => o.Type.Equals("FullWidthImage", StringComparison.InvariantCultureIgnoreCase));
                    var header = new Header()
                    {
                        Type = HeaderType.FullWidthImage,
                        Alignment = this.CastToEnum<HeaderAlignment>(pageLayoutHeaderFields.First().Alignment),
                        ShowPublishedDate = pageLayoutHeaderFields.First().ShowPublishedDate,
                        ShowPublishedDateSpecified = true,
                    };

                    List<HeaderField> headerFields = new List<HeaderField>();
                    foreach (var field in pageLayoutHeaderFields)
                    {
                        headerFields.Add(new HeaderField()
                        {
                            Name = field.Name,
                            HeaderProperty = this.CastToEnum<HeaderFieldHeaderProperty>(field.HeaderProperty),
                            Functions = field.Functions
                        });
                    }

                    header.Field = headerFields.ToArray();

                    return header;
                }
                else
                {
                    return null;
                }

            }catch(Exception ex)
            {
                LogError(LogStrings.Error_AnalyserExtractPageHeaderFromPageLayout, LogStrings.Heading_PageLayoutAnalyser, ex);
            }

            return null;
        }

        /// <summary>
        /// Ensures that we have context of the source site collection
        /// </summary>
        /// <param name="context">Connection to SharePoint</param>
        private void EnsureSiteCollectionContext(PnPContext context)
        {
            try
            {
                if (context.Web.IsSubSite())
                {
                    string siteCollectionUrl = context.Site.EnsureProperty(o => o.Url).AbsoluteUri;
                    _siteCollContext = context.Clone(new Uri(siteCollectionUrl));
                }
                else
                {
                    _siteCollContext = context;
                }
            }
            catch (Exception ex)
            {
                LogError(LogStrings.Error_CannotGetSiteCollContext, LogStrings.Heading_PageLayoutAnalyser, ex);
            }
        }


        /// <summary>
        /// Cast a string to enum value
        /// </summary>
        /// <typeparam name="T">Enum Type</typeparam>
        /// <param name="enumString">string value</param>
        /// <returns></returns>
        private T CastToEnum<T>(string enumString)
        {
            if (!string.IsNullOrEmpty(enumString))
            {
                try
                {

                    return (T)Enum.Parse(typeof(T), enumString, true);

                }
                catch (Exception ex)
                {
                    LogError(LogStrings.Error_CannotCastToEnum, LogStrings.Heading_PageLayoutAnalyser, ex);
                }
            }

            return default(T);
        }

        #endregion

        

    }
}