# Managed Bootstrap Install App

**Managed Bootstrap Install** is the optional desktop app installed beside the command-line
tool. It shows and edits the machine settings, runs the CLI with live output, and browses past
run logs. It is an operator's convenience, not part of the provisioning path: it never installs
anything itself, it starts `managedbootstrapinstall.exe`, and an unattended run does not involve
it.

## Where it is

| Item | Value |
|---|---|
| Executable | `C:\Program Files\BootstrapMate\Managed Bootstrap Install.exe` |
| Start Menu entry | **Managed Bootstrap Install** |
| Framework | WinUI 3 on the Windows App SDK, self-contained, .NET 10 |
| Window title | Managed Bootstrap Install |

The app's manifest requests `asInvoker`, so it opens with the signed-in user's token.

If the app fails during startup it writes the exception to
`%LOCALAPPDATA%\BootstrapMate\startup-crash.log`.

## Prefs

The first tab, and the one the app opens on. It shows the settings from
`HKLM\SOFTWARE\BootstrapMate\Settings`, with policy values from
`HKLM\SOFTWARE\Policies\BootstrapMate` applied on top:

| Section | Settings |
|---|---|
| Connection | Manifest URL, with a **Manifest Preview** that fetches and shows the manifest; Authorization Header |
| Behavior | Suppress console output, Enable verbose logging, Dry run (refuse to run) |
| Dialog | Show progress dialog, Title, Message, Icon, Blur screen behind dialog |
| Advanced | Custom Install Path, Network Timeout |

Reporting, signature verification and the baseline interval are not on this tab; set them
through policy or the registry. See [Preferences](Preferences).

### Saving changes

Every setting policy does not manage is editable. Edits stay pending until you press **Save** (or
**Discard**). Settings live in `HKLM`, so if the app is not elevated, Save asks for administrator
approval through UAC; declining the prompt leaves the edits pending. Save writes only the settings
this tab shows, so values it does not show keep whatever the key already holds. Settings shown in
gray have been configured by a policy.

### Services

The **Services** card is read-only. It shows the scheduled task the installer registers,
**Daily self-heal** (`BootstrapMate Self-Heal`), with its current state; expand the entry for
details.

### The Authorization header

A saved header is never displayed. The field's placeholder reads `Token saved — enter new to
replace` when one exists. A new value is saved to `HKLM\SOFTWARE\BootstrapMate\Secrets`, the
protected key, and never placed on the CLI's command line. The Manifest Preview uses the typed
value, or the saved one when the field is empty.

### Dry run

The **Dry run (refuse to run)** toggle saves `DryRun`. While it is on, every run on the device
refuses to start, the scheduled task included, and a run from the Run tab passes `--dry-run` and
exits `1`. It is a way to stop a device from running, not a rehearsal.

## Run

**Run Managed Bootstrap Install** starts the CLI elevated, through UAC. The command line is
`--verbose` followed by switches built from the Prefs tab:

| Prefs setting | Switch |
|---|---|
| Manifest URL | `--url <url>` |
| Dry run | `--dry-run` |
| Suppress console output | `--silent` |
| Enable verbose logging | `--verbose` |
| Show progress dialog off | `--no-dialog` |
| Blur screen behind dialog | `--blur-screen` |
| Title, when not the default | `--dialog-title <text>` |
| Message, when not the default | `--dialog-message <text>` |

The app finds the CLI in `C:\Program Files\BootstrapMate`, then beside itself, then in a
development layout's `..\..\executables\<arch>\`. It then tails the run's session log,
`C:\ProgramData\ManagedBootstrap\logs\<date>\<time>\bootstrap.log`, colouring lines by level and
counting steps from `[PROGRESS]` lines and errors from `ERROR` lines. **Debug** shows or hides
Debug lines, and **Clear** empties the view. When the run ends the tab shows success, or
`Failed (exit code N)` with the CLI's exit code; see
[Command Line Reference](Command-Line-Reference#exit-codes).

While a run is going the button reads **Stop**. Stopping a run asks the progress dialog to quit through its command file, ends any `dialog.exe`
it can, and ends the CLI's process tree. A package installer that was mid-install when the CLI
ended is not rolled back.

## Logs

Lists every run, newest first, by session id, plus any flat `*.log` files at the root of
`C:\ProgramData\ManagedBootstrap\logs`. Selecting one shows its `bootstrap.log`, coloured by
level, and a filter box narrows the lines. The tab can open the selected log in an editor or
open its folder. Logs are opened with shared read access, so a run in progress can be read here
too. `events.jsonl` and `session.json` are not shown; see
[Logging and Reporting](Logging-and-Reporting).

## See also

* [Preferences](Preferences)
* [Command Line Reference](Command-Line-Reference)
* [Logging and Reporting](Logging-and-Reporting)
* [Deployment](Deployment)
