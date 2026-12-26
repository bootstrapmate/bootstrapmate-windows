# How It Works

This page describes what happens during a run, in order. Read it when a run did something you
did not expect and you need to know which step could have produced it.

## 1. Invocation

A run is one execution of `managedbootstrapinstall.exe`; nothing is resident between runs. On a
managed device a run starts three ways: the MSI starts the `BootstrapMate Self-Heal` task during
install, the same task runs daily at 03:00 as SYSTEM, and you can start one by hand or from your
MDM.

`--last-run`, `--version`/`-V` and `--status` are answered first, from any position, without
elevation, logging or a lock. Everything else needs administrator rights.

An elevated run then, before reading anything from disk:

1. Resets the ACL on `C:\ProgramData\ManagedBootstrap` and removes links and anything a
   non-administrator created there.
2. Removes the stale 32-bit settings key, once.
3. Moves any credential header found in the policy or settings key into the protected
   `Secrets` key.

The configuration loads, `SilentMode` and `VerboseMode` from it are applied, and the logger opens
the run's session directory, pruning logs past 30 days and sessions past the newest 100. Each
startup action above is logged as a warning, and so is any retired setting still turned on.

Unelevated, the run exits `3` unless it can ask on an interactive console, in which case it
offers a UAC relaunch. Elevated, it takes the global single-instance mutex, waiting up to 30
minutes for another run, then exits `1` if it never gets it.

Inside the lock, it sets `BOOTSTRAPMATE_BASELINE_EXIT_CODE=2` for every child process, deletes
phase status keys completed more than 24 hours earlier, and empties the download cache. Then it
parses the remaining switches; an unrecognised one exits `1`.

## 2. Manifest fetch

The manifest URL is `--url` if given, otherwise policy, then machine settings, then the built-in
default; see [Preferences](Preferences). `DryRun` in configuration stops the run here with exit
`1`.

`last-run.json` is written with status `running`. If the previous record was still `running`,
that run died, and it is recorded as `interrupted` first. The manifest is fetched with a timeout
of `NetworkTimeout` seconds, with the `Authorization` header if one is configured, and the
manifest's host is remembered as the only host the header may go to. The body is parsed as JSON,
or as YAML when the URL ends `.yaml`/`.yml` or the content does not start with `{` or `[`. A
download or parse failure ends the run with exit `1`.

## 3. Preflight

If the manifest has a non-empty `preflight` array, each `ps1` script runs in manifest order and
its exit code decides the mode: `0` Skip, `2` Baseline, any other positive code Provision, a
negative code or a script that cannot run Failed. Without one, the run provisions. The run's
`run_type` is set from the decision.

* **Skip** ends the run with exit `0`.
* **Failed** ends it with exit `1`.
* **Baseline** consults the throttle in `baseline.json`. A throttled baseline ends as `skip` with
  exit `0`, having downloaded nothing.
* **Provision** mutes system sounds and opens the progress dialog, if csharpDialog is installed
  and the dialog is not turned off.

See [Preflight and Baseline](Preflight-and-Baseline).

## 4. Stage ordering

`setupassistant` runs, then `userland`, in the same process with no wait in between. A baseline
skips `userland`. A stage whose key is missing is recorded as `Skipped`.

Within each stage, items are reordered: `msi` and `exe` first, then `nupkg`, then `ps1`, then
anything else, with scripts whose `name` contains a cleanup-sounding word last of all. Manifest
order holds inside each group. There is no dependency graph. See [Stages](Stages).

### Where the device/user split comes from

There is no OOBE or ESP detection in this product. Nothing probes enrollment state, tests for a
user session, waits for sign-in or resumes across a reboot. What makes the split real is when the
run is started: the MSI's install-time trigger fires during the ESP, and the daily task runs
afterwards. Both run as SYSTEM, so `userland` items also run as SYSTEM, not in a user's session.
See [Autopilot and the ESP](Autopilot-and-the-ESP).

## 5. Per-item download and install

For each item, in order:

1. **Baseline filter.** In a baseline, an item with `"baseline": false` is skipped.
2. **Condition.** If `condition` names an architecture other than the OS's, the item is skipped.
3. **Baseline pre-check.** In a baseline, an item whose `hash` is in the install ledger, or whose
   MSI `productCode`/`upgradeCode` is installed at its `version` or newer, is skipped without a
   download.
4. **Download.** Any cached copy is deleted, then the file streams to
   `C:\ProgramData\ManagedBootstrap\cache\<file>`. The `Authorization` header goes only to the
   manifest's host. Stalls, network errors and `5xx` responses are retried, up to three attempts.
5. **Hash.** With a `hash`, the file's SHA-256 must match.
6. **Baseline post-check.** In a baseline, a file already in the ledger, or an MSI whose product
   is installed at its version or newer, is skipped and deleted.
7. **Signature.** `msi` and `exe` items are checked with `WinVerifyTrust` when
   `VerifyPackageSignatures` is on, the default. Revocation is not checked. See
   [Security and Package Verification](Security-and-Package-Verification).
8. **Install.** Dispatch by `type`; see [Item Types](Item-Types). MSIs retry certain exit codes
   and wait out other installers; see [Retries and Timeouts](Retries-and-Timeouts).
9. **Record.** On success the file's hash goes into the install ledger and the cached file is
   deleted. On failure the file is kept, with `Keeping cached file for inspection`.

Each item is recorded in `last-run.json` as `installed`, `skipped` or `failed`. A failed item does
not stop the run; it is logged as `Failed to install package {name}: {msg}` and the next item
runs.

## 6. Status and records

Each stage writes its key under `HKLM\SOFTWARE\BootstrapMate\Status\`, in both registry views,
and the same record into `status.json`. A stage with a failed package is `Failed` with the names
in `LastError`. After a run with no failed package, the CLI's version is written to
`LastRunVersion`.

`last-run.json` and `session.json` are rewritten with the outcome. A baseline updates
`baseline.json`; a completed provisioning run clears it. If `ReportingUrl` is set, a JSON run
summary is POSTed; reporting never fails the run. See [Logging and Reporting](Logging-and-Reporting).

## 7. Exit

| Code | Meaning |
|---|---|
| `0` | Every item installed or was skipped, or the preflight chose Skip, or a baseline was throttled |
| `1` | Usage error, dry run, manifest fetch or parse failure, failed preflight, or 30 minutes waiting for another run |
| `2` | The run completed but one or more packages failed |
| `3` | Administrator rights were required and not obtained |

## See also

- [Overview](Overview)
- [Preflight and Baseline](Preflight-and-Baseline)
- [Retries and Timeouts](Retries-and-Timeouts)
- [Logging and Reporting](Logging-and-Reporting)
- [Troubleshooting and Gotchas](Troubleshooting-and-Gotchas)
