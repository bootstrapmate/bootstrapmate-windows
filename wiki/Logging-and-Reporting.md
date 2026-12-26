# Logging and Reporting

Where BootstrapMate writes its logs, what a log line looks like, what records it leaves on
disk and in the registry, and how to tell a healthy run from a bad one. Read this before you
write monitoring or an Intune detection rule against the tool.

## Files at a glance

Everything lives under `C:\ProgramData\ManagedBootstrap`:

| Path | What it is |
|---|---|
| `logs\<yyyy-MM-dd>\<HHmmss>\bootstrap.log` | The human log for one run |
| `logs\<yyyy-MM-dd>\<HHmmss>\events.jsonl` | The same lines as JSON records |
| `logs\<yyyy-MM-dd>\<HHmmss>\session.json` | The run as a whole: mode, status, times, counts |
| `last-run.json` | The most recent run's outcome, with one entry per item |
| `status.json` | The latest status of each phase |
| `baseline.json` | The baseline throttle's record; see [Preflight and Baseline](Preflight-and-Baseline) |
| `installed.json` | The install ledger; see [Preflight and Baseline](Preflight-and-Baseline) |
| `cache\` | Downloads. Empty after a clean run |

The folder has its own ACL, set by the MSI and reset before every elevated run: owner SYSTEM,
SYSTEM and Administrators full control, Users read, not inherited from `ProgramData`. Before
each run BootstrapMate also removes links and anything a non-administrator created there, since
a SYSTEM run acts on what it finds. Entries under `logs\` that are not links are kept
and taken back for SYSTEM instead, whoever created them, because logs are only read. Each removal is logged as a warning starting `Data
directory:`.

## The session directory

Each run owns a directory named for its start time in local time:

```
C:\ProgramData\ManagedBootstrap\logs\yyyy-MM-dd\HHmmss\
```

The session id is the two names joined with a hyphen, `yyyy-MM-dd-HHmmss`, and every record in
`events.jsonl` and `session.json` carries it. If a previous run started in the same second, the
new directory takes a `_2` through `_9` suffix, which becomes part of the id. If the directory
cannot be created, the run falls back to a single flat file at the logs root,
`yyyy-MM-dd-HHmmss.log`, and writes no structured files. Search recursively to find both:

```powershell
Get-ChildItem C:\ProgramData\ManagedBootstrap\logs -Filter *.log -Recurse | Sort-Object LastWriteTime -Descending | Select-Object -First 1
```

### Line format

Every line in `bootstrap.log` is:

```
[yyyy-MM-dd HH:mm:ss] LEVEL message
```

The timestamp is local time to the second. `LEVEL` is `DEBUG`, `INFO`, `WARN` or `ERROR`, padded
to five characters, so `INFO` and `WARN` are followed by two spaces. Success lines are `INFO`
with a `[SUCCESS]` marker. ANSI colour escapes are stripped.

```
[2026-10-05 03:00:02] INFO  === BootstrapMate Session Started ===
[2026-10-05 03:00:03] INFO  Downloading manifest from: https://example.com/bootstrap/bootstrapmate.json
[2026-10-05 03:00:07] WARN  MSI error 1603, retrying in 10 seconds... (attempt 1/5)
[2026-10-05 03:00:19] ERROR Failed to install package Example App: Download failed: Forbidden
[2026-10-05 03:00:20] INFO  [OUTPUT] Example Tools: Installing the following packages:
```

The file receives every level, including `DEBUG`. `--verbose` and `--silent` change the console
only.

The run opens with a header: version, start time, process id, user, machine, OS, process and OS
architecture, working directory, the command line with `--headers` redacted, whether the session
is interactive, and the verbose and silent flags. It closes with `=== BootstrapMate Session Ended
=== (Duration: …)`.

Classification beyond the level is a bracketed marker at the start of the message:
`[SECTION]`, `[PROGRESS]`, `[SUB-PROGRESS]`, `[SUCCESS]`, `[SKIPPED]`, `[COMPLETION]`,
`[OUTPUT]`. Grep for these rather than the level.

### Captured package output

A package's own output is written into the same log, one stamped line each, prefixed `[OUTPUT]
{name}: `. Standard output is `INFO` and standard error is `WARN`. This covers PowerShell, EXE
and Chocolatey items. sbin-installer's output is written at `DEBUG` as `sbin-installer stdout:
…` and `sbin-installer stderr: …`.

## Structured events

`events.jsonl` carries every line written to `bootstrap.log` as one JSON object per line. The
layout and field names match Cimian's session logs and the macOS BootstrapMate's, so the same
readers work on every tool.

| Field | Meaning |
|---|---|
| `event_id` | `{session_id}-{NNNNN}`, a five-digit counter across the run |
| `session_id` | The run's session id |
| `timestamp` | Local time to the millisecond with offset |
| `level` | `DEBUG`, `INFO`, `WARN` or `ERROR` |
| `event_type` | See below |
| `status` | `SUCCESS`, `SKIPPED`, `PROGRESS`, `FAILED`, or absent |
| `message` | The text, with a recognised leading marker removed |
| `error` | The text again, on `ERROR` records only |

| Marker | `event_type` | `status` |
|---|---|---|
| `[SECTION]` | `section` | none |
| `[PROGRESS]`, `[SUB-PROGRESS]` | `progress` | `PROGRESS` |
| `[SUCCESS]` | `item` | `SUCCESS` |
| `[SKIPPED]` | `item` | `SKIPPED` |
| `[COMPLETION]` | `session_end` | `SUCCESS` |
| `[OUTPUT]` | `output` | none |
| anything else | `message`, or `error` at `ERROR` level | none, or `FAILED` at `ERROR` level |

A `[COMPLETION]` line is mapped to `SUCCESS` whatever it says, so read the outcome from
`session.json` or `last-run.json`, not from that record. Every error in a run:

```powershell
Get-Content <session>\events.jsonl | ConvertFrom-Json | Where-Object level -eq ERROR | Select-Object timestamp, message
```

## session.json

`session.json` describes the run: `session_id`, `start_time`, `end_time`, `duration_seconds`,
`run_type`, `status`, `tool_version`, an `environment` object (`hostname`, `os_version`,
`user`, `pid`, `command_line` with `--headers` redacted) and a `summary` object (`events`,
`errors`, `warnings`).

It is written when the run starts, with `run_type` `provisioning` and `status` `running`,
rewritten when the preflight chooses a mode, and rewritten with the outcome when the run ends.

| `run_type` | Meaning |
|---|---|
| `provisioning` | The full bootstrap, or a failed preflight |
| `baseline` | The preflight chose baseline |
| `skip` | The preflight chose Skip, or a baseline was throttled |

| `status` | Meaning |
|---|---|
| `running` | The run has not ended |
| `completed` | No errors were logged |
| `partial_failure` | The run finished with at least one error logged |
| `failed` | The preflight failed, or the manifest would not download or parse |
| `interrupted` | The run died without recording its end; set by the next run |

A run that stops before it reaches the manifest (an unrecognised argument, refused elevation)
leaves its `session.json` at `running`.

## last-run.json

`C:\ProgramData\ManagedBootstrap\last-run.json` holds the outcome of the most recent run that
reached the manifest. It is written atomically when the run starts, with `status` `running`,
`end_time` and `duration_seconds` `null` and `items` empty, and again when the run ends.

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

`run_type` and `status` take the same values as in `session.json`. `result` is `installed`,
`skipped` or `failed`; `error` is set only on failures and is cut to its first line, 200
characters at most. Items left out by `"baseline": false`, skipped by architecture, or already
in place in a baseline are `skipped`.

`managedbootstrapinstall.exe --last-run` prints this record as one line; see
[Command Line Reference](Command-Line-Reference#--last-run).

## Status in the registry

### Per phase

Each phase writes its own key, in both the 64-bit and 32-bit registry views:

```
HKLM\SOFTWARE\BootstrapMate\Status\Preflight
HKLM\SOFTWARE\BootstrapMate\Status\SetupAssistant
HKLM\SOFTWARE\BootstrapMate\Status\Userland
```

| Value | Type | Meaning |
|---|---|---|
| `Stage` | REG_SZ | `Starting`, `Running`, `Completed`, `Failed` or `Skipped` |
| `StartTime` | REG_SZ | `yyyy-MM-dd HH:mm:ss` |
| `CompletionTime` | REG_SZ | Same format, on terminal stages |
| `ExitCode` | REG_DWORD | `0`, `1` on a failed phase; for `Preflight`, the deciding script's exit code |
| `Phase` | REG_SZ | The phase name, lowercased |
| `Architecture` | REG_SZ | OS architecture, uppercased |
| `BootstrapUrl` | REG_SZ | The manifest URL for this run |
| `LastError` | REG_SZ | Error text, or empty |
| `RunId` | REG_SZ | A GUID for this run |

Every run that loads its manifest writes a record for every phase. A phase the run did not
execute is `Skipped` with `ExitCode` 0: `SetupAssistant` and `Userland` on a Skip run,
`Userland` on a baseline, `Preflight` when the manifest has none, and any phase whose array is
missing. A phase in which a package failed is `Failed` with `ExitCode` 1 and `LastError` reading
`N package(s) failed: <names>`; the other packages in it were still attempted. The `Preflight`
record's `ExitCode` shows which mode the run took. See
[Preflight and Baseline](Preflight-and-Baseline#what-each-mode-records).

At the start of each run, phase keys whose `CompletionTime` is more than 24 hours old are
deleted, and the run then writes fresh ones.

Status written by older builds under `HKLM\SOFTWARE\Cimian\BootstrapMate` is copied to the
current location on startup, where the current location does not already have a value.

### status.json

`C:\ProgramData\ManagedBootstrap\status.json` holds the same records, keyed by phase name. In
this file `Stage` and `Phase` are the enum numbers: `Stage` `0` Starting, `1` Running, `2`
Completed, `3` Failed, `4` Skipped; `Phase` `0` SetupAssistant, `1` Userland, `2` Preflight.

### Under `HKLM\SOFTWARE\BootstrapMate`

| Value | Written by | Meaning |
|---|---|---|
| `Version` | MSI | The installed build, `YYYY.MM.DD.HHMM` |
| `LastRunVersion` | MSI, and a run | The MSI writes its version at install. A run writes the CLI's version after a run with no failed package, including Skip and throttled runs |
| `InstallPath`, `InstallDate`, `Architecture` | MSI | Install metadata |

Because the MSI writes `LastRunVersion` at install, and a failed run leaves the existing value in
place, `LastRunVersion` alone does not prove a bootstrap succeeded. Use `last-run.json` for that.

`--status` prints the phase records and `LastRunVersion`; it reads only these locations and
needs no elevation. `--clear-status` deletes the phase keys, `LastRunVersion` and `status.json`.

## Detecting a good run

Pick the signal for the question:

| Question | Read |
|---|---|
| Is BootstrapMate installed, at which build? | `HKLM\SOFTWARE\BootstrapMate` → `Version` |
| How did the last run go? | `last-run.json` `status`, or `managedbootstrapinstall.exe --last-run` |
| Which mode did it take? | `last-run.json` `run_type`, or `Status\Preflight` → `ExitCode` |
| Which packages failed? | `last-run.json` `items`, or `LastError` on the phase keys |

A minimal remediation-style check that the last run completed:

```powershell
(Get-Content C:\ProgramData\ManagedBootstrap\last-run.json -Raw | ConvertFrom-Json).status -eq 'completed'
```

The shipped scripts in `examples/detection-scripts/` compare `LastRunVersion` under
`HKLM\SOFTWARE\BootstrapMate` to a version hard-coded in each script. They detect that a given
build was installed or completed a clean run; update the version in them before use.

## Retention

Old logs are pruned when each run starts. Day directories older than 30 days are deleted whole;
then, across the remaining days, all but the newest 100 session directories are deleted. Flat
`*.log` files at the logs root whose last-write time is older than 30 days are deleted too.
Pruning is best-effort and never stops a run.

## Following a run live

Tail the newest log:

```powershell
Get-Content (Get-ChildItem C:\ProgramData\ManagedBootstrap\logs -Filter *.log -Recurse | Sort-Object LastWriteTime -Descending | Select-Object -First 1).FullName -Wait -Tail 50
```

The [Managed Bootstrap Install App](Managed-Bootstrap-Install-App) tails the same file from its
Run tab and lists past runs on its Logs tab.

## Run summary reporting

If `ReportingUrl` is set, BootstrapMate POSTs a JSON run summary at the end of every run that
reached the manifest: completed, failed, skipped or throttled. An empty `ReportingUrl` turns it
off. The POST times out after 15 seconds, sends `User-Agent: BootstrapMate/{version}`, and
attaches `ReportingHeader` as the `Authorization` header when one is set. A failed POST logs
`Reporting POST failed: {msg}` and never fails the run.

The payload is vendor-neutral, so any service that accepts a JSON POST can consume it, and the
macOS build emits the same schema:

| Field | Meaning |
|---|---|
| `tool` | `BootstrapMate` |
| `platform` | `Windows` |
| `schemaVersion` | `1` |
| `version` | The CLI build |
| `runId` | The GUID also written as `RunId` |
| `success` | `false` when the run failed or any package failed |
| `startTime`, `endTime` | UTC, ISO 8601 |
| `durationSeconds` | Whole seconds |
| `architecture` | `X64`, `ARM64` or `X86` |
| `hostname` | The machine name |
| `serialNumber` | WMI `Win32_BIOS` serial number, else the `Win32_BaseBoard` serial number, else empty. Placeholder values such as `Default String` are ignored |
| `manifestUrl` | The manifest URL used |
| `phases` | `SetupAssistant` and `Userland`, each with `stage`, `exitCode`, `startTime`, `completionTime`, `lastError` |

## What a healthy run looks like

In `bootstrap.log`:

```
[…] INFO  === BootstrapMate Session Started ===
[…] INFO  Version: <yyyy.MM.dd.HHmm>
[…] INFO  Settings loaded from: Management
[…] INFO  Downloading manifest from: https://example.com/bootstrap/bootstrapmate.json
[…] INFO  [SECTION] Processing Setup Assistant packages
[…] INFO  [PROGRESS] Processing: <package>
[…] INFO  [SUB-PROGRESS] Downloading from: https://example.com/bootstrap/packages/<file>
[…] INFO  [SUB-PROGRESS] Downloaded: 12.4 MB
[…] INFO  [SUCCESS] <package> installed successfully
[…] INFO  [SECTION] Processing Userland packages
[…] INFO  [COMPLETION] BootstrapMate completed successfully! (…)
[…] INFO  === BootstrapMate Session Ended === (Duration: 214.7s)
```

A run with failures logs an `ERROR` line naming them and a `[COMPLETION]` line that counts them,
and exits `2`:

```
[…] ERROR userland: 2 of 5 package(s) failed: Example App, Other App
[…] ERROR BootstrapMate completed with 2 failed package(s): Example App, Other App
[…] INFO  [COMPLETION] BootstrapMate completed with 2 failed package(s) (…)
```

On the device after a healthy run, `last-run.json` reads `completed`, the cache directory is
empty, and the phase keys read `Completed` or `Skipped`.

## See also

* [Troubleshooting and Gotchas](Troubleshooting-and-Gotchas)
* [Preflight and Baseline](Preflight-and-Baseline)
* [Deployment](Deployment)
* [Preferences](Preferences)
* [Command Line Reference](Command-Line-Reference)
