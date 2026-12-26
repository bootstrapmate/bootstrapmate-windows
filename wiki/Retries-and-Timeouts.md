# Retries and Timeouts

Retry behaviour is not configurable from the manifest; there are no `retries`, `retrywait` or
`timeout` keys. The figures below are compiled in, except the download stall timeout, which is
the `NetworkTimeout` setting. This page gives the exact numbers and what a failure does to the
rest of the run.

## Download retries

Package downloads stream to disk with no overall HTTP timeout. An attempt fails when no data
arrives for `NetworkTimeout` seconds (default 120, clamped to 10-600), or when it runs longer
than 30 minutes. A large package keeps downloading for as long as data keeps arriving.

| Failure | Retried |
|---|---|
| Stalled transfer, or an attempt past 30 minutes | Yes |
| Network error or I/O error | Yes |
| HTTP 5xx, or 408 Request Timeout | Yes |
| Any other HTTP 4xx | No |

Up to three attempts in all, with 10- and 20-second waits between them. Each retry logs at
Warning:

```
Download of {name} failed (attempt 1/3): Download stalled: no data for 120 seconds - retrying in 10s
```

A final failure fails the item with the last error, for example `Download failed: Forbidden` or
`Download stalled: no data for 120 seconds`.

The manifest request uses `NetworkTimeout` as its timeout and is not retried. Preflight scripts
are downloaded with the same retries as packages.

## MSI retries

Two policies, chosen per item:

| | Installer helper | Everything else |
|---|---|---|
| Attempts | 10 | 5 |
| Wait between attempts | 15 seconds | 10 seconds |
| Retries on | Any non-zero exit code | Only `1603`, `1619`, `1620`, `1612` |

An item gets the first policy when its `name` contains `System Binary Installer` or
`sbin-installer`, or its file name contains `sbin-installer`, case-insensitively. Those items
log `CRITICAL PACKAGE: {name} - using aggressive retry strategy` and, when they run out, fail
with `CRITICAL: {name} failed with exit code {n} after {a} attempts. System cannot continue
without this package.` Everything else fails with `MSI installer failed with exit code: {n}`.

A retry logs at Warning: `MSI error {code}, retrying in {n} seconds... (attempt {a}/{max})`.

No other install retries. A `ps1`, `exe`, `nupkg` or `pkg` item that exits non-zero fails on
the first attempt.

## Installer mutex collisions

Exit code `1618`, ERROR_INSTALL_ALREADY_RUNNING, is not a failure. Another installer held the
Windows Installer transaction; during the ESP this is usually the Intune Management Extension.

Before every launch, BootstrapMate waits on `Global\_MSIExecute` for up to 600 seconds, polling
every 2 seconds. If the wait times out it launches anyway and logs `Windows Installer still busy
after 600s; launching anyway (a 1618 will be retried, not failed)`.

A launch that returns 1618 counts a collision, waits for idle again, sleeps 3 seconds, and
retries without using an attempt. That is logged at Debug: `MSI already running (1618) - waiting
for the active installer to finish, then retrying (collision {n}, not counted as a failed
attempt)`. More than 30 collisions fails the item with `MSI installer for {name} could not start:
another Windows Installer transaction held the system across {n} collisions.`

A mutex that cannot be opened (absent, or denied by its ACL) is treated as idle, so a
permissions quirk never blocks a bootstrap; the 3-second backoff keeps that from spinning
through all 30 collisions. If `msiexec.exe` cannot be started at all, that is logged and uses an
attempt; running out of attempts that way fails the item with `MSI installer for {name} was
never started`.

## Timeouts

| Operation | Limit |
|---|---|
| Manifest request | `NetworkTimeout` (default 120 seconds) |
| Package download, no data received | `NetworkTimeout` (default 120 seconds), then retried |
| Package download, one attempt | 30 minutes, then retried |
| Waiting for an installer or script to exit | None |
| Windows Installer idle wait, per attempt | 600 seconds |
| Run summary POST | 15 seconds |
| Waiting for another BootstrapMate run | 30 minutes |
| `where.exe` lookups for Chocolatey and sbin-installer | 5 seconds |
| `choco --version` health check | 5 seconds |
| `choco cache clear` during a cache clear | 10 seconds |
| Named pipe connect for `--pipe` | 5 seconds |

Once an installer or script starts, BootstrapMate waits for it with no time limit, so a hung
installer hangs the run. There is no `donotwait` equivalent.

If a second BootstrapMate starts while one is running, it logs `Another BootstrapMate instance is
already running - waiting for it to finish`, and after 30 minutes gives up with `Timed out after
30 minutes waiting for another BootstrapMate instance to finish` and exits `1`.

## What a failure does to the run

An item failure is caught, logged as `Failed to install package {name}: {message}`, recorded as
`failed` in `last-run.json`, and stepped over; the next item runs. At the end, the stage is
`Failed` with `ExitCode` 1 and the names in `LastError`, `LastRunVersion` is not written, the run
summary reports `success: false`, and the process exits `2`.

The run stops early, exiting `1`, only for failures outside the item loop: the manifest cannot be
downloaded or parsed, or a preflight script fails.

There is no reboot handling and no resume. The retry mechanism for a failed item is the next run:
the `BootstrapMate Self-Heal` task runs daily at 03:00 as SYSTEM, and a failed baseline gets one
retry after 24 hours. See [Preflight and Baseline](Preflight-and-Baseline).

## See also

- [Item Types](Item-Types)
- [Preflight and Baseline](Preflight-and-Baseline)
- [Logging and Reporting](Logging-and-Reporting)
- [Autopilot and the ESP](Autopilot-and-the-ESP)
- [Retries and Timeouts on macOS](https://github.com/bootstrapmate/bootstrapmate-macintosh/wiki/Retries-and-Timeouts)
