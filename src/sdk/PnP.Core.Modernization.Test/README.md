# Modernization tests

Use the .NET 11 SDK to run the tests from the repository root:

```powershell
dotnet test src\sdk\PnP.Core.Modernization.Test\PnP.Core.Modernization.Test.csproj
```

| Category | Execution |
| --- | --- |
| `Offline` | Transformation tests, Core-interface mocks, and HTTP fixtures; selected by default and in CI. |
| `Integration` | SharePoint Online scenarios using `TestCommon`/`App.config` for fixture URLs and certificate authentication. |
| `Manual` | Fixture-dependent transformations, layout analysis, and file-output exercises requiring manual setup or inspection. |
| `Live` | Opt-in page transformation and SharePoint reporting smoke tests. |

`offline.runsettings` selects only `Offline` tests when no filter is supplied.
Use `--filter TestCategory=Integration`, `Manual`, or `Live` to select another
category after configuring its fixtures. Some integration tests require manual
inspection and report `Assert.Inconclusive`.

## Manual scenarios

The fixture-driven bullet, detection, header, rich-text, table, web-part, and
publishing scenarios use `[Ignore]` with their setup requirements. To run one,
configure the test sites and certificate authentication, prepare the named
fixtures, temporarily remove that method's `[Ignore]`, and select it with a
test-name filter. These scenarios can overwrite and publish pages; use test
sites and inspect the resulting content and reports.

Publishing mappings are loaded from `Transform\Publishing` and `Transform\Mapping`
under the test output directory, where the project copies the fixture files.
Reports and generated layout mappings go to `TestContext.ResultsDirectory`.
The historical `PageTransformationDemoTest` additionally requires a locally
supplied `Transform\Publishing\contosomapping.xml` matching its `D88_specs`
fixtures; add it before building the test project.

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

### Live warning regressions

`WarningLiveTests` additionally requires `PNP_MODERNIZATION_LIVE_WARNINGS=1`.
It creates GUID-named lists/libraries in `PNP_MODERNIZATION_WIKI_SOURCE` and
`PNP_MODERNIZATION_PUBLISHING_SOURCE`, then deletes them and verifies cleanup
in `finally`. Existing libraries, pages, and versioning settings are unchanged.

```powershell
dotnet test src\sdk\PnP.Core.Modernization.Test\PnP.Core.Modernization.Test.csproj --filter FullyQualifiedName~WarningLiveTests
```
