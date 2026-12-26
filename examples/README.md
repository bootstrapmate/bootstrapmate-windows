# Manifest examples

## Baseline configuration

BootstrapMate has no built-in manifest. `baseline/` holds a neutral starting point:

- `baseline/manifest.json` is a valid manifest that installs nothing. Serve it from your own
  host, then add your items to it.
- `baseline/policy.reg` lists every policy setting. Imported unchanged it sets only
  `ManifestUrl`, to a made-up address that you replace with yours.

A device with no `ManifestUrl` installs nothing, logs which setting is missing and exits `1`,
without contacting any address.

## A manifest with items

`bootstrapmate.json` is a minimal, working manifest. Point the CLI at a copy of it:

```powershell
managedbootstrapinstall.exe --url https://example.com/bootstrap/bootstrapmate.json
```

## Item keys

Every item **must** carry `name`, `url`, `file` and `type` — the parser reads all four
with `GetProperty`, so an item missing any of them aborts that item. `name` is the key
the parser reads for the display name; there is no `displayname` key.

Optional keys: `arguments`, `target` (sbin-installer `pkg` items), `condition`
(`architecture_x64` / `architecture_arm64`), `expectedPublisher`, `allowUnsigned` and
`hash`.

## Payload hashes

`hash` is the SHA-256 of the file, as hex, optionally prefixed with `sha256:`. A download
that does not match fails the item. The value in the example is a placeholder that matches
no file: replace it with the digest of your own package, or the item will be refused.

```powershell
(Get-FileHash .\SampleApp.msi -Algorithm SHA256).Hash
```

An item without `hash` is not pinned. Authenticode verification of `msi` and `exe`
installers is a separate check; see the signature verification section of the top-level
README.

## Detection scripts

`detection-scripts/` holds Intune Win32 detection scripts for the setup-assistant phase,
the userland phase and a generic "did the last run succeed" check.
