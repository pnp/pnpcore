using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PnP.Core.Model.SharePoint
{
    /// <summary>
    /// Controls of type 4 ( = text control)
    /// </summary>
    internal sealed class PageText : CanvasControl, IPageText
    {
        #region variables
        internal const string TextRteAttribute = "data-sp-rte";

        public ControlFlexLayoutPosition FlexibleLayoutPosition
        {
            get
            {
                if (SpControlData == null || SpControlData.FlexibleLayoutPosition == null)
                {
                    return null;
                }

                return new ControlFlexLayoutPosition
                {
                    XPos = SpControlData.FlexibleLayoutPosition.LG.X,
                    YPos = SpControlData.FlexibleLayoutPosition.LG.Y,
                    Width = SpControlData.FlexibleLayoutPosition.LG.W,
                    Height = SpControlData.FlexibleLayoutPosition.LG.H,
                    WpGroupId = SpControlData.FlexibleLayoutPosition.GroupId
                };
            }
            set
            {
                if (value != null)
                {
                    if (SpControlData == null)
                    {
                        SpControlData = new TextControlData();
                    }

                    SpControlData.FlexibleLayoutPosition = new CanvasControlFlexibleLayoutPosition
                    {
                        GroupId = value.WpGroupId,
                        LG = new CanvasControlFlexibleLayoutPositionLG
                        {
                            X = value.XPos,
                            Y = value.YPos,
                            W = value.Width,
                            H = value.Height
                        }
                    };
                }
                else
                {
                    if (SpControlData != null)
                    {
                        SpControlData.FlexibleLayoutPosition = null;
                    }
                }
            }
        }
        #endregion

        #region construction
        /// <summary>
        /// Creates a <see cref="PageText"/> instance
        /// </summary>
        internal PageText() : base()
        {
            controlType = 4;
            Rte = "";
            PreviewText = "";
        }
        #endregion

        #region Properties
        /// <summary>
        /// Text value of the client side text control
        /// </summary>
        public string Text { get; set; }

        /// <summary>
        /// Value of the "data-sp-rte" attribute
        /// </summary>
        public string Rte { get; private set; }

        /// <summary>
        /// Text used in page preview in news web part
        /// </summary>
        public string PreviewText { get; private set; }

        /// <summary>
        /// Type of the control (= <see cref="PageText"/>)
        /// </summary>
        public override Type Type
        {
            get
            {
                return typeof(PageText);
            }
        }

        /// <summary>
        /// Deserialized value of the "data-sp-controldata" attribute
        /// </summary>
        internal TextControlData SpControlData { get; private set; }

        /// <summary>
        /// List of web parts to be added when this text control is added
        /// </summary>
        internal List<PageWebPart> InlineWebParts { get; } = new List<PageWebPart>();
        #endregion

        #region public methods
        /// <summary>
        /// Converts this <see cref="PageText"/> control to it's html representation
        /// </summary>
        /// <param name="controlIndex">The sequence of the control inside the section</param>
        /// <returns>Html representation of this <see cref="PageText"/> control</returns>
        public override string ToHtml(float controlIndex)
        {
            // Can this control be hosted in this section type?
            if (Section.Type == CanvasSectionTemplate.OneColumnFullWidth)
            {
                throw new ClientException(ErrorType.Unsupported, PnPCoreResources.Exception_Page_ControlNotAllowedInFullWidthSection);
            }

            BuildControlData(controlIndex);

            try
            {
                var nodeList = new HtmlParser().ParseFragment(Text, null);
                PreviewText = string.Concat(nodeList.Select(x => x.Text()));
            }
            catch { }

            StringBuilder html = new StringBuilder();
            html.Append($@"<div {CanvasControlAttribute}=""{CanvasControlData}"" {CanvasDataVersionAttribute}=""{DataVersion}""  {ControlDataAttribute}=""{jsonControlData.Replace("\"", "&quot;")}"">");
            html.Append($@"<div {TextRteAttribute}=""{Rte}"">");
            if (!string.IsNullOrEmpty(Text))
            {
                if (Regex.IsMatch(Text.Trim(), @"^<(p|h1|h2|h3|h4|h5|ul|blockquote|pre)(\s+[^>]*)?>\s*", RegexOptions.IgnoreCase))
                {
                    html.Append(Text);
                }
                else
                {
                    html.Append($@"<p>{Text}</p>");
                }
            }
            html.Append("</div>");
            html.Append("</div>");
            return html.ToString();
        }

        /// <summary>
        /// Builds Control attributes based on current settings, also used by pnpframework
        /// </summary>
        public void BuildControlData(float controlIndex)
        {
            // Obtain the json data
            TextControlData controlData = new TextControlData()
            {
                ControlType = ControlType,
                Id = InstanceId.ToString("D"),
                Position = new CanvasControlPosition()
                {
                    ZoneIndex = Section.Order,
                    SectionIndex = Column.Order,
                    SectionFactor = Column.ColumnFactor,
                    LayoutIndex = Column.LayoutIndex,
                    ControlIndex = controlIndex,
                    ZoneId = column.ZoneId,
                    IsLayoutReflowOnTop = Column.IsLayoutReflowOnTop
                },
                Emphasis = new SectionEmphasis()
                {
                    ZoneEmphasis = Column.VerticalSectionEmphasis ?? Section.ZoneEmphasis,
                },
                EditorType = "CKEditor",
                FlexibleLayoutPosition = SpControlData?.FlexibleLayoutPosition
            };

            if (column.ZoneReflowStrategy.HasValue)
            {
                controlData.ZoneReflowStrategy = new CanvasColumnZoneReflowStrategy { Axis = column.ZoneReflowStrategy.Value };
            }
            else
            {
                controlData.ZoneReflowStrategy = null;
            }

            // Persist the collapsible section settings
            if (Section.Collapsible && !Column.IsVerticalSectionColumn)
            {
                controlData.ZoneGroupMetadata = new SectionZoneGroupMetadata()
                {
                    // Set section type to 1 if it was not set (when new sections are added via code)
                    Type = (Section as CanvasSection).SectionType == 0 ? 1 : (Section as CanvasSection).SectionType,
                    DisplayName = Section.DisplayName,
                    HeadingLevel = Section.HeadingLevel,
                    IsExpanded = Section.IsExpanded,
                    ShowDividerLine = Section.ShowDividerLine,
                };

                if (Section.IconAlignment.HasValue)
                {
                    controlData.ZoneGroupMetadata.IconAlignment = Section.IconAlignment.Value.ToString().ToLower();
                }
                else
                {
                    controlData.ZoneGroupMetadata.IconAlignment = "true";
                }
            }
            jsonControlData = JsonSerializer.Serialize(controlData);
        }
        #endregion

        #region Internal and private methods
        internal override void FromHtml(IElement element, bool isHeader)
        {
            base.FromHtml(element, isHeader);

            var div = element.GetElementsByTagName("div").FirstOrDefault(a => a.HasAttribute(TextRteAttribute));

            if (div != null)
            {
                Rte = div.GetAttribute(TextRteAttribute);
            }
            else
            {
                // supporting updated rendering of Text controls, no nested DIV tag with the data-sp-rte attribute...so HTML content is embedded at the root
                Rte = "";
                div = element;
            }

            // By default simple plain text is wrapped in a Paragraph, need to drop it to avoid getting multiple paragraphs on page edits.
            // Only drop the paragraph tag when there's only one Paragraph element underneath the DIV tag
            if ((div.FirstChild != null && (div.FirstChild as IElement) != null && (div.FirstChild as IElement).TagName.Equals("P", StringComparison.InvariantCultureIgnoreCase)) &&
                (div.ChildElementCount == 1))
            {
                Text = (div.FirstChild as IElement).InnerHtml;
            }
            else
            {
                Text = div.InnerHtml;
            }

            SpControlData = JsonSerializer.Deserialize<TextControlData>(element.GetAttribute(ControlDataAttribute), PnPConstants.JsonSerializer_IgnoreNullValues);
            controlType = SpControlData.ControlType;
        }
        #endregion
    }
}
