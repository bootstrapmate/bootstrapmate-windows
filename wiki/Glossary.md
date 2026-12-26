# Glossary

The terms used across this wiki, with the meaning they carry here. Several of them are
borrowed from Munki and from InstallApplications and do not mean quite the same thing in
BootstrapMate — those collisions are called out explicitly.

## BootstrapMate terms

### manifest

The document BootstrapMate downloads and runs: JSON or YAML, served over HTTPS, listing what to
install. It has up to three root keys, `preflight`, `setupassistant` and `userland`, each holding
an array of items.

**This is not a Munki or Cimian manifest.** A Munki manifest describes the desired software
state of a client and is re-evaluated on every check-in, with catalogs, pkginfo and an
`installs` array behind it. A BootstrapMate manifest is a one-shot ordered list of downloads
to run during provisioning; it has no desired-state semantics and no uninstall concept. If an admin hands you "the manifest" and you are not sure which one they
mean, ask. The full schema is in [Manifest Reference](Manifest-Reference).

### item

One unit of work inside a phase: one download plus one installation. An item names `name`,
`url`, `file` and `type`, and optionally `arguments`, `condition` and a few others. Items are
independent — one failing does not stop the others.

### phase

The Windows code and registry name for the manifest's groupings: `Preflight`, `SetupAssistant`
and `Userland`, each with a status key under `HKLM\SOFTWARE\BootstrapMate\Status`. **The macOS
build and this wiki call them stages.** Read "phase" and "stage" as the same idea.

All stages run back to back in a single process, so the split is organisational; it comes from
when the run is started, not from anything the tool detects. See [Stages](Stages).

### preflight

The first stage: PowerShell scripts whose exit code chooses the run's mode. `0` skips the run,
`2` runs a baseline, any other positive code provisions, and a negative code fails the run. See
[Preflight and Baseline](Preflight-and-Baseline). Munki uses "preflight" for something different:
its own hook script that runs before each `managedsoftwareupdate` check.

### baseline

The mode a preflight chooses with exit `2`, for a machine already provisioned and in use. It runs
`setupassistant` only, with no dialog, skips items already installed, and is throttled to once per
`BaselineMinIntervalHours`. See [Preflight and Baseline](Preflight-and-Baseline).

### install ledger

`C:\ProgramData\ManagedBootstrap\installed.json`: the SHA-256 of every package file BootstrapMate
has installed. A baseline skips any file already in it.

### last-run record

`C:\ProgramData\ManagedBootstrap\last-run.json`: the most recent run's mode, status and items,
printed as one line by `--last-run`. See [Logging and Reporting](Logging-and-Reporting).

### setupassistant

The first install stage. On macOS the name is literal: it runs while Setup Assistant is still on
screen. On Windows it is a label for the first install array, which in practice runs during the
Enrollment Status Page because that is when the MSI starts the run. Baseline runs refresh it.

### userland

The second install stage. On Windows it runs immediately after `setupassistant` in the same
SYSTEM process, so its items do **not** run in a user's session, and a baseline never runs it.
Anything genuinely user-context belongs in the ongoing management tool.

### handoff

What BootstrapMate leaves behind for the tool that manages the device from then on — Cimian on
Windows, Munki on macOS. BootstrapMate's job is finished once that tool is installed and
running; it does no ongoing management of its own. See [Handoff to Cimian](Handoff-to-Cimian).

## Windows platform terms

### OOBE (Out-of-Box Experience)

The Windows first-boot setup flow a device runs through before anyone signs in. During OOBE
there is no user session and no user profile, and network access can be intermittent —
which is why BootstrapMate's signature verification deliberately skips revocation checks.

### ESP (Enrollment Status Page)

The Autopilot screen that blocks a user from reaching the desktop while enrollment-time apps
and policies install. Apps delivered as blocking ESP applications are the normal way to get
BootstrapMate to run early. BootstrapMate does not detect the ESP — it has no idea whether it
is running inside one. See [Autopilot and the ESP](Autopilot-and-the-ESP).

### Autopilot

Microsoft's Windows provisioning service: a device boots, identifies itself against a profile
registered by hardware hash, and enrolls into Intune before first use, optionally showing the
ESP while it does. Autopilot is the *context* BootstrapMate is usually deployed into, not a
dependency of it — BootstrapMate is MDM-agnostic and runs anywhere you can invoke it elevated.

### Intune Win32 app

The `.intunewin` packaging format Intune uses for classic Windows installers. It carries an
install command, an uninstall command and a **detection rule**. BootstrapMate's build produces
`.intunewin` output alongside the MSI. See [Deployment](Deployment).

### detection script

The PowerShell script an Intune Win32 app runs to decide whether the app is already installed:
exit 0 means present, exit 1 means install it. Getting this wrong makes Intune reinstall
endlessly. `HKLM\SOFTWARE\BootstrapMate\LastRunVersion` is written by the MSI at install as well
as by a clean run, so a rule on it alone detects the install; read `last-run.json` to detect a
completed bootstrap. See [Deployment](Deployment#detection).

### ProductCode and UpgradeCode

Two GUIDs in every MSI. The **ProductCode** identifies one specific product version and
changes with each build — BootstrapMate does not declare one, so WiX generates a fresh
ProductCode per build. The **UpgradeCode** identifies the product family across versions and
must stay fixed for upgrades to be recognised; BootstrapMate's is
`{87654321-4321-8765-CBA9-BA0987654321}`. Detect on the UpgradeCode or on a registry value,
never on a ProductCode.

## Neighbouring tools

### Cimian

The Windows configuration-management client BootstrapMate normally hands off to: the ongoing
layer that keeps software installed and updated after provisioning ends. BootstrapMate routes an
MSI containing the marker `CIMIAN_PKG_BUILD_INFO` to sbin-installer, and writes its session logs
in Cimian's format. See [Handoff to Cimian](Handoff-to-Cimian).

### Munki

The macOS configuration-management system Cimian is modelled on, and the handoff target of
BootstrapMate for macOS. Its vocabulary — manifest, catalog, pkginfo, installs array,
bootstrap mode — is where several words in this glossary come from. Munki does not run on
Windows; it appears here because the two BootstrapMate wikis share terminology.

## See also

- [Overview](Overview)
- [How It Works](How-It-Works)
- [Manifest Reference](Manifest-Reference)
- [Handoff to Cimian](Handoff-to-Cimian)
- [Preflight and Baseline](Preflight-and-Baseline)
- [FAQ](FAQ)
