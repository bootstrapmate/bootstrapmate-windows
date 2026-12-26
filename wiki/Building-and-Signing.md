# Building and Signing

This page covers building BootstrapMate for Windows from source: what you need installed, every
`build.ps1` parameter, where the output lands, how the MSI is versioned and upgraded, and how
code signing works. Read it before you cut a build you intend to deploy: the GitHub release
workflow produces artifacts, but not signed ones.

## Prerequisites

* .NET SDK 10.0.x. Both GitHub workflows use `dotnet-version: '10.0.x'`.
* A Windows host. The CLI and the app build for `win-x64` and `win-arm64`; both workflows run on
  `windows-latest`.
* Windows SDK, for `signtool.exe` and `makepri.exe`. Needed to sign, and to generate the app's
  `resources.pri`.
* PowerShell 7 (`pwsh`), which the WiX project calls to generate the app's file list, and to run
  `build.ps1`.
* Nothing else needs pre-installing. NuGet restores from nuget.org only (`nuget.config` clears all
  other sources), the WiX toolset comes in as the `WixToolset.Sdk/6.0.2` MSBuild SDK, and
  `build.ps1` downloads `IntuneWinAppUtil.exe` if it cannot find one.

| Project | `TargetFramework` | Output |
|---|---|---|
| `BootstrapMate.csproj` | `net10.0-windows` | `managedbootstrapinstall.exe`, self-contained single file |
| `src/BootstrapMate.Core/BootstrapMate.Core.csproj` | `net10.0-windows` | Shared library |
| `src/BootstrapMate.App/BootstrapMate.App.csproj` | `net10.0-windows10.0.19041.0` | `Managed Bootstrap Install.exe`, self-contained WinUI 3 |
| `tests/BootstrapMate.Core.Tests` | | xUnit tests for the core library |

## `build.ps1` parameters

`build.ps1` is the full pipeline: version stamp, publish per architecture, sign, build the MSI,
sign that, and wrap each MSI in a `.intunewin`. Run with no parameters for the default build:

```powershell
.\build.ps1
```

| Parameter | Type | Default | What it does |
|---|---|---|---|
| `-Thumbprint <string>` | string | none | Signs with exactly this certificate, looked up in `CurrentUser\My` then `LocalMachine\My` |
| `-Architecture x64\|arm64\|both` | string | `both` | Which architectures to publish, and so which MSIs and `.intunewin` files are made |
| `-Clean` | switch | off | Wipes the publish, MSI and `.intunewin` output first |
| `-Test` | switch | off | Runs each produced CLI with `--version` and `--help` as a smoke test |
| `-AllowUnsigned` | switch | off | Skips signing entirely. Development only |
| `-SkipMSI` | switch | off | Builds the executables and stops: no MSI, no `.intunewin` |
| `-ListCerts` | switch | off | Prints the candidate signing certificates and exits without building |
| `-FindCertSubject <string>` | string | none | Prints certificates whose subject contains this string and exits without building |

### Order of operations

1. Load `.env` into the process environment (see [Code signing](#code-signing)).
2. Prune old build artifacts, keeping the newest per architecture.
3. Handle `-ListCerts` / `-FindCertSubject` and exit if either was given.
4. Regenerate the app's `.ico` from its PNG source.
5. Compute the version stamp (see [Versioning](#versioning)).
6. Check that `dotnet` is on `PATH`, and that the WiX project exists unless `-SkipMSI`.
7. Select a signing certificate.
8. Publish and sign the CLI, per architecture.
9. Publish the app and generate its `resources.pri`, per architecture.
10. Build and sign the MSI, per architecture.
11. Wrap each MSI as a `.intunewin`.

It exits `0` when everything succeeded and `1` otherwise.

## Output layout

All output is under `publish\` in the repository root.

| Path | Contents |
|---|---|
| `publish\executables\<arch>\managedbootstrapinstall.exe` | The CLI |
| `publish\app\<arch>\Managed Bootstrap Install.exe` | The app, with its WinUI 3 payload alongside |
| `publish\msi\BootstrapMate-<arch>-<version>.msi` | The installer, copied from `installer\bin\<arch>\Release\` |
| `publish\intunewin\BootstrapMate-<arch>-<version>.intunewin` | The Intune Win32 package |

`<arch>` is `x64` or `arm64`; `<version>` is the `YYYY.MM.DD.HHMM` stamp.

The CLI publish command is:

```powershell
dotnet publish BootstrapMate.csproj --configuration Release --runtime win-x64 --output publish\executables\x64 --self-contained true --verbosity minimal
```

## Building the MSI

`build.ps1` builds the WiX project once per architecture, passing the build stamp and the
absolute paths of the published CLI and app. `BinDir` and `AppDir` default to
`publish\executables\<arch>` and `publish\app\<arch>`, so after a publish the MSI builds with:

```powershell
dotnet build installer\BootstrapMate.Installer.wixproj --configuration Release -p:Platform=x64 -p:FullVersion=2026.10.05.1229
```

The `.wixproj` fails with a readable message if `managedbootstrapinstall.exe` is missing from
`BinDir` or `Managed Bootstrap Install.exe` is missing from `AppDir`, so build the executables
first. It suppresses `ICE03`, because two WinUI 3 MUI locales have LCIDs outside the ICE table
and `Microsoft.ui.xaml.dll` overflows the 255-character `File.Language` column.

The app's files are generated into a `GuiAppFiles` ComponentGroup by
`installer/Generate-GuiAppFiles.ps1`, with Component and File ids derived from a hash of each
relative path, so an unchanged file keeps its identity across builds.

### UpgradeCode, ProductCode and upgrades

`Product.wxs` declares a fixed `UpgradeCode`, `{87654321-4321-8765-CBA9-BA0987654321}`, which
makes every build recognisable as the same product. There is no `ProductCode` in the source; WiX
generates a new one per build, the normal arrangement for a `MajorUpgrade` package.

| `MajorUpgrade` attribute | Value | Consequence |
|---|---|---|
| `AllowSameVersionUpgrades` | `no` | Two MSIs with the same ProductVersion do not upgrade each other |
| `AllowDowngrades` | `no` | An older MSI over a newer one fails with `A newer version of [ProductName] is already installed.` |
| `MigrateFeatures` | `yes` | The previous feature selection carries forward |
| `Schedule` | `afterInstallInitialize` | The old version is removed before the new files are laid down |

The MSI's product name is **Managed Bootstrap Install**, its manufacturer `Windows Admins Open
Source`. It removes files left by earlier builds on install: `installapplications.exe`, the
app's earlier `BootstrapMate.exe` and its companion files, and the earlier `BootstrapMate` Start
Menu folder.

## Versioning

Everything carries the build stamp `YYYY.MM.DD.HHMM`: file and assembly versions, `--version`,
`HKLM\SOFTWARE\BootstrapMate\Version`, logs, `last-run.json`, artifact names and release tags.

The CLI stamps itself at compile time: `BootstrapMate.csproj` computes
`DateTime.Now.ToString("yyyy.MM.dd.HHmm")` and uses it for `AssemblyVersion`, `FileVersion` and an
`AssemblyMetadataAttribute("BuildTimestamp", …)` that the tool reads back at runtime, falling back
to `dev.build`. `build.ps1` and the workflows compute the stamp for the MSI and artifact names
separately, so the CLI's own version can differ from the MSI's by a minute or two.

### The MSI ProductVersion

Windows Installer version fields are numeric (255.255.65535) and upgrades compare only the first
three, so the MSI ProductVersion is `YY.M.DDHH.MM`, derived in the `.wixproj` from
`-p:FullVersion`:

```
2026.10.04.1951 → 26.10.419.51
```

Upgrades therefore compare to the hour. Two builds made in the same hour compare equal and do
not upgrade each other, so publish at most one deployable build per hour per architecture. The
MSI writes the full stamp, not the ProductVersion, to `HKLM\SOFTWARE\BootstrapMate` → `Version`
and `LastRunVersion`.

## Code signing

Signing runs automatically; the only way to turn it off is `-AllowUnsigned`.

### Certificate discovery

`build.ps1` looks for a certificate in this order and stops at the first hit. A thumbprint given by
`-Thumbprint` or `CERT_THUMBPRINT` that is in neither store fails the build.

1. `-Thumbprint`, or the `CERT_THUMBPRINT` environment variable, in `CurrentUser\My` then
   `LocalMachine\My`.
2. A certificate whose subject contains `BOOTSTRAPMATE_CERT_CN`, preferring one with the Code Signing
   EKU.
3. A certificate whose subject contains `BOOTSTRAPMATE_CERT_SUBJECT`.
4. A `LocalMachine` certificate with the Code Signing EKU whose subject does not contain `Test`.
5. A certificate with no EKU whose subject contains one of a small set of keywords.
6. Any certificate with the Code Signing EKU whose subject does not contain `Test`.
7. As a last resort, any certificate with the Code Signing EKU, test certificates included.

`BOOTSTRAPMATE_CERT_CN` and `BOOTSTRAPMATE_CERT_SUBJECT` fall back to `ENTERPRISE_CERT_CN` /
`CIMIAN_CERT_CN` and `ENTERPRISE_CERT_SUBJECT` / `CIMIAN_CERT_SUBJECT`. They come from a `.env`
file in the repository root, which `build.ps1` loads first; `.env.example` shows the shape. Its
`BOOTSTRAP_MANIFEST_URL` line is not read by the build. `.env` is build-time only and is not part
of any artifact.

Use `-ListCerts` to see what discovery can see, and `-FindCertSubject` to check a subject string,
before you commit to a build.

**If no certificate is found, the build does not fail.** It logs `No code signing certificate
found — building unsigned` and continues. Check the log, not the exit code, when you care whether
the output is signed.

### How artifacts are signed

`build.ps1` resolves `signtool.exe` from `PATH`, then from `Windows Kits\10\bin` under both
Program Files roots and the `KitsRoot10` registry value, newest SDK first. The command has this
shape, with `/sm` added when the certificate is in `LocalMachine`:

```
signtool sign /s My /sha1 <thumbprint> /fd SHA256 /td SHA256 /tr <timestamp-url> /v <file>
```

Signing is attempted up to four times, cycling through four RFC 3161 timestamp authorities:

* `http://timestamp.digicert.com`
* `http://timestamp.sectigo.com`
* `http://timestamp.entrust.net/TSS/RFC3161sha2TS`
* `http://timestamp.comodoca.com/authenticode`

After signing, `build.ps1` waits up to 60 seconds for the file to become accessible again,
because endpoint protection commonly holds a freshly signed file open. Both executables and the
MSIs are signed; the `.intunewin` is built from the signed MSI.

### Unsigned development build

```powershell
.\build.ps1 -AllowUnsigned -Architecture x64 -SkipMSI
```

That gives `publish\executables\x64\managedbootstrapinstall.exe` with no MSI and no signing
attempt. Drop `-SkipMSI` for an unsigned MSI to test the install sequence, and add `-Test` to
smoke-test the result.

## The workflows

`.github/workflows/ci.yml` runs on pushes and pull requests to `main`, for `x64` and `arm64`. It
parses the ADMX and ADML as XML, runs the unit tests (on `x64`), publishes the CLI and the app,
and builds the MSI. It uploads nothing.

`.github/workflows/release.yml` runs on a pushed `v*` tag. For each architecture it publishes
both projects, generates `resources.pri`, builds the MSI with `FullVersion` taken from the tag,
and stages:

* `BootstrapMate-<arch>-<version>.msi`
* `BootstrapMate-<arch>-<version>.zip`, holding the CLI and the whole app publish tree

A second job creates the GitHub Release with generated notes.

**Those artifacts are unsigned.** The workflow has no certificate and calls no `signtool`, and the
release notes say so. Build locally with `build.ps1`, or sign the release MSI yourself, before you
distribute it.

## See also

* [Deployment](Deployment)
* [Release Notes](Release-Notes)
* [Contributing](Contributing)
* [Security and Package Verification](Security-and-Package-Verification)
