# BootstrapMate for Windows

A bootstrapping tool for Windows device provisioning that downloads and installs packages during Windows Out of Box Experience (OOBE) Enrollment Status Page (ESP) or after user login.

## Features

- **Dual Phase Support**: `setupassistant` items, then `userland` items, in the same run
- **Package Types**: MSI, EXE, PowerShell scripts, Chocolatey packages (.nupkg), sbin-installer packages (.pkg)
- **Primary Package Manager**: sbin-installer (lightweight, fast, no cache management) with Chocolatey fallback
- **Registry Status Tracking**: Provides completion status for Intune detection scripts
- **Architecture Support**: x64 and ARM64 with conditional installation
- **Admin Escalation**: An interactive run without administrator rights offers to relaunch elevated

## Before upgrading

Releases up to v2026.10.28.1730 came with a built-in manifest address, and their MSI wrote it to
`HKLM\SOFTWARE\BootstrapMate\Settings\ManifestUrl`. There is no built-in address now, and the
upgrade removes that value, including one written there by hand.

**Set `ManifestUrl` by policy (`HKLM\SOFTWARE\Policies\BootstrapMate`) before you upgrade.** A
device without one stops bootstrapping: every run, the daily scheduled task included, installs
nothing, logs `No manifest URL configured` and exits `1`. The
[baseline configuration](examples/baseline) is a starting point.

## Configuration

Before building, set up your environment variables:

1. **Copy the example environment file**:
   ```powershell
   Copy-Item .env.example .env
   ```

2. **Edit `.env` with your organization's settings**:
   ```bash
   # Your code signing certificate Common Name
   BOOTSTRAPMATE_CERT_CN=Your Organization Code Signing Certificate
   
   # Optional: Specific certificate thumbprint
   # CERT_THUMBPRINT=1234567890ABCDEF1234567890ABCDEF12345678
   ```

3. **Install your code signing certificate** in the Current User or Local Machine certificate store

The build does not read a manifest URL. Set it on the device with `--url`, policy or machine settings.

## Where settings are read

There is no default manifest. Until `ManifestUrl` is set by policy or machine settings, or `--url`
is passed, a run installs nothing, says so and exits `1` without contacting any address. The
[baseline configuration](examples/baseline) has a manifest and a policy template to start from.

Settings come from policy (`HKLM\SOFTWARE\Policies\BootstrapMate`, written by Intune or Group
Policy) and then machine settings (`HKLM\SOFTWARE\BootstrapMate\Settings`). Both are read from
the 64-bit registry view only. A copy of the settings key in `WOW6432Node` is stale. The MSI
removes it, and the CLI removes it once and logs which values it removed. The policy key is
shared between the two views and is never removed.

`AuthorizationHeader` and `ReportingHeader` carry credentials, so they live in
`HKLM\SOFTWARE\BootstrapMate\Secrets`. Only SYSTEM and Administrators can read that key.
Deliver a header through policy as usual. The next elevated run moves it into that key and
blanks the copy in policy, which every user can read. The policy value is emptied, not deleted,
so the setting still shows as managed. The GUI shows a saved header masked and saves a new one
when you click Save on the Prefs tab. BootstrapMate never writes a header to its logs, `session.json` or
`last-run.json`, and it redacts `--headers` from every logged command line.

## Reporting

When a run completes, BootstrapMate can POST a vendor-neutral JSON run summary to an optional endpoint, turning "did this PC provision cleanly?" into a fleet-dashboard query. The payload is plain JSON and not tied to any specific backend — any service accepting a JSON POST (a custom collector, ReportMate, MunkiReport, etc.) can consume it. Both the Windows and macOS clients emit the same schema.

Configure via Intune CSP / Group Policy (the bundled ADMX), the machine registry (`HKLM\SOFTWARE\BootstrapMate\Settings`), or both keys below:

| Key | Type | Effect |
|---|---|---|
| `ReportingUrl` | string | Endpoint to POST the run summary to. When unset, no report is sent. |
| `ReportingHeader` | string | Optional `Authorization` header value sent with the POST. |

The POST is best-effort: it is bounded by a short timeout and never fails the run (a slow or unreachable endpoint can delay completion by up to that timeout). Payload fields include `tool`, `platform`, `version`, `runId`, `success`, `startTime`/`endTime`, `durationSeconds`, `architecture`, `hostname`, `serialNumber`, `manifestUrl`, and per-phase outcomes.
## Security: package signature verification

Before any MSI or EXE installer is executed elevated, BootstrapMate verifies its Authenticode signature with `WinVerifyTrust`. A successful download only proves where the bytes came from — not who produced them. The signature gate ensures an installer carries a signature that chains to a trusted root (and, when configured, matches an expected publisher) before it runs as an elevated process.

Behaviour is controlled via Intune CSP / Group Policy (the bundled ADMX), the machine registry, or per-item manifest fields.

Policy / registry keys (`HKLM\SOFTWARE\Policies\BootstrapMate` for policy; `HKLM\SOFTWARE\BootstrapMate\Settings` for machine settings):

| Key | Type | Default | Effect |
|---|---|---|---|
| `VerifyPackageSignatures` | DWORD | `1` | Verify every MSI/EXE installer before running it. |
| `ExpectedPublisher` | string | _unset_ | Require installers to be signed by a certificate whose common name/subject contains this value. When unset, any Windows-trusted signature is accepted. |
| `AllowUnsigned` | DWORD | `0` | Permit unsigned/untrusted installers (logged as a warning). A publisher *mismatch* is never bypassed, even with this set. |

Per-item manifest overrides (fall back to the global config): `expectedPublisher`, `allowUnsigned`.

Only `msi` and `exe` items are Authenticode-gated; `nupkg`/`pkg`/`ps1` items continue to rely on their existing handling.

## Quick Start

```powershell
# Build signed executables + MSI + .intunewin (production)
.\build.ps1

# Development build (unsigned - for testing only)
.\build.ps1 -AllowUnsigned

# Build specific architecture
.\build.ps1 -Architecture x64

# Build without MSI/IntuneWin packages
.\build.ps1 -SkipMSI

# Run with a manifest URL
.\publish\executables\x64\managedbootstrapinstall.exe --url "https://example.com/bootstrap/management.json"

# Check status (useful for troubleshooting)
.\publish\executables\x64\managedbootstrapinstall.exe --status

# Clear status (for testing)
.\publish\executables\x64\managedbootstrapinstall.exe --clear-status
```

## Exit Codes

The CLI's exit code is the only thing an Intune app, a scheduled task or a wrapper
script sees, so each outcome has its own value:

| Code | Meaning |
| --- | --- |
| 0 | Success |
| 1 | Usage error (unrecognised argument, missing value), or the manifest could not be fetched or processed |
| 2 | The run completed but one or more packages failed |
| 3 | Administrator privileges are required and were not obtained (nothing was attempted) |

Code 3 is deliberately distinct from 1: an unelevated `--silent` run installed
nothing and is a configuration mistake, not a failed installation.

## Preflight exit codes

An optional top-level `preflight` array in the manifest runs before every other
stage. Its items use the same schema as `setupassistant` (`name`, `file`, `url`,
`arguments`, `type`) and must be PowerShell scripts (`ps1`). They run in manifest
order, ahead of the type-based reordering the later stages use. The preflight
script's exit code decides the rest of the run:

| Exit code | Mode | What runs |
|---|---|---|
| `0` | Skip | Nothing. The run ends successfully. |
| `2` | Baseline | `setupassistant` items, with no dialog, no `userland` stage and no reboot. |
| any other positive | Provision | The full bootstrap: `setupassistant`, then `userland`. |
| negative, or the script cannot be downloaded or started | Failed | Nothing further. The run exits `1`. |

With several preflight scripts, the first to return Skip, Baseline or Failed
decides; Provision moves on to the next one. A manifest without `preflight` runs
the full bootstrap, as before.

These are the preflight *script's* exit codes. They are separate from the CLI's own
exit codes above: a baseline run that installs cleanly exits `0`.

Baseline mode is for a machine that is already provisioned and in use. The daily
Self-Heal task is how it reaches those machines: it brings the tooling in the
manifest back to the published versions without provisioning the machine again.
An MSI is skipped when its product (by ProductCode, or by UpgradeCode after a major
upgrade) is installed at the package's ProductVersion or newer. BootstrapMate also
keeps a ledger of the package files it has installed, by SHA-256 hash, in
`C:\ProgramData\ManagedBootstrap\installed.json`, and a baseline run skips any file
already in it. That covers scripts and EXEs, which register no product. A baseline
run on a current machine installs nothing. An item leaves itself out of baseline
runs with `"baseline": false`.

Every process BootstrapMate starts runs with `BOOTSTRAPMATE_BASELINE_EXIT_CODE=2`
in its environment. A preflight that may be run by an older build checks for it
before asking for baseline, because a build without baseline mode treats exit `2`
as Provision.

The dialog opens, and system sounds are muted, only after the preflight has
chosen Provision, so Skip and Baseline runs show nothing to the person at the
machine. Unlike macOS there is no one-shot launcher to remove on Skip: the Windows
launcher is the daily Self-Heal scheduled task, and it stays.

```json
{
  "preflight": [
    {
      "name": "Preflight",
      "file": "preflight.ps1",
      "type": "ps1",
      "url": "https://example.com/bootstrap/preflight.ps1",
      "arguments": []
    }
  ],
  "setupassistant": [],
  "userland": []
}
```

## Last run

Each session's `session.json` starts with `run_type` set to `provisioning`. Once
the preflight has decided, it is rewritten with `skip`, `baseline` or
`provisioning`. A failed preflight stays `provisioning`.

`C:\ProgramData\ManagedBootstrap\last-run.json` holds the outcome of the most recent
run. It is written atomically when the run starts, with status `running`, and
again when the session closes. At the start, `end_time` and `duration_seconds` are
`null` and `items` is empty. Its status values match `session.json`: `running`,
`completed`, `partial_failure` (some items failed), `failed` (the preflight
failed or the manifest would not load), and `interrupted`: a run that died without
recording its end (a reboot, a killed process). The next run finds the record still
at `running`, relabels that run's `session.json`, and logs a warning before it
writes its own record. The time in the `--last-run` line is UTC
to the minute.

```json
{
  "session_id": "2026-10-04-030001",
  "run_type": "baseline",
  "status": "partial_failure",
  "tool_version": "2026.10.04.1200",
  "start_time": "2026-10-04T03:00:01.120-07:00",
  "end_time": "2026-10-04T03:04:12.480-07:00",
  "duration_seconds": 251,
  "errors": 1,
  "warnings": 0,
  "items": [
    { "name": "Example Agent", "stage": "setupassistant", "result": "skipped" },
    { "name": "Example Tools", "stage": "setupassistant", "result": "failed", "error": "Download stalled: no data for 60 seconds" }
  ]
}
```

`result` is `installed`, `skipped` or `failed`. `error` is set only on failures and
is cut to its first line, 200 characters at most.

`managedbootstrapinstall.exe --last-run` prints that record as a single line of at
most 1000 characters, made for an Intune remediation script's output column:

```
2026-10-04T10:04Z baseline partial_failure v2026.10.04.1200 installed=0 skipped=1 failed=1: Example Tools: Download stalled: no data for 60 seconds
```

When no run has been recorded it prints `no run recorded`. It always exits 0, needs
no elevation and creates no session.

`--status` works the same way. It only reads `HKLM\SOFTWARE\BootstrapMate` and
`status.json`, so it runs for any user, opens no session and never prompts. An
install run started without elevation and without an interactive console (a script,
a remote shell, redirected input) exits `3` instead of waiting at the elevation
prompt.

## Baseline throttle

Every baseline run downloads from the package host, so baselines are rate-limited.
The check runs only after the preflight has chosen baseline, so provisioning is never
limited. It reads `C:\ProgramData\ManagedBootstrap\baseline.json`, which holds the
last baseline's `end_time`, `status`, `consecutive_failures`, the version that last
completed one (`tool_version`) and the version that last tried (`attempt_version`). `last-run.json`
cannot hold the clock, because every run rewrites it.

| Last baseline | Next baseline |
|---|---|
| Completed by another BootstrapMate version, and this version has not tried one | Runs |
| Interrupted (the run never recorded its end) | Runs at the next trigger |
| Completed less than `BaselineMinIntervalHours` ago (default 144) | Skips |
| Failed or partially failed for the first time | One retry after 24 hours, never sooner |
| Failed again after that retry | Waits the full interval |
| None: a provisioning run clears the record | Runs |
| Any, with `C:\ProgramData\ManagedBootstrap\.bootstrap_force` present | Runs; the preflight consumes the file |

A throttled run fetches the manifest and runs the preflight, then downloads nothing.
It logs why, ends as `skip`, records SetupAssistant and Userland as `Skipped` in
`status.json`, and leaves `baseline.json` alone. `--force` does not bypass the
throttle, and BootstrapMate never relaunches itself: a retry comes only from the next
normal trigger (the Intune install or the daily Self-Heal task). `BaselineMinIntervalHours` comes from policy or the settings registry
(0-8760; 0 disables the limit for completed runs).

A baseline run also skips an item without downloading it when the manifest says
enough: its `hash` is already in the install ledger, or an `msi` item's `productCode`
or `upgradeCode` is installed at its `version` (the MSI ProductVersion) or newer.
Without those fields, the file is downloaded and checked afterwards.

## Versions

Everything carries the build stamp `YYYY.MM.DD.HHMM`: file and assembly versions,
`--version`, `HKLM\SOFTWARE\BootstrapMate\Version` (the Intune detection value),
logs, `last-run.json` and release tags.

The MSI ProductVersion is the only exception. Windows Installer fields are numeric
(255.255.65535), and upgrades compare only the first three fields, so the MSI uses
`YY.M.DDHH.MM`: `2026.10.04.1951` is `26.10.419.51`. Upgrades compare to the hour.
Two builds made in the same hour compare equal and do not upgrade each other, so
publish at most one build per hour. Pass `-p:FullVersion=YYYY.MM.DD.HHMM` to the
installer project; it derives the ProductVersion.

## Downloads

Package downloads stream to disk with no overall HTTP timeout. An attempt fails when
no data arrives for `NetworkTimeout` seconds (default 120, range 10-600), or when it
runs longer than 30 minutes. A stalled transfer, a network error, a 408 or a 5xx response
is retried up to three attempts in all, with 10- and 20-second waits between them. Any
other 4xx response is not retried. The manifest request uses the same `NetworkTimeout`.

### Payload integrity

When a manifest item carries `hash`, a SHA-256 hex digest (optionally prefixed with
`sha256:`), the downloaded file must match it before it runs. A mismatch, or a `hash`
that is not a SHA-256 digest, fails the item. This applies to every item type,
preflight scripts included. Items without `hash` are not pinned; the log records
the file's SHA-256 so it can be copied into the manifest.

Chocolatey keeps its own checksum verification on. A `nupkg` item that genuinely
needs it off sets `"ignoreChecksums": true`, and the run logs a warning when it does.

### Which installer runs an MSI

A Cimian-built MSI goes to sbin-installer, which runs the package's embedded scripts,
with two exceptions that go to `msiexec /i … /qn /norestart`: an item that has
`arguments` (those are msiexec arguments, and sbin-installer's command line takes
none), and the sbin-installer package itself, under whatever name it is published.
Third-party MSIs always use msiexec.

## Settings that were removed

`FollowRedirects` and `Reboot` were read from policy, the registry and the GUI, but
nothing ever acted on them. They are removed from the configuration, the ADMX and
the GUI. Redirects are always followed, and BootstrapMate never restarts the machine.
A value still set for either is logged as a warning and otherwise ignored.

`DryRun` is honoured by refusing to run, exactly like `--dry-run`: BootstrapMate has
no simulated install, so a policy-set `DryRun` exits `1` without installing anything.
`EnableDialog` set to false turns the dialog off, as `NoDialog` does; the ADMX has a
policy for each, and either one locks the Prefs tab's "Show progress dialog" switch. `DialogIcon`
sets the dialog's icon. `SilentMode` and `VerboseMode` from policy or settings turn
those modes on, and a CLI switch cannot turn them off.

The GUI Prefs tab edits every setting that policy does not manage; policy-set fields show in gray
under one note at the top of the tab. Edits stay pending until you click Save, which writes them to
`HKLM\SOFTWARE\BootstrapMate\Settings`. An unelevated GUI asks for administrator approval at that
point and runs a headless, elevated copy of itself (`--apply-settings <pipe>`). The values travel
over a named pipe that only the user, Administrators and SYSTEM can open, never through a file.
The writer re-reads policy and never writes a managed value. Declining the prompt keeps the edits
pending.

## csharpDialog authorisation key

When csharpDialog is managed with an authorisation key, it opens only for a caller that
passes the matching plain key in the `DIALOG_AUTH_KEY` environment variable, and otherwise
exits `30`. BootstrapMate passes its own `DIALOG_AUTH_KEY` through when it has one, and
otherwise reads the key from the file named by `DialogAuthKeyPath` (policy or machine
settings; default `C:\ProgramData\ManagedNotifications\authkey`), which should be readable
only by SYSTEM and Administrators. The key is never put on the command line or logged. With
no key, or a wrong one, the dialog does not open, a warning is logged, and the run carries
on without it.

## Registry Status Contract

BootstrapMate tracks completion status in both 64-bit and 32-bit registry views:

```
HKLM\SOFTWARE\BootstrapMate\LastRunVersion                    # Written only after successful completion
HKLM\SOFTWARE\BootstrapMate\Status\Preflight
HKLM\SOFTWARE\BootstrapMate\Status\SetupAssistant
HKLM\SOFTWARE\BootstrapMate\Status\Userland
HKLM\SOFTWARE\WOW6432Node\BootstrapMate\Status\Preflight
HKLM\SOFTWARE\WOW6432Node\BootstrapMate\Status\SetupAssistant  
HKLM\SOFTWARE\WOW6432Node\BootstrapMate\Status\Userland
```

**Status Values**: `Starting`, `Running`, `Completed`, `Failed`, `Skipped`

The same records are written to `C:\ProgramData\ManagedBootstrap\status.json`,
keyed by phase name, where `Stage` and `Phase` are the enum numbers: Stage
`0` Starting, `1` Running, `2` Completed, `3` Failed, `4` Skipped; Phase `0`
SetupAssistant, `1` Userland, `2` Preflight.

Every run writes a record for every phase. A phase the run did not execute is
`Skipped` with `ExitCode` 0 and a fresh `CompletionTime`: SetupAssistant and
Userland on a Skip run, Userland on a Baseline run, Preflight when the manifest has
none. The Preflight record's `ExitCode` is the deciding script's exit code (0, 2 or
the Provision code), so it shows which mode the run took.

**Completion Registry Value** (written only after successful run):
- `LastRunVersion`: BootstrapMate version that successfully completed (e.g., "2025.08.30.1300")

The MSI does not write it, so it is absent until a run succeeds, and uninstall removes it.

**For Intune Detection**: Use `HKLM\SOFTWARE\BootstrapMate\LastRunVersion` to require a successful run, or
`HKLM\SOFTWARE\BootstrapMate\Version`, which the MSI writes, to require only the install.

## Intune Implementation

### Option 1: MSI Deployment (Recommended)

The most reliable way to deploy BootstrapMate is using the signed MSI installer:

```powershell
# Build signed executables, MSI and .intunewin packages with an auto-detected certificate
.\build.ps1

# Deploy via Intune Win32 app using generated files:
# - BootstrapMate-x64-VERSION.msi (signed, for x64 systems)
# - BootstrapMate-arm64-VERSION.msi (signed, for ARM64 systems)  
# - BootstrapMate-x64-VERSION.intunewin (for direct upload)
# - BootstrapMate-arm64-VERSION.intunewin (for direct upload)
```

**Benefits of MSI deployment:**
- Proper Windows Installer integration
- **Code signed with enterprise certificate**
- Separate x64 and ARM64 packages
- Clean uninstall capability
- Shows in Add/Remove Programs
- Reliable upgrade path
- **.intunewin packages for direct Intune upload**

### Option 2: PowerShell Script Deployment

For simple deployments, you can package the executable with a PowerShell script:

### Detection Script for Intune Win32 App

Use this PowerShell detection script in your Intune Win32 app configuration:

```powershell
# Intune Detection Script for BootstrapMate
$regPath = "HKLM:\SOFTWARE\BootstrapMate"
$expectedVersion = "2025.08.30.1300"  # Update this when you deploy new versions

try {
    $lastRunVersion = Get-ItemProperty -Path $regPath -Name "LastRunVersion" -ErrorAction Stop
    if ($lastRunVersion.LastRunVersion -eq $expectedVersion) {
        Write-Output "BootstrapMate $expectedVersion completed successfully"
        exit 0  # Found - app is installed
    } else {
        Write-Output "Found version $($lastRunVersion.LastRunVersion), expected $expectedVersion"
        exit 1  # Wrong version - trigger reinstall
    }
} catch {
    Write-Output "BootstrapMate not found or never completed successfully"
    exit 1  # Not found - trigger install
}
```

### Intune Win32 App Configuration

#### Basic Information
- **Name**: BootstrapMate OOBE Bootstrap
- **Description**: Automated software provisioning during Windows OOBE
- **Publisher**: Your Organization
- **Category**: Computer Management

#### Program Settings
- **Install command**: `powershell.exe -ExecutionPolicy Bypass -File install.ps1`
- **Uninstall command**: `powershell.exe -ExecutionPolicy Bypass -Command "Remove-Item -Path 'HKLM:\SOFTWARE\BootstrapMate' -Recurse -Force -ErrorAction SilentlyContinue; Remove-Item -Path (Join-Path $env:ProgramFiles 'BootstrapMate') -Recurse -Force -ErrorAction SilentlyContinue"`
- **Install behavior**: System
- **Device restart behavior**: No specific action

#### Requirements
- **Operating system architecture**: 64-bit (or configure separate packages for x64/ARM64)
- **Minimum operating system**: Windows 10 1809
- **Disk space required**: 500 MB
- **Physical memory required**: 512 MB

#### Detection Rules
- **Rules format**: Use custom detection script
- **Script file**: Upload the detection script from above

#### Dependencies
- None (BootstrapMate is self-contained)

### Package Structure

Create your Win32 app package with these files:

```
BootstrapMate-Package/
├── managedbootstrapinstall.exe     # BootstrapMate executable (x64 or ARM64)
├── install.ps1                     # Installation script
└── detection.ps1                   # Detection script (see examples/detection-scripts/)
```

### Deployment Strategy

#### Autopilot Deployment
1. **Create Win32 App**: Package BootstrapMate as described above
2. **Assign to Device Groups**: Target your Autopilot device groups
3. **Set as Required**: Deploy as required during ESP
4. **Configure Dependencies**: Ensure this runs before other software

#### Group Assignments
- **Target**: Device groups (Autopilot devices)
- **Assignment type**: Required
- **Delivery optimization**: Download content in background using HTTP only

#### ESP Configuration
In your Autopilot profile ESP settings:
- **Show app installation progress**: Yes
- **Block device use until required apps install**: Yes
- **Include BootstrapMate in required apps list**

## Troubleshooting

### Registry Diagnostic Keys

These values help with troubleshooting. The MSI writes all but `LastRunVersion`. Per-phase results are under `Status`.

```
HKLM\SOFTWARE\BootstrapMate\
├── LastRunVersion              # Only exists after successful completion
├── Version
├── InstallPath
├── InstallDate
├── Architecture
└── Status\
```

### Log Files

BootstrapMate creates detailed logs:
- **Location**: `C:\ProgramData\ManagedBootstrap\logs\`
- **Layout**: one directory per run, `YYYY-MM-DD\HHMMSS\`, holding `bootstrap.log`, `events.jsonl` and `session.json`
- **Line format** (`bootstrap.log`): `[yyyy-MM-dd HH:mm:ss] LEVEL message` in local time, where `LEVEL` is `DEBUG`, `INFO`, `WARN` or `ERROR` padded to five characters
- **Retention**: at the start of each run, logs older than 30 days are deleted and at most 100 run directories are kept

### Common Issues

1. **Architecture Mismatch**: Deploy separate packages for x64 and ARM64
2. **Certificate Issues**: Ensure your code signing certificate is deployed via Intune
3. **Network Connectivity**: Manifest URL must be accessible during ESP
4. **Permission Issues**: BootstrapMate needs administrator rights; an interactive run offers to relaunch elevated, and an unattended one exits `3`
5. **sbin-installer Not Found**: Deploy sbin-installer first if using .nupkg/.pkg packages for optimal performance

### sbin-installer Troubleshooting

**Check Installation:**
```powershell
# Verify sbin-installer is available
if (Test-Path "C:\Program Files\sbin\installer.exe") {
    Write-Host "sbin-installer is installed"
    & "C:\Program Files\sbin\installer.exe" --vers
} else {
    Write-Host "sbin-installer not found - will use Chocolatey fallback"
}
```

**Common sbin-installer Issues:**
- **Package Format**: Ensure .nupkg/.pkg files are valid ZIP archives
- **Permissions**: Verify BootstrapMate runs as administrator
- **Target Path**: Check target path permissions for installation

### Status Checking

Use this PowerShell command to check BootstrapMate status on a device:

```powershell
# Check BootstrapMate status
$regPath = "HKLM:\SOFTWARE\BootstrapMate"
if (Test-Path $regPath) {
    Get-ItemProperty -Path $regPath | Format-List
} else {
    Write-Host "BootstrapMate registry not found - never installed or completed"
}

# Check detailed status
& "$env:ProgramFiles\BootstrapMate\managedbootstrapinstall.exe" --status
```

### Version Management

#### Updating BootstrapMate
1. **Build new version** — the version is the build timestamp, generated automatically
2. **Update detection script** with new version number
3. **Create new Win32 app** or update existing with supersedence
4. **Deploy to test group** first
5. **Monitor deployment** using Intune reporting
6. **Roll out** to production groups

#### Version Numbering
BootstrapMate uses format: `YYYY.MM.DD.HHMM`
- Example: `2025.08.30.1300` (August 30, 2025, 1:00 PM)

## Overview

BootstrapMate for Windows enables IT administrators to:

- **Bootstrap software deployment** during Windows Setup Assistant (OOBE)
- **Orchestrate package installation** from any web-accessible repository
- **Support multiple package formats** (MSI, EXE, PowerShell, Chocolatey, sbin-installer)
- **Work with any MDM solution** (Intune, JAMF Pro, Workspace ONE, etc.)
- **Provide real-time feedback** to users and administrators
- **Order installs by package type** automatically, with cleanup scripts last
- **Leverage sbin-installer** for fast, lightweight package management

## How It Works

### Windows OOBE/Autopilot Workflow

1. **MDM Trigger**: MDM system deploys BootstrapMate via Win32 app or script
2. **First Run**: the MSI starts the self-heal scheduled task, which runs `managedbootstrapinstall.exe --silent --no-dialog`
3. **Configuration Download**: Downloads package manifest from configured repository
4. **OOBE Package Installation**: Installs system-level packages during device setup
5. **Userland Packages**: Installs the userland packages next, in the same run
6. **Exit**: the process exits, having written its status to the registry
7. **Self-Heal**: a daily scheduled task (`BootstrapMate Self-Heal`, 03:00 as SYSTEM) re-runs the CLI so a device that missed or failed a phase converges

BootstrapMate is a one-shot process, not a resident service. Nothing supervises it between runs: a failed run is retried by the scheduled task, or by the MDM re-running the app, not by a service restart.

### Architecture

```
┌─────────────────┐    ┌──────────────────┐    ┌─────────────────┐
│   MDM System    │───►│ managedbootstrap │───►│ Package Repo    │
│ (Intune, etc.)  │    │ install.exe (CLI)│    │ (HTTPS/Azure)   │
└─────────────────┘    └──────────────────┘    └─────────────────┘
                                │
                                ▼
                       ┌──────────────────┐
                       │ Package Manifest │
                       │ (JSON/YAML)      │
                       └──────────────────┘
                                │
                                ▼
                       ┌──────────────────┐
                       │ Software Packages│
                       │ MSI/EXE/PS1/PKG  │
                       └──────────────────┘
```

## Quick Start

### 1. Deploy via MDM (Intune Example)

```powershell
# Deploy as Win32 app or PowerShell script
$installCommand = "managedbootstrapinstall.exe --url https://example.com/bootstrap/bootstrapmate.json --silent"
```

### 2. Package Manifest Structure

```json
{
  "setupassistant": [
    {
      "name": "Microsoft Teams",
      "file": "teams.msi",
      "type": "msi",
      "url": "https://example.com/packages/teams.msi",
      "arguments": ["/quiet", "ALLUSERS=1"]
    },
    {
      "name": "System Utility",
      "file": "system-utility-1.0.0.nupkg",
      "type": "nupkg",
      "url": "https://example.com/packages/system-utility-1.0.0.nupkg",
      "arguments": ["--verbose"]
    }
  ],
  "userland": [
    {
      "name": "Adobe Reader",
      "file": "reader.exe", 
      "type": "exe",
      "url": "https://example.com/packages/reader.exe",
      "arguments": ["/S"]
    },
    {
      "name": "User App",
      "file": "userapp-2.0.0.pkg",
      "type": "pkg",
      "url": "https://example.com/packages/userapp-2.0.0.pkg",
      "target": "CurrentUserHomeDirectory",
      "arguments": ["--verbose"]
    }
  ]
}
```

*Note: For .nupkg and .pkg packages, `target` defaults to `"/"` (system root) when omitted.*

### 3. Supported Package Types

- **MSI**: Windows Installer packages
- **EXE**: Executable installers
- **PowerShell**: `.ps1` scripts with elevation
- **nupkg**: NuGet packages via sbin-installer (primary) or Chocolatey (fallback)
- **pkg**: sbin-installer native packages (lightweight, fast, no cache)

#### Package Manager Priority

For `.nupkg` packages:
1. **sbin-installer**: Primary choice (if available at `C:\Program Files\sbin\installer.exe`)
2. **Chocolatey**: Fallback option (automatically installs if needed)

For `.pkg` packages:
1. **sbin-installer**: Native format (requires sbin-installer to be installed)

## sbin-installer Integration

BootstrapMate includes out of the box support for [sbin-installer](https://github.com/windowsadmins/sbin-installer), a lightweight alternative to `choco`.

### Why sbin-installer?

**Advantages over Chocolatey:**
- **2-4x faster** package installations
- **No cache management** - direct package execution  
- **90% less disk usage** - no persistent cache
- **Simple command structure** - `installer --pkg <path> --target <target>`
- **Deterministic behavior** - predictable, reliable operation

### Deployment Options

Deploy sbin-installer before using .nupkg/.pkg packages.

Option 1, install the MSI from the latest release (recommended):

```powershell
$arch = if ($env:PROCESSOR_ARCHITECTURE -eq 'ARM64') { 'arm64' } else { 'x64' }
$release = Invoke-RestMethod -Uri "https://api.github.com/repos/windowsadmins/sbin-installer/releases/latest"
$asset = $release.assets | Where-Object name -like "installer-$arch-*.msi"
Invoke-WebRequest -Uri $asset.browser_download_url -OutFile "sbin-installer.msi"
Start-Process msiexec -ArgumentList "/i sbin-installer.msi /quiet" -Wait
```

Option 2, include it in the BootstrapMate manifest as the first package:

```json
{
  "setupassistant": [
    {
      "name": "sbin-installer",
      "file": "sbin-installer.msi", 
      "type": "msi",
      "url": "https://example.com/packages/sbin-installer.msi",
      "arguments": ["/quiet"]
    }
  ]
}
```

### Package Configuration

```json
{
  "setupassistant": [
    {
      "name": "System Tool",
      "file": "systemtool-1.0.0.nupkg",
      "type": "nupkg",
      "url": "https://example.com/packages/systemtool-1.0.0.nupkg",
      "arguments": ["--verbose"]
    }
  ]
}
```

**Target Options** (optional):
- **Omitted** → `"/"` (system root) - Default
- `"CurrentUserHomeDirectory"` → User's home folder  
- `"C:\\Custom\\Path"` → Custom installation path

## Features

### Core Functionality
- One-shot CLI, run by the MSI at install time and by a daily self-heal scheduled task
- OOBE/Autopilot integration
- Multiple package format support
- Progress reporting
- Error handling and retry logic
- Cleanup of cached downloads

### Planned Features
- Advanced logging and telemetry
- Rollback capabilities
- Integration with popular MDM systems

## Installation

### Prerequisites
- Windows 10/11 (1809 or later)
- No runtime prerequisite — the executable is published self-contained
- Administrative privileges

### Command Line Options

```powershell
managedbootstrapinstall.exe [OPTIONS]

Options:
  --url <url>               URL of the bootstrapmate.json / .yaml manifest
  --force                   Clear the BootstrapMate and Chocolatey caches before the run
  --headers <value>         Authorization header for manifest and package downloads
  --verbose, -v             Enable detailed logging
  --silent                  Run with no console output
  --no-dialog               Disable the progress dialog
  --blur-screen             Show the progress dialog full screen
  --dialog-title <text>     Custom progress dialog title
  --dialog-message <text>   Custom progress dialog message
  --pipe <name>             Named pipe for GUI output streaming
  --save-settings           Save settings to the HKLM machine settings key (administrator)
  --status                  Show current installation status
  --last-run                Print a one-line summary of the last run
  --clear-status            Clear all installation status data
  --clear-cache             Clear caches, including failed installation files
  --reset-chocolatey        Complete Chocolatey reset
  --version, -V             Print the version and exit
  --help, -h                Show help information
```

## Configuration

### Repository Structure
```
repository/
├── manifest.json          # Package definitions
└── packages/              # Package files
    ├── teams.msi
    ├── reader.exe
    └── scripts/
        └── setup.ps1
```

### Manifest Schema

Items live under the two phase keys, `setupassistant` and `userland`. Each item must
carry `name`, `url`, `file` and `type`; the rest are optional. See
[examples/bootstrapmate.json](examples/bootstrapmate.json) for a runnable copy.

```json
{
  "setupassistant": [
    {
      "name": "Sample Application",
      "file": "SampleApp.msi",
      "url": "https://example.com/bootstrap/packages/SampleApp.msi",
      "type": "msi",
      "arguments": ["/quiet", "/norestart"],
      "condition": "architecture_x64",
      "expectedPublisher": "Example Publisher",
      "allowUnsigned": false
    }
  ],
  "userland": [
    {
      "name": "Modern App",
      "file": "ModernApp-2.0.0.pkg",
      "url": "https://example.com/bootstrap/packages/ModernApp-2.0.0.pkg",
      "type": "pkg",
      "target": "CurrentUserHomeDirectory"
    }
  ]
}
```

`type` is one of `msi`, `exe`, `ps1`, `nupkg` or `pkg`. `condition` accepts
`architecture_x64` or `architecture_arm64`. Other optional keys are `hash`
([Payload integrity](#payload-integrity)), `expectedPublisher` and `allowUnsigned`
([signature verification](#security-package-signature-verification)), `baseline`,
`version`, `productCode` and `upgradeCode` ([Baseline throttle](#baseline-throttle)),
and `ignoreChecksums` for `nupkg` items. YAML manifests are accepted and converted to
the same shape.

## Development

### Building from Source

```powershell
# Clone repository
git clone https://github.com/bootstrapmate/bootstrapmate-windows.git
cd bootstrapmate-windows

# Signed build (signing is the default; a certificate is auto-detected)
.\build.ps1

# Build specific architecture
.\build.ps1 -Architecture x64

# Build and test
.\build.ps1 -Test
```

### Build Script Options

- `-Architecture`: Target architecture (x64, arm64, both)
- `-Thumbprint`: Specific certificate thumbprint to use
- `-Clean`: Clean build directories before building
- `-Test`: Run basic functionality tests after building
- `-AllowUnsigned`: Development build without signing (not for production)
- `-SkipMSI`: Build executables only, skipping MSI and .intunewin
- `-ListCerts` / `-FindCertSubject`: Inspect available code signing certificates

## Security Considerations

1. **Code Signing**: Always sign BootstrapMate executable with your enterprise certificate
2. **HTTPS**: Use HTTPS for all manifest and package URLs
3. **Certificate Deployment**: Deploy your code signing certificate via Intune before BootstrapMate
4. **Manifest Security**: Protect your bootstrap manifest URL from unauthorized access
5. **Package Integrity**: Pin downloaded packages with the manifest `hash` key

## Best Practices

1. **Test Architecture Combinations**: Test on both x64 and ARM64 devices
2. **Monitor Deployments**: Use Intune device compliance and app installation reports
3. **Staged Rollout**: Deploy to pilot groups before full production
4. **Backup Strategy**: Maintain previous working versions for rollback
5. **Documentation**: Document your manifest structure and package dependencies
6. **Regular Updates**: Keep BootstrapMate updated for security and functionality improvements

### Project Structure

Three projects and a test project (`tests/BootstrapMate.Core.Tests`). There is no Windows Service:

```
BootstrapMate.csproj        # CLI (managedbootstrapinstall.exe), sources at the repo root
src/BootstrapMate.Core/     # Shared library (constants, signature verification, reporting)
src/BootstrapMate.App/      # WinUI 3 GUI (Managed Bootstrap Install.exe), launches the CLI elevated
installer/                  # WiX MSI: registers the self-heal task and starts it at install
examples/                   # Example manifest and Intune detection scripts
tests/                      # Unit tests for the shared library and CLI behaviour
```

## Contributing

1. Fork the repository
2. Create a feature branch (`git checkout -b feature/amazing-feature`)
3. Commit your changes (`git commit -m 'Add amazing feature'`)
4. Push to the branch (`git push origin feature/amazing-feature`)
5. Open a Pull Request

## Documentation

The [wiki](https://github.com/bootstrapmate/bootstrapmate-windows/wiki) is published from the [`wiki/`](wiki) folder. Change a page there by pull request; edits made directly on the wiki are overwritten.

## License

This project is licensed under the MIT License - see the [LICENSE](LICENSE) file for details.

## Acknowledgments

- Original [InstallApplications](https://github.com/macadmins/installapplications) macOS project
- [sbin-installer](https://github.com/windowsadmins/sbin-installer) for lightweight package management
- [BootstrapMate for Mac](https://github.com/bootstrapmate/bootstrapmate-macintosh), the macOS counterpart
- Windows Admin community for feedback and testing

## Support

- [Documentation](https://github.com/bootstrapmate/bootstrapmate-windows/wiki)
- [Issue Tracker](https://github.com/bootstrapmate/bootstrapmate-windows/issues)
- [Examples](https://github.com/bootstrapmate/bootstrapmate-windows/tree/main/examples)
