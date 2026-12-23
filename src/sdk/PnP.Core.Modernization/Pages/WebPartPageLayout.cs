using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using PnP.Core.Modernization.Entities;

namespace PnP.Core.Modernization.Pages
{
    internal sealed class WebPartPageLayout
    {
        internal List<CanvasSectionTemplate> Sections { get; } = new List<CanvasSectionTemplate>();
        private readonly Dictionary<string, (int Row, int Column, int Order)> zones =
            new Dictionary<string, (int Row, int Column, int Order)>(StringComparer.OrdinalIgnoreCase);

        internal static WebPartPageLayout Parse(string markup, IEnumerable<string> occupiedZones)
        {
            // ASP.NET directives and self-closing server controls are not HTML.
            markup = Regex.Replace(markup, @"<%.*?%>", "", RegexOptions.Singleline);
            markup = Regex.Replace(markup, @"<(?<tag>[\w]+:WebPartZone)\b(?<attributes>[^>]*?)/>",
                "<${tag}${attributes}></${tag}>", RegexOptions.IgnoreCase);
            using (var document = new HtmlParser().ParseDocument(markup))
            {
                var zoneElements = document.All.Where(element =>
                    element.LocalName.EndsWith(":webpartzone", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(element.GetAttribute("runat"), "server", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(element.Id, "TitleBar", StringComparison.OrdinalIgnoreCase)).ToList();
                if (zoneElements.Count == 0)
                {
                    return null;
                }

                var table = zoneElements[0].Closest("table");
                if (table == null || zoneElements.Any(zone => zone.Closest("table") != table))
                {
                    return null;
                }

                var layout = new WebPartPageLayout();
                foreach (var row in table.QuerySelectorAll("tr").Where(row => row.Closest("table") == table))
                {
                    var cells = row.Children.Where(cell => cell.LocalName == "td" || cell.LocalName == "th").ToList();
                    if (!zoneElements.Any(zone => zone.Closest("tr") == row))
                    {
                        continue;
                    }

                    // Complex spans/nested grids do not have an unambiguous modern section equivalent.
                    if (cells.Count < 1 || cells.Count > 3 || cells.Any(cell =>
                        (cell.HasAttribute("rowspan") && cell.GetAttribute("rowspan") != "1") ||
                        (cells.Count > 1 && cell.HasAttribute("colspan") && cell.GetAttribute("colspan") != "1")))
                    {
                        return null;
                    }

                    layout.Sections.Add(cells.Count == 3 ? CanvasSectionTemplate.ThreeColumn :
                        cells.Count == 2 ? CanvasSectionTemplate.TwoColumn : CanvasSectionTemplate.OneColumn);
                    for (var column = 0; column < cells.Count; column++)
                    {
                        var order = 0;
                        foreach (var zone in zoneElements.Where(zone => zone.Closest("td, th") == cells[column]))
                        {
                            if (string.IsNullOrWhiteSpace(zone.Id) || layout.zones.ContainsKey(zone.Id))
                            {
                                return null;
                            }
                            layout.zones.Add(zone.Id, (layout.Sections.Count, column + 1, order++));
                        }
                    }
                }

                if (layout.zones.Count != zoneElements.Count || occupiedZones.Any(zone =>
                    !string.Equals(zone, "TitleBar", StringComparison.OrdinalIgnoreCase) &&
                    (zone == null || !layout.zones.ContainsKey(zone))))
                {
                    return null;
                }
                return layout;
            }
        }

        internal void Apply(List<WebPartEntity> webparts)
        {
            foreach (var group in webparts.Where(part => zones.ContainsKey(part.ZoneId))
                .GroupBy(part => (zones[part.ZoneId].Row, zones[part.ZoneId].Column)))
            {
                var order = 0;
                foreach (var part in group.OrderBy(part => zones[part.ZoneId].Order).ThenBy(part => part.ZoneIndex))
                {
                    part.Row = group.Key.Row;
                    part.Column = group.Key.Column;
                    part.Order = order++;
                }
            }
        }
    }
}
