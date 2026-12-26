# Stages

BootstrapMate for Windows runs up to three stages from a manifest: `preflight`,
`setupassistant` and `userland`. The code and registry call them phases. Read this page before
deciding which items belong where, because the split does less than the names suggest.

## The three stages

| Stage | Manifest key | Order | Status key |
|---|---|---|---|
| Preflight | `preflight` | First | `HKLM\SOFTWARE\BootstrapMate\Status\Preflight` |
| Setup Assistant | `setupassistant` | Second | `HKLM\SOFTWARE\BootstrapMate\Status\SetupAssistant` |
| Userland | `userland` | Third | `HKLM\SOFTWARE\BootstrapMate\Status\Userland` |

All three run inside one invocation of `managedbootstrapinstall.exe`, one after another, with
nothing in between: no wait for a user session, no reboot, no second process.

**Preflight** runs PowerShell scripts whose exit code chooses the mode: Skip, Baseline,
Provision or Failed. It is covered on [Preflight and Baseline](Preflight-and-Baseline).

**Setup Assistant** runs in Provision and Baseline modes. **Userland** runs only in Provision
mode.

A stage whose key is absent from the manifest is recorded as `Skipped`. A stage that runs goes
`Starting` → `Running` → `Completed`, or `Failed` if any of its packages failed or it threw.
Individual item failures do not stop the stage; each is caught and the next item runs.

## Ordering inside a stage

In `setupassistant` and `userland`, manifest order is not execution order. Items are sorted by
a priority from `type` and `name`:

| Priority | Matches |
|---|---|
| 1 | `type` is `msi` or `exe` |
| 2 | `type` is `nupkg` |
| 3 | `type` is `powershell` or `ps1` |
| 5 | Any other or unreadable type |
| 10 | `powershell`/`ps1` whose `name` contains `cleanup`, `clean`, `wipe`, `remove`, `delete`, `purge`, `nuclear` or `maintenance` |

The sort is stable, so manifest order holds within a band. When it changes anything, the log
says `Optimizing package installation order to prevent dependency conflicts`. Preflight
scripts are not reordered.

There is no dependency graph. If item B needs item A, the priority table is the only lever,
and the priority-10 rule catches a script called "Remove Legacy Agent" whether you meant it to
or not.

## Security context

Every item runs with the token of the process that started BootstrapMate; child installers
inherit it. An install run is always elevated: the CLI checks its own token and exits `3` if it
cannot get administrator rights.

In a normal MSI deployment that token is SYSTEM, in every stage. The MSI's install-time run and
the daily 03:00 run both go through the `BootstrapMate Self-Heal` task, which runs as SYSTEM.
Nothing in `userland` runs as the signed-in user. Hand per-user work to the ongoing management
agent; see [Handoff to Cimian](Handoff-to-Cimian).

## The stage names are labels, not detection

There is no OOBE (Out-of-Box Experience) or ESP (Enrollment Status Page) detection in this
build. Nothing probes enrollment state, session 0 or a console user, and nothing waits for
sign-in. `ManagementDetector`, despite its name, reads managed settings from the registry.

What makes a stage a "device stage" is when the CLI is started. Delivering the MSI as a
required Win32 app during the ESP gives a device-context run; the daily task gives another every
morning, which the preflight can turn into a Skip or a Baseline. Read the two install stages as
a coarse ordering with separate status reporting: put what everything else depends on (the
management agent, the installer helper, runtimes) in `setupassistant`, which baselines refresh,
and the rest in `userland`.

## Mapping to the macOS stage model

The macOS build uses the same three key names and calls them stages. The JSON keys are the same
word on both platforms; the Windows code and registry say *phase* (`InstallationPhase`, and a
`Phase` value under each status key). The two builds differ in how they time `setupassistant`
and `userland`; see https://github.com/bootstrapmate/bootstrapmate-macintosh/wiki/Stages.

## See also

- [Preflight and Baseline](Preflight-and-Baseline)
- [Manifest Reference](Manifest-Reference)
- [Item Types](Item-Types)
- [How It Works](How-It-Works)
- [Autopilot and the ESP](Autopilot-and-the-ESP)
