# Common SharePoint Online tests

These integration tests transform publishing, web part, and wiki fixtures in
SharePoint Online. Configure `SPOPublishingSite`, `SPOTeamSite`, and
`SPOTargetSiteUrl` in `App.config`, along with the certificate authentication
settings described in the test project's README.

Publishing fixtures use the `Common` filename prefix; web part and wiki fixtures
use `Common-WebPartPage` and `Common-WikiPage`. Target filenames include a `-SPO`
suffix, for example `WelcomePage-1-SPO.aspx`. Existing targets are overwritten.
See the provisioning folder for source content and assets.