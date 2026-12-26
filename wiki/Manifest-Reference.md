# Manifest Reference

Every key the Windows parser reads, with its exact casing: three top-level keys, four required
item keys and a handful of optional ones. Keys not listed here are parsed and never looked at.
For what a manifest is and how it is fetched, see [Manifests](Manifests).

## Top-level keys

| Key | Type | Required | Summary |
|---|---|---|---|
| `preflight` | Array of items | No | PowerShell scripts that choose the run's mode. Run first |
| `setupassistant` | Array of items | No | The first install phase |
| `userland` | Array of items | No | The second install phase. Not run in baseline mode |

### `preflight`

* **Type**: Array of item objects, `ps1` only
* **Default**: none; the run provisions

Scripts that run before every other stage, in manifest order. The first script to return `0`
(Skip), `2` (Baseline) or a negative code (Failed) decides the run; any other positive code
moves on to the next script. Items of any type but `ps1`/`powershell` are ignored with a
warning. The full contract is on [Preflight and Baseline](Preflight-and-Baseline).

### `setupassistant`

* **Type**: Array of item objects

The first install phase. Its items are processed before any `userland` item. If the key is
absent the phase is recorded as `Skipped` and the run continues. An empty array is a present
phase with nothing in it, recorded as `Completed`.

### `userland`

* **Type**: Array of item objects

The second install phase, processed straight after `setupassistant` in the same process.
Absent behaves as for `setupassistant`. A baseline run skips it. "userland" is an ordering
label, not a security context; see [Stages](Stages).

## Item keys

| Key | Type | Required | Default | Summary |
|---|---|---|---|---|
| `name` | String | Yes | | Display name, used in logs, the dialog, `last-run.json` and ordering |
| `url` | String | Yes | | Download source |
| `file` | String | Yes | | File name to write into the cache directory |
| `type` | String | Yes | | `msi`, `exe`, `ps1`, `powershell`, `nupkg` or `pkg` |
| `arguments` | Array of strings | No | empty | Extra arguments for the installer |
| `condition` | String | No | | Architecture gate |
| `target` | String | No | `/` | sbin-installer `--target` value |
| `hash` | String | No | | SHA-256 the download must match |
| `expectedPublisher` | String | No | `ExpectedPublisher` setting | Required signer, `msi` and `exe` only |
| `allowUnsigned` | Boolean | No | `AllowUnsigned` setting | Permit an untrusted signature, `msi` and `exe` only |
| `ignoreChecksums` | Boolean | No | `false` | Turn off Chocolatey's checksum verification |
| `baseline` | Boolean | No | `true` | `false` leaves the item out of baseline runs |
| `version` | String | No | | MSI ProductVersion, for the baseline pre-download check |
| `productCode` | String | No | | MSI ProductCode, for the baseline pre-download check |
| `upgradeCode` | String | No | | MSI UpgradeCode, for the baseline pre-download check |

### `name`

* **Type**: String
* **Required**: Yes

The display name. It appears in every log line about the item, in the progress dialog, in
`last-run.json` and in `Failed to install package {name}`. It is read with a hard property
lookup, so an item without it throws. When the progress dialog is in use it lists every item in
both phases before the first install, and when a phase is reordered the log lists its items, so
in either case one item missing `name` stops the run. Otherwise only that item fails.

`name` also affects ordering and retries. A `ps1` item whose name contains `cleanup`, `clean`,
`wipe`, `remove`, `delete`, `purge`, `nuclear` or `maintenance` moves to the end of its phase.
An `msi` item whose name contains `System Binary Installer` or `sbin-installer` gets the
aggressive retry policy in [Retries and Timeouts](Retries-and-Timeouts). Both are
case-insensitive substring tests.

### `url`

* **Type**: String
* **Required**: Yes

Where to download the file from. Each item is downloaded fresh; any cached copy of `file` is
deleted first. The configured `Authorization` header is sent only when this URL's host matches
the manifest's host. Downloads retry transient failures; see
[Retries and Timeouts](Retries-and-Timeouts).

### `file`

* **Type**: String
* **Required**: Yes

The file name to write inside `C:\ProgramData\ManagedBootstrap\cache`, and the path handed to
the installer, so its extension should match `type`. It is deleted after a successful install
and kept after a failed one. Two items sharing one `file` overwrite each other.

### `type`

* **Type**: String
* **Required**: Yes

How to install the download, matched case-insensitively: `msi`, `exe`, `ps1` or `powershell`,
`nupkg`, `pkg`. Anything else fails the item with `Unsupported package type: {type}. Supported
types are: msi, exe, ps1, nupkg, pkg`. `type` is also the main ordering key within a phase. See
[Item Types](Item-Types).

### `arguments`

* **Type**: Array of strings
* **Default**: empty

Extra arguments, appended after the ones the tool builds. Non-string elements are skipped and a
non-array value is ignored. The list is joined with single spaces, so an element containing
spaces is not quoted for you.

On an `msi` item, `arguments` are msiexec arguments, so an item that has them always goes to
`msiexec`, even when it is a Cimian-built MSI.

### `condition`

* **Type**: String

An architecture gate. Two substrings are recognised, `architecture_x64` and
`architecture_arm64`; anything else is ignored. It applies to preflight items too. See
[Conditions and Skipping](Conditions-and-Skipping).

### `target`

* **Type**: String
* **Default**: `/`

Passed as sbin-installer's `--target`. Meaningful for `pkg`, for `nupkg` when sbin-installer is
present, and for a Cimian-built `msi` routed to sbin-installer. An empty value leaves the
default.

### `hash`

* **Type**: String: 64 hex digits, optionally prefixed with `sha256:`

When present, the downloaded file's SHA-256 must match before it runs, for every item type,
preflight scripts included. A mismatch fails the item with `SHA-256 mismatch: manifest {want},
downloaded {got}`, and a value that is not a SHA-256 digest fails it with `manifest hash is not
a SHA-256 hex digest`. Without `hash`, the log records the file's SHA-256 at Debug so it can be
copied into the manifest. In a baseline run, a `hash` already in the install ledger skips the
item without downloading it.

### `expectedPublisher`

* **Type**: String
* **Default**: the `ExpectedPublisher` setting

Per-item required signer, compared case-insensitively as a substring of the signing
certificate's CN (or its whole subject when no CN can be read). A mismatch always fails the
item. Only consulted for `msi` and `exe`, and only when signature verification is on.

### `allowUnsigned`

* **Type**: Boolean
* **Default**: the `AllowUnsigned` setting

Per-item permission for an installer whose signature does not verify. It never permits a
publisher mismatch. `msi` and `exe` only. Only JSON `true`/`false` are read; a string `"true"`
is ignored.

### `ignoreChecksums`

* **Type**: Boolean
* **Default**: `false`

On a `nupkg` item that falls back to Chocolatey, `true` passes `--ignore-checksums` and logs a
warning. Chocolatey verifies checksums otherwise.

### `baseline`

* **Type**: Boolean
* **Default**: `true`

`false` leaves the item out of baseline runs; it is recorded as `skipped`. Provisioning runs
ignore it. See [Preflight and Baseline](Preflight-and-Baseline).

### `version`, `productCode`, `upgradeCode`

* **Type**: String

On an `msi` item in a baseline run, `version` plus `productCode` or `upgradeCode` lets the run
skip the item without downloading it when that product is installed at `version` or newer.
`version` is the MSI ProductVersion. Without them the file is downloaded and its own
ProductCode, UpgradeCode and ProductVersion are checked instead.

## Keys that are not read

`displayname` is not read; use `name`. `packageid` is read by one function that nothing calls.
A manifest written for the macOS build parses here, but its macOS-only keys are ignored; compare
https://github.com/bootstrapmate/bootstrapmate-macintosh/wiki/Manifest-Reference before sharing
one document between platforms.

## See also

- [Manifests](Manifests)
- [Preflight and Baseline](Preflight-and-Baseline)
- [Item Types](Item-Types)
- [Conditions and Skipping](Conditions-and-Skipping)
- [Example Manifests](Example-Manifests)
