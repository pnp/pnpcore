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

HTML Summary Links retain descriptions and transfer supported cross-site linked
assets before writing their destination URLs. In-place links are retained.
Media iframe embeds without positive numeric dimensions use the browser defaults
of 300 by 150 pixels; destination HTML Field Security and browser framing policies
still apply. Cross-site picture library slideshows require a destination library
with the same title. If it cannot be resolved, conversion warns and skips the
slideshow; it does not migrate the library or its pictures.

The package includes the MIT license and CAML attribution.
