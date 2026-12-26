# Conditions and Skipping

Per-item gating in this build is one key with two accepted values, plus the skips a baseline run
makes on its own. Gating a whole run is the preflight's job. This page states exactly what each
mechanism does and what administrators do when they need more.

## The `condition` key

`condition` is a string on an item. It is not an expression language; two substring tests are
run against it and everything else in the string is ignored.

| Substring | Item is skipped when |
|---|---|
| `architecture_x64` | The OS architecture is not `X64` |
| `architecture_arm64` | The OS architecture is not `ARM64` |

A `condition` containing neither substring never skips anything, and neither does an item with
no `condition`. It applies to preflight items as well as install items.

```json
{
  "name": "Design Suite (x64)",
  "url": "https://example.com/bootstrap/packages/DesignSuite-x64.msi",
  "file": "DesignSuite-x64.msi",
  "type": "msi",
  "condition": "architecture_x64"
}
```

Ship the same item twice, once per architecture, with a different `url`, `file` and
`condition`, to deliver an architecture-specific payload.

### What "architecture" means

The comparison uses the OS architecture, not the process architecture: an x64 build running
under ARM64 emulation still reports `ARM64` and gets the ARM64 items. An `X86` device matches
neither substring, so an item carrying either condition is skipped on it.

### How an architecture skip is reported

```
[SKIPPED] Skipping - x64 condition not met on {architecture}
```

Grep for `[SKIPPED]` to find every skip in a run. The item is recorded as `skipped` in
`last-run.json`, and the progress dialog marks it `Architecture mismatch`. A skip does not fail
the item, the stage or the run.

## Skips a baseline run makes

In baseline mode BootstrapMate also skips, without any manifest condition:

* Items with `"baseline": false`.
* Items whose `hash` is in the install ledger, or whose MSI product is installed at the item's
  version or newer.

These are logged `[SKIPPED]` with the reason and recorded as `skipped`. Provisioning runs make
neither skip; they install every item. See [Preflight and Baseline](Preflight-and-Baseline).

## Gating a whole run

A `preflight` script decides whether the run happens at all: exit `0` skips it, `2` runs a
baseline, any other positive code provisions. That is where to test "is this machine already
provisioned", "is this the right hardware", or anything else that should stop the run before it
starts.

## What does not exist

* No `installs` array, receipt check or file check in provisioning mode. A provisioning run
  installs every item; only baseline mode skips what is already present.
* No OS version, hostname, domain, group, model or registry conditions on an item.
* No `required` flag, no dependencies, no `donotwait`. Every item is attempted, and a failure is
  logged and stepped over.
* No way to gate a single install stage except leaving its key out, which records it as
  `Skipped`, or a baseline, which skips `userland`.

## What administrators do instead

**Put the condition inside a `ps1` item.** A script can test anything and exit `0` when there is
nothing to do. Since a non-zero exit is the only failure signal, a script that decides to do
nothing must exit `0`.

**Gate the whole run in a preflight script.** See above.

**Gate delivery at the deployment layer.** BootstrapMate is normally delivered as a required
Win32 app, so the app's requirement rules and assignments decide which devices run it at all.

The macOS model is described at
https://github.com/bootstrapmate/bootstrapmate-macintosh/wiki/Conditions-and-Skipping.

## See also

- [Preflight and Baseline](Preflight-and-Baseline)
- [Manifest Reference](Manifest-Reference)
- [Item Types](Item-Types)
- [Stages](Stages)
- [Deployment](Deployment)
