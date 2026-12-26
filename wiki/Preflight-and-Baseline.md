# Preflight and Baseline

A manifest can carry a `preflight` stage: PowerShell scripts that run before anything else and
decide what the rest of the run does. Their exit code picks one of three modes: skip the run,
provision the machine, or run a **baseline**, which brings the tooling in the manifest back to
the published versions on a machine that is already provisioned and in use. This page covers
the preflight contract, baseline mode, the install ledger that keeps baselines from
reinstalling, and the throttle that keeps them from repeating.

## The preflight stage

`preflight` is an optional top-level array in the manifest. Its items use the same keys as any
other item (`name`, `url`, `file`, `type`, `arguments`, `condition`, `hash`) and must be
PowerShell scripts: `type` `ps1` or `powershell`. An item of any other type logs `Preflight item
{name} has type '{type}'; only ps1 runs in preflight - ignored` and is skipped. An item whose
`condition` does not match the machine's architecture is skipped too.

Preflight scripts run in manifest order, ahead of every other stage and without the type-based
reordering the other stages use. Each is downloaded, checked against its `hash` when it has
one, run with `powershell.exe -ExecutionPolicy Bypass -NoProfile -File`, and deleted.

```json
{
  "preflight": [
    {
      "name": "Preflight",
      "file": "preflight.ps1",
      "type": "ps1",
      "url": "https://example.com/bootstrap/preflight.ps1"
    }
  ],
  "setupassistant": [],
  "userland": []
}
```

### Exit codes

The script's exit code decides the run:

| Exit code | Mode | What runs |
|---|---|---|
| `0` | Skip | Nothing. The run ends successfully |
| `2` | Baseline | `setupassistant` items, with no dialog, no `userland` stage and no reboot |
| Any other positive | Provision | The full bootstrap: `setupassistant`, then `userland` |
| Negative, or the script cannot be downloaded, verified or started | Failed | Nothing further. The run exits `1` |

With several preflight scripts, the first to return Skip, Baseline or Failed decides; Provision
moves on to the next script, and the run provisions when every script returns Provision. A
manifest without `preflight`, or with an empty one, provisions.

These are the preflight script's exit codes, separate from the CLI's own: a baseline run that
installs cleanly exits `0`, and one with failed packages exits `2`. See
[Command Line Reference](Command-Line-Reference#exit-codes).

### Telling the script that baseline is supported

Every process BootstrapMate starts runs with `BOOTSTRAPMATE_BASELINE_EXIT_CODE=2` in its
environment. A preflight that may also be run by a build without baseline mode checks for it
before returning `2`, because such a build reads `2` as Provision. The repository's
`examples/preflight.ps1` follows this pattern:

```powershell
$provisioned = Test-Path 'HKLM:\SOFTWARE\Example\Provisioned'

if (-not $provisioned) {
    exit 1
}

if ($env:BOOTSTRAPMATE_BASELINE_EXIT_CODE) {
    exit [int]$env:BOOTSTRAPMATE_BASELINE_EXIT_CODE
}

exit 0
```

### What each mode records

The dialog opens, and system sounds are muted, only after the preflight has chosen Provision,
so a Skip or Baseline run shows nothing to the person at the machine.

| Mode | `run_type` | `Preflight` status | `SetupAssistant` | `Userland` | `LastRunVersion` |
|---|---|---|---|---|---|
| Skip | `skip` | `Completed`, `ExitCode` 0 | `Skipped` | `Skipped` | Written |
| Baseline | `baseline` | `Completed`, `ExitCode` 2 | `Completed` or `Failed` | `Skipped` | Written when no package failed |
| Provision | `provisioning` | `Completed`, `ExitCode` = the script's code | `Completed` or `Failed` | `Completed` or `Failed` | Written when no package failed |
| Failed | `provisioning` | `Failed` | `Failed`, `LastError` `Preflight failed` | `Skipped` | Not written |
| No preflight | `provisioning` | `Skipped` | as Provision | as Provision | as Provision |

`run_type` appears in `session.json` and `last-run.json`. See
[Logging and Reporting](Logging-and-Reporting).

## Baseline mode

Baseline is for a machine that is already provisioned. The daily `BootstrapMate Self-Heal`
task is how it reaches those machines: the preflight recognises a provisioned machine and asks
for baseline, and the run refreshes the `setupassistant` items without provisioning again.

In a baseline run:

* Only `setupassistant` items run. `userland` is recorded as `Skipped`.
* An item with `"baseline": false` is left out and recorded as `skipped` in `last-run.json`.
* No dialog opens and system sounds are not muted.
* An item already in place is skipped, as described next.

### What counts as already in place

Before downloading an item, a baseline run checks whether the manifest alone says enough:

* The item's `hash` is already in the install ledger, or
* An `msi` item carries `version` (its MSI ProductVersion) and a `productCode` or
  `upgradeCode`, and that product is installed at that version or newer.

Either way the item is logged `[SKIPPED] {name} - {reason} (not downloaded)` and nothing is
downloaded. Without those fields, the file is downloaded and then checked:

* Its SHA-256 is already in the install ledger, or
* It is an MSI whose product, read from its ProductCode or, after a major upgrade, its
  UpgradeCode, is installed at the package's ProductVersion or newer.

A skipped file is deleted from the cache. Versions are compared field by field as numbers, so
`1.2` equals `1.2.0`.

```json
{
  "name": "Example Agent",
  "url": "https://example.com/bootstrap/packages/ExampleAgent-4.2.0.msi",
  "file": "ExampleAgent-4.2.0.msi",
  "type": "msi",
  "hash": "sha256:0f1e2d3c4b5a69788796a5b4c3d2e1f00f1e2d3c4b5a69788796a5b4c3d2e1f0",
  "version": "4.2.0",
  "upgradeCode": "{00000000-0000-0000-0000-000000000000}"
}
```

### The install ledger

`C:\ProgramData\ManagedBootstrap\installed.json` records every package file BootstrapMate has
installed, keyed by lowercase SHA-256, with the item name and install time. Every successful
install adds to it, in any mode. It covers what the MSI product check cannot: scripts and EXEs,
which register no product, and MSIs that do not register the version they carry. The same file,
by hash, is installed once in baseline mode. Provisioning runs do not consult the ledger; they
install every item.

## The baseline throttle

Every baseline run downloads from the package host, so baselines are rate-limited. The check
runs only after the preflight has chosen baseline, so provisioning is never limited. It reads
`C:\ProgramData\ManagedBootstrap\baseline.json`, which holds the last baseline's `end_time`,
`status`, `consecutive_failures`, the version that last completed one (`tool_version`) and the
version that last tried one (`attempt_version`).

| Last baseline | Next baseline |
|---|---|
| None: no record, or a completed provisioning run cleared it | Runs |
| Completed by another BootstrapMate version, and this version has not tried one | Runs |
| Interrupted: the run never recorded its end | Runs at the next trigger |
| Completed less than `BaselineMinIntervalHours` ago (default 144) | Skips |
| Failed or partially failed for the first time | One retry after 24 hours, never sooner |
| Failed again after that retry | Waits the full interval |
| Any, while `C:\ProgramData\ManagedBootstrap\.bootstrap_force` exists | Runs |

The rules are checked top to bottom, except that the force file overrides all of them.
BootstrapMate only checks for `.bootstrap_force`; it never deletes it, so the preflight script
is expected to remove it once it has acted on it.

A throttled run fetches the manifest and runs the preflight, then downloads nothing. It logs
`[SKIPPED] Baseline throttle: skipping this run: {reason}` with the time the next baseline is
allowed, records `SetupAssistant` and `Userland` as `Skipped`, ends with `run_type` `skip` and
exit code `0`, and leaves `baseline.json` alone. `--force` does not bypass the throttle, and
BootstrapMate never relaunches itself: a retry comes only from the next normal trigger, the
Intune install or the daily task.

`BaselineMinIntervalHours` comes from policy or settings. See [Preferences](Preferences).

## Interrupted runs

`last-run.json` is written with status `running` when a run starts. If a run dies without
recording its end (a reboot, a killed process, an MSI upgrade that stops a running bootstrap),
the next run finds the record still at `running`. Because that run holds the single-instance
lock, the earlier one cannot still be going, so it relabels the earlier run's `session.json`
`interrupted`, logs `Previous run {session} ({run_type}, started {time}) never finished;
recorded as interrupted`, and then replaces `last-run.json` with its own record. An
interrupted baseline is recorded in `baseline.json` as well, which lets the next baseline run
straight away.

## See also

* [Stages](Stages)
* [Manifest Reference](Manifest-Reference)
* [Logging and Reporting](Logging-and-Reporting)
* [Deployment](Deployment)
* [Retries and Timeouts](Retries-and-Timeouts)
