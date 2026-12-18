# PnP Page Modernization: data flow and security notes

**PnP Page Modernization runs on a computer or server controlled by the organization, not in a PnP-hosted service.** The `PnP.Core.Modernization` .NET library reads classic pages from SharePoint Online (SPO), converts them in memory and writes modern pages back to SPO.

The main security boundary is between **SharePoint Online and the conversion host**. Page content leaves SharePoint for processing on that host, even when the original and modern pages are in the same site. SharePoint controls access to the stored pages. The organization controls access to the host, its memory, local files and logs. [Transformation telemetry](#transformation-telemetry) and requests for [external content](#external-content-during-conversion) are separate from the transfer of page content.

These notes cover the [page types supported by PnP modernization](modernization-intro.md): SharePoint Online wiki pages, web part pages, blog posts, publishing pages and Enterprise Wiki pages. They exclude on-premises SharePoint and the legacy PnP Framework conversion tool.

## Data flow and trust boundaries

![PnP modernization uses Microsoft Entra ID for sign-in, reads a classic SharePoint page, converts it in memory and saves a modern page. The completion event sends only system metadata, including the tenant ID, to Microsoft-owned Azure Application Insights. Other connections can include Microsoft Graph and external content providers.](../images/modernization-data-flow.svg)

The solid arrows show authentication, API calls and page data. The dashed arrows show separate outbound requests. The source and destination can be the same SharePoint site.

| Stage | Data exchanged | Where access is controlled |
| --- | --- | --- |
| 1. Authentication | Microsoft Entra ID issues access tokens for SharePoint and, when used, Microsoft Graph. Page content is not part of the sign-in request. | The organization's Entra tenant controls application consent and sign-in policies. Each service enforces access to its resources. |
| 2. Source read | The host receives HTML, page fields, web part settings and, as needed, files, layouts, names, group memberships, categories and page permissions. | SharePoint checks the conversion identity's access to the source page and referenced resources, which may be on other sites. |
| 3. In-memory conversion | PnP modernization builds the modern layout and maps links, web parts, users and categories. It can request additional site or taxonomy information from SharePoint or Microsoft Graph. | The host process handles the content. Custom conversion code runs with the same privileges as that process. |
| 4. Destination write | The host sends the new page to Site Pages and may copy files to Site Assets. Metadata, permissions and publication status can change in later requests. | SharePoint enforces destination permissions and library policies. The original page's restrictions do not automatically follow the content. |

### External content during conversion

The host can load linked resources, and SharePoint can import images using the full URL, including query parameters. Stock images, failed imports and unsupported image URLs can remain in the saved page. The host's firewall does not control requests made by SharePoint or by readers on other devices.

### Code execution on the host and in the browser

Custom conversion code runs with the host process's permissions. Scripts that a web part runs when someone views the page execute in the reader's browser, not under the conversion identity.

By default, the built-in mappings do not transfer classic Script Editor or Content Editor scripts into the community SharePoint Framework (SPFx) Script Editor web part. Enabling `UseCommunityScriptEditor` can allow that web part to run migrated JavaScript in a reader's browser. The default setting is not a general-purpose HTML security filter.

## Identity and least privilege

PnP modernization uses the identity provided by the organization through a Microsoft Entra application registration. It does not have its own standing access to the tenant. **The list of pages selected for conversion limits what the job processes, not what the identity can access.**

| Access model | Whose permissions apply? | Scope of access |
| --- | --- | --- |
| Delegated | A signed-in user acts through the registered application. Effective access is limited by both the user's rights and the application's consented permissions. Entra sign-in policies, including Conditional Access and multifactor authentication, apply as configured. | SharePoint scopes such as `AllSites.Read` and `AllSites.Write` cover operations across sites the user can access. They do not restrict the application to the sites in a conversion job. |
| App-only | The application authenticates independently, for example with a certificate. No signed-in user's permissions limit its access. | SharePoint `Sites.Selected` requires both admin consent and [explicit grants to individual sites](https://learn.microsoft.com/sharepoint/dev/sp-add-ins-modernize/understanding-rsc-for-msgraph-and-sharepoint-online). A site grant covers more than the pages selected for conversion. |

For basic content transfer, the identity needs to read source pages and linked files, and read, add and edit pages and files at the destination. With separate sites, a source `read` grant and a destination `write` grant illustrate this division of access. For same-site conversion, the write grant also applies to the site holding the originals. These grants do not cover every operation, particularly copying permissions or changing library structure.

**SharePoint and Microsoft Graph authorize requests separately.** A Graph permission does not grant access to SharePoint REST. Graph supports `Sites.Selected` for applicable site operations, but other calls have their own requirements. For example, the [Graph Get store API](https://learn.microsoft.com/graph/api/termstore-store-get?view=graph-rest-1.0) used for some taxonomy mappings requires delegated `TermStore.Read.All` and does not support app-only access.

### Token and credential handling

The interactive and certificate-based [authentication providers](configuring%20authentication.md) use the Microsoft Authentication Library (MSAL) to obtain and reuse tokens. SharePoint and Microsoft Graph each receive a token intended for that service over HTTPS. With certificate authentication, the host proves its identity to Entra ID with a signed assertion. The private key is not transmitted. The organization's host and sign-in configuration determine who can use the key and whether a token cache persists between runs.

## Destination access and changes to SharePoint

**SharePoint saves the new page before PnP modernization applies page-specific permissions.** The destination library's permissions and draft visibility rules govern initial access. For example, a page restricted to HR at the source could be visible to a broader group at the destination, even if the conversion later copies its permissions successfully.

### How page permissions transfer

By default, PnP modernization attempts to copy unique permissions (`KeepPageSpecificPermissions = true`). The outcome depends on two separate authorization decisions:

- **Source:** PnP modernization checks `ManagePermissions` on both the source pages library and the individual page. A `Sites.Selected` grant of `read` is insufficient. A failed library check produces a warning. A failed item check can prevent copying without a warning.
- **Destination:** After the page and metadata are saved, SharePoint checks whether the identity can stop inheriting library permissions and assign roles. A failure to break inheritance can stop conversion. A role assignment error can be logged without stopping it. Cross-site copies can omit guests absent from the destination user list or custom roles with no matching name.

The new page, its images and documents, and any conversion report can each have a different audience. A successful conversion does not establish that access matches the source.

### Other changes the conversion can make

| Resource | Possible change and scope |
| --- | --- |
| Pages and navigation | Publication is on by default. Posting as news also enables publication. Library versioning, approval policies and the identity's rights affect the final state. An optional same-site name swap renames the original page and can update navigation. |
| Files and libraries | Copying files can create Site Assets. Saving a SharePoint report can create Site Pages and a report folder. These operations require creation rights when the locations do not already exist. |
| Enterprise Wiki | With `EnableEnterpriseWikiCapabilities` enabled, PnP modernization can add category and rating columns and update the `Site Page` content type. These changes affect the library, not just the converted page, and can require library management rights. |

## Data residency, personal information and retention

SharePoint stores the original and modern pages under their respective sites' Microsoft 365 residency and retention policies. The conversion host is an additional processing location. Even within one tenant, the two sites, the host and any log or backup services can be in different regions.

PnP modernization does not anonymize content. Page text, file names, URLs, authors, email addresses, ratings, user mappings and access lists can contain personally identifiable information (PII).

| Location | Data handled | Persistence and access |
| --- | --- | --- |
| Host memory and storage | Page content, file streams and cached user and mapping information | Conversion does not require a local page export. The default cache is in memory and can span pages. Mapping files, exported layouts, operating system paging files, crash dumps and backups can persist. A configured remote cache adds another storage location. |
| Console and local reports | Progress, page URLs, names, settings and errors. SDK debug logs can include request bodies. | Optional console logging writes to the host's output. Local Markdown reports default to the working folder. A scheduler or monitoring agent may forward this information elsewhere. |
| SharePoint reports | Optional summaries and details of converted pages | Reports default to `Site Pages/Transformation-Reports`. Access follows the report's permissions, not those of the pages it describes. Version history, retention policies and holds can preserve previous copies. |
| Audit and monitoring services | Entra sign-ins, Microsoft 365 audit records and network activity | These records are separate from PnP reports and telemetry. Each service has its own access and retention policies. |

### What can appear in logs

PnP modernization can log text and yes/no settings at information level before validating them. Mapping file paths and a supplied `LDAPConnectionString` can therefore appear in logs even though LDAP lookups are unsupported. This behavior does not require debug logging.

**Log entries are shared within a process, not isolated by site.** Local Markdown and SharePoint reports use the same in-memory log. Console summaries use a separate shared log. A new SharePoint connection does not clear either one. If a report fails to save or its entries are not cleared, a later report for another site can include the earlier site's activity.

### Transformation telemetry

Both transformation types default to `SkipTelemetry = false`. On completion the library attempts to send a `PageTransformed` event to a package-configured Azure Application Insights resource, separate from the customer's SPO site. The event includes a tenant GUID, a fixed product identifier (`Product = "PnP.Core.Modernization"`), the engine version (`Version`), source and target SharePoint versions, page type, cross-site and cross-farm flags, and duration when nonzero. Client context includes a session ID, role and operating system. **The tenant identifier makes this data linkable to an organization.**

The completion event does not explicitly include any user data, including page bodies, titles, URLs, user names, site settings or access tokens. Microsoft owns the data.

Set `SkipTelemetry = true` on **every** `PageTransformationInformation` and `PublishingPageTransformationInformation` before calling `Transform`.

## Network and firewall requirements

The conversion host initiates outbound HTTPS connections over TCP port 443. **PnP modernization does not require a public inbound connection.** Interactive sign-in may redirect the browser to a local address on the same computer.

| Destination in the Microsoft 365 commercial cloud | Purpose and dependency |
| --- | --- |
| `login.microsoftonline.com` | Microsoft Entra sign-in and token requests. Federation and multifactor authentication can involve additional identity services. |
| SharePoint hosts such as `contoso.sharepoint.com` | SharePoint REST (`/_api/`), site files and `/_layouts/` resources support page reads and writes. Multiple sites can share a host name, so a firewall rule for that host does not limit access to a particular site. |
| `/_vti_bin/client.svc/ProcessQuery` on SharePoint hosts | The SharePoint Client-Side Object Model (CSOM) uses `POST` requests for operations such as reading Summary Links, Enterprise Wiki ratings, publishing layouts and category labels. Blocking the entire `/_vti_bin/client.svc` path can break conversion **even when telemetry is off**. |
| `graph.microsoft.com` | Site and taxonomy lookups depend on the page and conversion options. The SDK prefers Graph by default (`GraphFirst = true`). Disabling that preference does not prevent all Graph requests. |
| Azure Application Insights, for example `dc.services.visualstudio.com` or regional `*.in.applicationinsights.azure.com` addresses | The default telemetry destination receives completion events. Page conversion does not depend on delivery of these events. |

**Proxy coverage.** Not all requests pass through the SharePoint SDK. The HTML reader (AngleSharp) can load linked resources. For a SharePoint system image with no specified width, a separate HTTP client can request part of the image from `/_layouts/.../images/` without credentials and follow redirects. Neither path uses the custom proxy or TLS handlers configured on `PnPContext`. Host and network policies still apply.

**Cloud boundaries.** PnP modernization recognizes `.sharepoint.com`, `.sharepoint.us`, `.sharepoint-mil.us`, `.sharepoint.cn` and `.sharepoint.de` addresses. The SharePoint suffix alone does not determine where other services process data. In particular, the default commercial Application Insights destination is separate from the tenant's cloud. The [Microsoft 365 endpoint guidance](https://learn.microsoft.com/microsoft-365/enterprise/microsoft-365-endpoints) and [endpoint web service](https://learn.microsoft.com/microsoft-365/enterprise/microsoft-365-ip-web-service) describe current dependencies by cloud.

## Enterprise security FAQ

### Does a third party receive a copy of the page for conversion?

No third-party page processor is involved in the standard conversion. The organization runs the conversion on its own host. A provider of [external content](#external-content-during-conversion) may receive a request for a resource, not the SharePoint page. Custom code and log forwarding can introduce additional recipients.

### Does disabling telemetry restrict all outbound traffic?

No. The opt-out applies to transformation telemetry. It does not disable Microsoft 365 API calls, external resource requests, service auditing or the organization's own monitoring.

### Is a draft visible only to the conversion identity?

No. SharePoint's library settings and item permissions determine who can read drafts. Linked files can be accessible independently of the page. [Copying page permissions](#how-page-permissions-transfer) does not establish equivalent access to every file.

### Can conversion change or overwrite existing content?

Yes. A separately named modern page normally leaves the original in place. An optional same-site name swap (`TargetPageTakesSourcePageName`) moves the original to a prefixed name and the modern page to the original name. Both moves can overwrite existing files. The page-level `Overwrite = false` default does not protect a file already using the prefixed name or prevent replacement of copied assets.

### Does a failed conversion roll back the changes?

No. Page saves, asset copies, metadata updates, role assignments and publication are separate operations. A failure can leave earlier changes in SharePoint. With a logging component (`ILogObserver`) registered, both conversion paths can log a critical error and return an empty string instead of throwing an exception. A returned page URL does not establish that every file, field or permission transferred successfully.

### What determines the security boundary for a specific deployment?

The application registration and site grants determine the identity's reach. The host location, custom code, caches and logging destinations determine where data can be processed or retained. SharePoint's effective permissions determine who can read the result. These deployment details cannot be inferred from the PnP package alone.
