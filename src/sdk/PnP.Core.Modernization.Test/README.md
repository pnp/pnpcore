# Modernization tests

Use the .NET 11 SDK to run the tests from the repository root:

```powershell
dotnet test src\sdk\PnP.Core.Modernization.Test\PnP.Core.Modernization.Test.csproj
```

| Category | Execution |
| --- | --- |
| `Offline` | Transformation tests, Core-interface mocks, and HTTP fixtures; selected by default and in CI. |
| `Integration` | SharePoint Online scenarios using `TestCommon`/`App.config` for fixture URLs and certificate authentication. |
| `Manual` | HTML file-output exercise requiring a local file path. |
| `Live` | Opt-in page transformation and SharePoint reporting smoke tests. |

`offline.runsettings` selects only `Offline` tests when no filter is supplied.
Use `--filter TestCategory=Integration`, `Manual`, or `Live` to select another
category after configuring its fixtures. Some integration tests require manual
inspection and report `Assert.Inconclusive`.

## Live tests

`MigrationLiveTests` uses certificate authentication with a certificate in
`CurrentUser\My` and tests the local library directly.

Use existing test pages without images or asset-transfer requirements. The wiki
scenario creates a draft in a separate destination web; the publishing scenario
creates a draft in the source web. Both require an existing Site Pages library,
check the page content and draft state, verify the source is unchanged, and
delete their generated page in `finally`.

`CoreReportCreatesModernPageAndCleansUpOwnedFolder` creates a report in a
GUID-named folder in the wiki destination's Site Pages library. It checks the
report page and removes its generated folder.

Configure these environment variables locally:

- `PNP_MODERNIZATION_LIVE=1`
- `PNP_MODERNIZATION_CLIENT_ID`
- `PNP_MODERNIZATION_TENANT_ID`
- `PNP_MODERNIZATION_CERTIFICATE_THUMBPRINT`
- `PNP_MODERNIZATION_WIKI_SOURCE`: source web URL
- `PNP_MODERNIZATION_WIKI_PAGE`: existing source page's server-relative URL
- `PNP_MODERNIZATION_WIKI_TARGET`: separate destination web URL
- `PNP_MODERNIZATION_PUBLISHING_SOURCE`: publishing source web URL
- `PNP_MODERNIZATION_PUBLISHING_PAGE`: existing publishing page's server-relative URL

```powershell
dotnet test src\sdk\PnP.Core.Modernization.Test\PnP.Core.Modernization.Test.csproj --filter TestCategory=Live
```

Missing configuration is reported as inconclusive. Use a test-name filter when
configuring only one scenario. Keep tenant configuration and credentials out of
commits.
