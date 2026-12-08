# Build scripts and tools

## Modernization package publication

The scheduled Core publisher runs `publish-nightly.ps1`, which publishes the
packages in `build/package/PnP.Core-packages.zip`. It does not build projects.
Adding `PnP.Core.Modernization` to the explicit push lists alone is therefore
not enough: the [PowerShell build/sign/package workflow](https://github.com/pnp/powershell/actions/workflows/pnpcorebuild.yml)
must include it in `build/Build-Nightly-PnP-Core.ps1` and install the SDKs required
by the Core target frameworks.

Before the first modernization publication, release maintainers must:

- Merge the Core changes and the corresponding PowerShell producer changes, then select the approved Core source branch.
- Confirm that the existing `gh_releases` environment, signing identity, and certificate are authorized for `PnP.Core.Modernization`, and that Core's NuGet publishing credential permits the new package ID. Do not copy credentials into scripts or share their values.
- Validate the release build and regression results, the package identity and matching Core dependencies, and consumption from a separate application. Local strong-name signing is not evidence of Authenticode signing.
- Verify that the producer signs `PnP.Core.Modernization.dll` for `netstandard2.0`, `net10.0`, and `net11.0`, and that its validated ZIP contains both `PnP.Core.Modernization.<version>.nupkg` and `.snupkg` alongside the other Core packages at the same version.
- Approve the release before the ZIP is committed to Core's `dev` branch: that handoff makes the artifacts eligible for automatic NuGet publication. Use `version.debug` for a nightly or `version.release` for an approved stable release.

Do not substitute unsigned local packages for the producer's signed artifacts.
The local build and package-consumption checks do not publish anything or prove
that the signing and NuGet permissions are available.

## Instructions to release a new minor version

Releasing a new minor PnP Core version takes these steps:

- checkout `dev` branch (be sure you have all the changes pulled)
- Update the nightly version number in the `version.debug` file to match the minor version of the new minor release (e.g. `1.0.{incremental}-nightly` will become `1.1.{incremental}-nightly`)
- Reset the nightly release version counter by setting it to 0 in the `version.debug.increment` file
- Update the `Version` tag in PnP.Core.csproj, PnP.Core.Auth.csproj, PnP.Core.Admin.csproj, PnP.Core.Provisioning.csproj, PnP.Core.Modernization.csproj to match the new version
- git commit and push
- In PnP PowerShell repo, run the [PnP Core build](https://github.com/pnp/powershell/actions/workflows/pnpcorebuild.yml) with `version.release` input Version file. This will build, sign and package the project and commit it to the PnP Core repository as a zip file.
- In PnP Core repo, run the [Nightly nuget release](https://github.com/pnp/pnpcore/actions/workflows/nightlynuget_dev.yml) GitHub workflow which will unzip the NuGet packages and publish it to NuGet.org
- git pull the latest changes
- Update Readme.md if needed
- Update the changelog to reflect the released version and add the version number to the latest unreleased section
- git commit and push the changes to `dev` branch with commit message like 'Version 1.16.0'
- Perform a new release using GiHub UI, create a new tag (like 1.16.0) for the created version and copy over the changelog
- Ensure everything is checked into dev and merged into master to perform a snapshot release of the new minor version

---

// TODO guide to release new major version is outdated and should be revised when performing new major release

## Instructions to release a new major version

Releasing a new major PnP Core version takes these steps:

- Update the major version number in the `version.release` file by 1 (e.g. `1.{minorrelease}.0` will become `2.{minorrelease}.0`)
- Reset the minor release version counter by setting it to -1 in the `version.release.increment` file
- Update the `Version` tag in PnP.Core.csproj, PnP.Core.Auth.csproj, PnP.Core.Admin.csproj, PnP.Core.Provisioning.csproj, PnP.Core.Modernization.csproj to match the new version
- Update the nightly version number in the `version.debug` file to match the major and minor versions of the new release (e.g. `1.3.{incremental}-nightly` will become `2.0.{incremental}-nightly`)
- Reset the nightly release version counter by setting it to 0 in the `version.debug.increment` file
- Run the `release-official.ps1` script and follow the steps
- Update readme.md if needed
- Update the changelog to reflect the released version
- Create a tag for the created version
- Ensure everything is checked into dev and merged into master