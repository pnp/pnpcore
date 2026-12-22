# PnP Core Modernization

`PnP.Core.Modernization` converts classic SharePoint Online pages into modern
pages using the PnP Core SDK. It supports wiki pages, web part pages, blog posts,
publishing pages, and Enterprise Wiki pages, with mappings for content, web
parts, page layouts, and metadata.

Only SharePoint Online sources and destinations are supported. For on-premises
SharePoint sources, use the legacy [PnP Framework](https://github.com/pnp/pnpframework)
page modernization engine instead.

## Getting started

Create an authenticated `PnPContext` using `PnPContextFactory`, as described in
the [SDK setup guide](https://pnp.github.io/pnpcore/using-the-sdk/readme.html).
The following example converts classic pages whose names start with `Classic`
into new modern drafts in the same site's Site Pages library.

```csharp
using System;
using PnP.Core.Modernization.Telemetry.Observers;
using PnP.Core.Modernization.Transform;
using ModernizationWeb = PnP.Core.Modernization.WebExtensions;

using (var context = await pnpContextFactory.CreateAsync("SiteToWorkWith"))
{
    var transformator = new PageTransformator(
        context, BasePageTransformator.LoadDefaultWebPartMapping());
    transformator.RegisterObserver(new ConsoleObserver());

    foreach (var sourcePage in ModernizationWeb.GetPages(context.Web, "Classic"))
    {
        var information = new PageTransformationInformation(sourcePage)
        {
            TargetPageName = $"Modern-{sourcePage.Id}.aspx",
            Overwrite = false,
            PublishCreatedPage = false
        };

        Console.WriteLine(transformator.Transform(information));
    }
}
```

Use `PageTransformator` for wiki pages, web part pages, and blog posts.
Use `PublishingPageTransformator` with `PublishingPageTransformationInformation`
for publishing pages. For Enterprise Wiki pages, transform within the same web
and enable `EnableEnterpriseWikiCapabilities` to include category and rating
metadata.

The [page modernization guide](https://pnp.github.io/pnpcore/using-the-sdk/modernization-intro.html)
covers cross-site transformations, Enterprise Wiki prerequisites, custom mappings,
metadata and permission options, and transformation reports. Review the generated
pages alongside the warnings and errors reported by the log observers.

Hidden web parts are still transformed by default. The content transformator
warns registered log observers before transforming them without their hidden
state; set `SkipHiddenWebParts = true` to exclude them. Applications must connect
an observer to their user-facing warning channel to display these warnings.

`PageTransformator.Transform` logs and rethrows critical conversion errors even
when observers are registered. A failure after saving can leave a partial draft;
inspect the destination and conversion report before retrying. Enabling file
logging does not turn such a failure into a successful conversion.

Wiki extraction retains preformatted blocks, indentation, line breaks and
inline code rather than flattening code examples into ordinary text.

The package includes the MIT license and CAML attribution.
