# Troubleshooting and Gotchas

Symptom-first diagnosis for a run that did something you did not expect, plus the behaviours
an administrator can plausibly trip over. Read [Logging and Reporting](Logging-and-Reporting)
first if you have not found the log yet.

Start with the last run's summary, which needs no elevation:

```
managedbootstrapinstall.exe --last-run
```

Then find the newest log. Each run has its own session directory, so the search recurses:

```powershell
Get-ChildItem C:\ProgramData\ManagedBootstrap\logs -Filter *.log -Recurse | Sort-Object LastWriteTime -Descending | Select-Object -First 1
```

## Symptoms

**Nothing ran at all; there is no log for the provisioning window.**
The CLI was never started. The MSI's install-time run goes through the `BootstrapMate
Self-Heal` scheduled task, and the custom action that starts it ignores its result, so the MSI
reports success either way. Check that the task exists and read its last result:

```
schtasks /Query /TN "BootstrapMate Self-Heal" /V /FO LIST
```

Also check whether the MSI installed at all (`HKLM\SOFTWARE\BootstrapMate` → `Version`). An MSI
built in the same hour as the installed one does not upgrade it, so it never starts an
install-time run. See [Building and Signing](Building-and-Signing#versioning).

**`--last-run` says `skip` and nothing installed.**
Either the preflight returned `0`, or it asked for baseline and the throttle skipped the run.
The log says which: `Preflight script {name} exited 0 - skipping bootstrap`, or `[SKIPPED]
Baseline throttle: skipping this run: {reason}` with the time the next baseline is allowed. To
force a baseline, create `C:\ProgramData\ManagedBootstrap\.bootstrap_force`. See
[Preflight and Baseline](Preflight-and-Baseline).

**The run exited `3`.**
It was not elevated, and it either had `--silent` (which cannot show a UAC prompt) or had no
interactive console to ask from. Nothing was installed. Run it as SYSTEM through the scheduled
task, or from an elevated shell.

**The run exited `1` immediately.**
Look at the top of the log or the console:

* `Unrecognised argument: <arg>`: the command line has a switch the CLI does not accept. See
  [Command Line Reference](Command-Line-Reference).
* `ERROR: --url requires a URL parameter`, or `--headers requires a header value`.
* `--dry-run is not implemented…` or `DryRun is set in policy or settings…`: dry run is on. The
  GUI's **Dry run** toggle sets `DryRun` for every run on the device.
* `Timed out after 30 minutes waiting for another BootstrapMate instance to finish`.
* `Preflight failed - setupassistant and userland are skipped`: a preflight script returned a
  negative code, or could not be downloaded, verified or started.
* `Error processing manifest: {msg}`: the manifest did not download or parse.

**The run exited `2`.**
At least one package failed; the rest were still attempted. `--last-run` names the failed items
with their first error line, and so does `LastError` under
`HKLM\SOFTWARE\BootstrapMate\Status\SetupAssistant` and `...\Userland`. The failed files are
kept in `C:\ProgramData\ManagedBootstrap\cache` for inspection.

```powershell
Select-String 'Failed to install package ' <logfile>
```

**A download stalled or timed out.**
A download fails when no data arrives for `NetworkTimeout` seconds (default 120) or an attempt
runs past 30 minutes, and it is retried up to three attempts in all. The log shows `Download of
{name} failed (attempt 1/3): Download stalled: no data for 120 seconds - retrying in 10s`. A
`4xx` response is not retried. Raise `NetworkTimeout` for a slow link; see
[Retries and Timeouts](Retries-and-Timeouts).

**A package failed with `SHA-256 mismatch`.**
The item's `hash` does not match what was downloaded, or the `hash` is not a 64-digit SHA-256
digest. The message gives both values. Update the manifest, or check that the host is serving
the file you expect. A `hash` is optional; an item without one logs its SHA-256 at Debug so it
can be copied into the manifest.

**An MSI failed with 1603.**
1603 is treated as retryable: a normal package gets 5 attempts 10 seconds apart, and the
sbin-installer package gets 10 attempts 15 seconds apart, retrying on any non-zero code. The
other retryable codes are 1619, 1620 and 1612. The log shows each attempt as `MSI error 1603,
retrying in 10 seconds... (attempt 1/5)` and ends with `MSI installer failed with exit code:
{n}`. Diagnose the 1603 from the package's own MSI logging; BootstrapMate runs `msiexec /i
"<path>" /qn /norestart` followed by the item's `arguments`.

**Installs are blocked by another installer.**
1618 (`ERROR_INSTALL_ALREADY_RUNNING`) is not a failure. Before each launch BootstrapMate waits up
to 600 seconds for the Windows Installer mutex, and a 1618 backs off and retries without using a
retry attempt, up to 30 times. Look for `MSI already running (1618)` and `Windows Installer still
busy after 600s` in the log. During the ESP the other installer is usually the Intune Management
Extension.

**A Cimian-built MSI went to `msiexec` instead of sbin-installer.**
A Cimian-built MSI goes to sbin-installer only when sbin-installer is present, the item carries
no `arguments` (those are msiexec arguments), and the item is not the sbin-installer package
itself. The Debug log names the reason. See [Item Types](Item-Types#msi).

**Package downloads fail with `Download failed: Forbidden`.**
Check the Debug line `Authorization header withheld for cross-host download: {url}`. The
`AuthorizationHeader` is sent only to the manifest's host. A package on another host must be
reachable without it, and a package on the manifest's host receives it. Some object stores
return 403 for a public object requested with an `Authorization` header they cannot validate.

**The header stopped working after a standard user ran something.**
The header lives in `HKLM\SOFTWARE\BootstrapMate\Secrets`, which only SYSTEM and Administrators
can read, so an unelevated process sees no header. Install runs are always elevated, so this
affects only the GUI's Manifest Preview when unelevated. See
[Preferences](Preferences#credential-headers).

**A setting in `HKLM\SOFTWARE\BootstrapMate\Settings` does nothing.**
Check the policy key first: policy wins. Then check that the value is in the 64-bit view, not
under `WOW6432Node`, which is never read. A `ManifestUrl` written by hand to the settings key
is reset to the build's default on every MSI install or upgrade; set it by policy.

**`--save-settings` reset settings I had not mentioned.**
It writes every setting, at its default where the command line does not give one, and deletes a
stored `ReportingHeader` from the `Secrets` key. Policy-managed values are skipped. Use the GUI or a direct registry write to change one value. See
[Command Line Reference](Command-Line-Reference#--save-settings).

**A signature check failed.**
Look for `Signature check failed for {file}: {reason}` and `Refusing to install {file} —
{reason}`. An untrusted signature can be allowed with `AllowUnsigned`, which logs `untrusted
signature ({detail}) — allowed because AllowUnsigned is set`. A publisher mismatch is always
refused and reads `publisher mismatch — found '{p}', expected publisher '{x}'`. The publisher
test is a case-insensitive substring of the certificate's CN, so an over-narrow
`ExpectedPublisher` is the usual cause. Revocation is not checked. See
[Security and Package Verification](Security-and-Package-Verification).

**No progress dialog appeared.**
The dialog opens only on a run that provisions; Skip and Baseline runs never show one. It also
needs `C:\Program Files\csharpDialog\dialog.exe`. Without it the log carries `csharpdialog not
found at {path} - running in headless mode` at Debug level and every dialog call does nothing.
`EnableDialog = 0`, `NoDialog = 1` and `--no-dialog` all turn it off, and the scheduled task
passes `--no-dialog`. A csharpDialog that requires an authorisation key exits `30` when it gets none
or the wrong one; the run continues without a dialog and logs `csharpdialog requires an authorisation
key and none was found` or `csharpdialog rejected the authorisation key`. Supply the key through the
`DIALOG_AUTH_KEY` environment variable or the file named by
[`DialogAuthKeyPath`](Preferences#dialogauthkeypath).

**A `.pkg` or `.nupkg` install failed with no useful detail.**
sbin-installer's output is logged at Debug. Read the log file directly rather than a filtered
view, or run with `--verbose`.

**The run threw before installing anything.**
An item missing `name` throws when the progress dialog lists every item, before any install,
and when the log describes a reordered phase. Give every item a `name`; `displayname` is not
read.

**The GUI's Prefs tab will not let me edit anything.**
Only a setting managed by policy is locked (shown in gray). Other edits are kept by **Save**, which
asks for administrator approval. See [Managed Bootstrap Install App](Managed-Bootstrap-Install-App).

## Gotchas

**`LastRunVersion` is written by the MSI as well as by a run.** The MSI writes its version
there at install, and a run with a failed package leaves the existing value in place. Detect a
completed bootstrap from `last-run.json`, not from `LastRunVersion` alone. See
[Logging and Reporting](Logging-and-Reporting#detecting-a-good-run).

**The example detection scripts carry a hard-coded version.** The scripts in
`examples/detection-scripts/` compare `LastRunVersion` to a literal and report a mismatch on any
other build until you update it.

**`CustomInstallPath` is inert.** It is read and shown in the GUI, but nothing uses it.

**`NoDialog`, `BlurScreen`, `DialogTitle` and `DialogMessage` from configuration apply only
when the run takes its URL from configuration.** A run started with `--url` uses the matching
command-line switches instead. `EnableDialog` and `DialogIcon` apply either way.

**Session logs of runs that stopped early stay at `running`.** A run that exits before it
reaches the manifest (an unrecognised argument, refused elevation) never closes its
`session.json`. `last-run.json` is not touched by such a run.

**Phase status keys expire.** At the start of each run, phase keys completed more than 24 hours
earlier are deleted before the run writes fresh ones.

**Chocolatey repair rewrites the machine `PATH`.** When Chocolatey's directory exists but
`choco.exe` does not work, BootstrapMate deletes `C:\ProgramData\chocolatey`, clears
`ChocolateyInstall`, and removes Chocolatey's own directory from the machine `PATH`, preserving
the value's registry type. `Broken Chocolatey detected` precedes it in the log. It also needs
internet access to `community.chocolatey.org` to reinstall.

**A hung installer hangs the run.** BootstrapMate waits for each installer or script to exit with
no time limit.

## See also

* [Logging and Reporting](Logging-and-Reporting)
* [Preflight and Baseline](Preflight-and-Baseline)
* [Deployment](Deployment)
* [Security and Package Verification](Security-and-Package-Verification)
* [Command Line Reference](Command-Line-Reference)
