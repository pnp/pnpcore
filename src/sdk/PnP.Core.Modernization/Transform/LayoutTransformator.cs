using System;
using System.Collections.Generic;
using PnP.Core.Modernization.Entities;
using PnP.Core.Modernization.Pages;

namespace PnP.Core.Modernization.Transform
{

    /// <summary>
    /// Transforms the layout of a classic wiki/webpart page into a modern client side page using sections and columns
    /// </summary>
    public class LayoutTransformator: ILayoutTransformator
    {
        private IPage page;
        private readonly WebPartPageLayout structuralLayout;

        #region Construction
        /// <summary>
        /// Creates a layout transformator instance
        /// </summary>
        /// <param name="page">Client side page that will be receive the created layout</param>
        public LayoutTransformator(IPage page)
        {
            this.page = page;
        }

        internal LayoutTransformator(IPage page, WebPartPageLayout structuralLayout) : this(page)
        {
            this.structuralLayout = structuralLayout;
        }
        #endregion

        /// <summary>
        /// Transforms a classic wiki/webpart page layout into a modern client side page layout
        /// </summary>
        /// <param name="pageData">Information about the analyed page</param>
        public virtual void Transform(Tuple<PageLayout, List<WebPartEntity>> pageData)
        {
            if (pageData.Item1 == PageLayout.WebPart_Custom && structuralLayout != null)
            {
                for (var row = 0; row < structuralLayout.Sections.Count; row++)
                {
                    page.AddSection(structuralLayout.Sections[row], row + 1);
                }
                return;
            }

            switch (pageData.Item1)
            {
                // In case of a custom layout let's stick with one column as model
                case PageLayout.Wiki_OneColumn:
                case PageLayout.WebPart_FullPageVertical:
                case PageLayout.Wiki_Custom:
                case PageLayout.WebPart_Custom:
                    {
                        page.AddSection(CanvasSectionTemplate.OneColumn, 1);
                        return;
                    }
                case PageLayout.Wiki_TwoColumns:
                    {
                        page.AddSection(CanvasSectionTemplate.TwoColumn, 1);
                        return;
                    }
                case PageLayout.Wiki_ThreeColumns:
                    {
                        page.AddSection(CanvasSectionTemplate.ThreeColumn, 1);
                        return;
                    }
                case PageLayout.Wiki_TwoColumnsWithSidebar:
                case PageLayout.WebPart_2010_TwoColumnsLeft:
                    {
                        page.AddSection(CanvasSectionTemplate.TwoColumnLeft, 1);
                        return;
                    }
                case PageLayout.WebPart_HeaderRightColumnBody:
                case PageLayout.WebPart_DocumentWorkspace:
                    {
                        page.AddSection(CanvasSectionTemplate.OneColumn, 1);
                        page.AddSection(CanvasSectionTemplate.TwoColumnLeft, 2);
                        return;
                    }
                case PageLayout.WebPart_HeaderLeftColumnBody:
                    {
                        page.AddSection(CanvasSectionTemplate.OneColumn, 1);
                        page.AddSection(CanvasSectionTemplate.TwoColumnRight, 2);
                        return;
                    }
                case PageLayout.Wiki_TwoColumnsWithHeader:
                case PageLayout.WebPart_ProjectSite:
                    {
                        page.AddSection(CanvasSectionTemplate.OneColumn, 1);
                        page.AddSection(CanvasSectionTemplate.TwoColumn, 2);
                        return;
                    }
                case PageLayout.WebPart_DocumentCenter:
                    {
                        page.AddSection(CanvasSectionTemplate.TwoColumnLeft, 1);
                        page.AddSection(CanvasSectionTemplate.TwoColumn, 2);
                        return;
                    }
                case PageLayout.Wiki_TwoColumnsWithHeaderAndFooter:
                    {
                        page.AddSection(CanvasSectionTemplate.OneColumn, 1);
                        page.AddSection(CanvasSectionTemplate.TwoColumn, 2);
                        page.AddSection(CanvasSectionTemplate.OneColumn, 3);
                        return;
                    }
                case PageLayout.Wiki_ThreeColumnsWithHeader:
                    {
                        page.AddSection(CanvasSectionTemplate.OneColumn, 1);
                        page.AddSection(CanvasSectionTemplate.ThreeColumn, 2);
                        return;
                    }
                case PageLayout.Wiki_ThreeColumnsWithHeaderAndFooter:
                case PageLayout.WebPart_HeaderFooterThreeColumns:
                case PageLayout.WebPart_HeaderFooter4ColumnsTopRow:
                case PageLayout.WebPart_HeaderFooter2Columns4Rows:
                    {
                        page.AddSection(CanvasSectionTemplate.OneColumn, 1);
                        page.AddSection(CanvasSectionTemplate.ThreeColumn, 2);
                        page.AddSection(CanvasSectionTemplate.OneColumn, 3);
                        return;
                    }
                case PageLayout.WebPart_LeftColumnHeaderFooterTopRow3Columns:
                case PageLayout.WebPart_RightColumnHeaderFooterTopRow3Columns:
                    {
                        page.AddSection(CanvasSectionTemplate.OneColumn, 1);
                        page.AddSection(CanvasSectionTemplate.OneColumn, 2);
                        page.AddSection(CanvasSectionTemplate.ThreeColumn, 3);
                        page.AddSection(CanvasSectionTemplate.OneColumn, 4);
                        return;
                    }
                default:
                    {
                        page.AddSection(CanvasSectionTemplate.OneColumn, 1);
                        return;
                    }
            }
        }

    }
}
